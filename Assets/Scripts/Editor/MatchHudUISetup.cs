using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using DontBoomMe.Network;
using DontBoomMe.UI;

namespace DontBoomMe.EditorTools
{
    /// <summary>
    /// 编辑器一键搭建脚本：创建可复用的「玩家头像项」预制体，
    /// 并在当前场景的 GameUICanvas 中搭建 UNO 风格「顶部玩家栏」与炸弹猫风格「底部引线计时器」。
    /// 严禁破坏已有 UI，仅增量挂载于主 HUD 层级。
    /// </summary>
    public static class MatchHudUISetup
    {
        private const string PrefabDirectory = "Assets/Prefabs/UI";
        private const string AvatarItemPrefabPath = "Assets/Prefabs/UI/玩家头像项.prefab";
        private const string RoundedRectPath = "Assets/Art/UI/UI_RoundedRect.png";
        private const string CartoonFramePath = "Assets/Art/UI/UI_CartoonFrame.png";
        private const string CircleHandlePath = "Assets/Art/UI/UI_CircleHandle.png";
        private const string FontAssetPath = "Assets/Art/Fonts/SimHei.ttf";

        private static readonly Color OutlineColor = new Color(0.16f, 0.11f, 0.08f, 0.96f);
        private static readonly Color CreamColor = new Color(0.99f, 0.96f, 0.88f, 1f);
        private static readonly Color DarkInkColor = new Color(0.20f, 0.14f, 0.10f, 1f);
        private static readonly Color FuseTrackColor = new Color(0.20f, 0.15f, 0.12f, 0.92f);
        private static readonly Color FuseNormalColor = new Color(0.95f, 0.72f, 0.34f, 1f);
        private static readonly Color HandBadgeColor = new Color(0.96f, 0.50f, 0.18f, 1f);

        [MenuItem("DontBoomMe/搭建顶部玩家栏与底部引线计时器 UI")]
        public static void BuildMatchHudUI()
        {
            Sprite roundedRect = AssetDatabase.LoadAssetAtPath<Sprite>(RoundedRectPath);
            Sprite cartoonFrame = AssetDatabase.LoadAssetAtPath<Sprite>(CartoonFramePath);
            Sprite circleHandle = AssetDatabase.LoadAssetAtPath<Sprite>(CircleHandlePath);
            Font chineseFont = AssetDatabase.LoadAssetAtPath<Font>(FontAssetPath);

            EnsureFolder("Assets", "Prefabs");
            EnsureFolder("Assets/Prefabs", "UI");

            PlayerAvatarItemView avatarPrefab = BuildOrUpdateAvatarItemPrefab(roundedRect, cartoonFrame, circleHandle, chineseFont);

            GameObject canvasObj = GameObject.Find("GameUICanvas");
            if (canvasObj == null)
            {
                Debug.LogError("[MatchHudUISetup] 未在当前场景中找到 GameUICanvas，请先运行暂停菜单 UI 搭建或打开 CardHandTest 场景。");
                return;
            }

            LanNetworkClient networkClient = Object.FindAnyObjectByType<LanNetworkClient>();

            BuildTopPlayerBar(canvasObj.transform, networkClient, avatarPrefab);
            BuildBottomFuseTimer(canvasObj.transform, networkClient, roundedRect, cartoonFrame, circleHandle, chineseFont);

            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();
            Debug.Log("[MatchHudUISetup] 已成功生成 玩家头像项.prefab，并搭建 顶部玩家栏 与 底部引线计时器。");
        }

        private static PlayerAvatarItemView BuildOrUpdateAvatarItemPrefab(
            Sprite roundedRect,
            Sprite cartoonFrame,
            Sprite circleHandle,
            Font chineseFont)
        {
            GameObject rootObj = new GameObject(
                "玩家头像项",
                typeof(RectTransform),
                typeof(CanvasGroup),
                typeof(LayoutElement),
                typeof(PlayerAvatarItemView));

            RectTransform rootRt = rootObj.GetComponent<RectTransform>();
            rootRt.sizeDelta = new Vector2(144f, 162f);

            CanvasGroup canvasGroup = rootObj.GetComponent<CanvasGroup>();
            LayoutElement layoutElement = rootObj.GetComponent<LayoutElement>();
            layoutElement.preferredWidth = 144f;
            layoutElement.preferredHeight = 162f;
            layoutElement.minWidth = 132f;
            layoutElement.minHeight = 156f;

            // 1. 当前回合发光外框（置于头像外框背后）
            GameObject glowObj = new GameObject("回合发光框", typeof(RectTransform), typeof(Image));
            glowObj.transform.SetParent(rootObj.transform, false);
            RectTransform glowRt = glowObj.GetComponent<RectTransform>();
            glowRt.anchorMin = new Vector2(0.5f, 1f);
            glowRt.anchorMax = new Vector2(0.5f, 1f);
            glowRt.pivot = new Vector2(0.5f, 1f);
            glowRt.anchoredPosition = new Vector2(0f, -2f);
            glowRt.sizeDelta = new Vector2(118f, 118f);
            Image glowImg = glowObj.GetComponent<Image>();
            glowImg.sprite = roundedRect;
            glowImg.type = roundedRect != null ? Image.Type.Sliced : Image.Type.Simple;
            glowImg.color = new Color(1.00f, 0.86f, 0.22f, 0.92f);
            glowImg.raycastTarget = false;
            glowObj.SetActive(false);

            // 2. 方形圆角头像外框
            GameObject frameObj = new GameObject("头像外框", typeof(RectTransform), typeof(Image), typeof(Shadow));
            frameObj.transform.SetParent(rootObj.transform, false);
            RectTransform frameRt = frameObj.GetComponent<RectTransform>();
            frameRt.anchorMin = new Vector2(0.5f, 1f);
            frameRt.anchorMax = new Vector2(0.5f, 1f);
            frameRt.pivot = new Vector2(0.5f, 1f);
            frameRt.anchoredPosition = new Vector2(0f, -9f);
            frameRt.sizeDelta = new Vector2(104f, 104f);
            Image frameImg = frameObj.GetComponent<Image>();
            frameImg.sprite = cartoonFrame != null ? cartoonFrame : roundedRect;
            frameImg.type = frameImg.sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            frameImg.color = new Color(0.24f, 0.16f, 0.10f, 1f);
            frameImg.raycastTarget = false;
            Shadow frameShadow = frameObj.GetComponent<Shadow>();
            frameShadow.effectColor = new Color(0f, 0f, 0f, 0.35f);
            frameShadow.effectDistance = new Vector2(0f, -4f);

            // 3. 头像彩色底图
            GameObject bgObj = new GameObject("头像底色", typeof(RectTransform), typeof(Image));
            bgObj.transform.SetParent(frameObj.transform, false);
            RectTransform bgRt = bgObj.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = new Vector2(8f, 8f);
            bgRt.offsetMax = new Vector2(-8f, -8f);
            Image bgImg = bgObj.GetComponent<Image>();
            bgImg.sprite = roundedRect;
            bgImg.type = roundedRect != null ? Image.Type.Sliced : Image.Type.Simple;
            bgImg.color = new Color(0.24f, 0.64f, 0.96f, 1f);
            bgImg.raycastTarget = false;

            // 4. 可选自定义头像贴图
            GameObject portraitObj = new GameObject("头像贴图", typeof(RectTransform), typeof(Image));
            portraitObj.transform.SetParent(bgObj.transform, false);
            RectTransform portraitRt = portraitObj.GetComponent<RectTransform>();
            portraitRt.anchorMin = Vector2.zero;
            portraitRt.anchorMax = Vector2.one;
            portraitRt.offsetMin = new Vector2(3f, 3f);
            portraitRt.offsetMax = new Vector2(-3f, -3f);
            Image portraitImg = portraitObj.GetComponent<Image>();
            portraitImg.preserveAspect = true;
            portraitImg.raycastTarget = false;
            portraitObj.SetActive(false);

            // 5. 默认昵称首字
            Text initialText = CreateStyledText(
                bgObj.transform,
                "昵称首字",
                "A",
                chineseFont,
                44,
                Color.white,
                TextAnchor.MiddleCenter,
                addOutline: true);
            StretchFull(initialText.rectTransform);

            // 6. 状态遮罩（已淘汰 / 断线 / 观战）
            GameObject overlayObj = new GameObject("状态遮罩", typeof(RectTransform), typeof(Image));
            overlayObj.transform.SetParent(bgObj.transform, false);
            StretchFull(overlayObj.GetComponent<RectTransform>());
            Image overlayImg = overlayObj.GetComponent<Image>();
            overlayImg.sprite = roundedRect;
            overlayImg.type = roundedRect != null ? Image.Type.Sliced : Image.Type.Simple;
            overlayImg.color = new Color(0.08f, 0.08f, 0.10f, 0.68f);
            overlayImg.raycastTarget = false;
            Text overlayText = CreateStyledText(
                overlayObj.transform,
                "状态文本",
                "已淘汰",
                chineseFont,
                22,
                Color.white,
                TextAnchor.MiddleCenter,
                addOutline: true);
            StretchFull(overlayText.rectTransform);
            overlayObj.SetActive(false);

            // 7. 剩余手牌数角标（头像右上角）
            GameObject badgeObj = new GameObject("手牌角标", typeof(RectTransform), typeof(Image), typeof(Outline));
            badgeObj.transform.SetParent(frameObj.transform, false);
            RectTransform badgeRt = badgeObj.GetComponent<RectTransform>();
            badgeRt.anchorMin = new Vector2(1f, 1f);
            badgeRt.anchorMax = new Vector2(1f, 1f);
            badgeRt.pivot = new Vector2(0.5f, 0.5f);
            badgeRt.anchoredPosition = new Vector2(-4f, -4f);
            badgeRt.sizeDelta = new Vector2(38f, 38f);
            Image badgeImg = badgeObj.GetComponent<Image>();
            badgeImg.sprite = circleHandle != null ? circleHandle : roundedRect;
            badgeImg.color = HandBadgeColor;
            badgeImg.raycastTarget = false;
            Outline badgeOutline = badgeObj.GetComponent<Outline>();
            badgeOutline.effectColor = OutlineColor;
            badgeOutline.effectDistance = new Vector2(2f, -2f);

            Text handCountText = CreateStyledText(
                badgeObj.transform,
                "手牌数量文本",
                "5",
                chineseFont,
                22,
                Color.white,
                TextAnchor.MiddleCenter,
                addOutline: true);
            StretchFull(handCountText.rectTransform);

            // 8. 头像正下方圆角名字条（UNO 样式）
            GameObject pillObj = new GameObject("名字条", typeof(RectTransform), typeof(Image), typeof(Shadow));
            pillObj.transform.SetParent(rootObj.transform, false);
            RectTransform pillRt = pillObj.GetComponent<RectTransform>();
            pillRt.anchorMin = new Vector2(0.5f, 0f);
            pillRt.anchorMax = new Vector2(0.5f, 0f);
            pillRt.pivot = new Vector2(0.5f, 0f);
            pillRt.anchoredPosition = new Vector2(0f, 4f);
            pillRt.sizeDelta = new Vector2(140f, 38f);
            Image pillImg = pillObj.GetComponent<Image>();
            pillImg.sprite = cartoonFrame != null ? cartoonFrame : roundedRect;
            pillImg.type = pillImg.sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            pillImg.color = CreamColor;
            pillImg.raycastTarget = false;
            Shadow pillShadow = pillObj.GetComponent<Shadow>();
            pillShadow.effectColor = new Color(0f, 0f, 0f, 0.3f);
            pillShadow.effectDistance = new Vector2(0f, -3f);

            Text nameText = CreateStyledText(
                pillObj.transform,
                "玩家昵称文本",
                "玩家",
                chineseFont,
                20,
                DarkInkColor,
                TextAnchor.MiddleCenter,
                addOutline: false);
            RectTransform nameRt = nameText.rectTransform;
            nameRt.anchorMin = Vector2.zero;
            nameRt.anchorMax = Vector2.one;
            nameRt.offsetMin = new Vector2(8f, 2f);
            nameRt.offsetMax = new Vector2(-8f, -2f);
            nameText.resizeTextForBestFit = true;
            nameText.resizeTextMinSize = 14;
            nameText.resizeTextMaxSize = 20;

            // 9. 左上角「我」小角标
            GameObject selfTagObj = new GameObject("自己标识", typeof(RectTransform), typeof(Image));
            selfTagObj.transform.SetParent(frameObj.transform, false);
            RectTransform selfTagRt = selfTagObj.GetComponent<RectTransform>();
            selfTagRt.anchorMin = new Vector2(0f, 1f);
            selfTagRt.anchorMax = new Vector2(0f, 1f);
            selfTagRt.pivot = new Vector2(0.5f, 0.5f);
            selfTagRt.anchoredPosition = new Vector2(6f, -6f);
            selfTagRt.sizeDelta = new Vector2(30f, 30f);
            Image selfTagImg = selfTagObj.GetComponent<Image>();
            selfTagImg.sprite = circleHandle != null ? circleHandle : roundedRect;
            selfTagImg.color = new Color(0.18f, 0.62f, 0.95f, 1f);
            selfTagImg.raycastTarget = false;
            Text selfTagText = CreateStyledText(
                selfTagObj.transform,
                "自己标识文本",
                "我",
                chineseFont,
                16,
                Color.white,
                TextAnchor.MiddleCenter,
                addOutline: true);
            StretchFull(selfTagText.rectTransform);
            selfTagObj.SetActive(false);

            PlayerAvatarItemView view = rootObj.GetComponent<PlayerAvatarItemView>();
            view.EditorBindReferences(
                rootRt,
                glowImg,
                frameImg,
                bgImg,
                portraitImg,
                initialText,
                pillImg,
                nameText,
                selfTagObj,
                badgeImg,
                handCountText,
                overlayObj,
                overlayText,
                canvasGroup);

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(rootObj, AvatarItemPrefabPath);
            Object.DestroyImmediate(rootObj);
            return savedPrefab.GetComponent<PlayerAvatarItemView>();
        }

        private static void BuildTopPlayerBar(
            Transform canvasTransform,
            LanNetworkClient networkClient,
            PlayerAvatarItemView avatarPrefab)
        {
            Transform existing = canvasTransform.Find("顶部玩家栏");
            if (existing != null)
            {
                Object.DestroyImmediate(existing.gameObject);
            }

            GameObject barObj = new GameObject(
                "顶部玩家栏",
                typeof(RectTransform),
                typeof(HorizontalLayoutGroup),
                typeof(TopPlayerBarController));
            barObj.transform.SetParent(canvasTransform, false);
            // 放在 HUD 之后、暂停/设置弹窗之前，避免遮挡全屏菜单
            barObj.transform.SetSiblingIndex(Mathf.Min(1, canvasTransform.childCount - 1));

            RectTransform barRt = barObj.GetComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0.5f, 1f);
            barRt.anchorMax = new Vector2(0.5f, 1f);
            barRt.pivot = new Vector2(0.5f, 1f);
            barRt.anchoredPosition = new Vector2(0f, -18f);
            barRt.sizeDelta = new Vector2(960f, 172f);

            HorizontalLayoutGroup hlg = barObj.GetComponent<HorizontalLayoutGroup>();
            hlg.childAlignment = TextAnchor.UpperCenter;
            hlg.spacing = 24f;
            hlg.padding = new RectOffset(12, 12, 6, 4);
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            TopPlayerBarController controller = barObj.GetComponent<TopPlayerBarController>();
            controller.EditorBindReferences(networkClient, barObj, barObj.transform, avatarPrefab);
        }

        private static void BuildBottomFuseTimer(
            Transform canvasTransform,
            LanNetworkClient networkClient,
            Sprite roundedRect,
            Sprite cartoonFrame,
            Sprite circleHandle,
            Font chineseFont)
        {
            Transform existing = canvasTransform.Find("底部引线计时器");
            if (existing != null)
            {
                Object.DestroyImmediate(existing.gameObject);
            }

            GameObject timerObj = new GameObject(
                "底部引线计时器",
                typeof(RectTransform),
                typeof(FuseTimerController));
            timerObj.transform.SetParent(canvasTransform, false);
            timerObj.transform.SetSiblingIndex(Mathf.Min(2, canvasTransform.childCount - 1));

            RectTransform timerRt = timerObj.GetComponent<RectTransform>();
            timerRt.anchorMin = new Vector2(0.5f, 0f);
            timerRt.anchorMax = new Vector2(0.5f, 0f);
            timerRt.pivot = new Vector2(0.5f, 0.5f);
            timerRt.anchoredPosition = new Vector2(0f, 295f);
            timerRt.sizeDelta = new Vector2(680f, 74f);

            // 1. 顶部回合提示行
            GameObject headerObj = new GameObject("回合提示行", typeof(RectTransform));
            headerObj.transform.SetParent(timerObj.transform, false);
            RectTransform headerRt = headerObj.GetComponent<RectTransform>();
            headerRt.anchorMin = new Vector2(0f, 1f);
            headerRt.anchorMax = new Vector2(1f, 1f);
            headerRt.pivot = new Vector2(0.5f, 1f);
            headerRt.anchoredPosition = new Vector2(0f, 0f);
            headerRt.sizeDelta = new Vector2(-32f, 32f);

            Text promptText = CreateStyledText(
                headerObj.transform,
                "回合提示文本",
                "你的回合",
                chineseFont,
                24,
                CreamColor,
                TextAnchor.MiddleLeft,
                addOutline: true);
            RectTransform promptRt = promptText.rectTransform;
            promptRt.anchorMin = new Vector2(0f, 0f);
            promptRt.anchorMax = new Vector2(0.75f, 1f);
            promptRt.offsetMin = Vector2.zero;
            promptRt.offsetMax = Vector2.zero;

            Text secondsText = CreateStyledText(
                headerObj.transform,
                "剩余秒数文本",
                "30s",
                chineseFont,
                26,
                Color.white,
                TextAnchor.MiddleRight,
                addOutline: true);
            RectTransform secondsRt = secondsText.rectTransform;
            secondsRt.anchorMin = new Vector2(0.75f, 0f);
            secondsRt.anchorMax = new Vector2(1f, 1f);
            secondsRt.offsetMin = Vector2.zero;
            secondsRt.offsetMax = Vector2.zero;

            // 2. 引线底槽
            GameObject trackObj = new GameObject("引线底槽", typeof(RectTransform), typeof(Image), typeof(Shadow));
            trackObj.transform.SetParent(timerObj.transform, false);
            RectTransform trackRt = trackObj.GetComponent<RectTransform>();
            trackRt.anchorMin = new Vector2(0.5f, 0f);
            trackRt.anchorMax = new Vector2(0.5f, 0f);
            trackRt.pivot = new Vector2(0.5f, 0f);
            trackRt.anchoredPosition = new Vector2(0f, 8f);
            trackRt.sizeDelta = new Vector2(648f, 26f);
            Image trackImg = trackObj.GetComponent<Image>();
            trackImg.sprite = cartoonFrame != null ? cartoonFrame : roundedRect;
            trackImg.type = trackImg.sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            trackImg.color = FuseTrackColor;
            trackImg.raycastTarget = false;
            Shadow trackShadow = trackObj.GetComponent<Shadow>();
            trackShadow.effectColor = new Color(0f, 0f, 0f, 0.38f);
            trackShadow.effectDistance = new Vector2(0f, -3f);

            // 3. 引线燃烧进度条（Image Filled / Horizontal / Left，从右向左燃烧缩短）
            GameObject fillObj = new GameObject("引线进度条", typeof(RectTransform), typeof(Image));
            fillObj.transform.SetParent(trackObj.transform, false);
            RectTransform fillRt = fillObj.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = new Vector2(6f, 5f);
            fillRt.offsetMax = new Vector2(-6f, -5f);
            Image fillImg = fillObj.GetComponent<Image>();
            fillImg.sprite = roundedRect;
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImg.fillAmount = 1f;
            fillImg.color = FuseNormalColor;
            fillImg.raycastTarget = false;

            // 4. 燃烧末端火花特效（双层发光圆形叠加）
            GameObject sparkObj = new GameObject("引线火花", typeof(RectTransform));
            sparkObj.transform.SetParent(fillObj.transform, false);
            RectTransform sparkRt = sparkObj.GetComponent<RectTransform>();
            sparkRt.anchorMin = new Vector2(0.5f, 0.5f);
            sparkRt.anchorMax = new Vector2(0.5f, 0.5f);
            sparkRt.pivot = new Vector2(0.5f, 0.5f);
            sparkRt.sizeDelta = new Vector2(44f, 44f);
            sparkRt.anchoredPosition = Vector2.zero;

            GameObject outerGlowObj = new GameObject("火花外光晕", typeof(RectTransform), typeof(Image));
            outerGlowObj.transform.SetParent(sparkObj.transform, false);
            StretchFull(outerGlowObj.GetComponent<RectTransform>());
            Image outerGlowImg = outerGlowObj.GetComponent<Image>();
            outerGlowImg.sprite = circleHandle != null ? circleHandle : roundedRect;
            outerGlowImg.color = new Color(1.00f, 0.68f, 0.16f, 0.92f);
            outerGlowImg.raycastTarget = false;

            GameObject coreObj = new GameObject("火花核心", typeof(RectTransform), typeof(Image));
            coreObj.transform.SetParent(sparkObj.transform, false);
            RectTransform coreRt = coreObj.GetComponent<RectTransform>();
            coreRt.anchorMin = new Vector2(0.5f, 0.5f);
            coreRt.anchorMax = new Vector2(0.5f, 0.5f);
            coreRt.pivot = new Vector2(0.5f, 0.5f);
            coreRt.sizeDelta = new Vector2(20f, 20f);
            Image coreImg = coreObj.GetComponent<Image>();
            coreImg.sprite = circleHandle != null ? circleHandle : roundedRect;
            coreImg.color = new Color(1.00f, 0.98f, 0.80f, 1f);
            coreImg.raycastTarget = false;

            FuseTimerController controller = timerObj.GetComponent<FuseTimerController>();
            controller.EditorBindReferences(
                networkClient,
                timerObj,
                trackImg,
                fillImg,
                fillRt,
                sparkRt,
                outerGlowImg,
                coreImg,
                promptText,
                secondsText);
        }

        private static Text CreateStyledText(
            Transform parent,
            string name,
            string content,
            Font font,
            int fontSize,
            Color color,
            TextAnchor alignment,
            bool addOutline)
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

            if (addOutline)
            {
                Outline outline = textObj.AddComponent<Outline>();
                outline.effectColor = OutlineColor;
                outline.effectDistance = new Vector2(2f, -2f);
            }

            return txt;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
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
