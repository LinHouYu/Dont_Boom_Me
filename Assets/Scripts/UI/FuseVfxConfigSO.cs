using System;
using UnityEngine;

namespace DontBoomMe.UI
{
    [Serializable]
    public struct FuseFireStateParams
    {
        [Tooltip("火焰发射口截面宽度/上下粗细（UI 像素单位，蓝火应比红火更粗 25%~55%）")]
        public float emitterWidth;

        [Tooltip("火焰沿喷射方向的发射口厚度（UI 像素单位）")]
        public float emitterHeight;

        [Tooltip("每秒发射粒子数量（Rate over Time）")]
        public float emissionRate;

        [Tooltip("水平向右喷射最小初速度（UI 像素/秒）")]
        public float startSpeedMin;

        [Tooltip("水平向右喷射最大初速度（UI 像素/秒）")]
        public float startSpeedMax;

        [Tooltip("粒子最小生命周期（秒，蓝火应更短以压短尾焰长度）")]
        public float lifetimeMin;

        [Tooltip("粒子最大生命周期（秒）")]
        public float lifetimeMax;

        [Tooltip("像素方块最小尺寸（UI 像素）")]
        public float sizeMin;

        [Tooltip("像素方块最大尺寸（UI 像素）")]
        public float sizeMax;

        [Tooltip("Noise 扰动强度（蓝火应明显更剧烈）")]
        public float noiseStrength;

        [Tooltip("Noise 扰动频率")]
        public float noiseFrequency;

        [Tooltip("Noise 滚动速度")]
        public float noiseScrollSpeed;

        [Tooltip("Additive 材质 HDR 辉光倍率")]
        public float hdrIntensity;

        [Tooltip("火焰生命周期颜色渐变（底→中→顶）")]
        public Gradient colorOverLifetime;
    }

    /// <summary>
    /// 底部引线计时器特效配置资产：集中暴露红/蓝双态像素火焰、卡通麻绳灰烬与震动参数。
    /// </summary>
    [CreateAssetMenu(fileName = "FuseVfxConfig", menuName = "DontBoomMe/UI/引线燃烧特效配置")]
    public sealed class FuseVfxConfigSO : ScriptableObject
    {
        [Header("危急变蓝阈值与状态过渡")]
        [Range(0.05f, 0.65f)] public float criticalThreshold = 0.30f;
        [Range(1f, 25f)] public float stateTransitionSpeed = 8f;

        [Header("卡通麻绳燃烧与灰烬 Shader 参数")]
        [Range(0.01f, 0.25f)] public float ashLength = 0.125f;
        [Range(0.005f, 0.08f)] public float emberWidth = 0.030f;
        [Range(0.0f, 0.05f)] public float jaggedNoiseAmp = 0.018f;
        [Range(2f, 30f)] public float normalFlickerSpeed = 9f;
        [Range(6f, 50f)] public float criticalFlickerSpeed = 24f;
        [ColorUsage(true, true)] public Color normalEmberHdrColor = new Color(3.5f, 1.05f, 0.14f, 1f);
        [ColorUsage(true, true)] public Color criticalEmberHdrColor = new Color(0.32f, 2.95f, 4.4f, 1f);
        public Color ashColor = new Color(0.18f, 0.18f, 0.20f, 1f);

        [Header("常规红火态参数（修长、高喷射、橙红渐变）")]
        public FuseFireStateParams normalFire = CreateDefaultNormalFire();

        [Header("危急蓝火态参数（更宽 +25%~40%、更短、更高密、更狂躁）")]
        public FuseFireStateParams criticalFire = CreateDefaultCriticalFire();

        [Header("飘落灰烬粒子参数")]
        [Range(5f, 120f)] public float ashNormalEmissionRate = 24f;
        [Range(10f, 180f)] public float ashCriticalEmissionRate = 52f;
        [Range(2f, 16f)] public float ashSizeMin = 4.5f;
        [Range(4f, 20f)] public float ashSizeMax = 8.5f;

        [Header("危急态高频震动（营造爆燃紧迫感）")]
        [Range(0f, 12f)] public float criticalRopeShakeAmp = 3.2f;
        [Range(0f, 14f)] public float criticalBurnPointShakeAmp = 4.6f;
        [Range(10f, 80f)] public float criticalShakeFrequency = 46f;

        [Header("文本配色")]
        public Color normalSecondsColor = Color.white;
        public Color criticalSecondsColor = new Color(0.32f, 0.90f, 1.00f, 1f);
        public Color suddenDeathPromptColor = new Color(1.00f, 0.42f, 0.56f, 1f);
        public Color normalPromptColor = new Color(0.99f, 0.96f, 0.88f, 1f);

        public static FuseFireStateParams CreateDefaultNormalFire()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.00f, 0.98f, 0.80f), 0.00f),
                    new GradientColorKey(new Color(1.00f, 0.78f, 0.20f), 0.25f),
                    new GradientColorKey(new Color(1.00f, 0.38f, 0.06f), 0.56f),
                    new GradientColorKey(new Color(0.72f, 0.09f, 0.02f), 0.84f),
                    new GradientColorKey(new Color(0.24f, 0.03f, 0.02f), 1.00f)
                },
                new[]
                {
                    new GradientAlphaKey(1.00f, 0.00f),
                    new GradientAlphaKey(1.00f, 0.55f),
                    new GradientAlphaKey(0.68f, 0.85f),
                    new GradientAlphaKey(0.00f, 1.00f)
                });

            return new FuseFireStateParams
            {
                // 适配底边引线的紧凑修长红火（避免遮挡手牌主体）
                emitterWidth = 24f,
                emitterHeight = 8f,
                emissionRate = 280f,
                startSpeedMin = 125f,
                startSpeedMax = 185f,
                lifetimeMin = 0.44f,
                lifetimeMax = 0.64f,
                sizeMin = 6.5f,
                sizeMax = 12.5f,
                noiseStrength = 14f,
                noiseFrequency = 1.6f,
                noiseScrollSpeed = 1.7f,
                hdrIntensity = 2.40f,
                colorOverLifetime = g
            };
        }

        public static FuseFireStateParams CreateDefaultCriticalFire()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.90f, 1.00f, 1.00f), 0.00f),
                    new GradientColorKey(new Color(0.28f, 0.96f, 1.00f), 0.24f),
                    new GradientColorKey(new Color(0.06f, 0.60f, 1.00f), 0.56f),
                    new GradientColorKey(new Color(0.04f, 0.22f, 0.88f), 0.84f),
                    new GradientColorKey(new Color(0.02f, 0.06f, 0.36f), 1.00f)
                },
                new[]
                {
                    new GradientAlphaKey(1.00f, 0.00f),
                    new GradientAlphaKey(1.00f, 0.55f),
                    new GradientAlphaKey(0.72f, 0.85f),
                    new GradientAlphaKey(0.00f, 1.00f)
                });

            return new FuseFireStateParams
            {
                // 蓝火比红火宽约 +58%（38 vs 24），喷射高度压低约 42%（更宽、更短、更高密、更狂躁）
                emitterWidth = 38f,
                emitterHeight = 11f,
                emissionRate = 520f,
                startSpeedMin = 98f,
                startSpeedMax = 142f,
                lifetimeMin = 0.28f,
                lifetimeMax = 0.42f,
                sizeMin = 6.5f,
                sizeMax = 12.0f,
                noiseStrength = 40f,
                noiseFrequency = 4.4f,
                noiseScrollSpeed = 5.4f,
                hdrIntensity = 2.85f,
                colorOverLifetime = g
            };
        }
    }
}
