using System;
using UnityEngine;

namespace DontBoomMe.Settings
{
    /// <summary>
    /// 设置面板分页枚举（第一页：视角设置；第二页：UI 设置；第三页：画面设置）。
    /// </summary>
    public enum SettingsPageType
    {
        Perspective = 0,
        UiDisplay = 1,
        Graphics = 2
    }

    /// <summary>
    /// 目标帧率预设选项。
    /// </summary>
    public enum FrameRatePreset
    {
        Fps30 = 0,
        Fps60 = 1,
        Fps120 = 2,
        Unlimited = 3,
        Custom = 4
    }

    /// <summary>
    /// 游戏内信息 HUD 停靠角落位置。
    /// </summary>
    public enum HudCornerAnchor
    {
        TopRight = 0,
        TopLeft = 1,
        BottomLeft = 2,
        BottomRight = 3
    }

    /// <summary>
    /// 第一人称视角下的摄像机可调参数（FOV、高度、X 轴俯仰角）。
    /// </summary>
    [Serializable]
    public sealed class CameraModeSettings
    {
        public const float DefaultFov = 35.6f;
        public const float DefaultCameraHeight = 8.54f;
        public const float DefaultCameraPitchX = 50.5f;

        [Tooltip("摄像机视野角度（FOV）")]
        public float fov = DefaultFov;

        [Tooltip("摄像机世界坐标高度（Y 轴）")]
        public float cameraHeight = DefaultCameraHeight;

        [Tooltip("摄像机俯仰角度（仅限 Rotation X 轴，单位：度）")]
        public float cameraPitchX = DefaultCameraPitchX;

        public CameraModeSettings()
        {
        }

        public CameraModeSettings(float fov, float cameraHeight, float cameraPitchX)
        {
            this.fov = fov;
            this.cameraHeight = cameraHeight;
            this.cameraPitchX = cameraPitchX;
        }

        public CameraModeSettings Clone()
        {
            return new CameraModeSettings(fov, cameraHeight, cameraPitchX);
        }

        public bool ApproximatelyEquals(CameraModeSettings other, float epsilon = 0.01f)
        {
            if (other == null)
            {
                return false;
            }

            return Mathf.Abs(fov - other.fov) <= epsilon
                && Mathf.Abs(cameraHeight - other.cameraHeight) <= epsilon
                && Mathf.Abs(cameraPitchX - other.cameraPitchX) <= epsilon;
        }
    }

    /// <summary>
    /// 游戏内 HUD 显示设置（FPS / PING / 玩家人数 / 幸存玩家 / 观战玩家 + 缩放 / 透明度 / 角落位置）。
    /// </summary>
    [Serializable]
    public sealed class HudDisplaySettings
    {
        [Tooltip("是否显示实时帧率 FPS")]
        public bool showFps = true;

        [Tooltip("是否显示网络延迟 PING")]
        public bool showPing = true;

        [Tooltip("是否显示当前房间总玩家人数")]
        public bool showTotalPlayers = true;

        [Tooltip("是否显示当前对局幸存玩家数")]
        public bool showAlivePlayers = true;

        [Tooltip("是否显示当前观战玩家数")]
        public bool showSpectators = true;

        [Tooltip("HUD 整体缩放比例")]
        [Range(0.7f, 1.45f)]
        public float hudScale = 1.0f;

        [Tooltip("HUD 背景与文字透明度")]
        [Range(0.35f, 1.0f)]
        public float hudOpacity = 0.94f;

        [Tooltip("HUD 停靠的屏幕角落位置")]
        public HudCornerAnchor cornerAnchor = HudCornerAnchor.TopRight;

        public HudDisplaySettings Clone()
        {
            return new HudDisplaySettings
            {
                showFps = showFps,
                showPing = showPing,
                showTotalPlayers = showTotalPlayers,
                showAlivePlayers = showAlivePlayers,
                showSpectators = showSpectators,
                hudScale = hudScale,
                hudOpacity = hudOpacity,
                cornerAnchor = cornerAnchor
            };
        }

        public bool ApproximatelyEquals(HudDisplaySettings other, float epsilon = 0.01f)
        {
            if (other == null)
            {
                return false;
            }

            return showFps == other.showFps
                && showPing == other.showPing
                && showTotalPlayers == other.showTotalPlayers
                && showAlivePlayers == other.showAlivePlayers
                && showSpectators == other.showSpectators
                && cornerAnchor == other.cornerAnchor
                && Mathf.Abs(hudScale - other.hudScale) <= epsilon
                && Mathf.Abs(hudOpacity - other.hudOpacity) <= epsilon;
        }

        public static HudDisplaySettings CreateDefault()
        {
            return new HudDisplaySettings
            {
                showFps = true,
                showPing = true,
                showTotalPlayers = true,
                showAlivePlayers = true,
                showSpectators = true,
                hudScale = 1.0f,
                hudOpacity = 0.94f,
                cornerAnchor = HudCornerAnchor.TopRight
            };
        }
    }

    /// <summary>
    /// 画面设置参数（URP 渲染比例、帧率上限预设/自定义值、垂直同步开关）。
    /// </summary>
    [Serializable]
    public sealed class GraphicsSettingsData
    {
        public const float MinRenderScale = 0.5f;
        public const float MaxRenderScale = 2.0f;
        public const int MinCustomFrameRate = 15;
        public const int MaxCustomFrameRate = 240;

        [Tooltip("画面渲染比例（0.5 ~ 2.0，默认 1.0）")]
        [Range(MinRenderScale, MaxRenderScale)]
        public float renderScale = 1.0f;

        [Tooltip("帧率上限选项（30 / 60 / 120 / 无限制 / 自定义，默认 60）")]
        public FrameRatePreset frameRatePreset = FrameRatePreset.Fps60;

        [Tooltip("自定义帧率数值（仅在自定义模式下生效，范围 15 ~ 240）")]
        [Range(MinCustomFrameRate, MaxCustomFrameRate)]
        public int customFrameRate = 60;

        [Tooltip("是否开启垂直同步（默认开启）")]
        public bool vSyncEnabled = true;

        public void Sanitize()
        {
            renderScale = renderScale <= 0.01f ? 1.0f : Mathf.Clamp(renderScale, MinRenderScale, MaxRenderScale);
            customFrameRate = customFrameRate <= 0 ? 60 : Mathf.Clamp(customFrameRate, MinCustomFrameRate, MaxCustomFrameRate);
            if (!Enum.IsDefined(typeof(FrameRatePreset), frameRatePreset))
            {
                frameRatePreset = FrameRatePreset.Fps60;
            }
        }

        public int ResolveTargetFrameRate() => frameRatePreset switch
        {
            FrameRatePreset.Fps30 => 30,
            FrameRatePreset.Fps60 => 60,
            FrameRatePreset.Fps120 => 120,
            FrameRatePreset.Unlimited => -1,
            FrameRatePreset.Custom => Mathf.Clamp(customFrameRate, MinCustomFrameRate, MaxCustomFrameRate),
            _ => 60
        };

        public GraphicsSettingsData Clone()
        {
            return new GraphicsSettingsData
            {
                renderScale = renderScale,
                frameRatePreset = frameRatePreset,
                customFrameRate = customFrameRate,
                vSyncEnabled = vSyncEnabled
            };
        }

        public bool ApproximatelyEquals(GraphicsSettingsData other, float epsilon = 0.01f)
        {
            if (other == null)
            {
                return false;
            }

            return Mathf.Abs(renderScale - other.renderScale) <= epsilon
                && frameRatePreset == other.frameRatePreset
                && customFrameRate == other.customFrameRate
                && vSyncEnabled == other.vSyncEnabled;
        }

        public static GraphicsSettingsData CreateDefault()
        {
            return new GraphicsSettingsData
            {
                renderScale = 1.0f,
                frameRatePreset = FrameRatePreset.Fps60,
                customFrameRate = 60,
                vSyncEnabled = true
            };
        }
    }

    /// <summary>
    /// 本地持久化游戏设置数据结构（序列化为 JSON 写入本地配置文件）。
    /// </summary>
    [Serializable]
    public sealed class GameSettingsData
    {
        public const int CurrentPerspectiveDefaultsVersion = 2;

        [Tooltip("视角默认参数版本号（用于旧版默认配置的自动迁移）")]
        public int perspectiveDefaultsVersion = CurrentPerspectiveDefaultsVersion;

        [Tooltip("第一人称视角参数")]
        public CameraModeSettings firstPerson = new CameraModeSettings(
            CameraModeSettings.DefaultFov,
            CameraModeSettings.DefaultCameraHeight,
            CameraModeSettings.DefaultCameraPitchX);

        [Tooltip("游戏内 HUD 显示与布局参数")]
        public HudDisplaySettings hud = HudDisplaySettings.CreateDefault();

        [Tooltip("画面渲染比例、帧率与垂直同步参数")]
        public GraphicsSettingsData graphics = GraphicsSettingsData.CreateDefault();

        public GameSettingsData Clone()
        {
            return new GameSettingsData
            {
                perspectiveDefaultsVersion = perspectiveDefaultsVersion,
                firstPerson = firstPerson != null
                    ? firstPerson.Clone()
                    : new CameraModeSettings(
                        CameraModeSettings.DefaultFov,
                        CameraModeSettings.DefaultCameraHeight,
                        CameraModeSettings.DefaultCameraPitchX),
                hud = hud != null ? hud.Clone() : HudDisplaySettings.CreateDefault(),
                graphics = graphics != null ? graphics.Clone() : GraphicsSettingsData.CreateDefault()
            };
        }

        public bool ApproximatelyEquals(GameSettingsData other, float epsilon = 0.01f)
        {
            if (other == null)
            {
                return false;
            }

            return firstPerson != null && firstPerson.ApproximatelyEquals(other.firstPerson, epsilon)
                && hud != null && hud.ApproximatelyEquals(other.hud, epsilon)
                && graphics != null && graphics.ApproximatelyEquals(other.graphics, epsilon);
        }

        public static GameSettingsData CreateDefault()
        {
            return new GameSettingsData
            {
                perspectiveDefaultsVersion = CurrentPerspectiveDefaultsVersion,
                firstPerson = new CameraModeSettings(
                    CameraModeSettings.DefaultFov,
                    CameraModeSettings.DefaultCameraHeight,
                    CameraModeSettings.DefaultCameraPitchX),
                hud = HudDisplaySettings.CreateDefault(),
                graphics = GraphicsSettingsData.CreateDefault()
            };
        }
    }
}
