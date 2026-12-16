using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace DontBoomMe.Editor
{
    /// <summary>
    /// 纯编辑器辅助工具：关闭 Game 视图中的 Gizmos 开关及 Canvas 辅助白框线。
    /// 仅在 Unity 编辑器内生效，完全不修改场景物体，不影响游戏逻辑或打包结果。
    /// </summary>
    public static class GameViewGizmoCleaner
    {
        [MenuItem("DontBoomMe/隐藏 Game 视图辅助白线 (关闭 Gizmos)")]
        public static void HideGameViewWhiteLine()
        {
            bool gizmoDisabled = DisableGameViewGizmos();

            Debug.Log(
                $"[GameViewGizmoCleaner] 已处理编辑器辅助白线：" +
                $"Game 视图 Gizmos 已关闭={gizmoDisabled}（纯编辑器设置，不影响游戏运行）。"
            );
        }

        private static bool DisableGameViewGizmos()
        {
            Type gameViewType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
            if (gameViewType == null)
            {
                return false;
            }

            UnityEngine.Object[] windows = Resources.FindObjectsOfTypeAll(gameViewType);
            if (windows == null || windows.Length == 0)
            {
                return false;
            }

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            PropertyInfo gizmosProp = gameViewType.GetProperty("gizmos", flags)
                                      ?? gameViewType.BaseType?.GetProperty("gizmos", flags);
            FieldInfo gizmosField = gameViewType.GetField("m_Gizmos", flags)
                                    ?? gameViewType.BaseType?.GetField("m_Gizmos", flags);

            bool changedAny = false;
            foreach (UnityEngine.Object window in windows)
            {
                if (gizmosProp != null && gizmosProp.CanWrite)
                {
                    gizmosProp.SetValue(window, false);
                    changedAny = true;
                }
                else if (gizmosField != null)
                {
                    gizmosField.SetValue(window, false);
                    changedAny = true;
                }

                if (window is EditorWindow editorWindow)
                {
                    editorWindow.Repaint();
                }
            }

            return changedAny;
        }
    }
}
