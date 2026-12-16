using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using DontBoomMe.Card.Input;
using DontBoomMe.Card.Layout;
using DontBoomMe.Card.Table;
using DontBoomMe.Settings;
using DontBoomMe.UI;

namespace DontBoomMe.EditorTools
{
    /// <summary>
    /// 编辑器一键搭建脚本：为当前场景配置明亮轻卡通桌游风暂停菜单、全屏设置面板、
    /// 纯新输入系统 EventSystem 以及本地配置与视角切换系统。
    /// </summary>
    public static class PauseSettingsUISetup
    {
        private const string RoundedRectPath = "Assets/Art/UI/UI_RoundedRect.png";
        private const string CartoonFramePath = "Assets/Art/UI/UI_CartoonFrame.png";
        private const string CircleHandlePath = "Assets/Art/UI/UI_CircleHandle.png";
        private const string GearIconPath = "Assets/Art/UI/UI_GearIcon.png";
        private const string FontAssetPath = "Assets/Art/Fonts/SimHei.ttf";

        // 明亮轻卡通桌游风色板
        private static readonly Color CreamPanelColor = new Color(0.98f, 0.95f, 0.88f, 1f);
        private static readonly Color LightWoodCardColor = new Color(0.95f, 0.89f, 0.77f, 1f);
        private static readonly Color DarkBrownTextColor = new Color(0.29f, 0.21f, 0.14f, 1f);
        private static readonly Color MutedBrownTextColor = new Color(0.48f, 0.37f, 0.27f, 1f);
        private static readonly Color OutlineColor = new Color(0.29f, 0.21f, 0.14f, 0.95f);
        private static readonly Color ShadowColor = new Color(0.18f, 0.12f, 0.08f, 0.35f);

        private static readonly Color GrassGreenColor = new Color(0.30f, 0.75f, 0.35f, 1f);
        private static readonly Color BrightBlueColor = new Color(0.18f, 0.62f, 0.95f, 1f);
        private static readonly Color BrightYellowColor = new Color(0.99f, 0.79f, 0.18f, 1f);
        private static readonly Color TomatoRedColor = new Color(0.93f, 0.33f, 0.29f, 1f);
        private static readonly Color SoftNeutralColor = new Color(0.86f, 0.82f, 0.75f, 1f);
        private static readonly Color WarmOrangeColor = new Color(0.97f, 0.57f, 0.24f, 1f);

        [MenuItem("DontBoomMe/搭建暂停菜单与设置面板 UI")]
        public static void BuildPauseAndSettingsUI()
        {
            ConfigureUISpriteImporters();

            Sprite roundedRect = AssetDatabase.LoadAssetAtPath<Sprite>(RoundedRectPath);
            Sprite cartoonFrame = AssetDatabase.LoadAssetAtPath<Sprite>(CartoonFramePath);
            Sprite circleHandle = AssetDatabase.LoadAssetAtPath<Sprite>(CircleHandlePath);
            Sprite gearIcon = AssetDatabase.LoadAssetAtPath<Sprite>(GearIconPath);
            Font chineseFont = AssetDatabase.LoadAssetAtPath<Font>(FontAssetPath);

            EnsureEventSystem();
            GameSettingsManager settingsManager = EnsureSettingsSystem();

            // 清理旧 Canvas 防止重复生成
            GameObject existingCanvas = GameObject.Find("GameUICanvas");
            if (existingCanvas != null)
            {
                Object.DestroyImmediate(existingCanvas);
            }

            // 1. 根 Canvas
            GameObject canvasObj = new GameObject("GameUICanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            Canvas canvas = canvasObj.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;

            CanvasScaler scaler = canvasObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            PauseMenuController pauseController = canvasObj.AddComponent<PauseMenuController>();
            SettingsPanelController settingsController = canvasObj.AddComponent<SettingsPanelController>();

            // 2. 左上角圆角正方形齿轮设置按钮
            Button topLeftBtn = CreateSquareIconButton(
                canvasObj.transform,
                "TopLeftSettingsButton",
                cartoonFrame,
                gearIcon,
                CreamPanelColor,
                new Vector2(100f, 100f));
            RectTransform topLeftRt = topLeftBtn.GetComponent<RectTransform>();
            topLeftRt.anchorMin = new Vector2(0f, 1f);
            topLeftRt.anchorMax = new Vector2(0f, 1f);
            topLeftRt.pivot = new Vector2(0f, 1f);
            topLeftRt.anchoredPosition = new Vector2(32f, -32f);

            // 3. 左侧滑出暂停菜单
            GameObject menuOverlay = CreateFullStretchObject(canvasObj.transform, "PauseMenuOverlay");
            CanvasGroup backdropGroup = menuOverlay.AddComponent<CanvasGroup>();

            GameObject backdropObj = CreateFullStretchObject(menuOverlay.transform, "MenuBackdrop");
            Image backdropImg = backdropObj.AddComponent<Image>();
            backdropImg.color = new Color(0.08f, 0.06f, 0.04f, 0.52f);
            Button backdropBtn = backdropObj.AddComponent<Button>();
            backdropBtn.transition = Selectable.Transition.None;

            GameObject menuPanelObj = new GameObject("PauseMenuPanel", typeof(RectTransform), typeof(Image), typeof(Shadow));
            menuPanelObj.transform.SetParent(menuOverlay.transform, false);
            RectTransform menuPanelRt = menuPanelObj.GetComponent<RectTransform>();
            menuPanelRt.anchorMin = new Vector2(0f, 0.05f);
            menuPanelRt.anchorMax = new Vector2(0f, 0.95f);
            menuPanelRt.pivot = new Vector2(0f, 0.5f);
            menuPanelRt.sizeDelta = new Vector2(460f, 0f);
            menuPanelRt.anchoredPosition = new Vector2(28f, 0f);

            Image menuPanelImg = menuPanelObj.GetComponent<Image>();
            menuPanelImg.sprite = cartoonFrame;
            menuPanelImg.type = Image.Type.Sliced;
            menuPanelImg.pixelsPerUnitMultiplier = 1.2f;
            menuPanelImg.color = CreamPanelColor;
            ConfigureShadow(menuPanelObj.GetComponent<Shadow>(), new Vector2(8f, -8f));

            VerticalLayoutGroup menuLayout = menuPanelObj.AddComponent<VerticalLayoutGroup>();
            menuLayout.padding = new RectOffset(38, 38, 52, 52);
            menuLayout.spacing = 28f;
            menuLayout.childAlignment = TextAnchor.UpperCenter;
            menuLayout.childControlWidth = true;
            menuLayout.childControlHeight = false;
            menuLayout.childForceExpandWidth = true;
            menuLayout.childForceExpandHeight = false;

            Text menuTitle = CreateText(menuPanelObj.transform, "MenuTitle", "暂停菜单", chineseFont, 50, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleCenter);
            menuTitle.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 76f);

            Button resumeBtn = CreateCartoonButton(menuPanelObj.transform, "ResumeButton", "继续游戏", chineseFont, 36, cartoonFrame, GrassGreenColor, Color.white, 108f);
            Button restartBtn = CreateCartoonButton(menuPanelObj.transform, "RestartButton", "重开游戏", chineseFont, 36, cartoonFrame, BrightBlueColor, Color.white, 108f);
            Button settingsBtn = CreateCartoonButton(menuPanelObj.transform, "SettingsButton", "设置", chineseFont, 36, cartoonFrame, BrightYellowColor, DarkBrownTextColor, 108f);
            Button quitBtn = CreateCartoonButton(menuPanelObj.transform, "QuitButton", "退出游戏", chineseFont, 36, cartoonFrame, TomatoRedColor, Color.white, 108f);

            // 4. 全屏掉落设置面板
            GameObject settingsRoot = CreateFullStretchObject(canvasObj.transform, "SettingsPanelRoot");
            GameObject settingsContent = CreateFullStretchObject(settingsRoot.transform, "SettingsPanelContent");
            RectTransform settingsContentRt = settingsContent.GetComponent<RectTransform>();
            Image settingsBg = settingsContent.AddComponent<Image>();
            settingsBg.color = CreamPanelColor;

            // 顶栏
            GameObject topBar = new GameObject("TopBar", typeof(RectTransform));
            topBar.transform.SetParent(settingsContent.transform, false);
            RectTransform topBarRt = topBar.GetComponent<RectTransform>();
            topBarRt.anchorMin = new Vector2(0f, 1f);
            topBarRt.anchorMax = new Vector2(1f, 1f);
            topBarRt.pivot = new Vector2(0.5f, 1f);
            topBarRt.sizeDelta = new Vector2(0f, 130f);
            topBarRt.anchoredPosition = Vector2.zero;

            Text settingsTitle = CreateText(topBar.transform, "SettingsTitle", "游戏设置", chineseFont, 56, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleCenter);
            StretchToParent(settingsTitle.GetComponent<RectTransform>());

            // 右上角返回按钮
            Button backBtn = CreateCartoonButton(topBar.transform, "BackButton", "返回", chineseFont, 32, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 76f);
            RectTransform backBtnRt = backBtn.GetComponent<RectTransform>();
            backBtnRt.anchorMin = new Vector2(1f, 0.5f);
            backBtnRt.anchorMax = new Vector2(1f, 0.5f);
            backBtnRt.pivot = new Vector2(1f, 0.5f);
            backBtnRt.sizeDelta = new Vector2(180f, 76f);
            backBtnRt.anchoredPosition = new Vector2(-42f, 0f);

            // 中部浅木色卡片容器
            GameObject bodyCard = new GameObject("SettingsCard", typeof(RectTransform), typeof(Image), typeof(Shadow));
            bodyCard.transform.SetParent(settingsContent.transform, false);
            RectTransform bodyCardRt = bodyCard.GetComponent<RectTransform>();
            bodyCardRt.anchorMin = new Vector2(0.08f, 0.16f);
            bodyCardRt.anchorMax = new Vector2(0.92f, 0.86f);
            bodyCardRt.offsetMin = Vector2.zero;
            bodyCardRt.offsetMax = Vector2.zero;

            Image bodyCardImg = bodyCard.GetComponent<Image>();
            bodyCardImg.sprite = cartoonFrame;
            bodyCardImg.type = Image.Type.Sliced;
            bodyCardImg.pixelsPerUnitMultiplier = 1.2f;
            bodyCardImg.color = LightWoodCardColor;
            ConfigureShadow(bodyCard.GetComponent<Shadow>(), new Vector2(6f, -6f));

            VerticalLayoutGroup cardLayout = bodyCard.AddComponent<VerticalLayoutGroup>();
            cardLayout.padding = new RectOffset(64, 64, 44, 38);
            cardLayout.spacing = 26f;
            cardLayout.childAlignment = TextAnchor.UpperCenter;
            cardLayout.childControlWidth = true;
            cardLayout.childControlHeight = false;
            cardLayout.childForceExpandWidth = true;
            cardLayout.childForceExpandHeight = false;

            // 4.1 视角模式左右切换行
            GameObject modeRow = new GameObject("PerspectiveModeRow", typeof(RectTransform));
            modeRow.transform.SetParent(bodyCard.transform, false);
            modeRow.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 108f);
            HorizontalLayoutGroup modeH = modeRow.AddComponent<HorizontalLayoutGroup>();
            modeH.spacing = 22f;
            modeH.childAlignment = TextAnchor.MiddleLeft;
            modeH.childControlWidth = false;
            modeH.childControlHeight = false;

            Text modeCaption = CreateText(modeRow.transform, "ModeCaption", "视角模式", chineseFont, 36, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            modeCaption.GetComponent<RectTransform>().sizeDelta = new Vector2(360f, 88f);

            Button prevModeBtn = CreateCartoonButton(modeRow.transform, "PrevModeButton", "◀", chineseFont, 34, cartoonFrame, BrightYellowColor, DarkBrownTextColor, 82f);
            prevModeBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(96f, 82f);

            GameObject modeBadge = new GameObject("ModeLabelBox", typeof(RectTransform), typeof(Image));
            modeBadge.transform.SetParent(modeRow.transform, false);
            modeBadge.GetComponent<RectTransform>().sizeDelta = new Vector2(440f, 82f);
            Image modeBadgeImg = modeBadge.GetComponent<Image>();
            modeBadgeImg.sprite = cartoonFrame;
            modeBadgeImg.type = Image.Type.Sliced;
            modeBadgeImg.pixelsPerUnitMultiplier = 1.4f;
            modeBadgeImg.color = CreamPanelColor;

            Text perspectiveLabelText = CreateText(modeBadge.transform, "PerspectiveLabelText", "第一人称视角", chineseFont, 36, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleCenter);
            StretchToParent(perspectiveLabelText.GetComponent<RectTransform>());

            Button nextModeBtn = CreateCartoonButton(modeRow.transform, "NextModeButton", "▶", chineseFont, 34, cartoonFrame, BrightYellowColor, DarkBrownTextColor, 82f);
            nextModeBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(96f, 82f);

            Text perspectiveDescText = CreateText(bodyCard.transform, "PerspectiveDescText", "经典牌桌坐姿视角，立体弧形持牌体验", chineseFont, 26, FontStyle.Normal, MutedBrownTextColor, TextAnchor.MiddleLeft);
            perspectiveDescText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 38f);

            // 4.2 三条摄像机滑条行（FOV、摄像机高度、摄像机角度 X 轴）
            CreateSliderRow(bodyCard.transform, "FovRow", "FOV（视野）", chineseFont, roundedRect, circleHandle, BrightBlueColor, out Slider fovSlider, out Text fovValueText);
            CreateSliderRow(bodyCard.transform, "HeightRow", "摄像机高度", chineseFont, roundedRect, circleHandle, GrassGreenColor, out Slider heightSlider, out Text heightValueText);
            CreateSliderRow(bodyCard.transform, "PitchXRow", "摄像机角度 (X轴)", chineseFont, roundedRect, circleHandle, WarmOrangeColor, out Slider pitchXSlider, out Text pitchXValueText);

            // 状态提示行
            Text statusHintText = CreateText(bodyCard.transform, "StatusHintText", "", chineseFont, 28, FontStyle.Bold, TomatoRedColor, TextAnchor.MiddleCenter);
            statusHintText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 44f);

            // 4.3 底栏（左下重置、中偏右预览、右下保存和应用）
            GameObject bottomBar = new GameObject("BottomBar", typeof(RectTransform));
            bottomBar.transform.SetParent(settingsContent.transform, false);
            RectTransform bottomBarRt = bottomBar.GetComponent<RectTransform>();
            bottomBarRt.anchorMin = new Vector2(0.08f, 0.03f);
            bottomBarRt.anchorMax = new Vector2(0.92f, 0.135f);
            bottomBarRt.offsetMin = Vector2.zero;
            bottomBarRt.offsetMax = Vector2.zero;

            Button resetBtn = CreateCartoonButton(bottomBar.transform, "ResetButton", "重置设置", chineseFont, 32, cartoonFrame, WarmOrangeColor, Color.white, 86f);
            RectTransform resetRt = resetBtn.GetComponent<RectTransform>();
            resetRt.anchorMin = new Vector2(0f, 0.5f);
            resetRt.anchorMax = new Vector2(0f, 0.5f);
            resetRt.pivot = new Vector2(0f, 0.5f);
            resetRt.sizeDelta = new Vector2(230f, 86f);
            resetRt.anchoredPosition = Vector2.zero;

            Button previewBtn = CreateCartoonButton(bottomBar.transform, "PreviewButton", "预览画面", chineseFont, 32, cartoonFrame, BrightBlueColor, Color.white, 86f);
            RectTransform previewRt = previewBtn.GetComponent<RectTransform>();
            previewRt.anchorMin = new Vector2(1f, 0.5f);
            previewRt.anchorMax = new Vector2(1f, 0.5f);
            previewRt.pivot = new Vector2(1f, 0.5f);
            previewRt.sizeDelta = new Vector2(230f, 86f);
            previewRt.anchoredPosition = new Vector2(-310f, 0f);

            Button saveBtn = CreateCartoonButton(bottomBar.transform, "SaveAndApplyButton", "保存和应用", chineseFont, 34, cartoonFrame, GrassGreenColor, Color.white, 86f);
            RectTransform saveRt = saveBtn.GetComponent<RectTransform>();
            saveRt.anchorMin = new Vector2(1f, 0.5f);
            saveRt.anchorMax = new Vector2(1f, 0.5f);
            saveRt.pivot = new Vector2(1f, 0.5f);
            saveRt.sizeDelta = new Vector2(280f, 86f);
            saveRt.anchoredPosition = Vector2.zero;

            // 5. 预览模式悬浮条
            GameObject previewOverlay = CreateFullStretchObject(canvasObj.transform, "PreviewOverlayRoot");
            GameObject previewBanner = new GameObject("PreviewBanner", typeof(RectTransform), typeof(Image), typeof(Shadow));
            previewBanner.transform.SetParent(previewOverlay.transform, false);
            RectTransform bannerRt = previewBanner.GetComponent<RectTransform>();
            bannerRt.anchorMin = new Vector2(0.5f, 1f);
            bannerRt.anchorMax = new Vector2(0.5f, 1f);
            bannerRt.pivot = new Vector2(0.5f, 1f);
            bannerRt.sizeDelta = new Vector2(620f, 94f);
            bannerRt.anchoredPosition = new Vector2(0f, -26f);

            Image bannerImg = previewBanner.GetComponent<Image>();
            bannerImg.sprite = cartoonFrame;
            bannerImg.type = Image.Type.Sliced;
            bannerImg.pixelsPerUnitMultiplier = 1.3f;
            bannerImg.color = CreamPanelColor;
            ConfigureShadow(previewBanner.GetComponent<Shadow>(), new Vector2(4f, -4f));

            Text previewTip = CreateText(previewBanner.transform, "PreviewTipText", "正在预览当前设置效果", chineseFont, 30, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            RectTransform previewTipRt = previewTip.GetComponent<RectTransform>();
            previewTipRt.anchorMin = new Vector2(0f, 0f);
            previewTipRt.anchorMax = new Vector2(0.62f, 1f);
            previewTipRt.offsetMin = new Vector2(28f, 0f);
            previewTipRt.offsetMax = Vector2.zero;

            Button exitPreviewBtn = CreateCartoonButton(previewBanner.transform, "ExitPreviewButton", "返回设置", chineseFont, 28, cartoonFrame, BrightYellowColor, DarkBrownTextColor, 64f);
            RectTransform exitPrevRt = exitPreviewBtn.GetComponent<RectTransform>();
            exitPrevRt.anchorMin = new Vector2(1f, 0.5f);
            exitPrevRt.anchorMax = new Vector2(1f, 0.5f);
            exitPrevRt.pivot = new Vector2(1f, 0.5f);
            exitPrevRt.sizeDelta = new Vector2(190f, 64f);
            exitPrevRt.anchoredPosition = new Vector2(-18f, 0f);

            // 6. 未保存修改确认弹窗（保存并返回 / 放弃修改 / 取消）
            GameObject unsavedDialog = CreateDialogOverlay(
                canvasObj.transform,
                "UnsavedConfirmDialog",
                "未保存的改动",
                "检测到你修改了设置但尚未保存，是否保存这些改动？",
                chineseFont,
                cartoonFrame,
                out Transform unsavedBtnRow);

            Button unsavedSaveBtn = CreateCartoonButton(unsavedBtnRow, "SaveAndReturnButton", "保存并返回", chineseFont, 28, cartoonFrame, GrassGreenColor, Color.white, 78f);
            unsavedSaveBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(220f, 78f);

            Button unsavedDiscardBtn = CreateCartoonButton(unsavedBtnRow, "DiscardButton", "放弃修改", chineseFont, 28, cartoonFrame, TomatoRedColor, Color.white, 78f);
            unsavedDiscardBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(200f, 78f);

            Button unsavedCancelBtn = CreateCartoonButton(unsavedBtnRow, "CancelButton", "取消", chineseFont, 28, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 78f);
            unsavedCancelBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(150f, 78f);

            // 7. 重置确认弹窗（确认重置 / 取消）
            GameObject resetDialog = CreateDialogOverlay(
                canvasObj.transform,
                "ResetConfirmDialog",
                "确认重置设置",
                "确定要将第一人称与俯视视角的所有参数重置为默认值吗？",
                chineseFont,
                cartoonFrame,
                out Transform resetBtnRow);

            Button resetConfirmBtn = CreateCartoonButton(resetBtnRow, "ConfirmResetButton", "确认重置", chineseFont, 30, cartoonFrame, TomatoRedColor, Color.white, 78f);
            resetConfirmBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(220f, 78f);

            Button resetCancelBtn = CreateCartoonButton(resetBtnRow, "CancelResetButton", "取消", chineseFont, 30, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 78f);
            resetCancelBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(180f, 78f);

            // 8. 绑定控制器引用
            CardInputHandler inputHandler = Object.FindAnyObjectByType<CardInputHandler>();
            CardDealFlow dealFlow = Object.FindAnyObjectByType<CardDealFlow>();

            pauseController.EditorBindReferences(
                inputHandler,
                dealFlow,
                settingsController,
                topLeftBtn,
                menuOverlay,
                backdropGroup,
                backdropBtn,
                menuPanelRt,
                resumeBtn,
                restartBtn,
                settingsBtn,
                quitBtn);

            settingsController.EditorBindReferences(
                settingsManager,
                settingsRoot,
                settingsContentRt,
                backBtn,
                resetBtn,
                previewBtn,
                saveBtn,
                statusHintText,
                prevModeBtn,
                nextModeBtn,
                perspectiveLabelText,
                perspectiveDescText,
                fovSlider,
                fovValueText,
                heightSlider,
                heightValueText,
                pitchXSlider,
                pitchXValueText,
                previewOverlay,
                exitPreviewBtn,
                unsavedDialog,
                unsavedSaveBtn,
                unsavedDiscardBtn,
                unsavedCancelBtn,
                resetDialog,
                resetConfirmBtn,
                resetCancelBtn);

            // 默认隐藏覆盖层
            menuOverlay.SetActive(false);
            settingsRoot.SetActive(false);
            previewOverlay.SetActive(false);
            unsavedDialog.SetActive(false);
            resetDialog.SetActive(false);

            EditorUtility.SetDirty(canvasObj);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();

            Debug.Log("[PauseSettingsUISetup] 暂停菜单与设置面板 UI 搭建完成并已保存场景。");
        }

        private static void ConfigureUISpriteImporters()
        {
            AssetDatabase.Refresh();
            ConfigureSprite(RoundedRectPath, new Vector4(44f, 44f, 44f, 44f));
            ConfigureSprite(CartoonFramePath, new Vector4(44f, 44f, 44f, 44f));
            ConfigureSprite(CircleHandlePath, Vector4.zero);
            ConfigureSprite(GearIconPath, Vector4.zero);
            AssetDatabase.Refresh();
        }

        private static void ConfigureSprite(string assetPath, Vector4 border)
        {
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                return;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = border;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;

            TextureImporterSettings settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMode = (int)SpriteImportMode.Single;
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteBorder = border;
            importer.SetTextureSettings(settings);

            importer.SaveAndReimport();
        }

        private static void EnsureEventSystem()
        {
            EventSystem existing = Object.FindAnyObjectByType<EventSystem>();
            GameObject esObj;
            if (existing != null)
            {
                esObj = existing.gameObject;
            }
            else
            {
                esObj = new GameObject("EventSystem", typeof(EventSystem));
            }

            // 移除旧输入模块（如存在）
            StandaloneInputModule legacy = esObj.GetComponent<StandaloneInputModule>();
            if (legacy != null)
            {
                Object.DestroyImmediate(legacy);
            }

            if (esObj.GetComponent<InputSystemUIInputModule>() == null)
            {
                esObj.AddComponent<InputSystemUIInputModule>();
            }
        }

        private static GameSettingsManager EnsureSettingsSystem()
        {
            GameSettingsManager existing = Object.FindAnyObjectByType<GameSettingsManager>();
            GameObject sysObj = existing != null ? existing.gameObject : new GameObject("GameSettingsSystem");

            CameraPerspectiveController camCtrl = sysObj.GetComponent<CameraPerspectiveController>();
            if (camCtrl == null)
            {
                camCtrl = sysObj.AddComponent<CameraPerspectiveController>();
            }

            GameSettingsManager manager = sysObj.GetComponent<GameSettingsManager>();
            if (manager == null)
            {
                manager = sysObj.AddComponent<GameSettingsManager>();
            }

            return manager;
        }

        private static GameObject CreateFullStretchObject(Transform parent, string name)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            StretchToParent(obj.GetComponent<RectTransform>());
            return obj;
        }

        private static void StretchToParent(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static Button CreateSquareIconButton(
            Transform parent,
            string name,
            Sprite frameSprite,
            Sprite iconSprite,
            Color bgColor,
            Vector2 size)
        {
            GameObject btnObj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(Shadow));
            btnObj.transform.SetParent(parent, false);
            btnObj.GetComponent<RectTransform>().sizeDelta = size;

            Image bg = btnObj.GetComponent<Image>();
            bg.sprite = frameSprite;
            bg.type = Image.Type.Sliced;
            bg.pixelsPerUnitMultiplier = 1.4f;
            bg.color = bgColor;
            ConfigureShadow(btnObj.GetComponent<Shadow>(), new Vector2(4f, -5f));

            GameObject iconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iconObj.transform.SetParent(btnObj.transform, false);
            RectTransform iconRt = iconObj.GetComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0.18f, 0.18f);
            iconRt.anchorMax = new Vector2(0.82f, 0.82f);
            iconRt.offsetMin = Vector2.zero;
            iconRt.offsetMax = Vector2.zero;

            Image iconImg = iconObj.GetComponent<Image>();
            iconImg.sprite = iconSprite;
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;

            Button btn = btnObj.GetComponent<Button>();
            btn.targetGraphic = bg;
            return btn;
        }

        private static Button CreateCartoonButton(
            Transform parent,
            string name,
            string label,
            Font font,
            int fontSize,
            Sprite frameSprite,
            Color bgColor,
            Color textColor,
            float height)
        {
            GameObject btnObj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(Shadow));
            btnObj.transform.SetParent(parent, false);
            btnObj.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, height);

            Image img = btnObj.GetComponent<Image>();
            img.sprite = frameSprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1.4f;
            img.color = bgColor;
            ConfigureShadow(btnObj.GetComponent<Shadow>(), new Vector2(0f, -6f));

            Text txt = CreateText(btnObj.transform, "Label", label, font, fontSize, FontStyle.Bold, textColor, TextAnchor.MiddleCenter);
            StretchToParent(txt.GetComponent<RectTransform>());
            txt.raycastTarget = false;

            if (textColor == Color.white)
            {
                Outline textOutline = txt.gameObject.AddComponent<Outline>();
                textOutline.effectColor = OutlineColor;
                textOutline.effectDistance = new Vector2(1.5f, -1.5f);
            }

            Button btn = btnObj.GetComponent<Button>();
            btn.targetGraphic = img;
            ColorBlock colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.94f);
            colors.pressedColor = new Color(0.86f, 0.86f, 0.86f, 1f);
            colors.selectedColor = Color.white;
            btn.colors = colors;
            return btn;
        }

        private static void CreateSliderRow(
            Transform parent,
            string rowName,
            string labelText,
            Font font,
            Sprite roundedSprite,
            Sprite handleSprite,
            Color fillColor,
            out Slider slider,
            out Text valueText)
        {
            GameObject row = new GameObject(rowName, typeof(RectTransform));
            row.transform.SetParent(parent, false);
            row.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 84f);

            HorizontalLayoutGroup h = row.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 24f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = false;
            h.childControlHeight = false;

            Text caption = CreateText(row.transform, "Caption", labelText, font, 34, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            caption.GetComponent<RectTransform>().sizeDelta = new Vector2(360f, 72f);

            // Slider 容器
            GameObject sliderObj = new GameObject("Slider", typeof(RectTransform), typeof(Slider));
            sliderObj.transform.SetParent(row.transform, false);
            RectTransform sliderRt = sliderObj.GetComponent<RectTransform>();
            sliderRt.sizeDelta = new Vector2(800f, 52f);

            // 背景轨道
            GameObject bgObj = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bgObj.transform.SetParent(sliderObj.transform, false);
            RectTransform bgRt = bgObj.GetComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0f, 0.28f);
            bgRt.anchorMax = new Vector2(1f, 0.72f);
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            Image bgImg = bgObj.GetComponent<Image>();
            bgImg.sprite = roundedSprite;
            bgImg.type = Image.Type.Sliced;
            bgImg.pixelsPerUnitMultiplier = 2.0f;
            bgImg.color = new Color(0.82f, 0.76f, 0.65f, 1f);

            // Fill Area
            GameObject fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(sliderObj.transform, false);
            RectTransform fillAreaRt = fillArea.GetComponent<RectTransform>();
            fillAreaRt.anchorMin = new Vector2(0f, 0.28f);
            fillAreaRt.anchorMax = new Vector2(1f, 0.72f);
            fillAreaRt.offsetMin = new Vector2(4f, 0f);
            fillAreaRt.offsetMax = new Vector2(-4f, 0f);

            GameObject fillObj = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillObj.transform.SetParent(fillArea.transform, false);
            RectTransform fillRt = fillObj.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.sizeDelta = Vector2.zero;
            Image fillImg = fillObj.GetComponent<Image>();
            fillImg.sprite = roundedSprite;
            fillImg.type = Image.Type.Sliced;
            fillImg.pixelsPerUnitMultiplier = 2.0f;
            fillImg.color = fillColor;

            // Handle Slide Area
            GameObject handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleArea.transform.SetParent(sliderObj.transform, false);
            RectTransform handleAreaRt = handleArea.GetComponent<RectTransform>();
            handleAreaRt.anchorMin = Vector2.zero;
            handleAreaRt.anchorMax = Vector2.one;
            handleAreaRt.offsetMin = new Vector2(26f, 0f);
            handleAreaRt.offsetMax = new Vector2(-26f, 0f);

            GameObject handleObj = new GameObject("Handle", typeof(RectTransform), typeof(Image), typeof(Shadow));
            handleObj.transform.SetParent(handleArea.transform, false);
            RectTransform handleRt = handleObj.GetComponent<RectTransform>();
            // Slider 会将 handleRect 的纵向锚点设为 (0,1)，因此 sizeDelta.y 设为 0 以保持与轨道高度(52px)一致的正圆形
            handleRt.anchorMin = new Vector2(0f, 0f);
            handleRt.anchorMax = new Vector2(0f, 1f);
            handleRt.sizeDelta = new Vector2(52f, 0f);
            Image handleImg = handleObj.GetComponent<Image>();
            handleImg.sprite = handleSprite;
            handleImg.preserveAspect = true;
            handleImg.color = Color.white;
            ConfigureShadow(handleObj.GetComponent<Shadow>(), new Vector2(2f, -3f));

            slider = sliderObj.GetComponent<Slider>();
            slider.fillRect = fillRt;
            slider.handleRect = handleRt;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;

            valueText = CreateText(row.transform, "ValueText", "0.0", font, 34, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleRight);
            valueText.GetComponent<RectTransform>().sizeDelta = new Vector2(150f, 72f);
        }

        private static GameObject CreateDialogOverlay(
            Transform parent,
            string name,
            string title,
            string message,
            Font font,
            Sprite frameSprite,
            out Transform buttonRowTransform)
        {
            GameObject overlay = CreateFullStretchObject(parent, name);
            Image dim = overlay.AddComponent<Image>();
            dim.color = new Color(0.06f, 0.04f, 0.02f, 0.62f);

            GameObject box = new GameObject("DialogBox", typeof(RectTransform), typeof(Image), typeof(Shadow));
            box.transform.SetParent(overlay.transform, false);
            RectTransform boxRt = box.GetComponent<RectTransform>();
            boxRt.anchorMin = new Vector2(0.5f, 0.5f);
            boxRt.anchorMax = new Vector2(0.5f, 0.5f);
            boxRt.pivot = new Vector2(0.5f, 0.5f);
            boxRt.sizeDelta = new Vector2(760f, 380f);

            Image boxImg = box.GetComponent<Image>();
            boxImg.sprite = frameSprite;
            boxImg.type = Image.Type.Sliced;
            boxImg.pixelsPerUnitMultiplier = 1.2f;
            boxImg.color = CreamPanelColor;
            ConfigureShadow(box.GetComponent<Shadow>(), new Vector2(8f, -8f));

            VerticalLayoutGroup v = box.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(44, 44, 42, 38);
            v.spacing = 24f;
            v.childAlignment = TextAnchor.UpperCenter;
            v.childControlWidth = true;
            v.childControlHeight = false;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;

            Text titleTxt = CreateText(box.transform, "Title", title, font, 42, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleCenter);
            titleTxt.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 58f);

            Text msgTxt = CreateText(box.transform, "Message", message, font, 30, FontStyle.Normal, MutedBrownTextColor, TextAnchor.MiddleCenter);
            msgTxt.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 96f);

            GameObject btnRow = new GameObject("ButtonRow", typeof(RectTransform));
            btnRow.transform.SetParent(box.transform, false);
            btnRow.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 84f);

            HorizontalLayoutGroup h = btnRow.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 22f;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = false;
            h.childControlHeight = false;

            buttonRowTransform = btnRow.transform;
            return overlay;
        }

        private static Text CreateText(
            Transform parent,
            string name,
            string content,
            Font font,
            int fontSize,
            FontStyle style,
            Color color,
            TextAnchor alignment)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Text));
            obj.transform.SetParent(parent, false);
            Text txt = obj.GetComponent<Text>();
            txt.text = content;
            if (font != null)
            {
                txt.font = font;
            }

            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.color = color;
            txt.alignment = alignment;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            return txt;
        }

        private static void ConfigureShadow(Shadow shadow, Vector2 distance)
        {
            shadow.effectColor = ShadowColor;
            shadow.effectDistance = distance;
        }
    }
}
