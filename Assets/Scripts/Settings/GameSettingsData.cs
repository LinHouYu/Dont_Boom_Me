using System;
using UnityEngine;

namespace DontBoomMe.Settings
{
    /// <summary>
    /// 摄像机视角模式枚举。
    /// </summary>
    public enum CameraPerspectiveMode
    {
        /// <summary>第一人称牌桌视角（默认）。</summary>
        FirstPerson = 0,
        /// <summary>纯垂直正俯视视角。</summary>
        TopDown = 1
    }

    /// <summary>
    /// 单一视角模式下的摄像机可调参数（FOV、高度、X 轴俯仰角）。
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
    /// 本地持久化游戏设置数据结构（序列化为 JSON 写入本地配置文件）。
    /// </summary>
    [Serializable]
    public sealed class GameSettingsData
    {
        [Tooltip("当前选中的摄像机视角模式")]
        public CameraPerspectiveMode perspectiveMode = CameraPerspectiveMode.FirstPerson;

        [Tooltip("第一人称视角参数")]
        public CameraModeSettings firstPerson = new CameraModeSettings(42f, 5.15f, 29f);

        [Tooltip("俯视视角参数（纯垂直正俯视）")]
        public CameraModeSettings topDown = new CameraModeSettings(46f, 11.2f, 88f);

        public CameraModeSettings GetModeSettings(CameraPerspectiveMode mode)
        {
            if (mode == CameraPerspectiveMode.TopDown)
            {
                topDown ??= new CameraModeSettings(46f, 11.2f, 88f);
                return topDown;
            }

            firstPerson ??= new CameraModeSettings(42f, 5.15f, 29f);
            return firstPerson;
        }

        public GameSettingsData Clone()
        {
            return new GameSettingsData
            {
                perspectiveMode = perspectiveMode,
                firstPerson = firstPerson != null ? firstPerson.Clone() : new CameraModeSettings(42f, 5.15f, 29f),
                topDown = topDown != null ? topDown.Clone() : new CameraModeSettings(46f, 11.2f, 88f)
            };
        }

        public bool ApproximatelyEquals(GameSettingsData other, float epsilon = 0.01f)
        {
            if (other == null)
            {
                return false;
            }

            return perspectiveMode == other.perspectiveMode
                && firstPerson != null && firstPerson.ApproximatelyEquals(other.firstPerson, epsilon)
                && topDown != null && topDown.ApproximatelyEquals(other.topDown, epsilon);
        }

        public static GameSettingsData CreateDefault()
        {
            return new GameSettingsData
            {
                perspectiveMode = CameraPerspectiveMode.FirstPerson,
                firstPerson = new CameraModeSettings(42f, 5.15f, 29f),
                topDown = new CameraModeSettings(46f, 11.2f, 88f)
            };
        }
    }
}
