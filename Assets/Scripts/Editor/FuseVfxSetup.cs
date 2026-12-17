using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using DontBoomMe.Card.Layout;
using DontBoomMe.Card.Table;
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
        private const string BombPieBaseTexturePath = "Assets/Art/UI/UI_PixelBombPieBase.png";
        private const string BombPieSliceTexturePath = "Assets/Art/UI/UI_PixelBombPieSlice.png";
        private const string BombPieRingTexturePath = "Assets/Art/UI/UI_PixelBombPieRing.png";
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
            Sprite pieBaseSprite = GeneratePixelBombPieBaseTexture();
            Sprite pieSliceSprite = GeneratePixelBombPieSliceTexture();
            Sprite pieRingSprite = GeneratePixelBombPieRingTexture();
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
            BuildFuseCanvasHierarchy(mainCam, config, ropeSprite, pieBaseSprite, pieSliceSprite, pieRingSprite, ropeMat, fireMat, ashMat);
            ApplyNonOverlappingTableLayout();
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

        private static Sprite GeneratePixelBombPieBaseTexture()
        {
            const int grid = 32;
            const int scale = 4;
            const int size = grid * scale;
            var pixels = new Color32[size * size];

            Color32 transparent = new Color32(0, 0, 0, 0);
            Color32 safeMain = new Color32(198, 238, 192, 255);      // 卡通浅薄荷安全底色
            Color32 safeHighlight = new Color32(236, 252, 224, 255); // 左上像素高光
            Color32 safeShadow = new Color32(154, 204, 152, 255);    // 右下像素阴影
            Color32 capMetal = new Color32(118, 124, 138, 255);      // 顶部炸弹引信帽
            Color32 capLight = new Color32(174, 182, 198, 255);
            Color32 fuseStub = new Color32(216, 158, 72, 255);       // 顶部小引信头

            const float cx = 15.5f;
            const float cy = 13.5f;
            const float innerR = 11.4f;

            for (int gy = 0; gy < grid; gy++)
            {
                for (int gx = 0; gx < grid; gx++)
                {
                    Color32 col = transparent;
                    float dx = gx - cx;
                    float dy = gy - cy;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);

                    if (dist <= innerR)
                    {
                        if (dx < -2f && dy > 2.5f && dist > 6.5f && dist < 10.2f)
                        {
                            col = safeHighlight;
                        }
                        else if (dy < -5.5f || (dx > 5.5f && dy < 1f))
                        {
                            col = safeShadow;
                        }
                        else
                        {
                            col = safeMain;
                        }
                    }
                    else if (gy >= 25 && gy <= 27 && gx >= 12 && gx <= 19)
                    {
                        col = gx <= 14 ? capLight : capMetal;
                    }
                    else if (gy >= 28 && gy <= 30 && gx >= 15 && gx <= 17)
                    {
                        col = fuseStub;
                    }

                    FillPixelBlock(pixels, size, gx, gy, scale, col);
                }
            }

            return SaveCrispPixelSprite(pixels, size, size, BombPieBaseTexturePath);
        }

        private static Sprite GeneratePixelBombPieSliceTexture()
        {
            const int grid = 32;
            const int scale = 4;
            const int size = grid * scale;
            var pixels = new Color32[size * size];

            Color32 transparent = new Color32(0, 0, 0, 0);
            Color32 white = new Color32(255, 255, 255, 255);

            const float cx = 15.5f;
            const float cy = 13.5f;
            const float sliceR = 11.4f;

            for (int gy = 0; gy < grid; gy++)
            {
                for (int gx = 0; gx < grid; gx++)
                {
                    float dx = gx - cx;
                    float dy = gy - cy;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    Color32 col = dist <= sliceR ? white : transparent;
                    FillPixelBlock(pixels, size, gx, gy, scale, col);
                }
            }

            return SaveCrispPixelSprite(pixels, size, size, BombPieSliceTexturePath);
        }

        private static Sprite GeneratePixelBombPieRingTexture()
        {
            const int grid = 32;
            const int scale = 4;
            const int size = grid * scale;
            var pixels = new Color32[size * size];

            Color32 transparent = new Color32(0, 0, 0, 0);
            Color32 outlineBlack = new Color32(18, 13, 12, 255);
            Color32 capHighlight = new Color32(236, 240, 248, 255);
            Color32 sparkYellow = new Color32(255, 224, 92, 255);
            Color32 sparkOrange = new Color32(255, 118, 42, 255);
            Color32 centerDisc = new Color32(24, 18, 16, 178); // 中心暗底圆，确保百分比清晰可读

            const float cx = 15.5f;
            const float cy = 13.5f;
            const float innerR = 11.1f;
            const float outerR = 13.2f;
            const float centerDiscR = 6.2f;

            for (int gy = 0; gy < grid; gy++)
            {
                for (int gx = 0; gx < grid; gx++)
                {
                    Color32 col = transparent;
                    float dx = gx - cx;
                    float dy = gy - cy;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);

                    // 粗黑卡通像素外圈
                    if (dist > innerR && dist <= outerR)
                    {
                        col = outlineBlack;
                    }
                    // 中心半透明深色像素小圆托底
                    else if (dist <= centerDiscR)
                    {
                        col = dist > centerDiscR - 0.9f ? outlineBlack : centerDisc;
                    }
                    // 顶部炸弹金属帽黑色描边
                    else if ((gy == 25 || gy == 28) && gx >= 11 && gx <= 20)
                    {
                        col = outlineBlack;
                    }
                    else if ((gy == 26 || gy == 27) && (gx == 11 || gx == 20))
                    {
                        col = outlineBlack;
                    }
                    else if (gy == 26 && gx == 13)
                    {
                        col = capHighlight;
                    }
                    // 顶部小引信火花点缀
                    else if (gy == 30 && gx == 17)
                    {
                        col = sparkYellow;
                    }
                    else if ((gy == 31 && (gx == 16 || gx == 18)) || (gy == 29 && gx == 18))
                    {
                        col = sparkOrange;
                    }

                    FillPixelBlock(pixels, size, gx, gy, scale, col);
                }
            }

            return SaveCrispPixelSprite(pixels, size, size, BombPieRingTexturePath);
        }

        private static void FillPixelBlock(Color32[] pixels, int texSize, int gx, int gy, int scale, Color32 color)
        {
            int startX = gx * scale;
            int startY = gy * scale;
            for (int py = 0; py < scale; py++)
            {
                int row = (startY + py) * texSize + startX;
                for (int px = 0; px < scale; px++)
                {
                    pixels[row + px] = color;
                }
            }
        }

        private static Sprite SaveCrispPixelSprite(Color32[] pixels, int width, int height, string assetPath)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            tex.Apply();

            string fullPath = Path.GetFullPath(assetPath);
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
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

            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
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
            Sprite pieBaseSprite,
            Sprite pieSliceSprite,
            Sprite pieRingSprite,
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
            CardDealFlow cardDealFlow = Object.FindAnyObjectByType<CardDealFlow>();

            // 左下角一体式状态组：严格落在手牌扇形左侧空白区域（6张手牌+拿起推开邻牌也不遮挡）
            GameObject cornerGroupObj = new GameObject("左下角状态组", typeof(RectTransform));
            cornerGroupObj.transform.SetParent(canvasObj.transform, false);
            RectTransform cornerRt = cornerGroupObj.GetComponent<RectTransform>();
            cornerRt.anchorMin = new Vector2(0f, 0f);
            cornerRt.anchorMax = new Vector2(0f, 0f);
            cornerRt.pivot = new Vector2(0f, 0f);
            cornerRt.anchoredPosition = new Vector2(22f, 28f);
            cornerRt.sizeDelta = new Vector2(226f, 292f);

            // 一、上方：卡通像素圆形炸弹概率饼状图
            BuildBombProbabilityPieWidget(
                cornerGroupObj.transform,
                networkClient,
                cardDealFlow,
                chineseFont,
                pieBaseSprite,
                pieSliceSprite,
                pieRingSprite);

            // 二、下方紧贴：紧凑型横向燃烧引线计时器（保留向右水平喷射红/蓝像素火焰 + 掉落灰烬）
            GameObject timerObj = new GameObject(
                "底部引线计时器",
                typeof(RectTransform),
                typeof(FuseTimerController));
            timerObj.transform.SetParent(cornerGroupObj.transform, false);

            RectTransform timerRt = timerObj.GetComponent<RectTransform>();
            timerRt.anchorMin = new Vector2(0f, 0f);
            timerRt.anchorMax = new Vector2(0f, 0f);
            timerRt.pivot = new Vector2(0f, 0f);
            timerRt.anchoredPosition = new Vector2(0f, 0f);
            timerRt.sizeDelta = new Vector2(214f, 62f);

            // 1. 回合提示行（置于麻绳正下方，简洁醒目）
            GameObject headerObj = new GameObject("回合提示行", typeof(RectTransform));
            headerObj.transform.SetParent(timerObj.transform, false);
            RectTransform headerRt = headerObj.GetComponent<RectTransform>();
            headerRt.anchorMin = new Vector2(0f, 0f);
            headerRt.anchorMax = new Vector2(1f, 0f);
            headerRt.pivot = new Vector2(0.5f, 0f);
            headerRt.anchoredPosition = new Vector2(0f, 0f);
            headerRt.sizeDelta = new Vector2(-10f, 24f);

            Text promptText = CreateStyledText(headerObj.transform, "回合提示文本", "你的回合", chineseFont, 18, CreamColor, TextAnchor.MiddleLeft);
            promptText.rectTransform.anchorMin = new Vector2(0f, 0f);
            promptText.rectTransform.anchorMax = new Vector2(0.68f, 1f);
            promptText.rectTransform.offsetMin = Vector2.zero;
            promptText.rectTransform.offsetMax = Vector2.zero;

            Text secondsText = CreateStyledText(headerObj.transform, "剩余秒数文本", "30s", chineseFont, 20, Color.white, TextAnchor.MiddleRight);
            secondsText.rectTransform.anchorMin = new Vector2(0.68f, 0f);
            secondsText.rectTransform.anchorMax = new Vector2(1f, 1f);
            secondsText.rectTransform.offsetMin = Vector2.zero;
            secondsText.rectTransform.offsetMax = Vector2.zero;

            // 2. 麻绳容器（紧凑宽度 192px，火焰向右烧也不会触碰右侧手牌）
            GameObject ropeContainerObj = new GameObject("麻绳容器", typeof(RectTransform));
            ropeContainerObj.transform.SetParent(timerObj.transform, false);
            RectTransform ropeContainerRt = ropeContainerObj.GetComponent<RectTransform>();
            ropeContainerRt.anchorMin = new Vector2(0f, 1f);
            ropeContainerRt.anchorMax = new Vector2(0f, 1f);
            ropeContainerRt.pivot = new Vector2(0f, 1f);
            ropeContainerRt.anchoredPosition = new Vector2(4f, 0f);
            ropeContainerRt.sizeDelta = new Vector2(192f, 30f);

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

            // 5. 像素火焰粒子（按紧凑引线等比缩放 0.60，保留水平向右红转蓝质感）
            ParticleSystem firePs = CreatePixelFireParticles(burnPointObj.transform, fireMat, config);
            firePs.transform.localScale = Vector3.one * 0.60f;

            // 6. 飘落灰烬粒子（深灰炭化像素方块）
            ParticleSystem ashPs = CreateFallingAshParticles(burnPointObj.transform, ashMat, config);
            ashPs.transform.localScale = Vector3.one * 0.60f;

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

        private static void BuildBombProbabilityPieWidget(
            Transform parent,
            LanNetworkClient networkClient,
            CardDealFlow cardDealFlow,
            Font chineseFont,
            Sprite baseSprite,
            Sprite sliceSprite,
            Sprite ringSprite)
        {
            GameObject pieRootObj = new GameObject(
                "炸弹概率饼图",
                typeof(RectTransform),
                typeof(BombProbabilityPieController));
            pieRootObj.transform.SetParent(parent, false);
            RectTransform pieRootRt = pieRootObj.GetComponent<RectTransform>();
            pieRootRt.anchorMin = new Vector2(0.5f, 1f);
            pieRootRt.anchorMax = new Vector2(0.5f, 1f);
            pieRootRt.pivot = new Vector2(0.5f, 1f);
            pieRootRt.anchoredPosition = new Vector2(-6f, 0f);
            pieRootRt.sizeDelta = new Vector2(190f, 218f);

            // 顶部卡通像素小标题
            Text titleText = CreateStyledText(pieRootObj.transform, "炸弹概率标题", "炸弹概率", chineseFont, 20, CreamColor, TextAnchor.MiddleCenter);
            titleText.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            titleText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            titleText.rectTransform.pivot = new Vector2(0.5f, 1f);
            titleText.rectTransform.anchoredPosition = new Vector2(0f, 0f);
            titleText.rectTransform.sizeDelta = new Vector2(180f, 26f);

            // 圆形炸弹表盘容器（高危时心跳缩放的目标）
            GameObject visualObj = new GameObject("饼图视觉根", typeof(RectTransform));
            visualObj.transform.SetParent(pieRootObj.transform, false);
            RectTransform visualRt = visualObj.GetComponent<RectTransform>();
            visualRt.anchorMin = new Vector2(0.5f, 1f);
            visualRt.anchorMax = new Vector2(0.5f, 1f);
            visualRt.pivot = new Vector2(0.5f, 1f);
            visualRt.anchoredPosition = new Vector2(0f, -24f);
            visualRt.sizeDelta = new Vector2(166f, 166f);

            // 1. 安全区底盘
            Image baseImg = CreatePieLayerImage(visualObj.transform, "安全区底盘", baseSprite, Color.white);

            // 2. 危险炸弹概率扇区（Radial360 顺时针填充）
            Image sliceImg = CreatePieLayerImage(visualObj.transform, "炸弹危险扇区", sliceSprite, new Color(0.95f, 0.24f, 0.20f, 1f));
            sliceImg.type = Image.Type.Filled;
            sliceImg.fillMethod = Image.FillMethod.Radial360;
            sliceImg.fillOrigin = (int)Image.Origin360.Top;
            sliceImg.fillClockwise = true;
            sliceImg.fillAmount = 0.08f;

            // 3. 卡通粗黑边外环 + 中心托圆
            Image ringImg = CreatePieLayerImage(visualObj.transform, "卡通黑边外框", ringSprite, Color.white);

            // 4. 中心百分比数字（对齐像素炸弹圆心：整体向下微偏 10px）
            Text pctText = CreateStyledText(visualObj.transform, "炸弹百分比文本", "8%", chineseFont, 30, CreamColor, TextAnchor.MiddleCenter);
            pctText.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            pctText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            pctText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            pctText.rectTransform.anchoredPosition = new Vector2(0f, -10f);
            pctText.rectTransform.sizeDelta = new Vector2(110f, 38f);

            // 5. 饼图底部剩余炸弹/总牌数角标
            Text badgeText = CreateStyledText(pieRootObj.transform, "剩余炸弹角标", "4/51", chineseFont, 18, new Color(1f, 0.90f, 0.62f, 1f), TextAnchor.MiddleCenter);
            badgeText.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            badgeText.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            badgeText.rectTransform.pivot = new Vector2(0.5f, 0f);
            badgeText.rectTransform.anchoredPosition = new Vector2(0f, 2f);
            badgeText.rectTransform.sizeDelta = new Vector2(160f, 24f);

            BombProbabilityPieController pieCtrl = pieRootObj.GetComponent<BombProbabilityPieController>();
            pieCtrl.EditorBindReferences(
                networkClient,
                cardDealFlow,
                visualRt,
                baseImg,
                sliceImg,
                ringImg,
                pctText,
                badgeText,
                titleText);
        }

        private static Image CreatePieLayerImage(Transform parent, string name, Sprite sprite, Color tint)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Image));
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Image img = obj.GetComponent<Image>();
            img.sprite = sprite;
            img.type = Image.Type.Simple;
            img.color = tint;
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }

        private static void ApplyNonOverlappingTableLayout()
        {
            // 上移中央牌堆与左侧出牌区并微调缩放，确保手牌拿起时顶端严格位于牌堆下方互不遮挡
            GameObject drawPileObj = GameObject.Find("DrawPile");
            if (drawPileObj != null)
            {
                drawPileObj.transform.localPosition = new Vector3(0f, 0.02f, 2.55f);
                drawPileObj.transform.localScale = new Vector3(1.22f, 1.22f, 1.22f);
                EditorUtility.SetDirty(drawPileObj.transform);
            }

            GameObject playPileObj = GameObject.Find("PlayPile");
            if (playPileObj != null)
            {
                playPileObj.transform.localPosition = new Vector3(-2.75f, 0.02f, 2.55f);
                playPileObj.transform.localScale = new Vector3(1.18f, 1.18f, 1.18f);
                EditorUtility.SetDirty(playPileObj.transform);
            }

            HandLayoutController handLayout = Object.FindAnyObjectByType<HandLayoutController>();
            if (handLayout != null)
            {
                var so = new SerializedObject(handLayout);
                SerializedProperty spacingProp = so.FindProperty("cardSpacing");
                SerializedProperty maxWidthProp = so.FindProperty("maxHandWidth");
                SerializedProperty liftHeightProp = so.FindProperty("liftHeightOffset");
                SerializedProperty liftForwardProp = so.FindProperty("liftForwardOffset");
                SerializedProperty liftedPitchProp = so.FindProperty("liftedPitchX");
                if (spacingProp != null) spacingProp.floatValue = 0.98f;
                if (maxWidthProp != null) maxWidthProp.floatValue = 7.1f;
                if (liftHeightProp != null) liftHeightProp.floatValue = 0.42f;
                if (liftForwardProp != null) liftForwardProp.floatValue = -0.32f;
                if (liftedPitchProp != null) liftedPitchProp.floatValue = 26f;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(handLayout);
            }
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
