using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DontBoomMe.Card.Layout;
using DontBoomMe.Network;
using DontBoomMe.UI;

namespace DontBoomMe.EditorTools
{
    /// <summary>
    /// 布局、红蓝像素火焰、5人(bot)头像栏、甩锅选目标、预言弹窗与残局死斗一键自检截图工具。
    /// </summary>
    public static class FuseVfxSelfCheck
    {
        private const int CaptureWidth = 1920;
        private const int CaptureHeight = 1080;

        [MenuItem("DontBoomMe/确保场景挂载联机对局控制器")]
        public static void EnsureOnlineMatchControllerInScene()
        {
            OnlineMatchController existing = Object.FindAnyObjectByType<OnlineMatchController>(FindObjectsInactive.Include);
            if (existing == null)
            {
                GameObject go = new GameObject("联机对局控制器");
                existing = go.AddComponent<OnlineMatchController>();
                EditorSceneManager.MarkSceneDirty(go.scene);
                EditorSceneManager.SaveOpenScenes();
                Debug.Log("[FuseVfxSelfCheck] 已在当前场景创建并保存「联机对局控制器」。");
            }
        }

        [MenuItem("DontBoomMe/一键自检截取全状态对比图")]
        public static void RunSelfCheckCapture()
        {
            EnsureOnlineMatchControllerInScene();

            FuseTimerController fuse = Object.FindAnyObjectByType<FuseTimerController>(FindObjectsInactive.Include);
            BombProbabilityPieController pie = Object.FindAnyObjectByType<BombProbabilityPieController>(FindObjectsInactive.Include);
            HandLayoutController hand = Object.FindAnyObjectByType<HandLayoutController>(FindObjectsInactive.Include);
            TopPlayerBarController topBar = Object.FindAnyObjectByType<TopPlayerBarController>(FindObjectsInactive.Include);
            OnlineMatchController matchCtrl = Object.FindAnyObjectByType<OnlineMatchController>(FindObjectsInactive.Include);
            Camera mainCam = Camera.main ?? Object.FindAnyObjectByType<Camera>();
            if (fuse == null || mainCam == null)
            {
                Debug.LogError("[FuseVfxSelfCheck] 未找到 FuseTimerController 或 Main Camera，请先运行引线搭建菜单。");
                return;
            }

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string docsDir = Path.Combine(projectRoot, "Docs");
            Directory.CreateDirectory(docsDir);

            string redPath = Path.Combine(docsDir, "fuse_check_red.png");
            string bluePath = Path.Combine(docsDir, "fuse_check_blue.png");
            string targetPath = Path.Combine(docsDir, "check_targeting.png");
            string prophecyPath = Path.Combine(docsDir, "check_prophecy.png");
            string deathmatchPath = Path.Combine(docsDir, "check_deathmatch.png");

            var mock5Players = new List<RoomPlayerSyncItemDto>
            {
                new() { playerId = "p_me", playerName = "房主小明", seatIndex = 0, avatarIndex = 0, handCount = 5, isAlive = true, isOnline = true, isBot = false },
                new() { playerId = "bot_1", playerName = "阿哲(bot)", seatIndex = 1, avatarIndex = 1, handCount = 4, isAlive = true, isOnline = true, isBot = true },
                new() { playerId = "bot_2", playerName = "团子(bot)", seatIndex = 2, avatarIndex = 2, handCount = 6, isAlive = true, isOnline = true, isBot = true },
                new() { playerId = "bot_3", playerName = "橘猫(bot)", seatIndex = 3, avatarIndex = 3, handCount = 3, isAlive = true, isOnline = true, isBot = true },
                new() { playerId = "bot_4", playerName = "豆包(bot)", seatIndex = 4, avatarIndex = 4, handCount = 0, isAlive = false, isOnline = true, isBot = true }
            };

            bool spawnedTempHand = false;
            try
            {
                if (hand != null && hand.HandCount == 0)
                {
                    hand.SpawnStartingHand();
                    spawnedTempHand = true;
                    if (hand.HandCount > 0)
                    {
                        int midIdx = hand.HandCount / 2;
                        hand.SelectCard(hand.ActiveCards[midIdx]);
                        hand.RefreshLayout(instant: true);
                    }
                }

                // 1) 常规红火 + 5人(bot)顶部头像高亮 + 低危概率
                if (topBar != null) topBar.SetInspectionState(mock5Players, "p_me", "bot_1", targetingMode: false);
                if (pie != null) pie.SetInspectionState(4, 31, false);
                CaptureState(mainCam, fuse, 0.65f, "阿哲(bot) 思考中", 1.6f, false, redPath);

                // 2) 危急蓝火 + 高危概率
                if (topBar != null) topBar.SetInspectionState(mock5Players, "p_me", "p_me", targetingMode: false);
                if (pie != null) pie.SetInspectionState(3, 8, false);
                CaptureState(mainCam, fuse, 0.15f, "你的回合", 1.4f, false, bluePath);

                // 3) 甩锅点击顶部头像选目标态
                if (topBar != null) topBar.SetInspectionState(mock5Players, "p_me", "p_me", targetingMode: true, targetingCardName: "甩锅");
                if (pie != null) pie.SetInspectionState(4, 24, false);
                CaptureState(mainCam, fuse, 0.55f, "你的回合", 1.2f, false, targetPath);

                // 4) 牌堆预言重排弹窗
                if (topBar != null) topBar.SetInspectionState(mock5Players, "p_me", "p_me", targetingMode: false);
                if (matchCtrl != null) matchCtrl.ShowInspectionProphecyPopup();
                CaptureState(mainCam, fuse, 0.50f, "你的回合", 1.0f, false, prophecyPath);
                if (matchCtrl != null) matchCtrl.HideInspectionPopups();

                // 5) 残局死斗态
                if (topBar != null) topBar.SetInspectionState(mock5Players, "p_me", "p_me", targetingMode: false);
                if (pie != null) pie.SetInspectionState(0, 12, true);
                CaptureState(mainCam, fuse, 0.45f, "残局死斗", 1.4f, true, deathmatchPath);
            }
            finally
            {
                if (spawnedTempHand && hand != null) hand.ClearHand();
                if (matchCtrl != null) matchCtrl.HideInspectionPopups();
                if (topBar != null) topBar.ClearInspectionState();
                if (pie != null) pie.ClearInspectionState();
                fuse.ClearInspectionState();
            }

            Debug.Log($"[FuseVfxSelfCheck] 全状态自检图已生成:\n  {redPath}\n  {bluePath}\n  {targetPath}\n  {prophecyPath}\n  {deathmatchPath}");
        }

        private static void CaptureState(
            Camera cam,
            FuseTimerController fuse,
            float progress,
            string promptLabel,
            float warmupSeconds,
            bool isSuddenDeath,
            string outputPath)
        {
            fuse.SetInspectionState(progress, promptLabel, warmupSeconds, isSuddenDeath);

            // 临时将 ScreenSpaceOverlay 画布切到 ScreenSpaceCamera，以便离屏 RenderTexture 完整渲染所有 UI
            Canvas[] allCanvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var savedModes = new List<(Canvas Canvas, RenderMode Mode, Camera WorldCam, float PlaneDist)>();
            for (int i = 0; i < allCanvases.Length; i++)
            {
                Canvas c = allCanvases[i];
                if (c != null && c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    savedModes.Add((c, c.renderMode, c.worldCamera, c.planeDistance));
                    c.renderMode = RenderMode.ScreenSpaceCamera;
                    c.worldCamera = cam;
                    c.planeDistance = 1.2f;
                }
            }

            Canvas.ForceUpdateCanvases();

            var rtDesc = new RenderTextureDescriptor(CaptureWidth, CaptureHeight, RenderTextureFormat.ARGB32, 24)
            {
                sRGB = true
            };
            RenderTexture rt = RenderTexture.GetTemporary(rtDesc);
            RenderTexture prevActive = RenderTexture.active;
            RenderTexture prevTarget = cam.targetTexture;

            try
            {
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture.active = rt;
                Texture2D tex = new Texture2D(CaptureWidth, CaptureHeight, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, CaptureWidth, CaptureHeight), 0, 0);
                tex.Apply();

                File.WriteAllBytes(outputPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);

                for (int i = 0; i < savedModes.Count; i++)
                {
                    var s = savedModes[i];
                    if (s.Canvas != null)
                    {
                        s.Canvas.renderMode = s.Mode;
                        s.Canvas.worldCamera = s.WorldCam;
                        s.Canvas.planeDistance = s.PlaneDist;
                    }
                }
            }
        }
    }
}
