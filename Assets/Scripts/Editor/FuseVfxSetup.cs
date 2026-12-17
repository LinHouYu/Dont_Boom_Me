using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using DontBoomMe.Debugging;
using DontBoomMe.Network;
using DontBoomMe.UI;

namespace DontBoomMe.EditorTools
{
    /// <summary>
    /// 一键搭建卡通粗黑边麻绳 + 燃烧灰烬 Shader + 红转蓝像素方块火焰 + URP Bloom 引线系统。
    /// 引线放置在独立的「引线画布」（ScreenSpaceCamera 挂载主相机），既能完整享用 URP HDR Bloom
    /// 与原生 ParticleSystem，又不破坏 GameUICanvas（ScreenSpaceOverlay）的任何已有 UI。
    /// </summary>
    public static class FuseVfxSetup
    {
        private const string RopeTexturePath = "Assets/Art/UI/Fuse_CartoonRope.png";
        private const string PixelSquareTexturePath = "Assets/Art/Textures/Tex_PixelSquare.png";
        private const string RopeMaterialPath = "Assets/Art/Materials/Mat_CartoonFuseBurn.mat";
        private const string FireMaterialPath = "Assets/Art/Materials/Mat_PixelFireAdditive.mat";
        private const string AshMaterialPath = "Assets/Art/Materials/Mat_PixelAsh.mat";
        private const string ConfigAssetPath = "Assets/Data/UI/FuseVfxConfig.asset";
        private const string BloomProfilePath = "Assets/Data/UI/FuseBloomProfile.asset";
        private const string FontAssetPath = "Assets/Art/Fonts/SimHei.ttf";

        private static readonly Color TextOutlineColor = new Color(0.14f, 0.09f, 0.06f, 0.96f);
        private static readonly Color CreamColor = new Color(0.99f, 0.96f, 0.88f, 1f);

        [MenuItem("DontBoomMe/升级搭建卡通燃烧引线与红蓝像素火焰")]
        public static void BuildCartoonFuseSystem()
        {
            EnsureFolders();

            Sprite ropeSprite = GenerateCartoonRopeTexture();
            Texture2D pixelSquareTex = GeneratePixelSquareTexture();

            Material ropeMat = CreateOrUpdateMaterial(
                RopeMaterialPath,
                "DontBoomMe/UI/CartoonFuseBurn",
                mat =>
                {
                    mat.SetTexture("_MainTex", ropeSprite != null ? ropeSprite.texture : null);
                    mat.SetFloat("_Progress", 1f);
                    mat.SetFloat("_CriticalFactor", 0f);
                    mat.SetFloat("_AshLength", 0.095f);
                    mat.SetFloat("_EmberWidth", 0.028f);
                    mat.SetFloat("_NoiseAmp", 0.018f);
                });

            Material fireMat = CreateOrUpdateMaterial(
                FireMaterialPath,
                "DontBoomMe/VFX/PixelParticleAdditive",
                mat =>
                {
                    mat.SetTexture("_MainTex", pixelSquareTex);
                    mat.SetFloat("_HdrIntensity", 2.35f);
                });

            Material ashMat = CreateOrUpdateMaterial(
                AshMaterialPath,
                "DontBoomMe/VFX/PixelParticleAlpha",
                mat =>
                {
                    mat.SetTexture("_MainTex", pixelSquareTex);
                });

            FuseVfxConfigSO config = CreateOrLoadConfig();
            VolumeProfile bloomProfile = CreateOrUpdateBloomProfile();

            Camera mainCam = Camera.main ?? Object.FindAnyObjectByType<Camera>();
            if (mainCam == null)
            {
                Debug.LogError("[FuseVfxSetup] 未找到 Main Camera，无法挂载引线画布。");
                return;
            }

            ConfigureCameraAndBloom(mainCam, bloomProfile);
            RemoveLegacyOverlayFuse();
            BuildFuseCanvasHierarchy(mainCam, config, ropeSprite, ropeMat, fireMat, ashMat);
            AttachDebugMatchScreenshot();

            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();
            Debug.Log("[FuseVfxSetup] 卡通粗黑边麻绳 + 燃烧灰烬 + 红转蓝像素方块火焰 + URP Bloom 搭建完成。");
        }

        private static void EnsureFolders()
        {
            EnsureFolder("Assets", "Art");
            EnsureFolder("Assets/Art", "UI");
            EnsureFolder("Assets/Art", "Textures");
            EnsureFolder("Assets/Art", "Materials");
            EnsureFolder("Assets", "Data");
            EnsureFolder("Assets/Data", "UI");
        }

        private static Sprite GenerateCartoonRopeTexture()
        {
            const int width = 512;
            const int height = 64;
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];

            Color32 transparent = new Color32(0, 0, 0, 0);
            Color32 blackOutline = new Color32(14, 10, 8, 255);
            Color32 darkGroove = new Color32(52, 32, 16, 255);
            Color32 ropeShadow = new Color32(142, 92, 38, 255);
            Color32 ropeMid = new Color32(198, 140, 62, 255);
            Color32 ropeHighlight = new Color32(236, 188, 104, 255);

            float centerY = (height - 1) * 0.5f;
            float outerHalfH = 22f;
            float outlineThickness = 6f;
            float leftCapCenterX = outerHalfH + 6f;
            float rightCapCenterX = width - outerHalfH - 6f;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    // 胶囊形麻绳外轮廓 SDF（带轻微起伏增强手绘麻绳感）
                    float wave = Mathf.Sin(x * 0.14f) * 1.15f;
                    float clampedX = Mathf.Clamp(x, leftCapCenterX, rightCapCenterX);
                    float dx = x - clampedX;
                    float dy = (y - centerY) + wave;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);

                    int idx = y * width + x;
                    if (dist > outerHalfH)
                    {
                        pixels[idx] = transparent;
                        continue;
                    }

                    // 粗厚纯黑卡通外描边
                    if (dist > outerHalfH - outlineThickness)
                    {
                        pixels[idx] = blackOutline;
                        continue;
                    }

                    // 内部斜纹编织麻绳纹理（45° 粗绳股 + 清晰黑色斜缝）
                    float twistPeriod = 30f;
                    float diag = (x + (y - centerY) * 1.15f) / twistPeriod;
                    float strandPhase = diag - Mathf.Floor(diag);
                    float verticalNorm = (y - (centerY - (outerHalfH - outlineThickness))) / ((outerHalfH - outlineThickness) * 2f);

                    // 绳股之间的深色斜缝
                    if (strandPhase < 0.16f || strandPhase > 0.90f)
                    {
                        pixels[idx] = darkGroove;
                    }
                    else
                    {
                        // 绳股立体明暗：上半高光、中部暖黄褐、底部投影
                        float ridge = Mathf.Sin(strandPhase * Mathf.PI);
                        float shade = ridge * 0.65f + (1f - Mathf.Abs(verticalNorm - 0.64f) * 1.6f) * 0.55f;

                        // 加入细微麻绳纤维像素纹理
                        int fiberHash = ((x / 2) * 37 + (y / 2) * 17) & 7;
                        if (fiberHash == 0)
                        {
                            shade -= 0.12f;
                        }

                        if (shade > 0.72f)
                        {
                            pixels[idx] = ropeHighlight;
                        }
                        else if (shade > 0.36f)
                        {
                            pixels[idx] = ropeMid;
                        }
                        else
                        {
                            pixels[idx] = ropeShadow;
                        }
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();

            string fullPath = Path.GetFullPath(RopeTexturePath);
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(RopeTexturePath, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(RopeTexturePath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.filterMode = FilterMode.Point;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(RopeTexturePath);
        }

        private static Texture2D GeneratePixelSquareTexture()
        {
            const int size = 8;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            var white = new Color32(255, 255, 255, 255);
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = white;
            }
            tex.SetPixels32(pixels);
            tex.Apply();

            string fullPath = Path.GetFullPath(PixelSquareTexturePath);
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(PixelSquareTexturePath, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(PixelSquareTexturePath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.filterMode = FilterMode.Point;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(PixelSquareTexturePath);
        }

        private static Material CreateOrUpdateMaterial(string assetPath, string shaderName, System.Action<Material> configure)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogError($"[FuseVfxSetup] 未找到 Shader: {shaderName}");
                return null;
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            configure?.Invoke(mat);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static FuseVfxConfigSO CreateOrLoadConfig()
        {
            FuseVfxConfigSO config = AssetDatabase.LoadAssetAtPath<FuseVfxConfigSO>(ConfigAssetPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<FuseVfxConfigSO>();
                AssetDatabase.CreateAsset(config, ConfigAssetPath);
            }
            else
            {
                // 同步最新调优默认值（如需保留自定义值可直接在 Inspector 修改）
                config.ashLength = 0.125f;
                config.emberWidth = 0.030f;
                config.normalFire = FuseVfxConfigSO.CreateDefaultNormalFire();
                config.criticalFire = FuseVfxConfigSO.CreateDefaultCriticalFire();
            }

            EditorUtility.SetDirty(config);
            return config;
        }

        private static VolumeProfile CreateOrUpdateBloomProfile()
        {
            VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(BloomProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, BloomProfilePath);
            }

            if (!profile.TryGet<Bloom>(out var bloom))
            {
                bloom = profile.Add<Bloom>(true);
            }

            bloom.active = true;
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 1.15f; // 仅对 HDR 火焰与灼烧边生效，不使卡牌与常规 UI 过曝
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.88f;
            bloom.scatter.overrideState = true;
            bloom.scatter.value = 0.62f;
            bloom.highQualityFiltering.overrideState = true;
            bloom.highQualityFiltering.value = false; // 适配安卓移动端性能

            EditorUtility.SetDirty(profile);
            return profile;
        }

        private static void ConfigureCameraAndBloom(Camera mainCam, VolumeProfile bloomProfile)
        {
            var camData = mainCam.GetUniversalAdditionalCameraData();
            if (camData != null)
            {
                camData.renderPostProcessing = true;
                EditorUtility.SetDirty(camData);
            }

            mainCam.allowHDR = true;
            EditorUtility.SetDirty(mainCam);

            GameObject volObj = GameObject.Find("全局后处理音量");
            if (volObj == null)
            {
                volObj = new GameObject("全局后处理音量", typeof(Volume));
            }

            Volume volume = volObj.GetComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.sharedProfile = bloomProfile;
            EditorUtility.SetDirty(volume);
        }

        private static void RemoveLegacyOverlayFuse()
        {
            GameObject overlayCanvas = GameObject.Find("GameUICanvas");
            if (overlayCanvas == null)
            {
                return;
            }

            Transform legacy = overlayCanvas.transform.Find("底部引线计时器");
            if (legacy != null)
            {
                Object.DestroyImmediate(legacy.gameObject);
            }
        }

        private static void BuildFuseCanvasHierarchy(
            Camera mainCam,
            FuseVfxConfigSO config,
            Sprite ropeSprite,
            Material ropeMat,
            Material fireMat,
            Material ashMat)
        {
            GameObject existingCanvas = GameObject.Find("引线画布");
            if (existingCanvas != null)
            {
                Object.DestroyImmediate(existingCanvas);
            }

            GameObject canvasObj = new GameObject(
                "引线画布",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler));

            Canvas canvas = canvasObj.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = mainCam;
            canvas.planeDistance = 1.5f;
            canvas.sortingOrder = 50;

            CanvasScaler scaler = canvasObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            Font chineseFont = AssetDatabase.LoadAssetAtPath<Font>(FontAssetPath);
            LanNetworkClient networkClient = Object.FindAnyObjectByType<LanNetworkClient>();

            GameObject timerObj = new GameObject(
                "底部引线计时器",
                typeof(RectTransform),
                typeof(FuseTimerController));
            timerObj.transform.SetParent(canvasObj.transform, false);

            RectTransform timerRt = timerObj.GetComponent<RectTransform>();
            timerRt.anchorMin = new Vector2(0.5f, 0f);
            timerRt.anchorMax = new Vector2(0.5f, 0f);
            timerRt.pivot = new Vector2(0.5f, 0f);
            // 方案 B：紧贴屏幕最底边（留 12px 安全边距），整体位于静止手牌（Y≈126）正下方不遮挡手牌
            timerRt.anchoredPosition = new Vector2(0f, 12f);
            timerRt.sizeDelta = new Vector2(720f, 74f);

            // 1. 回合提示行（置于麻绳正下方，避免被向上喷射的像素火焰遮挡）
            GameObject headerObj = new GameObject("回合提示行", typeof(RectTransform));
            headerObj.transform.SetParent(timerObj.transform, false);
            RectTransform headerRt = headerObj.GetComponent<RectTransform>();
            headerRt.anchorMin = new Vector2(0f, 0f);
            headerRt.anchorMax = new Vector2(1f, 0f);
            headerRt.pivot = new Vector2(0.5f, 0f);
            headerRt.anchoredPosition = new Vector2(0f, 0f);
            headerRt.sizeDelta = new Vector2(-40f, 28f);

            Text promptText = CreateStyledText(headerObj.transform, "回合提示文本", "你的回合", chineseFont, 22, CreamColor, TextAnchor.MiddleLeft);
            promptText.rectTransform.anchorMin = new Vector2(0f, 0f);
            promptText.rectTransform.anchorMax = new Vector2(0.75f, 1f);
            promptText.rectTransform.offsetMin = Vector2.zero;
            promptText.rectTransform.offsetMax = Vector2.zero;

            Text secondsText = CreateStyledText(headerObj.transform, "剩余秒数文本", "30s", chineseFont, 24, Color.white, TextAnchor.MiddleRight);
            secondsText.rectTransform.anchorMin = new Vector2(0.75f, 0f);
            secondsText.rectTransform.anchorMax = new Vector2(1f, 1f);
            secondsText.rectTransform.offsetMin = Vector2.zero;
            secondsText.rectTransform.offsetMax = Vector2.zero;

            // 2. 麻绳容器（位于提示行上方，危急态高频震动目标）
            GameObject ropeContainerObj = new GameObject("麻绳容器", typeof(RectTransform));
            ropeContainerObj.transform.SetParent(timerObj.transform, false);
            RectTransform ropeContainerRt = ropeContainerObj.GetComponent<RectTransform>();
            ropeContainerRt.anchorMin = new Vector2(0.5f, 1f);
            ropeContainerRt.anchorMax = new Vector2(0.5f, 1f);
            ropeContainerRt.pivot = new Vector2(0.5f, 1f);
            ropeContainerRt.anchoredPosition = new Vector2(0f, 0f);
            ropeContainerRt.sizeDelta = new Vector2(680f, 42f);

            // 3. 卡通麻绳条（粗黑边编织麻绳 + 燃烧灰烬 Shader）
            GameObject ropeObj = new GameObject("卡通麻绳条", typeof(RectTransform), typeof(Image));
            ropeObj.transform.SetParent(ropeContainerObj.transform, false);
            RectTransform ropeRt = ropeObj.GetComponent<RectTransform>();
            ropeRt.anchorMin = Vector2.zero;
            ropeRt.anchorMax = Vector2.one;
            ropeRt.offsetMin = Vector2.zero;
            ropeRt.offsetMax = Vector2.zero;

            Image ropeImg = ropeObj.GetComponent<Image>();
            ropeImg.sprite = ropeSprite;
            ropeImg.type = Image.Type.Simple;
            ropeImg.material = ropeMat;
            ropeImg.color = Color.white;
            ropeImg.raycastTarget = false;

            // 4. 引线燃烧点（跟随 _Progress 实时移动）
            GameObject burnPointObj = new GameObject("引线燃烧点", typeof(RectTransform));
            burnPointObj.transform.SetParent(ropeObj.transform, false);
            RectTransform burnPointRt = burnPointObj.GetComponent<RectTransform>();
            burnPointRt.anchorMin = new Vector2(0.5f, 0.5f);
            burnPointRt.anchorMax = new Vector2(0.5f, 0.5f);
            burnPointRt.pivot = new Vector2(0.5f, 0.5f);
            burnPointRt.sizeDelta = new Vector2(10f, 10f);
            burnPointRt.anchoredPosition = Vector2.zero;

            // 5. 像素火焰粒子（红转蓝无羽化像素方块火焰）
            ParticleSystem firePs = CreatePixelFireParticles(burnPointObj.transform, fireMat, config);

            // 6. 飘落灰烬粒子（深灰炭化像素方块）
            ParticleSystem ashPs = CreateFallingAshParticles(burnPointObj.transform, ashMat, config);

            FuseTimerController controller = timerObj.GetComponent<FuseTimerController>();
            controller.EditorBindReferences(
                networkClient,
                config,
                timerObj,
                ropeContainerRt,
                ropeImg,
                burnPointRt,
                firePs,
                ashPs,
                promptText,
                secondsText);
        }

        private static ParticleSystem CreatePixelFireParticles(Transform parent, Material fireMat, FuseVfxConfigSO config)
        {
            GameObject obj = new GameObject("像素火焰粒子", typeof(ParticleSystem));
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = new Vector3(4f, 0f, -4f);
            // 旋转 (0, 90, 0) 使 Box 发射器默认 +Z 喷射方向在 Game 视角中朝向 UI 正右方 (+X)
            obj.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            obj.transform.localScale = Vector3.one;

            ParticleSystem ps = obj.GetComponent<ParticleSystem>();
            FuseFireStateParams red = config != null ? config.normalFire : FuseVfxConfigSO.CreateDefaultNormalFire();

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 2f;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.gravityModifier = 0f;
            main.maxParticles = 1000;
            main.startLifetime = new ParticleSystem.MinMaxCurve(red.lifetimeMin, red.lifetimeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(red.startSpeedMin, red.startSpeedMax);
            main.startSize = new ParticleSystem.MinMaxCurve(red.sizeMin, red.sizeMax);
            main.startColor = Color.white;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = red.emissionRate;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            // 在 (0, 90, 0) 朝向下：本地 X 为屏幕纵深、Y 为火焰上下粗细、Z 为沿麻绳喷射口厚度
            shape.scale = new Vector3(1f, red.emitterWidth, red.emitterHeight);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(red.colorOverLifetime);

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            var sizeCurve = new AnimationCurve(
                new Keyframe(0.0f, 1.00f),
                new Keyframe(0.32f, 0.96f),
                new Keyframe(0.75f, 0.62f),
                new Keyframe(1.0f, 0.28f));
            sol.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

            var noise = ps.noise;
            noise.enabled = true;
            noise.separateAxes = true;
            noise.strengthX = 0f;
            noise.strengthY = red.noiseStrength;
            noise.strengthZ = red.noiseStrength * 0.35f;
            noise.frequency = red.noiseFrequency;
            noise.scrollSpeed = red.noiseScrollSpeed;
            noise.quality = ParticleSystemNoiseQuality.Low; // 移动端省性能

            var renderer = obj.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = fireMat;
            renderer.sortingOrder = 55;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            return ps;
        }

        private static ParticleSystem CreateFallingAshParticles(Transform parent, Material ashMat, FuseVfxConfigSO config)
        {
            GameObject obj = new GameObject("飘落灰烬粒子", typeof(ParticleSystem));
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = new Vector3(14f, -4f, -2f);
            // 旋转 +90° 使 Box 发射器默认 +Z 喷射方向朝向 UI 正下方 (-Y)
            obj.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            obj.transform.localScale = Vector3.one;

            ParticleSystem ps = obj.GetComponent<ParticleSystem>();

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 2f;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.gravityModifier = 0f;
            main.maxParticles = 240;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.65f, 1.15f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(18f, 44f);
            main.startSize = new ParticleSystem.MinMaxCurve(
                config != null ? config.ashSizeMin : 4.5f,
                config != null ? config.ashSizeMax : 8.5f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.26f, 0.25f, 0.27f, 1f),
                new Color(0.10f, 0.10f, 0.12f, 1f));

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = config != null ? config.ashNormalEmissionRate : 24f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(30f, 6f, 1f);

            var vol = ps.velocityOverLifetime;
            vol.enabled = true;
            vol.space = ParticleSystemSimulationSpace.Local;
            vol.x = new ParticleSystem.MinMaxCurve(-16f, 22f);
            vol.y = new ParticleSystem.MinMaxCurve(0f, 0f);
            vol.z = new ParticleSystem.MinMaxCurve(20f, 48f); // 模拟轻重力向下飘落，适配底边高度

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var ashGrad = new Gradient();
            ashGrad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.28f, 0.26f, 0.28f), 0f),
                    new GradientColorKey(new Color(0.12f, 0.12f, 0.14f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.95f, 0f),
                    new GradientAlphaKey(0.85f, 0.65f),
                    new GradientAlphaKey(0.00f, 1f)
                });
            col.color = new ParticleSystem.MinMaxGradient(ashGrad);

            var noise = ps.noise;
            noise.enabled = true;
            noise.separateAxes = true;
            noise.strengthX = 24f;
            noise.strengthY = 0f;
            noise.strengthZ = 8f;
            noise.frequency = 1.15f;
            noise.scrollSpeed = 0.85f;
            noise.quality = ParticleSystemNoiseQuality.Low;

            var renderer = obj.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = ashMat;
            renderer.sortingOrder = 52;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            return ps;
        }

        private static Text CreateStyledText(
            Transform parent,
            string name,
            string content,
            Font font,
            int fontSize,
            Color color,
            TextAnchor alignment)
        {
            GameObject textObj = new GameObject(name, typeof(RectTransform), typeof(Text));
            textObj.transform.SetParent(parent, false);
            Text txt = textObj.GetComponent<Text>();
            txt.text = content;
            txt.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            txt.fontSize = fontSize;
            txt.fontStyle = FontStyle.Bold;
            txt.color = color;
            txt.alignment = alignment;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;

            Outline outline = textObj.AddComponent<Outline>();
            outline.effectColor = TextOutlineColor;
            outline.effectDistance = new Vector2(2f, -2f);
            return txt;
        }

        private static void AttachDebugMatchScreenshot()
        {
            if (Object.FindAnyObjectByType<DebugMatchScreenshot>() != null)
            {
                return;
            }

            GameObject netObj = GameObject.Find("网络管理器");
            if (netObj != null)
            {
                netObj.AddComponent<DebugMatchScreenshot>();
                EditorUtility.SetDirty(netObj);
            }
        }

        private static void EnsureFolder(string parent, string folderName)
        {
            string fullPath = $"{parent}/{folderName}";
            if (!AssetDatabase.IsValidFolder(fullPath))
            {
                AssetDatabase.CreateFolder(parent, folderName);
            }
        }
    }
}
