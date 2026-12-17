using System.IO;
using UnityEditor;
using UnityEngine;
using DontBoomMe.Card.Layout;
using DontBoomMe.UI;

namespace DontBoomMe.EditorTools
{
    /// <summary>
    /// 布局与红蓝像素火焰一键自检截图工具：
    /// 自动模拟 5 张手牌 + 拿起正中卡牌 + 左下角炸弹概率饼状图 + 常规红火(0.65)/危急蓝火(0.15)，
    /// 直接通过主相机 + URP HDR Bloom 渲染并导出高清截图至 Docs/fuse_check_red.png 与 Docs/fuse_check_blue.png。
    /// </summary>
    public static class FuseVfxSelfCheck
    {
        private const int CaptureWidth = 1920;
        private const int CaptureHeight = 1080;

        [MenuItem("DontBoomMe/一键自检截取红蓝火焰对比图")]
        public static void RunSelfCheckCapture()
        {
            FuseTimerController fuse = Object.FindAnyObjectByType<FuseTimerController>(FindObjectsInactive.Include);
            BombProbabilityPieController pie = Object.FindAnyObjectByType<BombProbabilityPieController>(FindObjectsInactive.Include);
            HandLayoutController hand = Object.FindAnyObjectByType<HandLayoutController>(FindObjectsInactive.Include);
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

            bool spawnedTempHand = false;
            try
            {
                // 在 Edit Mode 临时生成起手牌并拿起中间卡牌，验证手牌/拿起牌/牌堆/左下角 UI 零遮挡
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

                if (pie != null) pie.SetInspectionState(4, 31, false);
                CaptureFuseState(mainCam, fuse, 0.65f, "你的回合", 1.6f, redPath);

                if (pie != null) pie.SetInspectionState(3, 8, false);
                CaptureFuseState(mainCam, fuse, 0.15f, "你的回合", 1.4f, bluePath);
            }
            finally
            {
                if (spawnedTempHand && hand != null)
                {
                    hand.ClearHand();
                }

                if (pie != null)
                {
                    pie.ClearInspectionState();
                }

                // 恢复隐藏/正常驱动状态，避免污染场景默认运行态
                fuse.ClearInspectionState();
            }

            Debug.Log($"[FuseVfxSelfCheck] 自检对比图已生成:\n  红火: {redPath}\n  蓝火: {bluePath}");
        }

        private static void CaptureFuseState(
            Camera cam,
            FuseTimerController fuse,
            float progress,
            string promptLabel,
            float warmupSeconds,
            string outputPath)
        {
            fuse.SetInspectionState(progress, promptLabel, warmupSeconds);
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
            }
        }
    }
}
