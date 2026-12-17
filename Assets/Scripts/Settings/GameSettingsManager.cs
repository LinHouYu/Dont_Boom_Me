using System;
using System.IO;
using UnityEngine;

namespace DontBoomMe.Settings
{
    /// <summary>
    /// 游戏设置本地持久化管理器：
    /// 负责本地 JSON 配置文件的读取与保存、草稿状态管理、未保存改动检测与回滚，
    /// 以及视角参数与 HUD 显示设置的实时预览/应用分发。
    /// </summary>
    public sealed class GameSettingsManager : MonoBehaviour
    {
        [Header("配置文件与引用")]
        [Tooltip("本地配置文件名称（保存于 Application.persistentDataPath 目录下）")]
        [SerializeField] private string configFileName = "game_settings.json";
        [SerializeField] private CameraPerspectiveController perspectiveController;

        [Header("默认参数（可在 Inspector 中微调）")]
        [Tooltip("第一人称默认设置")]
        [SerializeField] private CameraModeSettings defaultFirstPerson = new CameraModeSettings(42f, 5.15f, 29f);
        [Tooltip("HUD 默认显示设置")]
        [SerializeField] private HudDisplaySettings defaultHud = new HudDisplaySettings();

        private GameSettingsData savedSettings;
        private GameSettingsData draftSettings;

        public GameSettingsData SavedSettings => savedSettings;
        public GameSettingsData DraftSettings => draftSettings;
        public string ConfigFilePath => Path.Combine(Application.persistentDataPath, configFileName);
        public bool HasUnsavedChanges => draftSettings != null && savedSettings != null && !draftSettings.ApproximatelyEquals(savedSettings);

        /// <summary>
        /// 每次设置被加载、预览或保存应用时触发（供 HUD 等模块实时响应）。
        /// </summary>
        public event Action<GameSettingsData> OnSettingsApplied;

        private void Awake()
        {
            if (perspectiveController == null)
            {
                perspectiveController = FindAnyObjectByType<CameraPerspectiveController>();
            }

            LoadFromDisk();
        }

        /// <summary>
        /// 生成一套带有当前 Inspector 默认值的干净配置。
        /// </summary>
        public GameSettingsData CreateDefaultSettings()
        {
            return new GameSettingsData
            {
                firstPerson = defaultFirstPerson != null ? defaultFirstPerson.Clone() : new CameraModeSettings(42f, 5.15f, 29f),
                hud = defaultHud != null ? defaultHud.Clone() : HudDisplaySettings.CreateDefault()
            };
        }

        /// <summary>
        /// 从本地配置文件加载设置；若文件不存在或损坏则使用默认配置并自动生成本地文件。
        /// </summary>
        public void LoadFromDisk()
        {
            GameSettingsData loaded = null;
            string path = ConfigFilePath;

            if (File.Exists(path))
            {
                try
                {
                    string json = File.ReadAllText(path);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        loaded = JsonUtility.FromJson<GameSettingsData>(json);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[GameSettingsManager] 读取本地配置文件失败，将回退到默认设置：{ex.Message}", this);
                }
            }

            if (loaded == null)
            {
                loaded = CreateDefaultSettings();
                WriteToDisk(loaded);
            }
            else
            {
                loaded.firstPerson ??= defaultFirstPerson != null ? defaultFirstPerson.Clone() : new CameraModeSettings(42f, 5.15f, 29f);
                loaded.hud ??= defaultHud != null ? defaultHud.Clone() : HudDisplaySettings.CreateDefault();
            }

            savedSettings = loaded.Clone();
            draftSettings = loaded.Clone();
            ApplyToScene(savedSettings, instant: true);
        }

        /// <summary>
        /// 打开设置面板前同步草稿为当前已保存配置。
        /// </summary>
        public void BeginEditSession()
        {
            if (savedSettings == null)
            {
                LoadFromDisk();
            }

            draftSettings = savedSettings.Clone();
        }

        /// <summary>
        /// 将当前草稿参数临时应用到场景（用于“预览”按钮，不写入本地文件）。
        /// </summary>
        public void ApplyDraftPreview()
        {
            if (draftSettings == null)
            {
                return;
            }

            ApplyToScene(draftSettings, instant: false);
        }

        /// <summary>
        /// 将当前草稿重置为默认值（仍属于草稿状态，需点击保存和应用才会写入本地文件）。
        /// </summary>
        public void ResetDraftToDefaults()
        {
            draftSettings = CreateDefaultSettings();
            ApplyToScene(draftSettings, instant: false);
        }

        /// <summary>
        /// 保存当前草稿到本地配置文件并正式应用到游戏画面。
        /// </summary>
        public void SaveAndApplyDraft()
        {
            if (draftSettings == null)
            {
                return;
            }

            savedSettings = draftSettings.Clone();
            WriteToDisk(savedSettings);
            ApplyToScene(savedSettings, instant: false);
        }

        /// <summary>
        /// 放弃未保存的草稿改动，并恢复相机与 HUD 到修改前的已保存状态。
        /// </summary>
        public void DiscardDraftAndRestore()
        {
            if (savedSettings == null)
            {
                return;
            }

            draftSettings = savedSettings.Clone();
            ApplyToScene(savedSettings, instant: false);
        }

        private void ApplyToScene(GameSettingsData data, bool instant)
        {
            if (data == null)
            {
                return;
            }

            if (perspectiveController != null)
            {
                perspectiveController.ApplySettings(data, instant);
            }

            OnSettingsApplied?.Invoke(data);
        }

        private void WriteToDisk(GameSettingsData data)
        {
            try
            {
                string path = ConfigFilePath;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = JsonUtility.ToJson(data, prettyPrint: true);
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[GameSettingsManager] 写入本地配置文件失败：{ex.Message}", this);
            }
        }
    }
}
