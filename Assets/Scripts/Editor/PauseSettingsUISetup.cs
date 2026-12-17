using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using DontBoomMe.Card.Input;
using DontBoomMe.Card.Table;
using DontBoomMe.Network;
using DontBoomMe.Settings;
using DontBoomMe.UI;

namespace DontBoomMe.EditorTools
{
    /// <summary>
    /// 编辑器一键搭建脚本：为当前场景配置明亮轻卡通桌游风暂停菜单（含联机大厅入口）、
    /// 全屏设置面板（视角设置 + UI设置双页）、卡通像素风游戏内信息 HUD、局域网联机大厅 UI、
    /// 纯新输入系统 EventSystem 以及网络与本地配置管理器。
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
        private static readonly Color OutlineColor = new Color(0.20f, 0.14f, 0.09f, 0.96f);
        private static readonly Color ShadowColor = new Color(0.18f, 0.12f, 0.08f, 0.35f);

        private static readonly Color GrassGreenColor = new Color(0.30f, 0.75f, 0.35f, 1f);
        private static readonly Color BrightBlueColor = new Color(0.18f, 0.62f, 0.95f, 1f);
        private static readonly Color VibrantPurpleColor = new Color(0.55f, 0.38f, 0.92f, 1f);
        private static readonly Color BrightYellowColor = new Color(0.99f, 0.79f, 0.18f, 1f);
        private static readonly Color TomatoRedColor = new Color(0.93f, 0.33f, 0.29f, 1f);
        private static readonly Color SoftNeutralColor = new Color(0.86f, 0.82f, 0.75f, 1f);
        private static readonly Color WarmOrangeColor = new Color(0.97f, 0.57f, 0.24f, 1f);
        private static readonly Color HudDarkBadgeColor = new Color(0.16f, 0.13f, 0.10f, 0.92f);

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
            EnsureNetworkManagers(out LanNetworkClient networkClient, out LanServerScanner serverScanner);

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
            GameHudOverlayController hudController = canvasObj.AddComponent<GameHudOverlayController>();
            LanLobbyController lobbyController = canvasObj.AddComponent<LanLobbyController>();

            // 2. 游戏内卡通像素风格信息 HUD（置底于弹窗之下、牌桌之上）
            BuildGameHudOverlay(canvasObj.transform, hudController, settingsManager, networkClient, cartoonFrame, chineseFont);

            // 3. 左上角圆角正方形齿轮设置按钮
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

            // 4. 左侧滑出暂停菜单（在 RestartButton 正下方新增「联机大厅」按钮）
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
            menuLayout.padding = new RectOffset(38, 38, 44, 44);
            menuLayout.spacing = 22f;
            menuLayout.childAlignment = TextAnchor.UpperCenter;
            menuLayout.childControlWidth = true;
            menuLayout.childControlHeight = false;
            menuLayout.childForceExpandWidth = true;
            menuLayout.childForceExpandHeight = false;

            Text menuTitle = CreateText(menuPanelObj.transform, "MenuTitle", "暂停菜单", chineseFont, 48, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleCenter);
            menuTitle.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 68f);

            Button resumeBtn = CreateCartoonButton(menuPanelObj.transform, "ResumeButton", "继续游戏", chineseFont, 34, cartoonFrame, GrassGreenColor, Color.white, 96f);
            Button restartBtn = CreateCartoonButton(menuPanelObj.transform, "RestartButton", "重开游戏", chineseFont, 34, cartoonFrame, BrightBlueColor, Color.white, 96f);
            Button onlineLobbyBtn = CreateCartoonButton(menuPanelObj.transform, "OnlineLobbyButton", "联机大厅", chineseFont, 34, cartoonFrame, VibrantPurpleColor, Color.white, 96f);
            Button settingsBtn = CreateCartoonButton(menuPanelObj.transform, "SettingsButton", "设置", chineseFont, 34, cartoonFrame, BrightYellowColor, DarkBrownTextColor, 96f);
            Button quitBtn = CreateCartoonButton(menuPanelObj.transform, "QuitButton", "退出游戏", chineseFont, 34, cartoonFrame, TomatoRedColor, Color.white, 96f);

            // 5. 全屏掉落设置面板（视角设置 + UI设置）
            BuildSettingsPanel(
                canvasObj.transform,
                settingsController,
                settingsManager,
                roundedRect,
                cartoonFrame,
                circleHandle,
                chineseFont,
                out GameObject settingsRoot,
                out GameObject previewOverlay,
                out GameObject unsavedDialog,
                out GameObject resetDialog);

            // 6. 卡通风格局域网联机大厅 UI
            BuildLanLobbyPanel(
                canvasObj.transform,
                lobbyController,
                serverScanner,
                networkClient,
                roundedRect,
                cartoonFrame,
                chineseFont,
                out GameObject lobbyRoot);

            // 7. 绑定暂停菜单控制器引用
            CardInputHandler inputHandler = Object.FindAnyObjectByType<CardInputHandler>();
            CardDealFlow dealFlow = Object.FindAnyObjectByType<CardDealFlow>();

            pauseController.EditorBindReferences(
                inputHandler,
                dealFlow,
                settingsController,
                lobbyController,
                topLeftBtn,
                menuOverlay,
                backdropGroup,
                backdropBtn,
                menuPanelRt,
                resumeBtn,
                restartBtn,
                onlineLobbyBtn,
                settingsBtn,
                quitBtn);

            // 默认隐藏覆盖层
            menuOverlay.SetActive(false);
            settingsRoot.SetActive(false);
            previewOverlay.SetActive(false);
            unsavedDialog.SetActive(false);
            resetDialog.SetActive(false);
            lobbyRoot.SetActive(false);

            EditorUtility.SetDirty(canvasObj);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();

            Debug.Log("[PauseSettingsUISetup] 暂停菜单（含联机大厅）、设置面板（视角+UI设置）、卡通像素 HUD 与联机大厅 UI 搭建完成并已保存场景。");
        }

        private static void BuildGameHudOverlay(
            Transform canvasParent,
            GameHudOverlayController hudController,
            GameSettingsManager settingsManager,
            LanNetworkClient networkClient,
            Sprite cartoonFrame,
            Font chineseFont)
        {
            GameObject hudRoot = new GameObject("游戏内信息HUD", typeof(RectTransform), typeof(Image), typeof(CanvasGroup), typeof(Shadow));
            hudRoot.transform.SetParent(canvasParent, false);

            RectTransform hudRt = hudRoot.GetComponent<RectTransform>();
            hudRt.anchorMin = new Vector2(1f, 1f);
            hudRt.anchorMax = new Vector2(1f, 1f);
            hudRt.pivot = new Vector2(1f, 1f);
            hudRt.sizeDelta = new Vector2(276f, 214f);
            hudRt.anchoredPosition = new Vector2(-24f, -24f);

            Image hudBg = hudRoot.GetComponent<Image>();
            hudBg.sprite = cartoonFrame;
            hudBg.type = Image.Type.Sliced;
            hudBg.pixelsPerUnitMultiplier = 1.6f;
            hudBg.color = HudDarkBadgeColor;
            hudBg.raycastTarget = false;

            CanvasGroup hudCg = hudRoot.GetComponent<CanvasGroup>();
            hudCg.blocksRaycasts = false;
            hudCg.interactable = false;
            ConfigureShadow(hudRoot.GetComponent<Shadow>(), new Vector2(4f, -4f));

            VerticalLayoutGroup v = hudRoot.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(20, 20, 14, 14);
            v.spacing = 4f;
            v.childAlignment = TextAnchor.UpperCenter;
            v.childControlWidth = true;
            v.childControlHeight = false;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;

            ContentSizeFitter fitter = hudRoot.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            CreateHudMetricRow(hudRoot.transform, "FpsRow", "FPS", "60", chineseFont, out GameObject fpsRow, out Text fpsVal);
            CreateHudMetricRow(hudRoot.transform, "PingRow", "PING", "--ms", chineseFont, out GameObject pingRow, out Text pingVal);
            CreateHudMetricRow(hudRoot.transform, "TotalPlayersRow", "玩家人数", "1", chineseFont, out GameObject totalRow, out Text totalVal);
            CreateHudMetricRow(hudRoot.transform, "AlivePlayersRow", "幸存玩家", "1", chineseFont, out GameObject aliveRow, out Text aliveVal);
            CreateHudMetricRow(hudRoot.transform, "SpectatorsRow", "观战玩家", "0", chineseFont, out GameObject specRow, out Text specVal);

            hudController.EditorBindReferences(
                settingsManager,
                networkClient,
                hudRoot,
                hudRt,
                hudCg,
                chineseFont,
                fpsRow,
                fpsVal,
                pingRow,
                pingVal,
                totalRow,
                totalVal,
                aliveRow,
                aliveVal,
                specRow,
                specVal);
        }

        private static void CreateHudMetricRow(
            Transform parent,
            string rowName,
            string label,
            string defaultVal,
            Font font,
            out GameObject rowObj,
            out Text valueText)
        {
            rowObj = new GameObject(rowName, typeof(RectTransform), typeof(LayoutElement));
            rowObj.transform.SetParent(parent, false);
            rowObj.GetComponent<LayoutElement>().preferredHeight = 34f;
            rowObj.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 34f);

            HorizontalLayoutGroup h = rowObj.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 8f;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;

            Text caption = CreateText(rowObj.transform, "Label", label, font, 24, FontStyle.Bold, new Color(0.99f, 0.94f, 0.80f, 1f), TextAnchor.MiddleLeft);
            caption.raycastTarget = false;
            ApplyPixelCartoonTextStyle(caption);

            valueText = CreateText(rowObj.transform, "Value", defaultVal, font, 26, FontStyle.Bold, Color.white, TextAnchor.MiddleRight);
            valueText.raycastTarget = false;
            ApplyPixelCartoonTextStyle(valueText);
        }

        private static void ApplyPixelCartoonTextStyle(Text text)
        {
            Outline outline = text.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0.08f, 0.06f, 0.04f, 1f);
            outline.effectDistance = new Vector2(2f, -2f);

            Shadow pixelDrop = text.gameObject.AddComponent<Shadow>();
            pixelDrop.effectColor = new Color(0.04f, 0.03f, 0.02f, 0.95f);
            pixelDrop.effectDistance = new Vector2(2f, -3f);
        }

        private static void BuildSettingsPanel(
            Transform canvasParent,
            SettingsPanelController settingsController,
            GameSettingsManager settingsManager,
            Sprite roundedRect,
            Sprite cartoonFrame,
            Sprite circleHandle,
            Font chineseFont,
            out GameObject settingsRoot,
            out GameObject previewOverlay,
            out GameObject unsavedDialog,
            out GameObject resetDialog)
        {
            settingsRoot = CreateFullStretchObject(canvasParent, "SettingsPanelRoot");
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

            Text settingsTitle = CreateText(topBar.transform, "SettingsTitle", "游戏设置", chineseFont, 54, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleCenter);
            StretchToParent(settingsTitle.GetComponent<RectTransform>());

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
            bodyCardRt.anchorMin = new Vector2(0.08f, 0.155f);
            bodyCardRt.anchorMax = new Vector2(0.92f, 0.865f);
            bodyCardRt.offsetMin = Vector2.zero;
            bodyCardRt.offsetMax = Vector2.zero;

            Image bodyCardImg = bodyCard.GetComponent<Image>();
            bodyCardImg.sprite = cartoonFrame;
            bodyCardImg.type = Image.Type.Sliced;
            bodyCardImg.pixelsPerUnitMultiplier = 1.2f;
            bodyCardImg.color = LightWoodCardColor;
            ConfigureShadow(bodyCard.GetComponent<Shadow>(), new Vector2(6f, -6f));

            VerticalLayoutGroup cardLayout = bodyCard.AddComponent<VerticalLayoutGroup>();
            cardLayout.padding = new RectOffset(64, 64, 34, 28);
            cardLayout.spacing = 20f;
            cardLayout.childAlignment = TextAnchor.UpperCenter;
            cardLayout.childControlWidth = true;
            cardLayout.childControlHeight = false;
            cardLayout.childForceExpandWidth = true;
            cardLayout.childForceExpandHeight = false;

            // PerspectiveModeRow：已删除 ModeCaption，整体居中，PerspectiveLabelText 默认「视角设置」
            GameObject modeRow = new GameObject("PerspectiveModeRow", typeof(RectTransform));
            modeRow.transform.SetParent(bodyCard.transform, false);
            modeRow.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 92f);
            HorizontalLayoutGroup modeH = modeRow.AddComponent<HorizontalLayoutGroup>();
            modeH.spacing = 24f;
            modeH.childAlignment = TextAnchor.MiddleCenter;
            modeH.childControlWidth = false;
            modeH.childControlHeight = false;

            Button prevPageBtn = CreateCartoonButton(modeRow.transform, "PrevModeButton", "◀", chineseFont, 34, cartoonFrame, BrightYellowColor, DarkBrownTextColor, 78f);
            prevPageBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(96f, 78f);

            GameObject modeBadge = new GameObject("ModeLabelBox", typeof(RectTransform), typeof(Image));
            modeBadge.transform.SetParent(modeRow.transform, false);
            modeBadge.GetComponent<RectTransform>().sizeDelta = new Vector2(440f, 78f);
            Image modeBadgeImg = modeBadge.GetComponent<Image>();
            modeBadgeImg.sprite = cartoonFrame;
            modeBadgeImg.type = Image.Type.Sliced;
            modeBadgeImg.pixelsPerUnitMultiplier = 1.4f;
            modeBadgeImg.color = CreamPanelColor;

            Text perspectiveLabelText = CreateText(modeBadge.transform, "PerspectiveLabelText", "视角设置", chineseFont, 36, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleCenter);
            StretchToParent(perspectiveLabelText.GetComponent<RectTransform>());

            Button nextPageBtn = CreateCartoonButton(modeRow.transform, "NextModeButton", "▶", chineseFont, 34, cartoonFrame, BrightYellowColor, DarkBrownTextColor, 78f);
            nextPageBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(96f, 78f);

            // 分页 1：视角设置（第一人称 FOV / 高度 / 角度 X 轴）
            GameObject perspectivePageRoot = new GameObject("PerspectiveSettingsPage", typeof(RectTransform));
            perspectivePageRoot.transform.SetParent(bodyCard.transform, false);
            perspectivePageRoot.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 410f);
            VerticalLayoutGroup pLayout = perspectivePageRoot.AddComponent<VerticalLayoutGroup>();
            pLayout.spacing = 32f;
            pLayout.padding = new RectOffset(0, 0, 24, 12);
            pLayout.childAlignment = TextAnchor.UpperCenter;
            pLayout.childControlWidth = true;
            pLayout.childControlHeight = false;
            pLayout.childForceExpandWidth = true;
            pLayout.childForceExpandHeight = false;

            CreateSliderRow(perspectivePageRoot.transform, "FovRow", "FOV（视野）", chineseFont, roundedRect, circleHandle, BrightBlueColor, out Slider fovSlider, out Text fovValueText);
            CreateSliderRow(perspectivePageRoot.transform, "HeightRow", "摄像机高度", chineseFont, roundedRect, circleHandle, GrassGreenColor, out Slider heightSlider, out Text heightValueText);
            CreateSliderRow(perspectivePageRoot.transform, "PitchXRow", "摄像机角度 (X轴)", chineseFont, roundedRect, circleHandle, WarmOrangeColor, out Slider pitchXSlider, out Text pitchXValueText);

            // 分页 2：UI设置（5项显示开关 + HUD 角落位置 + 缩放 + 透明度）
            GameObject uiPageRoot = new GameObject("UiSettingsPage", typeof(RectTransform));
            uiPageRoot.transform.SetParent(bodyCard.transform, false);
            uiPageRoot.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 430f);
            VerticalLayoutGroup uiLayout = uiPageRoot.AddComponent<VerticalLayoutGroup>();
            uiLayout.spacing = 16f;
            uiLayout.padding = new RectOffset(0, 0, 6, 4);
            uiLayout.childAlignment = TextAnchor.UpperCenter;
            uiLayout.childControlWidth = true;
            uiLayout.childControlHeight = false;
            uiLayout.childForceExpandWidth = true;
            uiLayout.childForceExpandHeight = false;

            // 开关行 1（FPS / PING / 玩家人数）
            GameObject toggleRow1 = new GameObject("HudToggleRow1", typeof(RectTransform));
            toggleRow1.transform.SetParent(uiPageRoot.transform, false);
            toggleRow1.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 76f);
            HorizontalLayoutGroup tr1 = toggleRow1.AddComponent<HorizontalLayoutGroup>();
            tr1.spacing = 24f;
            tr1.childAlignment = TextAnchor.MiddleCenter;
            tr1.childControlWidth = true;
            tr1.childControlHeight = true;
            tr1.childForceExpandWidth = true;
            tr1.childForceExpandHeight = true;

            CreateHudToggleChip(toggleRow1.transform, "ToggleFps", "显示 FPS", chineseFont, cartoonFrame, out Button fpsBtn, out Text fpsStateText);
            CreateHudToggleChip(toggleRow1.transform, "TogglePing", "显示 PING", chineseFont, cartoonFrame, out Button pingBtn, out Text pingStateText);
            CreateHudToggleChip(toggleRow1.transform, "ToggleTotalPlayers", "玩家人数", chineseFont, cartoonFrame, out Button totalBtn, out Text totalStateText);

            // 开关行 2（幸存玩家 / 观战玩家 / HUD 位置）
            GameObject toggleRow2 = new GameObject("HudToggleRow2", typeof(RectTransform));
            toggleRow2.transform.SetParent(uiPageRoot.transform, false);
            toggleRow2.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 76f);
            HorizontalLayoutGroup tr2 = toggleRow2.AddComponent<HorizontalLayoutGroup>();
            tr2.spacing = 24f;
            tr2.childAlignment = TextAnchor.MiddleCenter;
            tr2.childControlWidth = true;
            tr2.childControlHeight = true;
            tr2.childForceExpandWidth = true;
            tr2.childForceExpandHeight = true;

            CreateHudToggleChip(toggleRow2.transform, "ToggleAlivePlayers", "幸存玩家", chineseFont, cartoonFrame, out Button aliveBtn, out Text aliveStateText);
            CreateHudToggleChip(toggleRow2.transform, "ToggleSpectators", "观战玩家", chineseFont, cartoonFrame, out Button specBtn, out Text specStateText);
            CreateCornerSelectorChip(toggleRow2.transform, chineseFont, cartoonFrame, out Button prevCornerBtn, out Button nextCornerBtn, out Text cornerLabelText);

            // HUD 缩放与透明度滑条
            CreateSliderRow(uiPageRoot.transform, "HudScaleRow", "HUD 缩放", chineseFont, roundedRect, circleHandle, VibrantPurpleColor, out Slider hudScaleSlider, out Text hudScaleValueText);
            CreateSliderRow(uiPageRoot.transform, "HudOpacityRow", "HUD 透明度", chineseFont, roundedRect, circleHandle, BrightBlueColor, out Slider hudOpacitySlider, out Text hudOpacityValueText);

            uiPageRoot.SetActive(false);

            // 分页 3：画面设置（画面渲染比例 0.5~2.0 + 帧率预设/自定义 + 垂直同步）
            GameObject graphicsPageRoot = new GameObject("GraphicsSettingsPage", typeof(RectTransform));
            graphicsPageRoot.transform.SetParent(bodyCard.transform, false);
            graphicsPageRoot.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 430f);
            VerticalLayoutGroup gLayout = graphicsPageRoot.AddComponent<VerticalLayoutGroup>();
            gLayout.spacing = 20f;
            gLayout.padding = new RectOffset(0, 0, 12, 8);
            gLayout.childAlignment = TextAnchor.UpperCenter;
            gLayout.childControlWidth = true;
            gLayout.childControlHeight = false;
            gLayout.childForceExpandWidth = true;
            gLayout.childForceExpandHeight = false;

            CreateSliderRow(graphicsPageRoot.transform, "RenderScaleRow", "画面渲染比例", chineseFont, roundedRect, circleHandle, GrassGreenColor, out Slider renderScaleSlider, out Text renderScaleValueText);

            // 帧率选择行（30 / 60 / 120 / 无限制 / 自定义）
            GameObject fpsRow = new GameObject("FrameRateRow", typeof(RectTransform));
            fpsRow.transform.SetParent(graphicsPageRoot.transform, false);
            fpsRow.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 82f);
            HorizontalLayoutGroup fpsH = fpsRow.AddComponent<HorizontalLayoutGroup>();
            fpsH.spacing = 18f;
            fpsH.childAlignment = TextAnchor.MiddleLeft;
            fpsH.childControlWidth = false;
            fpsH.childControlHeight = false;

            Text fpsCaption = CreateText(fpsRow.transform, "Caption", "帧率设置", chineseFont, 32, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            fpsCaption.GetComponent<RectTransform>().sizeDelta = new Vector2(260f, 72f);

            Button fps30Btn = CreateCartoonButton(fpsRow.transform, "Fps30Button", "30", chineseFont, 28, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 68f);
            fps30Btn.GetComponent<RectTransform>().sizeDelta = new Vector2(150f, 68f);
            Button fps60Btn = CreateCartoonButton(fpsRow.transform, "Fps60Button", "60", chineseFont, 28, cartoonFrame, BrightBlueColor, Color.white, 68f);
            fps60Btn.GetComponent<RectTransform>().sizeDelta = new Vector2(150f, 68f);
            Button fps120Btn = CreateCartoonButton(fpsRow.transform, "Fps120Button", "120", chineseFont, 28, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 68f);
            fps120Btn.GetComponent<RectTransform>().sizeDelta = new Vector2(150f, 68f);
            Button fpsUnlimitedBtn = CreateCartoonButton(fpsRow.transform, "FpsUnlimitedButton", "无限制", chineseFont, 28, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 68f);
            fpsUnlimitedBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(180f, 68f);
            Button fpsCustomBtn = CreateCartoonButton(fpsRow.transform, "FpsCustomButton", "自定义", chineseFont, 28, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 68f);
            fpsCustomBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(180f, 68f);

            // 自定义帧率输入行（选中「自定义」时展开）
            GameObject customFpsRow = new GameObject("CustomFrameRateRow", typeof(RectTransform));
            customFpsRow.transform.SetParent(graphicsPageRoot.transform, false);
            customFpsRow.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 74f);
            HorizontalLayoutGroup customH = customFpsRow.AddComponent<HorizontalLayoutGroup>();
            customH.spacing = 20f;
            customH.childAlignment = TextAnchor.MiddleLeft;
            customH.childControlWidth = false;
            customH.childControlHeight = false;

            Text customCaption = CreateText(customFpsRow.transform, "Caption", "自定义帧率", chineseFont, 30, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            customCaption.GetComponent<RectTransform>().sizeDelta = new Vector2(260f, 68f);

            InputField customFpsInput = CreateCartoonInputField(customFpsRow.transform, "CustomFpsInput", "输入 15~240", chineseFont, roundedRect, 66f);
            customFpsInput.GetComponent<RectTransform>().sizeDelta = new Vector2(280f, 66f);
            customFpsInput.contentType = InputField.ContentType.IntegerNumber;
            customFpsInput.characterLimit = 3;
            customFpsInput.text = "60";

            Text customRangeHint = CreateText(customFpsRow.transform, "RangeHint", "FPS（有效范围 15 ~ 240）", chineseFont, 26, FontStyle.Normal, MutedBrownTextColor, TextAnchor.MiddleLeft);
            customRangeHint.GetComponent<RectTransform>().sizeDelta = new Vector2(460f, 66f);
            customFpsRow.SetActive(false);

            // 垂直同步开关行
            GameObject vSyncRow = new GameObject("VSyncRow", typeof(RectTransform));
            vSyncRow.transform.SetParent(graphicsPageRoot.transform, false);
            vSyncRow.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 80f);
            HorizontalLayoutGroup vSyncH = vSyncRow.AddComponent<HorizontalLayoutGroup>();
            vSyncH.spacing = 24f;
            vSyncH.childAlignment = TextAnchor.MiddleLeft;
            vSyncH.childControlWidth = false;
            vSyncH.childControlHeight = false;

            Text vSyncCaption = CreateText(vSyncRow.transform, "Caption", "垂直同步", chineseFont, 32, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            vSyncCaption.GetComponent<RectTransform>().sizeDelta = new Vector2(260f, 72f);

            Button vSyncBtn = CreateCartoonButton(vSyncRow.transform, "ToggleVSyncButton", "开启", chineseFont, 28, cartoonFrame, GrassGreenColor, Color.white, 68f);
            vSyncBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(180f, 68f);
            Text vSyncStateText = vSyncBtn.GetComponentInChildren<Text>();

            Text vSyncHintText = CreateText(vSyncRow.transform, "VSyncHintText", "已开启：PC 端优先跟随屏幕刷新率", chineseFont, 26, FontStyle.Normal, MutedBrownTextColor, TextAnchor.MiddleLeft);
            vSyncHintText.GetComponent<RectTransform>().sizeDelta = new Vector2(680f, 68f);

            graphicsPageRoot.SetActive(false);

            // 状态提示行
            Text statusHintText = CreateText(bodyCard.transform, "StatusHintText", "", chineseFont, 26, FontStyle.Bold, TomatoRedColor, TextAnchor.MiddleCenter);
            statusHintText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 38f);

            // 底栏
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

            // 预览模式悬浮条
            previewOverlay = CreateFullStretchObject(canvasParent, "PreviewOverlayRoot");
            GameObject previewBanner = new GameObject("PreviewBanner", typeof(RectTransform), typeof(Image), typeof(Shadow));
            previewBanner.transform.SetParent(previewOverlay.transform, false);
            RectTransform bannerRt = previewBanner.GetComponent<RectTransform>();
            bannerRt.anchorMin = new Vector2(0.5f, 1f);
            bannerRt.anchorMax = new Vector2(0.5f, 1f);
            bannerRt.pivot = new Vector2(0.5f, 1f);
            bannerRt.sizeDelta = new Vector2(880f, 94f);
            bannerRt.anchoredPosition = new Vector2(0f, -26f);

            Image bannerImg = previewBanner.GetComponent<Image>();
            bannerImg.sprite = cartoonFrame;
            bannerImg.type = Image.Type.Sliced;
            bannerImg.pixelsPerUnitMultiplier = 1.3f;
            bannerImg.color = CreamPanelColor;
            ConfigureShadow(previewBanner.GetComponent<Shadow>(), new Vector2(4f, -4f));

            Text previewTip = CreateText(previewBanner.transform, "PreviewTipText", "正在预览当前设置效果", chineseFont, 26, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            RectTransform previewTipRt = previewTip.GetComponent<RectTransform>();
            previewTipRt.anchorMin = new Vector2(0f, 0f);
            previewTipRt.anchorMax = new Vector2(0.54f, 1f);
            previewTipRt.offsetMin = new Vector2(26f, 0f);
            previewTipRt.offsetMax = Vector2.zero;

            Button previewCycleCornerBtn = CreateCartoonButton(previewBanner.transform, "PreviewCycleCornerButton", "切换角落", chineseFont, 24, cartoonFrame, BrightBlueColor, Color.white, 62f);
            RectTransform cycleRt = previewCycleCornerBtn.GetComponent<RectTransform>();
            cycleRt.anchorMin = new Vector2(1f, 0.5f);
            cycleRt.anchorMax = new Vector2(1f, 0.5f);
            cycleRt.pivot = new Vector2(1f, 0.5f);
            cycleRt.sizeDelta = new Vector2(170f, 62f);
            cycleRt.anchoredPosition = new Vector2(-216f, 0f);

            Button exitPreviewBtn = CreateCartoonButton(previewBanner.transform, "ExitPreviewButton", "返回设置", chineseFont, 26, cartoonFrame, BrightYellowColor, DarkBrownTextColor, 62f);
            RectTransform exitPrevRt = exitPreviewBtn.GetComponent<RectTransform>();
            exitPrevRt.anchorMin = new Vector2(1f, 0.5f);
            exitPrevRt.anchorMax = new Vector2(1f, 0.5f);
            exitPrevRt.pivot = new Vector2(1f, 0.5f);
            exitPrevRt.sizeDelta = new Vector2(180f, 62f);
            exitPrevRt.anchoredPosition = new Vector2(-18f, 0f);

            // 未保存修改确认弹窗
            unsavedDialog = CreateDialogOverlay(
                canvasParent,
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

            // 重置确认弹窗
            resetDialog = CreateDialogOverlay(
                canvasParent,
                "ResetConfirmDialog",
                "确认重置设置",
                "确定要将视角、UI 与画面设置的所有参数重置为默认值吗？",
                chineseFont,
                cartoonFrame,
                out Transform resetBtnRow);

            Button resetConfirmBtn = CreateCartoonButton(resetBtnRow, "ConfirmResetButton", "确认重置", chineseFont, 30, cartoonFrame, TomatoRedColor, Color.white, 78f);
            resetConfirmBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(220f, 78f);

            Button resetCancelBtn = CreateCartoonButton(resetBtnRow, "CancelResetButton", "取消", chineseFont, 30, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 78f);
            resetCancelBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(180f, 78f);

            settingsController.EditorBindReferences(
                settingsManager,
                settingsRoot,
                settingsContentRt,
                backBtn,
                resetBtn,
                previewBtn,
                saveBtn,
                statusHintText,
                prevPageBtn,
                nextPageBtn,
                perspectiveLabelText,
                perspectivePageRoot,
                uiPageRoot,
                graphicsPageRoot,
                fovSlider,
                fovValueText,
                heightSlider,
                heightValueText,
                pitchXSlider,
                pitchXValueText,
                fpsBtn,
                fpsStateText,
                pingBtn,
                pingStateText,
                totalBtn,
                totalStateText,
                aliveBtn,
                aliveStateText,
                specBtn,
                specStateText,
                prevCornerBtn,
                nextCornerBtn,
                cornerLabelText,
                hudScaleSlider,
                hudScaleValueText,
                hudOpacitySlider,
                hudOpacityValueText,
                renderScaleSlider,
                renderScaleValueText,
                fps30Btn,
                fps60Btn,
                fps120Btn,
                fpsUnlimitedBtn,
                fpsCustomBtn,
                customFpsRow,
                customFpsInput,
                vSyncBtn,
                vSyncStateText,
                vSyncHintText,
                previewOverlay,
                exitPreviewBtn,
                previewCycleCornerBtn,
                previewTip,
                unsavedDialog,
                unsavedSaveBtn,
                unsavedDiscardBtn,
                unsavedCancelBtn,
                resetDialog,
                resetConfirmBtn,
                resetCancelBtn);
        }

        private static void BuildLanLobbyPanel(
            Transform canvasParent,
            LanLobbyController lobbyController,
            LanServerScanner serverScanner,
            LanNetworkClient networkClient,
            Sprite roundedRect,
            Sprite cartoonFrame,
            Font chineseFont,
            out GameObject lobbyRoot)
        {
            lobbyRoot = CreateFullStretchObject(canvasParent, "LanLobbyRoot");
            Image bg = lobbyRoot.AddComponent<Image>();
            bg.color = CreamPanelColor;

            // 顶栏
            GameObject topBar = new GameObject("TopBar", typeof(RectTransform));
            topBar.transform.SetParent(lobbyRoot.transform, false);
            RectTransform topBarRt = topBar.GetComponent<RectTransform>();
            topBarRt.anchorMin = new Vector2(0f, 1f);
            topBarRt.anchorMax = new Vector2(1f, 1f);
            topBarRt.pivot = new Vector2(0.5f, 1f);
            topBarRt.sizeDelta = new Vector2(0f, 130f);

            Text headerTitle = CreateText(topBar.transform, "HeaderTitle", "联机大厅", chineseFont, 54, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleCenter);
            StretchToParent(headerTitle.GetComponent<RectTransform>());

            Button closeBtn = CreateCartoonButton(topBar.transform, "CloseLobbyButton", "返回", chineseFont, 32, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 76f);
            RectTransform closeRt = closeBtn.GetComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(1f, 0.5f);
            closeRt.anchorMax = new Vector2(1f, 0.5f);
            closeRt.pivot = new Vector2(1f, 0.5f);
            closeRt.sizeDelta = new Vector2(180f, 76f);
            closeRt.anchoredPosition = new Vector2(-42f, 0f);

            // 主卡片
            GameObject mainCard = new GameObject("LobbyCard", typeof(RectTransform), typeof(Image), typeof(Shadow));
            mainCard.transform.SetParent(lobbyRoot.transform, false);
            RectTransform cardRt = mainCard.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.08f, 0.08f);
            cardRt.anchorMax = new Vector2(0.92f, 0.87f);
            cardRt.offsetMin = Vector2.zero;
            cardRt.offsetMax = Vector2.zero;

            Image cardImg = mainCard.GetComponent<Image>();
            cardImg.sprite = cartoonFrame;
            cardImg.type = Image.Type.Sliced;
            cardImg.pixelsPerUnitMultiplier = 1.2f;
            cardImg.color = LightWoodCardColor;
            ConfigureShadow(mainCard.GetComponent<Shadow>(), new Vector2(6f, -6f));

            // 视图 1：局域网服务器扫描列表
            GameObject serverListView = CreateFullStretchObject(mainCard.transform, "ServerListView");

            Text scanStatusText = CreateText(serverListView.transform, "ScanStatusText", "正在自动扫描局域网服务器...", chineseFont, 28, FontStyle.Bold, MutedBrownTextColor, TextAnchor.MiddleLeft);
            RectTransform statusRt = scanStatusText.GetComponent<RectTransform>();
            statusRt.anchorMin = new Vector2(0f, 1f);
            statusRt.anchorMax = new Vector2(0.75f, 1f);
            statusRt.pivot = new Vector2(0f, 1f);
            statusRt.sizeDelta = new Vector2(0f, 64f);
            statusRt.anchoredPosition = new Vector2(46f, -26f);

            Button refreshBtn = CreateCartoonButton(serverListView.transform, "RefreshScanButton", "刷新扫描", chineseFont, 28, cartoonFrame, BrightBlueColor, Color.white, 64f);
            RectTransform refreshRt = refreshBtn.GetComponent<RectTransform>();
            refreshRt.anchorMin = new Vector2(1f, 1f);
            refreshRt.anchorMax = new Vector2(1f, 1f);
            refreshRt.pivot = new Vector2(1f, 1f);
            refreshRt.sizeDelta = new Vector2(200f, 64f);
            refreshRt.anchoredPosition = new Vector2(-46f, -26f);

            Transform serverListContainer = CreateScrollList(serverListView.transform, "ServerScrollView", new Vector2(46f, 92f), new Vector2(-46f, -108f));

            // 角落极小的「手动输入 IP」按钮
            Button manualCornerBtn = CreateCartoonButton(serverListView.transform, "ManualIpCornerButton", "手动输入 IP", chineseFont, 22, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 48f);
            RectTransform manualCornerRt = manualCornerBtn.GetComponent<RectTransform>();
            manualCornerRt.anchorMin = new Vector2(0f, 0f);
            manualCornerRt.anchorMax = new Vector2(0f, 0f);
            manualCornerRt.pivot = new Vector2(0f, 0f);
            manualCornerRt.sizeDelta = new Vector2(184f, 48f);
            manualCornerRt.anchoredPosition = new Vector2(42f, 24f);

            // 视图 2：房间大厅
            GameObject roomLobbyView = CreateFullStretchObject(mainCard.transform, "RoomLobbyView");

            Text roomTitleText = CreateText(roomLobbyView.transform, "RoomTitleText", "房间大厅", chineseFont, 38, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            RectTransform rtTitle = roomTitleText.GetComponent<RectTransform>();
            rtTitle.anchorMin = new Vector2(0f, 1f);
            rtTitle.anchorMax = new Vector2(1f, 1f);
            rtTitle.pivot = new Vector2(0.5f, 1f);
            rtTitle.sizeDelta = new Vector2(-92f, 60f);
            rtTitle.anchoredPosition = new Vector2(0f, -26f);

            Text roomStatusText = CreateText(roomLobbyView.transform, "RoomStatusText", "等待玩家加入...", chineseFont, 26, FontStyle.Normal, MutedBrownTextColor, TextAnchor.MiddleLeft);
            RectTransform rtStatus = roomStatusText.GetComponent<RectTransform>();
            rtStatus.anchorMin = new Vector2(0f, 1f);
            rtStatus.anchorMax = new Vector2(1f, 1f);
            rtStatus.pivot = new Vector2(0.5f, 1f);
            rtStatus.sizeDelta = new Vector2(-92f, 42f);
            rtStatus.anchoredPosition = new Vector2(0f, -86f);

            Transform playerListContainer = CreateScrollList(roomLobbyView.transform, "PlayerScrollView", new Vector2(46f, 124f), new Vector2(-46f, -142f));

            Button leaveRoomBtn = CreateCartoonButton(roomLobbyView.transform, "LeaveRoomButton", "离开房间", chineseFont, 30, cartoonFrame, TomatoRedColor, Color.white, 76f);
            RectTransform leaveRt = leaveRoomBtn.GetComponent<RectTransform>();
            leaveRt.anchorMin = new Vector2(0f, 0f);
            leaveRt.anchorMax = new Vector2(0f, 0f);
            leaveRt.pivot = new Vector2(0f, 0f);
            leaveRt.sizeDelta = new Vector2(220f, 76f);
            leaveRt.anchoredPosition = new Vector2(46f, 26f);

            Button readyToggleBtn = CreateCartoonButton(roomLobbyView.transform, "ReadyToggleButton", "准备", chineseFont, 32, cartoonFrame, GrassGreenColor, Color.white, 76f);
            RectTransform readyRt = readyToggleBtn.GetComponent<RectTransform>();
            readyRt.anchorMin = new Vector2(1f, 0f);
            readyRt.anchorMax = new Vector2(1f, 0f);
            readyRt.pivot = new Vector2(1f, 0f);
            readyRt.sizeDelta = new Vector2(240f, 76f);
            readyRt.anchoredPosition = new Vector2(-46f, 26f);
            Text readyBtnText = readyToggleBtn.GetComponentInChildren<Text>();

            Button startGameBtn = CreateCartoonButton(roomLobbyView.transform, "StartGameButton", "开始游戏", chineseFont, 32, cartoonFrame, GrassGreenColor, Color.white, 76f);
            RectTransform startRt = startGameBtn.GetComponent<RectTransform>();
            startRt.anchorMin = new Vector2(1f, 0f);
            startRt.anchorMax = new Vector2(1f, 0f);
            startRt.pivot = new Vector2(1f, 0f);
            startRt.sizeDelta = new Vector2(260f, 76f);
            startRt.anchoredPosition = new Vector2(-46f, 26f);

            roomLobbyView.SetActive(false);

            // 弹窗 1：手动输入 IP
            GameObject manualDialog = CreateModalBox(lobbyRoot.transform, "ManualIpDialog", "手动连接服务器", new Vector2(740f, 470f), chineseFont, cartoonFrame, out Transform manualBox);
            InputField manualIpInput = CreateCartoonInputField(manualBox, "IpInput", "输入局域网 IP（如 192.168.1.100）", chineseFont, roundedRect, 68f);
            InputField manualPortInput = CreateCartoonInputField(manualBox, "PortInput", "端口（默认 5000）", chineseFont, roundedRect, 68f);
            Text manualErrText = CreateText(manualBox, "ManualIpErrorText", "", chineseFont, 24, FontStyle.Bold, TomatoRedColor, TextAnchor.MiddleCenter);
            manualErrText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 34f);

            GameObject manualBtnRow = CreateHorizontalButtonRow(manualBox);
            Button manualCancelBtn = CreateCartoonButton(manualBtnRow.transform, "CancelButton", "取消", chineseFont, 28, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 72f);
            manualCancelBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(180f, 72f);
            Button manualConfirmBtn = CreateCartoonButton(manualBtnRow.transform, "ConfirmButton", "下一步", chineseFont, 28, cartoonFrame, BrightBlueColor, Color.white, 72f);
            manualConfirmBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(220f, 72f);
            manualDialog.SetActive(false);

            // 弹窗 2：输入昵称加入（含输入框下方红字重名提示）
            GameObject nickDialog = CreateModalBox(lobbyRoot.transform, "NicknameDialog", "输入玩家昵称", new Vector2(740f, 460f), chineseFont, cartoonFrame, out Transform nickBox);
            Text nickTargetServerText = CreateText(nickBox, "TargetServerText", "目标房间：局域网房间", chineseFont, 26, FontStyle.Normal, MutedBrownTextColor, TextAnchor.MiddleCenter);
            nickTargetServerText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 40f);

            InputField nickInput = CreateCartoonInputField(nickBox, "NicknameInput", "请输入你的昵称...", chineseFont, roundedRect, 74f);
            Text nickErrText = CreateText(nickBox, "NicknameErrorText", "", chineseFont, 26, FontStyle.Bold, TomatoRedColor, TextAnchor.MiddleCenter);
            nickErrText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 40f);

            GameObject nickBtnRow = CreateHorizontalButtonRow(nickBox);
            Button nickCancelBtn = CreateCartoonButton(nickBtnRow.transform, "CancelButton", "取消", chineseFont, 28, cartoonFrame, SoftNeutralColor, DarkBrownTextColor, 74f);
            nickCancelBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(180f, 74f);
            Button nickJoinBtn = CreateCartoonButton(nickBtnRow.transform, "JoinButton", "加入", chineseFont, 30, cartoonFrame, GrassGreenColor, Color.white, 74f);
            nickJoinBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(240f, 74f);
            nickDialog.SetActive(false);

            lobbyController.EditorBindReferences(
                serverScanner,
                networkClient,
                lobbyRoot,
                closeBtn,
                headerTitle,
                serverListView,
                scanStatusText,
                serverListContainer,
                refreshBtn,
                manualCornerBtn,
                manualDialog,
                manualIpInput,
                manualPortInput,
                manualErrText,
                manualConfirmBtn,
                manualCancelBtn,
                nickDialog,
                nickTargetServerText,
                nickInput,
                nickErrText,
                nickJoinBtn,
                nickCancelBtn,
                roomLobbyView,
                roomTitleText,
                roomStatusText,
                playerListContainer,
                readyToggleBtn,
                readyBtnText,
                startGameBtn,
                leaveRoomBtn,
                cartoonFrame,
                chineseFont);
        }

        private static void CreateHudToggleChip(
            Transform parent,
            string name,
            string label,
            Font font,
            Sprite frameSprite,
            out Button toggleBtn,
            out Text stateText)
        {
            GameObject chip = new GameObject(name, typeof(RectTransform), typeof(Image));
            chip.transform.SetParent(parent, false);
            Image chipBg = chip.GetComponent<Image>();
            chipBg.sprite = frameSprite;
            chipBg.type = Image.Type.Sliced;
            chipBg.pixelsPerUnitMultiplier = 1.4f;
            chipBg.color = CreamPanelColor;

            HorizontalLayoutGroup h = chip.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(20, 14, 10, 10);
            h.spacing = 12f;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = false;
            h.childControlHeight = false;

            Text title = CreateText(chip.transform, "Caption", label, font, 28, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            title.GetComponent<RectTransform>().sizeDelta = new Vector2(200f, 52f);

            toggleBtn = CreateCartoonButton(chip.transform, "ToggleBtn", "开启", font, 24, frameSprite, GrassGreenColor, Color.white, 52f);
            toggleBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(116f, 52f);
            stateText = toggleBtn.GetComponentInChildren<Text>();
        }

        private static void CreateCornerSelectorChip(
            Transform parent,
            Font font,
            Sprite frameSprite,
            out Button prevBtn,
            out Button nextBtn,
            out Text cornerLabel)
        {
            GameObject chip = new GameObject("HudCornerSelector", typeof(RectTransform), typeof(Image));
            chip.transform.SetParent(parent, false);
            Image chipBg = chip.GetComponent<Image>();
            chipBg.sprite = frameSprite;
            chipBg.type = Image.Type.Sliced;
            chipBg.pixelsPerUnitMultiplier = 1.4f;
            chipBg.color = CreamPanelColor;

            HorizontalLayoutGroup h = chip.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(14, 14, 10, 10);
            h.spacing = 8f;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = false;
            h.childControlHeight = false;

            Text caption = CreateText(chip.transform, "Caption", "位置", font, 26, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            caption.GetComponent<RectTransform>().sizeDelta = new Vector2(68f, 52f);

            prevBtn = CreateCartoonButton(chip.transform, "PrevCornerBtn", "◀", font, 22, frameSprite, BrightYellowColor, DarkBrownTextColor, 48f);
            prevBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(54f, 48f);

            cornerLabel = CreateText(chip.transform, "CornerValue", "右上角", font, 26, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleCenter);
            cornerLabel.GetComponent<RectTransform>().sizeDelta = new Vector2(110f, 48f);

            nextBtn = CreateCartoonButton(chip.transform, "NextCornerBtn", "▶", font, 22, frameSprite, BrightYellowColor, DarkBrownTextColor, 48f);
            nextBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(54f, 48f);
        }

        private static Transform CreateScrollList(Transform parent, string name, Vector2 offsetMin, Vector2 offsetMax)
        {
            GameObject scrollObj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Mask), typeof(ScrollRect));
            scrollObj.transform.SetParent(parent, false);
            RectTransform scrollRt = scrollObj.GetComponent<RectTransform>();
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = offsetMin;
            scrollRt.offsetMax = offsetMax;

            Image maskImg = scrollObj.GetComponent<Image>();
            maskImg.color = new Color(0.88f, 0.82f, 0.70f, 0.45f);
            scrollObj.GetComponent<Mask>().showMaskGraphic = true;

            GameObject contentObj = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentObj.transform.SetParent(scrollObj.transform, false);
            RectTransform contentRt = contentObj.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.sizeDelta = new Vector2(0f, 0f);

            VerticalLayoutGroup v = contentObj.GetComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(16, 16, 16, 16);
            v.spacing = 14f;
            v.childAlignment = TextAnchor.UpperCenter;
            v.childControlWidth = true;
            v.childControlHeight = false;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;

            ContentSizeFitter csf = contentObj.GetComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect sr = scrollObj.GetComponent<ScrollRect>();
            sr.content = contentRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Elastic;

            return contentObj.transform;
        }

        private static GameObject CreateModalBox(
            Transform parent,
            string name,
            string title,
            Vector2 size,
            Font font,
            Sprite frameSprite,
            out Transform boxTransform)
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
            boxRt.sizeDelta = size;

            Image boxImg = box.GetComponent<Image>();
            boxImg.sprite = frameSprite;
            boxImg.type = Image.Type.Sliced;
            boxImg.pixelsPerUnitMultiplier = 1.2f;
            boxImg.color = CreamPanelColor;
            ConfigureShadow(box.GetComponent<Shadow>(), new Vector2(8f, -8f));

            VerticalLayoutGroup v = box.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(48, 48, 36, 32);
            v.spacing = 18f;
            v.childAlignment = TextAnchor.UpperCenter;
            v.childControlWidth = true;
            v.childControlHeight = false;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;

            Text titleTxt = CreateText(box.transform, "Title", title, font, 40, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleCenter);
            titleTxt.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 54f);

            boxTransform = box.transform;
            return overlay;
        }

        private static InputField CreateCartoonInputField(
            Transform parent,
            string name,
            string placeholder,
            Font font,
            Sprite bgSprite,
            float height)
        {
            GameObject inputObj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(InputField));
            inputObj.transform.SetParent(parent, false);
            inputObj.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, height);

            Image bg = inputObj.GetComponent<Image>();
            bg.sprite = bgSprite;
            bg.type = Image.Type.Sliced;
            bg.pixelsPerUnitMultiplier = 1.6f;
            bg.color = Color.white;

            Text phText = CreateText(inputObj.transform, "Placeholder", placeholder, font, 28, FontStyle.Italic, new Color(0.6f, 0.56f, 0.50f, 1f), TextAnchor.MiddleLeft);
            RectTransform phRt = phText.GetComponent<RectTransform>();
            phRt.anchorMin = Vector2.zero;
            phRt.anchorMax = Vector2.one;
            phRt.offsetMin = new Vector2(24f, 6f);
            phRt.offsetMax = new Vector2(-24f, -6f);

            Text textComp = CreateText(inputObj.transform, "Text", "", font, 30, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            textComp.supportRichText = false;
            RectTransform txtRt = textComp.GetComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = new Vector2(24f, 6f);
            txtRt.offsetMax = new Vector2(-24f, -6f);

            InputField field = inputObj.GetComponent<InputField>();
            field.textComponent = textComp;
            field.placeholder = phText;
            field.targetGraphic = bg;
            return field;
        }

        private static GameObject CreateHorizontalButtonRow(Transform parent)
        {
            GameObject btnRow = new GameObject("ButtonRow", typeof(RectTransform));
            btnRow.transform.SetParent(parent, false);
            btnRow.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 78f);

            HorizontalLayoutGroup h = btnRow.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 24f;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = false;
            h.childControlHeight = false;
            return btnRow;
        }

        private static void EnsureNetworkManagers(out LanNetworkClient client, out LanServerScanner scanner)
        {
            client = Object.FindAnyObjectByType<LanNetworkClient>();
            if (client == null)
            {
                GameObject netObj = new GameObject("网络管理器");
                client = netObj.AddComponent<LanNetworkClient>();
            }

            scanner = Object.FindAnyObjectByType<LanServerScanner>();
            if (scanner == null)
            {
                GameObject scanObj = new GameObject("局域网扫描器");
                scanner = scanObj.AddComponent<LanServerScanner>();
            }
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
            GameObject esObj = existing != null ? existing.gameObject : new GameObject("EventSystem", typeof(EventSystem));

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

            if (sysObj.GetComponent<CameraPerspectiveController>() == null)
            {
                sysObj.AddComponent<CameraPerspectiveController>();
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
            row.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 78f);

            HorizontalLayoutGroup h = row.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 24f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = false;
            h.childControlHeight = false;

            Text caption = CreateText(row.transform, "Caption", labelText, font, 32, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleLeft);
            caption.GetComponent<RectTransform>().sizeDelta = new Vector2(340f, 68f);

            GameObject sliderObj = new GameObject("Slider", typeof(RectTransform), typeof(Slider));
            sliderObj.transform.SetParent(row.transform, false);
            sliderObj.GetComponent<RectTransform>().sizeDelta = new Vector2(820f, 52f);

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

            valueText = CreateText(row.transform, "ValueText", "0.0", font, 32, FontStyle.Bold, DarkBrownTextColor, TextAnchor.MiddleRight);
            valueText.GetComponent<RectTransform>().sizeDelta = new Vector2(150f, 68f);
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

            GameObject btnRow = CreateHorizontalButtonRow(box.transform);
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
