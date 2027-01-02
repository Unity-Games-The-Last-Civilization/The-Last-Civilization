using System.Collections.Generic;
using SDGAdventure.SharedPlayer;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Self-contained visual HUD controller for Level01.
/// Transforms the legacy raw-text HUD into a clean, high-DPI tactical interface:
/// - Top-center frosted keybind pill tightly wrapping existing 'tips' TMP_Text
/// - Top-left 10-cell visual progress bar + Area 1 trilateration minimap + 3 color-coded scan chips
/// - Bottom-right radial 360 scanner cooldown ring + contextual action badge
/// - Temporarily hides the top-left shared player profile/health panel while playing Level01 and restores it on unload
/// Preserves the exact 3 scene TMP_Text components and their Noto CJK font for full test compatibility.
/// </summary>
public sealed class Level01HudController : MonoBehaviour
{
    private const string SharedPlayerHudCanvasName = "SDG Shared Level HUD Canvas";

    private static readonly Color PanelBgColor = new Color(0.043f, 0.086f, 0.133f, 0.86f);
    private static readonly Color PanelBorderColor = new Color(0.22f, 0.82f, 1.00f, 0.45f);
    private static readonly Color AccentCyan = new Color(0.22f, 0.91f, 1.00f, 1.0f);
    private static readonly Color AccentEmerald = new Color(0.24f, 0.95f, 0.66f, 1.0f);
    private static readonly Color AccentGold = new Color(1.00f, 0.78f, 0.24f, 1.0f);
    private static readonly Color MutedSlate = new Color(0.14f, 0.24f, 0.33f, 0.78f);
    private static readonly Color SoftTextColor = new Color(0.90f, 0.97f, 1.00f, 0.98f);

    private TreasureDetector detector;
    private scanball scanner;
    private DoorInteraction doorInteraction;
    private Transform playerTransform;

    private Level01UiSpriteFactory sprites;
    private Canvas hudCanvas;
    private CanvasGroup hudRootGroup;
    private Level01Minimap minimap;
    private Level01TriangulationTutorial tutorial;

    // Tutorial open prompt pill positioned directly below the 3 scan distance chips under the minimap
    private RectTransform tutorialPromptRect;
    private Image tutorialPromptBorder;
    private float tutorialPromptBelowChipsY;
    private float tutorialPromptCollapsedY;

    // Shared top-left player health/profile canvas hidden strictly while Level01 is active
    private Canvas hiddenSharedPlayerHudCanvas;

    // Top-center polished keybind pill backdrop (wraps existing 'tips' TMP_Text)
    private TextMeshProUGUI tipsTmp;
    private RectTransform tipsBackdropRect;

    // Top-left progress card
    private Image progressIcon;
    private Text progressHeaderText;
    private Text progressCountText;
    private readonly List<Image> progressSegments = new List<Image>(9);
    private Image progressCardBorder;

    // Center-lower interactive button prompt ([ F ] 合成電池 / [ F ] 塞入電池)
    private GameObject centerPromptRoot;
    private RectTransform centerPromptRect;
    private Image centerPromptBorder;
    private Image centerPromptKeyBg;
    private Text centerPromptKeyText;
    private Text centerPromptActionText;
    private Image centerPromptIcon;

    // Top-right 3 color-coded scan chips (hidden along with minimap after battery insertion)
    private readonly Image[] chipBgs = new Image[3];
    private readonly Image[] chipBorders = new Image[3];
    private readonly Image[] chipDots = new Image[3];
    private readonly Text[] chipValues = new Text[3];

    // Bottom-right radial scanner cooldown gauge
    private Image radialFillRing;
    private Image radialOuterGlow;
    private Image sonarIconImage;
    private Text scannerKeyBadgeText;
    private TextMeshProUGUI cooldownTmp;

    // Contextual action pill (reuses detector.distanceText TMP_Text cleanly)
    private GameObject actionPillRoot;
    private Image actionPillBg;
    private Image actionPillBorder;
    private Image actionPillDot;
    private TextMeshProUGUI actionTmp;

    private Font uiFont;
    private int lastSyncedCollected = -1;

    // Performance caches to avoid per-frame GameObject.Find, TMP GetPreferredValues, and Canvas batch rebuilds
    private float nextSharedHudSearchTime;
    private string lastTipsText;
    private int lastTipsScreenWidth = -1;
    private string lastScanBindText;
    private string lastCooldownText;
    private int lastScannerVisualState = -1;
    private int lastCooldownTenths = -1;
    private float lastRadialFillAmount = -1f;
    private string lastActionMessage;
    private Color lastActionAccent;
    private float lastActionWidth = -1f;
    private string lastCenterKeyText;
    private string lastCenterActionText;
    private float lastCenterWidth = -1f;
    private float nextAmbientPulseTime;
    private int lastProgressPulseState = -1;
    private int lastPulsedSegmentIdx = -1;

    public static Level01HudController EnsureInstalled(TreasureDetector treasureDetector, scanball scanBall)
    {
        if (treasureDetector == null) return null;

        Scene scene = treasureDetector.gameObject.scene;
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            Level01HudController existing = roots[i].GetComponentInChildren<Level01HudController>(true);
            if (existing != null) return existing;
        }

        GameObject host = new GameObject("Level01_VisualHUD");
        SceneManager.MoveGameObjectToScene(host, scene);
        Level01HudController controller = host.AddComponent<Level01HudController>();
        controller.Setup(treasureDetector, scanBall);
        return controller;
    }

    private void Setup(TreasureDetector treasureDetector, scanball scanBall)
    {
        detector = treasureDetector;
        scanner = scanBall != null ? scanBall : treasureDetector.GetComponent<scanball>();
        doorInteraction = FindDoorInScene(gameObject.scene);
        playerTransform = FindPlayerTransform(treasureDetector);

        uiFont = PlayerGuiFont.Load();
        sprites = new Level01UiSpriteFactory();

        HideSharedTopLeftHealthHud();
        BuildHudCanvas();
        StyleExistingTipsBar();
        BuildTopLeftRadarSuite();
        BuildBottomRightScannerWidget();
        BuildCenterConsolePromptButton();

        tutorial = gameObject.AddComponent<Level01TriangulationTutorial>();
        tutorial.Initialize(detector, doorInteraction, sprites, uiFont);

        if (detector != null)
        {
            detector.ManagedByVisualHud = true;
            detector.ProgressChanged += RefreshProgress;
            detector.ScanRecordsChanged += RefreshScanChips;
        }
        if (scanner != null)
        {
            scanner.ManagedByVisualHud = true;
        }
        if (doorInteraction != null)
        {
            doorInteraction.BatteryCrafted += RefreshProgress;
            doorInteraction.BatteryInserted += RefreshProgress;
        }

        RefreshProgress();
        RefreshScanChips();
    }

    private void HideSharedTopLeftHealthHud()
    {
        if (hiddenSharedPlayerHudCanvas == null)
        {
            if (Time.unscaledTime < nextSharedHudSearchTime) return;
            nextSharedHudSearchTime = Time.unscaledTime + 1.0f;

            GameObject sharedHudObj = GameObject.Find(SharedPlayerHudCanvasName);
            if (sharedHudObj != null)
            {
                hiddenSharedPlayerHudCanvas = sharedHudObj.GetComponent<Canvas>();
            }
        }

        if (hiddenSharedPlayerHudCanvas != null && hiddenSharedPlayerHudCanvas.enabled)
        {
            hiddenSharedPlayerHudCanvas.enabled = false;
        }
    }

    private void RestoreSharedTopLeftHealthHud()
    {
        if (hiddenSharedPlayerHudCanvas != null)
        {
            hiddenSharedPlayerHudCanvas.enabled = true;
            hiddenSharedPlayerHudCanvas = null;
        }
    }

    private static DoorInteraction FindDoorInScene(Scene scene)
    {
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            DoorInteraction door = roots[i].GetComponentInChildren<DoorInteraction>(true);
            if (door != null) return door;
        }
        return null;
    }

    private static Transform FindPlayerTransform(TreasureDetector detector)
    {
        SharedFirstPersonController fpc = detector.GetComponentInParent<SharedFirstPersonController>();
        if (fpc != null) return fpc.transform;
        return detector.transform;
    }

    private void BuildHudCanvas()
    {
        GameObject canvasGo = new GameObject("Level01_VisualHUD_Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
        canvasGo.transform.SetParent(transform, false);

        hudCanvas = canvasGo.GetComponent<Canvas>();
        hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        hudCanvas.sortingOrder = 120;

        CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        hudRootGroup = canvasGo.GetComponent<CanvasGroup>();
        hudRootGroup.interactable = false;
        hudRootGroup.blocksRaycasts = false;
    }

    private void StyleExistingTipsBar()
    {
        GameObject[] roots = gameObject.scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            TextMeshProUGUI[] tmps = roots[i].GetComponentsInChildren<TextMeshProUGUI>(true);
            for (int j = 0; j < tmps.Length; j++)
            {
                if (tmps[j].gameObject.name == "tips")
                {
                    tipsTmp = tmps[j];
                    break;
                }
            }
            if (tipsTmp != null) break;
        }

        if (tipsTmp == null) return;

        // Preserve exact anchor (0.5, 1) and negative anchoredPosition.y required by Level01FlowTests & Level01FontTests.
        RectTransform tipsRect = tipsTmp.rectTransform;
        tipsRect.anchorMin = new Vector2(0.5f, 1f);
        tipsRect.anchorMax = new Vector2(0.5f, 1f);
        tipsRect.pivot = new Vector2(0.5f, 1f);
        tipsRect.anchoredPosition = new Vector2(0f, -14f);

        // Disable TMP AutoSizing (which previously caused oversized preferredWidth) and keep font/material untouched.
        tipsTmp.enableAutoSizing = false;
        tipsTmp.fontSize = 22f;
        tipsTmp.alignment = TextAlignmentOptions.Center;
        tipsTmp.color = SoftTextColor;
        tipsTmp.raycastTarget = false;

        // Insert a sleek frosted glass pill backdrop tightly behind 'tips' in the same Canvas.
        GameObject pillGo = new GameObject("Level01_TipsPillBackdrop", typeof(RectTransform), typeof(Image));
        pillGo.transform.SetParent(tipsRect.parent, false);
        pillGo.transform.SetSiblingIndex(Mathf.Max(0, tipsRect.GetSiblingIndex()));

        tipsBackdropRect = pillGo.GetComponent<RectTransform>();
        tipsBackdropRect.anchorMin = new Vector2(0.5f, 1f);
        tipsBackdropRect.anchorMax = new Vector2(0.5f, 1f);
        tipsBackdropRect.pivot = new Vector2(0.5f, 1f);
        tipsBackdropRect.anchoredPosition = new Vector2(0f, -17f);
        tipsBackdropRect.sizeDelta = new Vector2(520f, 44f);

        Image bg = pillGo.GetComponent<Image>();
        bg.sprite = sprites.PillPanel;
        bg.type = Image.Type.Sliced;
        bg.color = PanelBgColor;
        bg.raycastTarget = false;

        Image border = CreateUiChild<Image>("Border", tipsBackdropRect);
        StretchFull(border.rectTransform);
        border.sprite = sprites.RoundedBorder;
        border.type = Image.Type.Sliced;
        border.color = new Color(0.22f, 0.85f, 1f, 0.38f);
        border.raycastTarget = false;
    }

    private void BuildTopLeftRadarSuite()
    {
        const float suiteWidth = 304f;
        const float progressCardHeight = 70f;
        const float chipsHeight = 46f;
        const float tutorialPromptHeight = 38f;
        const float tutorialPromptGap = 8f;

        tutorialPromptCollapsedY = -(progressCardHeight + 10f);
        tutorialPromptBelowChipsY = -(progressCardHeight + 10f + suiteWidth + 8f + chipsHeight + tutorialPromptGap);

        RectTransform suiteRoot = CreateRect("TopLeft_RadarSuite", hudCanvas.transform);
        suiteRoot.anchorMin = suiteRoot.anchorMax = new Vector2(0f, 1f);
        suiteRoot.pivot = new Vector2(0f, 1f);
        suiteRoot.anchoredPosition = new Vector2(22f, -20f);
        suiteRoot.sizeDelta = new Vector2(suiteWidth, progressCardHeight + 10f + suiteWidth + 8f + chipsHeight + tutorialPromptGap + tutorialPromptHeight);

        // 1. Objective Progress Card (10 segmented energy cells + icon + sharp 2x supersampled counter)
        RectTransform progressCard = CreateRect("ObjectiveProgressCard", suiteRoot);
        progressCard.anchorMin = progressCard.anchorMax = new Vector2(0.5f, 1f);
        progressCard.pivot = new Vector2(0.5f, 1f);
        progressCard.anchoredPosition = Vector2.zero;
        progressCard.sizeDelta = new Vector2(suiteWidth, progressCardHeight);

        Image cardBg = progressCard.gameObject.AddComponent<Image>();
        cardBg.sprite = sprites.RoundedPanel;
        cardBg.type = Image.Type.Sliced;
        cardBg.color = PanelBgColor;
        cardBg.raycastTarget = false;

        progressCardBorder = CreateUiChild<Image>("Border", progressCard);
        StretchFull(progressCardBorder.rectTransform);
        progressCardBorder.sprite = sprites.RoundedBorder;
        progressCardBorder.type = Image.Type.Sliced;
        progressCardBorder.color = PanelBorderColor;
        progressCardBorder.raycastTarget = false;

        progressIcon = CreateUiChild<Image>("ObjectiveIcon", progressCard);
        progressIcon.sprite = sprites.RecycleIcon;
        progressIcon.color = AccentCyan;
        progressIcon.raycastTarget = false;
        RectTransform iconRect = progressIcon.rectTransform;
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0f, 0.5f);
        iconRect.anchoredPosition = new Vector2(14f, 0f);
        iconRect.sizeDelta = new Vector2(32f, 32f);

        // Crisp 2x supersampled header text (shows current material type or synthesis status)
        progressHeaderText = CreateCrispText("HeaderTag", progressCard, "工業廢棄液體", 17, FontStyle.Bold, TextAnchor.MiddleLeft,
            new Color(0.70f, 0.90f, 1.0f, 0.95f), new Vector2(158f, 26f));
        RectTransform tagRect = progressHeaderText.rectTransform;
        tagRect.anchorMin = tagRect.anchorMax = new Vector2(0f, 1f);
        tagRect.pivot = new Vector2(0f, 1f);
        tagRect.anchoredPosition = new Vector2(56f, -10f);

        // Crisp 2x supersampled numeric counter ("0/9", effective 22pt bold)
        progressCountText = CreateCrispText("ProgressCounter", progressCard, "0/9", 22, FontStyle.Bold, TextAnchor.MiddleRight,
            SoftTextColor, new Vector2(92f, 30f));
        RectTransform countRect = progressCountText.rectTransform;
        countRect.anchorMin = countRect.anchorMax = new Vector2(1f, 1f);
        countRect.pivot = new Vector2(1f, 1f);
        countRect.anchoredPosition = new Vector2(-14f, -8f);

        // 9 visual segmented cells grouped as 3+3+3 (3 liquid, 3 metal, 3 circuit boards)
        int totalSegments = detector != null && detector.SearchableCount > 0 ? detector.SearchableCount : 9;
        const float segLeft = 56f;
        const float segRight = 14f;
        const float segGap = 3.5f;
        const float groupExtraGap = 6f;
        int groupBreaks = totalSegments == 9 ? 2 : 0;
        float availableWidth = suiteWidth - segLeft - segRight - groupBreaks * groupExtraGap;
        float segWidth = (availableWidth - segGap * (totalSegments - 1)) / totalSegments;

        progressSegments.Clear();
        float cursorX = segLeft;
        for (int i = 0; i < totalSegments; i++)
        {
            if (totalSegments == 9 && (i == 3 || i == 6))
            {
                cursorX += groupExtraGap;
            }
            Image seg = CreateUiChild<Image>("Seg_" + i, progressCard);
            seg.sprite = sprites.RoundedPanel;
            seg.type = Image.Type.Sliced;
            seg.color = MutedSlate;
            seg.raycastTarget = false;
            RectTransform segRect = seg.rectTransform;
            segRect.anchorMin = segRect.anchorMax = new Vector2(0f, 0f);
            segRect.pivot = new Vector2(0f, 0f);
            segRect.anchoredPosition = new Vector2(cursorX, 12f);
            segRect.sizeDelta = new Vector2(segWidth, 11f);
            progressSegments.Add(seg);
            cursorX += segWidth + segGap;
        }

        // 2. Collapsible Minimap + 3-Scan Trilateration Chips Section (hides once battery is inserted!)
        // Nested Canvas isolates frequent player-arrow movement from rebuilding the rest of the HUD.
        GameObject minimapSectionGo = new GameObject("MinimapSection", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        minimapSectionGo.transform.SetParent(suiteRoot, false);
        RectTransform minimapSectionRect = minimapSectionGo.GetComponent<RectTransform>();
        minimapSectionRect.anchorMin = minimapSectionRect.anchorMax = new Vector2(0.5f, 1f);
        minimapSectionRect.pivot = new Vector2(0.5f, 1f);
        minimapSectionRect.anchoredPosition = new Vector2(0f, -(progressCardHeight + 10f));
        minimapSectionRect.sizeDelta = new Vector2(suiteWidth, suiteWidth + 8f + chipsHeight);

        CanvasGroup minimapSectionGroup = minimapSectionGo.GetComponent<CanvasGroup>();
        minimapSectionGroup.interactable = false;
        minimapSectionGroup.blocksRaycasts = false;

        // Minimap outer frame
        RectTransform mapFrame = CreateRect("MinimapFrame", minimapSectionRect);
        mapFrame.anchorMin = mapFrame.anchorMax = new Vector2(0.5f, 1f);
        mapFrame.pivot = new Vector2(0.5f, 1f);
        mapFrame.anchoredPosition = Vector2.zero;
        mapFrame.sizeDelta = new Vector2(suiteWidth, suiteWidth);

        Image frameBg = mapFrame.gameObject.AddComponent<Image>();
        frameBg.sprite = sprites.RoundedPanel;
        frameBg.type = Image.Type.Sliced;
        frameBg.color = PanelBgColor;
        frameBg.raycastTarget = false;

        // Inner clipped viewport (1:1 square so trilateration circles are geometrically exact)
        RectTransform mapViewport = CreateRect("MapViewport", mapFrame);
        mapViewport.anchorMin = Vector2.zero;
        mapViewport.anchorMax = Vector2.one;
        mapViewport.offsetMin = new Vector2(8f, 8f);
        mapViewport.offsetMax = new Vector2(-8f, -8f);
        mapViewport.gameObject.AddComponent<RectMask2D>();

        // Outer glowing cyan frame border above viewport
        Image mapBorder = CreateUiChild<Image>("MapBorder", mapFrame);
        StretchFull(mapBorder.rectTransform);
        mapBorder.sprite = sprites.RoundedBorder;
        mapBorder.type = Image.Type.Sliced;
        mapBorder.color = PanelBorderColor;
        mapBorder.raycastTarget = false;

        // Initialize Area 1 trilateration minimap component
        minimap = minimapSectionGo.AddComponent<Level01Minimap>();
        minimap.Initialize(mapViewport, minimapSectionGo, minimapSectionGroup, detector, scanner, doorInteraction, playerTransform, sprites);

        // 3. Three Color-Coded Scan Distance Chips directly below minimap
        RectTransform chipsRow = CreateRect("ScanDistanceChips", minimapSectionRect);
        chipsRow.anchorMin = chipsRow.anchorMax = new Vector2(0.5f, 1f);
        chipsRow.pivot = new Vector2(0.5f, 1f);
        chipsRow.anchoredPosition = new Vector2(0f, -(suiteWidth + 8f));
        chipsRow.sizeDelta = new Vector2(suiteWidth, chipsHeight);

        const float chipGap = 7f;
        float chipWidth = (suiteWidth - chipGap * 2f) / 3f;
        for (int i = 0; i < 3; i++)
        {
            RectTransform chip = CreateRect("ScanChip_" + (i + 1), chipsRow);
            chip.anchorMin = chip.anchorMax = new Vector2(0f, 0.5f);
            chip.pivot = new Vector2(0f, 0.5f);
            chip.anchoredPosition = new Vector2(i * (chipWidth + chipGap), 0f);
            chip.sizeDelta = new Vector2(chipWidth, 44f);

            Image bg = chip.gameObject.AddComponent<Image>();
            bg.sprite = sprites.RoundedPanel;
            bg.type = Image.Type.Sliced;
            bg.color = PanelBgColor;
            bg.raycastTarget = false;
            chipBgs[i] = bg;

            Image border = CreateUiChild<Image>("Border", chip);
            StretchFull(border.rectTransform);
            border.sprite = sprites.RoundedBorder;
            border.type = Image.Type.Sliced;
            border.color = new Color(0.25f, 0.45f, 0.58f, 0.35f);
            border.raycastTarget = false;
            chipBorders[i] = border;

            Image dot = CreateUiChild<Image>("Dot", chip);
            dot.sprite = sprites.CircleFill;
            dot.color = Level01Minimap.ScanRingColors[i];
            dot.raycastTarget = false;
            RectTransform dotRect = dot.rectTransform;
            dotRect.anchorMin = dotRect.anchorMax = new Vector2(0f, 0.5f);
            dotRect.pivot = new Vector2(0f, 0.5f);
            dotRect.anchoredPosition = new Vector2(10f, 0f);
            dotRect.sizeDelta = new Vector2(11f, 11f);
            chipDots[i] = dot;

            // Crisp 2x supersampled distance value (effective 18pt bold)
            Text val = CreateCrispText("Value", chip, "--", 18, FontStyle.Bold, TextAnchor.MiddleRight,
                SoftTextColor, new Vector2(chipWidth - 32f, 34f));
            RectTransform valRect = val.rectTransform;
            valRect.anchorMin = valRect.anchorMax = new Vector2(1f, 0.5f);
            valRect.pivot = new Vector2(1f, 0.5f);
            valRect.anchoredPosition = new Vector2(-10f, 0f);
            chipValues[i] = val;
        }

        // 4. Tutorial open hotkey prompt directly below the 3 scan distance chips
        tutorialPromptRect = CreateRect("TutorialPromptPill", suiteRoot);
        tutorialPromptRect.anchorMin = tutorialPromptRect.anchorMax = new Vector2(0.5f, 1f);
        tutorialPromptRect.pivot = new Vector2(0.5f, 1f);
        tutorialPromptRect.anchoredPosition = new Vector2(0f, tutorialPromptBelowChipsY);
        tutorialPromptRect.sizeDelta = new Vector2(suiteWidth, tutorialPromptHeight);

        Image tutBg = tutorialPromptRect.gameObject.AddComponent<Image>();
        tutBg.sprite = sprites.RoundedPanel;
        tutBg.type = Image.Type.Sliced;
        tutBg.color = PanelBgColor;
        tutBg.raycastTarget = false;

        tutorialPromptBorder = CreateUiChild<Image>("Border", tutorialPromptRect);
        StretchFull(tutorialPromptBorder.rectTransform);
        tutorialPromptBorder.sprite = sprites.RoundedBorder;
        tutorialPromptBorder.type = Image.Type.Sliced;
        tutorialPromptBorder.color = new Color(AccentCyan.r, AccentCyan.g, AccentCyan.b, 0.48f);
        tutorialPromptBorder.raycastTarget = false;

        // Keycap badge ([ H ])
        RectTransform tutKeyRect = CreateRect("Keycap", tutorialPromptRect);
        tutKeyRect.anchorMin = tutKeyRect.anchorMax = new Vector2(0f, 0.5f);
        tutKeyRect.pivot = new Vector2(0f, 0.5f);
        tutKeyRect.anchoredPosition = new Vector2(10f, 0f);
        tutKeyRect.sizeDelta = new Vector2(28f, 24f);

        Image tutKeyBg = tutKeyRect.gameObject.AddComponent<Image>();
        tutKeyBg.sprite = sprites.RoundedPanel;
        tutKeyBg.type = Image.Type.Sliced;
        tutKeyBg.color = AccentCyan;
        tutKeyBg.raycastTarget = false;

        Text tutKeyLabel = CreateCrispText("KeyLabel", tutKeyRect, Level01TriangulationTutorial.OpenHotkeyLabel, 15, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.03f, 0.08f, 0.13f, 1f), new Vector2(26f, 22f));
        tutKeyLabel.rectTransform.anchorMin = tutKeyLabel.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        tutKeyLabel.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        tutKeyLabel.rectTransform.anchoredPosition = Vector2.zero;

        Text tutTitleLabel = CreateCrispText("PromptTitle", tutorialPromptRect, "三點定位教學", 15, FontStyle.Bold, TextAnchor.MiddleLeft,
            SoftTextColor, new Vector2(150f, 26f));
        tutTitleLabel.rectTransform.anchorMin = tutTitleLabel.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        tutTitleLabel.rectTransform.pivot = new Vector2(0f, 0.5f);
        tutTitleLabel.rectTransform.anchoredPosition = new Vector2(48f, 0f);

        Text tutSubLabel = CreateCrispText("PromptHint", tutorialPromptRect, "隨時開啟", 13, FontStyle.Normal, TextAnchor.MiddleRight,
            new Color(0.60f, 0.88f, 1.0f, 0.85f), new Vector2(96f, 24f));
        tutSubLabel.rectTransform.anchorMin = tutSubLabel.rectTransform.anchorMax = new Vector2(1f, 0.5f);
        tutSubLabel.rectTransform.pivot = new Vector2(1f, 0.5f);
        tutSubLabel.rectTransform.anchoredPosition = new Vector2(-12f, 0f);
    }

    private void BuildBottomRightScannerWidget()
    {
        const float dialSize = 118f;

        // Nested Canvas isolates radial cooldown & pulse updates from rebuilding static HUD elements.
        GameObject anchorGo = new GameObject("BottomRight_ScannerWidget", typeof(RectTransform), typeof(Canvas));
        anchorGo.transform.SetParent(hudCanvas.transform, false);
        RectTransform anchor = (RectTransform)anchorGo.transform;
        anchor.anchorMin = anchor.anchorMax = new Vector2(1f, 0f);
        anchor.pivot = new Vector2(1f, 0f);
        anchor.anchoredPosition = new Vector2(-26f, 22f);
        anchor.sizeDelta = new Vector2(128f, dialSize + 38f);

        // Circular radial scanner gauge
        RectTransform dial = CreateRect("RadialDial", anchor);
        dial.anchorMin = dial.anchorMax = new Vector2(0.5f, 1f);
        dial.pivot = new Vector2(0.5f, 1f);
        dial.anchoredPosition = Vector2.zero;
        dial.sizeDelta = new Vector2(dialSize, dialSize);

        Image discBg = dial.gameObject.AddComponent<Image>();
        discBg.sprite = sprites.CircleFill;
        discBg.color = new Color(0.04f, 0.08f, 0.13f, 0.88f);
        discBg.raycastTarget = false;

        radialOuterGlow = CreateUiChild<Image>("OuterGlow", dial);
        radialOuterGlow.sprite = sprites.RadialRing;
        radialOuterGlow.color = new Color(0.22f, 0.91f, 1f, 0.18f);
        radialOuterGlow.raycastTarget = false;
        radialOuterGlow.rectTransform.anchorMin = radialOuterGlow.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        radialOuterGlow.rectTransform.sizeDelta = new Vector2(dialSize + 6f, dialSize + 6f);

        Image trackRing = CreateUiChild<Image>("TrackRing", dial);
        trackRing.sprite = sprites.RadialRing;
        trackRing.color = new Color(0.16f, 0.28f, 0.38f, 0.65f);
        trackRing.raycastTarget = false;
        StretchFull(trackRing.rectTransform);

        radialFillRing = CreateUiChild<Image>("CooldownFillRing", dial);
        radialFillRing.sprite = sprites.RadialRing;
        radialFillRing.type = Image.Type.Filled;
        radialFillRing.fillMethod = Image.FillMethod.Radial360;
        radialFillRing.fillOrigin = (int)Image.Origin360.Top;
        radialFillRing.fillClockwise = true;
        radialFillRing.fillAmount = 1f;
        radialFillRing.color = AccentCyan;
        radialFillRing.raycastTarget = false;
        StretchFull(radialFillRing.rectTransform);

        sonarIconImage = CreateUiChild<Image>("SonarIcon", dial);
        sonarIconImage.sprite = sprites.SonarIcon;
        sonarIconImage.color = AccentCyan;
        sonarIconImage.raycastTarget = false;
        RectTransform sonarRect = sonarIconImage.rectTransform;
        sonarRect.anchorMin = sonarRect.anchorMax = new Vector2(0.5f, 0.5f);
        sonarRect.anchoredPosition = new Vector2(0f, 13f);
        sonarRect.sizeDelta = new Vector2(44f, 44f);

        // Reuse existing scanCD TMP_Text inside the dial without changing its font asset
        if (scanner != null && scanner.cooldownText != null)
        {
            cooldownTmp = scanner.cooldownText;
            cooldownTmp.rectTransform.SetParent(dial, false);
            cooldownTmp.rectTransform.anchorMin = cooldownTmp.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            cooldownTmp.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            cooldownTmp.rectTransform.anchoredPosition = new Vector2(0f, -24f);
            cooldownTmp.rectTransform.sizeDelta = new Vector2(96f, 30f);
            cooldownTmp.enableAutoSizing = false;
            cooldownTmp.fontSize = 20f;
            cooldownTmp.alignment = TextAlignmentOptions.Center;
            cooldownTmp.color = SoftTextColor;
            cooldownTmp.raycastTarget = false;
        }

        // Dynamic scan keycap pill right underneath the dial (2x supersampled crisp text)
        RectTransform keyPill = CreateRect("ScanKeyBadge", anchor);
        keyPill.anchorMin = keyPill.anchorMax = new Vector2(0.5f, 0f);
        keyPill.pivot = new Vector2(0.5f, 0f);
        keyPill.anchoredPosition = Vector2.zero;
        keyPill.sizeDelta = new Vector2(122f, 32f);

        Image keyBg = keyPill.gameObject.AddComponent<Image>();
        keyBg.sprite = sprites.PillPanel;
        keyBg.type = Image.Type.Sliced;
        keyBg.color = new Color(0.05f, 0.11f, 0.18f, 0.92f);
        keyBg.raycastTarget = false;

        Image keyBorder = CreateUiChild<Image>("Border", keyPill);
        StretchFull(keyBorder.rectTransform);
        keyBorder.sprite = sprites.RoundedBorder;
        keyBorder.type = Image.Type.Sliced;
        keyBorder.color = new Color(0.22f, 0.85f, 1f, 0.35f);
        keyBorder.raycastTarget = false;

        scannerKeyBadgeText = CreateCrispText("KeyText", keyPill, "滑鼠右鍵", 16, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.78f, 0.95f, 1f, 0.98f), new Vector2(114f, 28f));
        scannerKeyBadgeText.rectTransform.anchorMin = scannerKeyBadgeText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        scannerKeyBadgeText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        scannerKeyBadgeText.rectTransform.anchoredPosition = Vector2.zero;

        // Contextual Action Pill directly to the left of the scanner dial (reuses detector.distanceText TMP_Text)
        RectTransform pillRect = CreateRect("ContextualActionPill", hudCanvas.transform);
        pillRect.anchorMin = pillRect.anchorMax = new Vector2(1f, 0f);
        pillRect.pivot = new Vector2(1f, 0.5f);
        pillRect.anchoredPosition = new Vector2(-162f, 100f);
        pillRect.sizeDelta = new Vector2(310f, 52f);
        actionPillRoot = pillRect.gameObject;

        actionPillBg = pillRect.gameObject.AddComponent<Image>();
        actionPillBg.sprite = sprites.PillPanel;
        actionPillBg.type = Image.Type.Sliced;
        actionPillBg.color = PanelBgColor;
        actionPillBg.raycastTarget = false;

        actionPillBorder = CreateUiChild<Image>("Border", pillRect);
        StretchFull(actionPillBorder.rectTransform);
        actionPillBorder.sprite = sprites.RoundedBorder;
        actionPillBorder.type = Image.Type.Sliced;
        actionPillBorder.color = PanelBorderColor;
        actionPillBorder.raycastTarget = false;

        actionPillDot = CreateUiChild<Image>("StatusDot", pillRect);
        actionPillDot.sprite = sprites.CircleFill;
        actionPillDot.color = AccentCyan;
        actionPillDot.raycastTarget = false;
        RectTransform dotRect = actionPillDot.rectTransform;
        dotRect.anchorMin = dotRect.anchorMax = new Vector2(0f, 0.5f);
        dotRect.pivot = new Vector2(0f, 0.5f);
        dotRect.anchoredPosition = new Vector2(16f, 0f);
        dotRect.sizeDelta = new Vector2(12f, 12f);

        if (detector != null && detector.distanceText != null)
        {
            actionTmp = detector.distanceText;
            actionTmp.rectTransform.SetParent(pillRect, false);
            actionTmp.rectTransform.anchorMin = Vector2.zero;
            actionTmp.rectTransform.anchorMax = Vector2.one;
            actionTmp.rectTransform.offsetMin = new Vector2(36f, 2f);
            actionTmp.rectTransform.offsetMax = new Vector2(-18f, -2f);
            actionTmp.enableAutoSizing = false;
            actionTmp.fontSize = 21f;
            actionTmp.alignment = TextAlignmentOptions.MidlineLeft;
            actionTmp.color = SoftTextColor;
            actionTmp.raycastTarget = false;
        }
    }

    private void BuildCenterConsolePromptButton()
    {
        centerPromptRect = CreateRect("CenterConsolePromptButton", hudCanvas.transform);
        centerPromptRect.anchorMin = centerPromptRect.anchorMax = new Vector2(0.5f, 0.5f);
        centerPromptRect.pivot = new Vector2(0.5f, 0.5f);
        centerPromptRect.anchoredPosition = new Vector2(0f, -148f);
        centerPromptRect.sizeDelta = new Vector2(276f, 64f);
        centerPromptRoot = centerPromptRect.gameObject;

        Image bg = centerPromptRoot.AddComponent<Image>();
        bg.sprite = sprites.PillPanel;
        bg.type = Image.Type.Sliced;
        bg.color = new Color(0.04f, 0.09f, 0.14f, 0.92f);
        bg.raycastTarget = false;

        centerPromptBorder = CreateUiChild<Image>("Border", centerPromptRect);
        StretchFull(centerPromptBorder.rectTransform);
        centerPromptBorder.sprite = sprites.RoundedBorder;
        centerPromptBorder.type = Image.Type.Sliced;
        centerPromptBorder.color = AccentGold;
        centerPromptBorder.raycastTarget = false;

        // Keycap box ([ F ])
        RectTransform keyRect = CreateRect("Keycap", centerPromptRect);
        keyRect.anchorMin = keyRect.anchorMax = new Vector2(0f, 0.5f);
        keyRect.pivot = new Vector2(0f, 0.5f);
        keyRect.anchoredPosition = new Vector2(14f, 0f);
        keyRect.sizeDelta = new Vector2(44f, 44f);

        centerPromptKeyBg = keyRect.gameObject.AddComponent<Image>();
        centerPromptKeyBg.sprite = sprites.RoundedPanel;
        centerPromptKeyBg.type = Image.Type.Sliced;
        centerPromptKeyBg.color = AccentGold;
        centerPromptKeyBg.raycastTarget = false;

        centerPromptKeyText = CreateCrispText("KeyLabel", keyRect, "F", 22, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.04f, 0.08f, 0.12f, 1f), new Vector2(42f, 40f));
        centerPromptKeyText.rectTransform.anchorMin = centerPromptKeyText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        centerPromptKeyText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        centerPromptKeyText.rectTransform.anchoredPosition = Vector2.zero;

        // Battery icon next to keycap
        centerPromptIcon = CreateUiChild<Image>("PromptIcon", centerPromptRect);
        centerPromptIcon.sprite = sprites.BatteryIcon;
        centerPromptIcon.color = AccentGold;
        centerPromptIcon.raycastTarget = false;
        RectTransform pIconRect = centerPromptIcon.rectTransform;
        pIconRect.anchorMin = pIconRect.anchorMax = new Vector2(0f, 0.5f);
        pIconRect.pivot = new Vector2(0f, 0.5f);
        pIconRect.anchoredPosition = new Vector2(68f, 0f);
        pIconRect.sizeDelta = new Vector2(26f, 26f);

        // Action label ("塞入電池" / "合成電池")
        centerPromptActionText = CreateCrispText("ActionLabel", centerPromptRect, "塞入電池", 23, FontStyle.Bold, TextAnchor.MiddleLeft,
            SoftTextColor, new Vector2(170f, 44f));
        RectTransform actRect = centerPromptActionText.rectTransform;
        actRect.anchorMin = actRect.anchorMax = new Vector2(0f, 0.5f);
        actRect.pivot = new Vector2(0f, 0.5f);
        actRect.anchoredPosition = new Vector2(102f, 0f);

        centerPromptRoot.SetActive(false);
    }

    private void Update()
    {
        HideSharedTopLeftHealthHud();

        if (detector != null && detector.CollectedCount != lastSyncedCollected)
        {
            RefreshProgress();
            RefreshScanChips();
        }
        UpdateHudVisibility();
        if (hudCanvas != null && !hudCanvas.enabled) return;

        bool ambientPulseTick = Time.unscaledTime >= nextAmbientPulseTime;
        if (ambientPulseTick)
        {
            nextAmbientPulseTime = Time.unscaledTime + 0.066f; // ~15Hz smooth glow ticks cut Canvas rebuilds 4x
        }

        UpdateTipsBackdropSize();
        UpdateScannerDial(ambientPulseTick);
        UpdateContextualActionPill(ambientPulseTick);
        UpdateCenterConsolePrompt();
        UpdateProgressPulse(ambientPulseTick);
        UpdateTutorialPromptPosition(ambientPulseTick);
    }

    private void UpdateTutorialPromptPosition(bool ambientPulseTick)
    {
        if (tutorialPromptRect == null) return;

        float targetY = (minimap != null && minimap.IsHiddenAfterBattery)
            ? tutorialPromptCollapsedY
            : tutorialPromptBelowChipsY;
        Vector2 pos = tutorialPromptRect.anchoredPosition;
        if (Mathf.Abs(pos.y - targetY) > 0.25f)
        {
            pos.y = Mathf.MoveTowards(pos.y, targetY, Time.unscaledDeltaTime * 1100f);
            tutorialPromptRect.anchoredPosition = pos;
        }

        if (ambientPulseTick && tutorialPromptBorder != null)
        {
            float breathe = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2.4f);
            tutorialPromptBorder.color = new Color(AccentCyan.r, AccentCyan.g, AccentCyan.b, 0.36f + breathe * 0.22f);
        }
    }

    private void UpdateHudVisibility()
    {
        if (hudCanvas == null) return;
        PlayerInputService input = PlayerInputService.Instance;
        bool tutorialOpen = tutorial != null && tutorial.IsOpen;
        bool gameplayVisible = !tutorialOpen && (input == null || input.Context == PlayerInputContext.Gameplay);
        if (hudCanvas.enabled != gameplayVisible)
        {
            hudCanvas.enabled = gameplayVisible;
        }
        if (tipsBackdropRect != null && tipsBackdropRect.gameObject.activeSelf != gameplayVisible)
        {
            tipsBackdropRect.gameObject.SetActive(gameplayVisible);
        }
    }

    private void UpdateTipsBackdropSize()
    {
        if (tipsTmp == null || tipsBackdropRect == null) return;
        if (tipsTmp.enableAutoSizing) tipsTmp.enableAutoSizing = false;

        string currentText = tipsTmp.text ?? string.Empty;
        int currentScreenWidth = Screen.width;
        if (currentScreenWidth == lastTipsScreenWidth && string.Equals(currentText, lastTipsText, System.StringComparison.Ordinal))
        {
            return;
        }

        lastTipsText = currentText;
        lastTipsScreenWidth = currentScreenWidth;
        Vector2 textSize = tipsTmp.GetPreferredValues(currentText);
        float maxAllowed = Mathf.Max(300f, currentScreenWidth - 720f);
        float width = Mathf.Clamp(textSize.x + 56f, 280f, maxAllowed);
        tipsBackdropRect.sizeDelta = new Vector2(width, 44f);
    }

    private void UpdateScannerDial(bool ambientPulseTick)
    {
        if (scanner == null || radialFillRing == null) return;

        if (scannerKeyBadgeText != null)
        {
            string scanBind = Level01Input.Binding("ScanAim");
            string desiredBind = string.IsNullOrEmpty(scanBind) ? "右鍵掃描" : scanBind;
            if (!string.Equals(desiredBind, lastScanBindText, System.StringComparison.Ordinal))
            {
                lastScanBindText = desiredBind;
                scannerKeyBadgeText.text = desiredBind;
            }
        }

        if (scanner.IsRunning)
        {
            bool stateChanged = lastScannerVisualState != 1;
            lastScannerVisualState = 1;
            if (!stateChanged && !ambientPulseTick) return;

            float pulse = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 10f);
            if (Mathf.Abs(lastRadialFillAmount - 1f) > 0.001f)
            {
                lastRadialFillAmount = 1f;
                radialFillRing.fillAmount = 1f;
            }
            radialFillRing.color = Color.Lerp(AccentCyan, Color.white, pulse * 0.45f);
            if (radialOuterGlow != null) radialOuterGlow.color = new Color(0.22f, 0.91f, 1f, 0.25f + pulse * 0.35f);
            if (sonarIconImage != null) sonarIconImage.color = Color.Lerp(AccentCyan, Color.white, pulse * 0.5f);
            if (cooldownTmp != null && stateChanged)
            {
                SetCooldownText("掃描中", AccentCyan);
            }
        }
        else if (scanner.IsOnCooldown)
        {
            bool stateChanged = lastScannerVisualState != 2;
            lastScannerVisualState = 2;

            float fill = scanner.CooldownProgress01;
            if (stateChanged || Mathf.Abs(fill - lastRadialFillAmount) > 0.004f)
            {
                lastRadialFillAmount = fill;
                radialFillRing.fillAmount = fill;
            }
            if (stateChanged)
            {
                radialFillRing.color = new Color(0.32f, 0.64f, 0.96f, 0.95f);
                if (radialOuterGlow != null) radialOuterGlow.color = new Color(0.22f, 0.60f, 0.95f, 0.08f);
                if (sonarIconImage != null) sonarIconImage.color = new Color(0.45f, 0.62f, 0.76f, 0.55f);
            }
            if (cooldownTmp != null)
            {
                int tenths = Mathf.RoundToInt(scanner.CooldownRemaining * 10f);
                if (stateChanged || tenths != lastCooldownTenths)
                {
                    lastCooldownTenths = tenths;
                    SetCooldownText($"{tenths * 0.1f:F1}s", new Color(0.82f, 0.92f, 1.0f, 0.98f));
                }
            }
        }
        else
        {
            bool stateChanged = lastScannerVisualState != 0;
            lastScannerVisualState = 0;
            lastCooldownTenths = -1;

            if (stateChanged)
            {
                if (Mathf.Abs(lastRadialFillAmount - 1f) > 0.001f)
                {
                    lastRadialFillAmount = 1f;
                    radialFillRing.fillAmount = 1f;
                }
                radialFillRing.color = Color.Lerp(AccentCyan, AccentEmerald, 0.32f);
                if (cooldownTmp != null)
                {
                    SetCooldownText("就緒", AccentEmerald);
                }
            }

            if (stateChanged || ambientPulseTick)
            {
                float breathe = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2.8f);
                if (radialOuterGlow != null) radialOuterGlow.color = new Color(0.22f, 0.94f, 0.88f, 0.14f + breathe * 0.16f);
                if (sonarIconImage != null) sonarIconImage.color = Color.Lerp(AccentCyan, Color.white, breathe * 0.22f);
            }
        }
    }

    private void SetCooldownText(string text, Color color)
    {
        if (cooldownTmp == null) return;
        if (!string.Equals(text, lastCooldownText, System.StringComparison.Ordinal))
        {
            lastCooldownText = text;
            cooldownTmp.text = text;
        }
        cooldownTmp.color = color;
    }

    private void UpdateCenterConsolePrompt()
    {
        if (centerPromptRoot == null || detector == null || doorInteraction == null) return;

        bool canInsert = doorInteraction.IsBatteryCrafted && !doorInteraction.IsBatteryInserted && !doorInteraction.IsBusy && !doorInteraction.IsOpenTriggered;
        bool canSynthesize = detector.IsAllSearchablesFound() && !doorInteraction.IsBatteryCrafted && !doorInteraction.IsSynthesizing &&
                             !doorInteraction.IsBusy && !doorInteraction.IsOpenTriggered && doorInteraction.IsPlayerInInteractRange;

        if (!canInsert && !canSynthesize)
        {
            if (centerPromptRoot.activeSelf) centerPromptRoot.SetActive(false);
            return;
        }

        if (!centerPromptRoot.activeSelf) centerPromptRoot.SetActive(true);

        string interactBind = Level01Input.Binding("Interact");
        string keyLabel = string.IsNullOrEmpty(interactBind) ? "F" : interactBind;
        if (!string.Equals(keyLabel, lastCenterKeyText, System.StringComparison.Ordinal))
        {
            lastCenterKeyText = keyLabel;
            centerPromptKeyText.text = keyLabel;
        }

        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5.0f);
        string actionLabel;
        float desiredWidth;
        Color accent;
        if (canInsert)
        {
            bool inRange = doorInteraction.IsPlayerInInteractRange;
            accent = Color.Lerp(AccentGold, AccentEmerald, 0.25f);
            actionLabel = inRange ? "塞入電池" : "靠近插槽塞入電池";
            desiredWidth = inRange ? 256f : 336f;
        }
        else
        {
            accent = AccentCyan;
            actionLabel = "合成電池";
            desiredWidth = 256f;
        }

        if (!string.Equals(actionLabel, lastCenterActionText, System.StringComparison.Ordinal))
        {
            lastCenterActionText = actionLabel;
            centerPromptActionText.text = actionLabel;
        }
        if (Mathf.Abs(desiredWidth - lastCenterWidth) > 0.5f)
        {
            lastCenterWidth = desiredWidth;
            centerPromptRect.sizeDelta = new Vector2(desiredWidth, 64f);
            centerPromptKeyBg.color = accent;
            centerPromptIcon.color = accent;
        }

        centerPromptBorder.color = new Color(accent.r, accent.g, accent.b, 0.55f + 0.45f * pulse);
        float scale = 1f + 0.025f * pulse;
        centerPromptRect.localScale = new Vector3(scale, scale, 1f);
    }

    private void UpdateContextualActionPill(bool ambientPulseTick)
    {
        if (actionPillRoot == null || actionTmp == null || detector == null) return;

        bool allMaterialsFound = detector.IsAllSearchablesFound();
        bool synthesizing = doorInteraction != null && doorInteraction.IsSynthesizing;
        bool crafted = doorInteraction != null && doorInteraction.IsBatteryCrafted;
        bool batteryInserted = doorInteraction != null && doorInteraction.IsBatteryInserted;
        bool doorOpen = doorInteraction != null && doorInteraction.IsOpen;

        string message = null;
        Color accent = AccentCyan;
        bool pulseBorder = false;

        if (doorOpen || batteryInserted)
        {
            message = doorOpen ? "大門已開啟 · 前往出口" : "電力啟動中 · 準備開啟大門";
            accent = AccentEmerald;
            pulseBorder = true;
        }
        else if (synthesizing)
        {
            message = "正在合成電池...";
            accent = AccentCyan;
            pulseBorder = true;
        }
        else if (crafted)
        {
            string interactBind = Level01Input.Binding("Interact");
            string keyStr = string.IsNullOrEmpty(interactBind) ? "F" : interactBind;
            message = $"電池合成完成 · 按 {keyStr} 塞入電池";
            accent = AccentGold;
            pulseBorder = true;
        }
        else if (allMaterialsFound)
        {
            string interactBind = Level01Input.Binding("Interact");
            string keyStr = string.IsNullOrEmpty(interactBind) ? "F" : interactBind;
            message = $"材料已集齊 · 前往面板按 {keyStr} 合成電池";
            accent = AccentGold;
            pulseBorder = true;
        }
        else if (detector.IsAnimating)
        {
            message = "正在回收目標...";
            accent = AccentEmerald;
        }
        else
        {
            IReadOnlyList<TreasureDetector.ScanRecord> records = detector.ScanRecords;
            if (records.Count == 0)
            {
                string scanBind = Level01Input.Binding("ScanAim");
                string keyStr = string.IsNullOrEmpty(scanBind) ? "滑鼠右鍵" : scanBind;
                message = $"按 {keyStr} 掃描鎖定位置";
                accent = new Color(0.55f, 0.85f, 1f, 0.90f);
            }
            else
            {
                float latestDist = records[records.Count - 1].Distance;
                if (latestDist <= detector.interactDistance)
                {
                    string digBind = Level01Input.Binding("Fire");
                    string keyStr = string.IsNullOrEmpty(digBind) ? "滑鼠左鍵" : digBind;
                    message = $"已進入挖掘範圍 · 按 {keyStr} 挖掘";
                    accent = AccentEmerald;
                    pulseBorder = true;
                }
            }
        }

        if (string.IsNullOrEmpty(message))
        {
            if (actionPillRoot.activeSelf) actionPillRoot.SetActive(false);
            return;
        }

        bool reactivated = !actionPillRoot.activeSelf;
        if (reactivated) actionPillRoot.SetActive(true);

        bool messageChanged = reactivated || !string.Equals(message, lastActionMessage, System.StringComparison.Ordinal);
        bool accentChanged = reactivated || accent != lastActionAccent;

        if (messageChanged)
        {
            lastActionMessage = message;
            actionTmp.text = message;
            Vector2 pref = actionTmp.GetPreferredValues(message);
            float width = Mathf.Clamp(pref.x + 62f, 220f, 440f);
            if (Mathf.Abs(width - lastActionWidth) > 0.5f)
            {
                lastActionWidth = width;
                ((RectTransform)actionPillRoot.transform).sizeDelta = new Vector2(width, 52f);
            }
        }

        if (accentChanged)
        {
            lastActionAccent = accent;
            actionTmp.color = Color.Lerp(SoftTextColor, accent, 0.22f);
            actionPillDot.color = accent;
            if (!pulseBorder)
            {
                actionPillBorder.color = new Color(accent.r, accent.g, accent.b, 0.40f);
            }
        }

        if (pulseBorder && (messageChanged || accentChanged || ambientPulseTick))
        {
            float borderAlpha = 0.45f + 0.45f * Mathf.Sin(Time.unscaledTime * 5.2f);
            actionPillBorder.color = new Color(accent.r, accent.g, accent.b, borderAlpha);
        }
    }

    private void RefreshProgress()
    {
        if (detector == null) return;
        lastSyncedCollected = detector.CollectedCount;

        int collectedMaterials = detector.CollectedSearchableCount;
        int totalMaterials = Mathf.Max(1, detector.SearchableCount);
        bool allMaterialsFound = detector.IsAllSearchablesFound();
        bool crafted = doorInteraction != null && doorInteraction.IsBatteryCrafted;
        bool batteryInserted = doorInteraction != null && doorInteraction.IsBatteryInserted;
        bool doorOpen = doorInteraction != null && doorInteraction.IsOpen;

        if (progressHeaderText != null)
        {
            if (doorOpen || batteryInserted)
            {
                progressHeaderText.text = "電力系統啟動";
                progressHeaderText.color = AccentEmerald;
            }
            else if (crafted)
            {
                progressHeaderText.text = "電池已合成";
                progressHeaderText.color = AccentGold;
            }
            else if (allMaterialsFound)
            {
                progressHeaderText.text = "可合成電池";
                progressHeaderText.color = AccentGold;
            }
            else
            {
                progressHeaderText.text = detector.CurrentMaterialDisplayName;
                progressHeaderText.color = new Color(0.70f, 0.90f, 1.0f, 0.95f);
            }
        }

        if (progressCountText != null)
        {
            if (doorOpen || batteryInserted)
            {
                progressCountText.text = "完成";
                progressCountText.color = AccentEmerald;
            }
            else if (crafted)
            {
                progressCountText.text = "待塞入";
                progressCountText.color = AccentGold;
            }
            else
            {
                progressCountText.text = $"{collectedMaterials}/{totalMaterials}";
                progressCountText.color = allMaterialsFound ? AccentGold : SoftTextColor;
            }
        }

        if (progressIcon != null)
        {
            if (doorOpen || batteryInserted)
            {
                progressIcon.sprite = sprites.GateIcon;
                progressIcon.color = AccentEmerald;
            }
            else if (allMaterialsFound || crafted)
            {
                progressIcon.sprite = sprites.BatteryIcon;
                progressIcon.color = AccentGold;
            }
            else
            {
                progressIcon.sprite = sprites.RecycleIcon;
                progressIcon.color = AccentCyan;
            }
        }

        for (int i = 0; i < progressSegments.Count; i++)
        {
            if (i < collectedMaterials)
            {
                if (doorOpen || batteryInserted)
                    progressSegments[i].color = AccentEmerald;
                else if (allMaterialsFound || crafted)
                    progressSegments[i].color = AccentGold;
                else if (i < 3)
                    progressSegments[i].color = AccentCyan;    // 3 工業廢棄液體
                else if (i < 6)
                    progressSegments[i].color = AccentEmerald; // 3 金屬廢料
                else
                    progressSegments[i].color = AccentGold;    // 3 廢電路板
            }
            else
            {
                progressSegments[i].color = MutedSlate;
            }
        }
    }

    private void UpdateProgressPulse(bool ambientPulseTick)
    {
        if (detector == null || progressCardBorder == null) return;

        bool allMaterialsFound = detector.IsAllSearchablesFound();
        bool doorOpen = doorInteraction != null && doorInteraction.IsOpen;
        bool synthesizing = doorInteraction != null && doorInteraction.IsSynthesizing;

        int state = doorOpen ? 3 : synthesizing ? 2 : allMaterialsFound ? 1 : 0;
        bool stateChanged = state != lastProgressPulseState;
        lastProgressPulseState = state;

        if (doorOpen)
        {
            if (stateChanged)
            {
                progressCardBorder.color = new Color(AccentEmerald.r, AccentEmerald.g, AccentEmerald.b, 0.78f);
            }
            if (progressIcon != null && progressIcon.sprite != sprites.GateIcon)
            {
                RefreshProgress();
            }
        }
        else if (synthesizing)
        {
            if (!stateChanged && !ambientPulseTick) return;
            float pulse = 0.45f + 0.55f * Mathf.Sin(Time.unscaledTime * 8f);
            progressCardBorder.color = new Color(AccentCyan.r, AccentCyan.g, AccentCyan.b, pulse);
        }
        else if (allMaterialsFound)
        {
            if (!stateChanged && !ambientPulseTick) return;
            float pulse = 0.45f + 0.45f * Mathf.Sin(Time.unscaledTime * 4f);
            progressCardBorder.color = new Color(AccentGold.r, AccentGold.g, AccentGold.b, pulse);
        }
        else
        {
            if (stateChanged)
            {
                progressCardBorder.color = PanelBorderColor;
            }
            int activeIdx = detector.CollectedSearchableCount;
            if (activeIdx >= 0 && activeIdx < progressSegments.Count && (stateChanged || activeIdx != lastPulsedSegmentIdx || ambientPulseTick))
            {
                lastPulsedSegmentIdx = activeIdx;
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3.5f);
                progressSegments[activeIdx].color = Color.Lerp(MutedSlate, new Color(0.22f, 0.72f, 0.90f, 0.78f), pulse * 0.55f);
            }
        }
    }

    private void RefreshScanChips()
    {
        if (detector == null) return;

        IReadOnlyList<TreasureDetector.ScanRecord> records = detector.ScanRecords;
        for (int i = 0; i < 3; i++)
        {
            Color ringColor = Level01Minimap.ScanRingColors[i];
            if (i < records.Count)
            {
                float dist = records[i].Distance;
                bool inDigRange = dist <= detector.interactDistance;
                chipValues[i].text = $"{dist:F1}m";
                chipValues[i].color = inDigRange ? AccentEmerald : SoftTextColor;
                chipDots[i].color = ringColor;
                chipBorders[i].color = new Color(ringColor.r, ringColor.g, ringColor.b, 0.78f);
                chipBgs[i].color = new Color(0.05f, 0.11f, 0.18f, 0.92f);
            }
            else
            {
                chipValues[i].text = "--";
                chipValues[i].color = new Color(0.55f, 0.68f, 0.78f, 0.60f);
                chipDots[i].color = new Color(ringColor.r, ringColor.g, ringColor.b, 0.28f);
                chipBorders[i].color = new Color(0.20f, 0.34f, 0.44f, 0.32f);
                chipBgs[i].color = new Color(0.04f, 0.08f, 0.12f, 0.72f);
            }
        }
    }

    /// <summary>
    /// Creates a 2x supersampled uGUI Text (double fontSize, 0.5x scale, overflow enabled)
    /// so CJK glyphs render razor-sharp without inflating the scene's TMP_Text count.
    /// </summary>
    private Text CreateCrispText(
        string name,
        Transform parent,
        string content,
        int visualFontSize,
        FontStyle style,
        TextAnchor alignment,
        Color color,
        Vector2 visualSize)
    {
        Text text = CreateUiChild<Text>(name, parent);
        text.font = uiFont;
        text.text = content;
        text.fontSize = visualFontSize * 2;
        text.fontStyle = style;
        text.alignment = alignment;
        text.color = color;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;

        RectTransform rt = text.rectTransform;
        rt.sizeDelta = visualSize * 2f;
        rt.localScale = new Vector3(0.5f, 0.5f, 1f);
        return text;
    }

    private static RectTransform CreateRect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static T CreateUiChild<T>(string name, Transform parent) where T : Component
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.AddComponent<T>();
    }

    private static void StretchFull(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private void OnDestroy()
    {
        RestoreSharedTopLeftHealthHud();

        if (detector != null)
        {
            detector.ProgressChanged -= RefreshProgress;
            detector.ScanRecordsChanged -= RefreshScanChips;
        }
        if (doorInteraction != null)
        {
            doorInteraction.BatteryCrafted -= RefreshProgress;
            doorInteraction.BatteryInserted -= RefreshProgress;
        }
        if (sprites != null)
        {
            sprites.Dispose();
            sprites = null;
        }
    }
}
