using System;
using UnityEngine;

namespace DontBoomMe.Settings
{
    /// <summary>
    /// 设置面板分页枚举（第一页：视角设置；第二页：UI 设置）。
    /// </summary>
    public enum SettingsPageType
    {
        Perspective = 0,
        UiDisplay = 1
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
        [Tooltip("摄像机视野角度（FOV）")]
        public float fov = 42f;

        [Tooltip("摄像机世界坐标高度（Y 轴）")]
        public float cameraHeight = 5.15f;

        [Tooltip("摄像机俯仰角度（仅限 Rotation X 轴，单位：度）")]
        public float cameraPitchX = 29f;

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
    /// 本地持久化游戏设置数据结构（序列化为 JSON 写入本地配置文件）。
    /// </summary>
    [Serializable]
    public sealed class GameSettingsData
    {
        [Tooltip("第一人称视角参数")]
        public CameraModeSettings firstPerson = new CameraModeSettings(42f, 5.15f, 29f);

        [Tooltip("游戏内 HUD 显示与布局参数")]
        public HudDisplaySettings hud = HudDisplaySettings.CreateDefault();

        public GameSettingsData Clone()
        {
            return new GameSettingsData
            {
                firstPerson = firstPerson != null ? firstPerson.Clone() : new CameraModeSettings(42f, 5.15f, 29f),
                hud = hud != null ? hud.Clone() : HudDisplaySettings.CreateDefault()
            };
        }

        public bool ApproximatelyEquals(GameSettingsData other, float epsilon = 0.01f)
        {
            if (other == null)
            {
                return false;
            }

            return firstPerson != null && firstPerson.ApproximatelyEquals(other.firstPerson, epsilon)
                && hud != null && hud.ApproximatelyEquals(other.hud, epsilon);
        }

        public static GameSettingsData CreateDefault()
        {
            return new GameSettingsData
            {
                firstPerson = new CameraModeSettings(42f, 5.15f, 29f),
                hud = HudDisplaySettings.CreateDefault()
            };
        }
    }
}
