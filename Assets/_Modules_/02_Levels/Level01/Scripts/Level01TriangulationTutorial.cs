using System.Collections.Generic;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Self-contained multi-page triangulation ("三點定位") tutorial modal strictly for Level01.
/// - Opens automatically upon entering Level01 (after PlayerPauseMenu.Start).
/// - Contains 3 illustrated pages with procedural vector-like radar diagrams & dynamic keybind callouts.
/// - Footer includes:
///   1) "我知道三點定位" button visible and clickable on EVERY page to close immediately.
///   2) Previous / Next page navigation buttons.
///   3) Close button ("完成閱讀・關閉") that unlocks only when flipped to the last page.
/// - Can be re-opened anytime during Level01 gameplay by pressing [H].
/// - Uses uGUI Text (PlayerGuiFont / NotoSansCJKtc-Regular) with 2x supersampling so the scene's
///   TMP_Text count (3), EventSystem count (1), and Camera count (1) remain strictly preserved.
/// </summary>
[DefaultExecutionOrder(250)]
public sealed class Level01TriangulationTutorial : MonoBehaviour
{
    public const string OpenHotkeyLabel = "H";
    private const int PageCount = 3;
    private const int DiagramWidth = 856;
    private const int DiagramHeight = 274;

    private static readonly Color BackdropDimColor = new Color(0.015f, 0.032f, 0.055f, 0.80f);
    private static readonly Color ModalBgColor = new Color(0.043f, 0.086f, 0.133f, 0.96f);
    private static readonly Color InnerCardBgColor = new Color(0.030f, 0.062f, 0.100f, 0.94f);
    private static readonly Color PanelBorderColor = new Color(0.22f, 0.85f, 1.00f, 0.58f);
    private static readonly Color SubtleBorderColor = new Color(0.22f, 0.52f, 0.68f, 0.36f);
    private static readonly Color AccentCyan = new Color(0.22f, 0.91f, 1.00f, 1.0f);
    private static readonly Color AccentEmerald = new Color(0.26f, 0.96f, 0.67f, 1.0f);
    private static readonly Color AccentGold = new Color(1.00f, 0.77f, 0.25f, 1.0f);
    private static readonly Color SoftTextColor = new Color(0.92f, 0.97f, 1.00f, 0.98f);
    private static readonly Color MutedTextColor = new Color(0.66f, 0.80f, 0.90f, 0.92f);
    private static readonly Color DisabledBtnBg = new Color(0.11f, 0.17f, 0.23f, 0.72f);
    private static readonly Color DisabledBtnText = new Color(0.48f, 0.58f, 0.66f, 0.78f);

    private TreasureDetector detector;
    private DoorInteraction doorInteraction;
    private Level01UiSpriteFactory sprites;
    private Font uiFont;

    private PlayerPauseMenu pauseMenu;
    private Level01CompletionView completionView;

    private Canvas tutorialCanvas;
    private GameObject overlayRoot;
    private CanvasGroup overlayGroup;

    // Header & page state UI
    private Text headerCategoryText;
    private Text titleText;
    private Text pageCounterText;
    private readonly Image[] pageDots = new Image[PageCount];

    // Diagram area
    private RawImage diagramRawImage;
    private readonly Texture2D[] pageDiagrams = new Texture2D[PageCount];
    private readonly GameObject[] pageDiagramOverlayGroups = new GameObject[PageCount];

    // Dynamic keycap labels on page 3 diagram
    private Text page3ScanKeyLabel;
    private Text page3DigKeyLabel;
    private Text page3InteractKeyLabel;

    // Explanation copy
    private Text bodyHeadlineText;
    private Text bodyDescriptionText;
    private Text tipBannerText;

    // Footer buttons
    private Button knowAlreadyButton;
    private Button prevButton;
    private Image prevButtonBg;
    private Image prevButtonBorder;
    private Text prevButtonLabel;

    private Button nextButton;
    private Image nextButtonBg;
    private Image nextButtonBorder;
    private Text nextButtonLabel;

    private Button lastPageCloseButton;
    private Image lastPageCloseBg;
    private Image lastPageCloseBorder;
    private Text lastPageCloseLabel;

    private readonly List<Texture2D> ownedTextures = new List<Texture2D>();

    private bool initialized;
    private bool autoOpenPending;
    private bool hasDismissedInitial;
    private bool isOpen;
    private int currentPage;
    private int openedFrame = -1;
    private float previousTimeScale = 1f;
    private float openAnimT;
    private float nextPauseMenuLookupTime;
    private float nextCompletionViewLookupTime;

    public bool IsOpen => isOpen;
    public int CurrentPage => currentPage;
    public int TotalPages => PageCount;

    public void Initialize(
        TreasureDetector treasureDetector,
        DoorInteraction door,
        Level01UiSpriteFactory spriteFactory,
        Font font)
    {
        if (initialized) return;
        initialized = true;

        detector = treasureDetector;
        doorInteraction = door;
        sprites = spriteFactory;
        uiFont = font != null ? font : PlayerGuiFont.Load();

        CacheSceneReferences();
        BuildModalUi();
        BuildAllPageDiagrams();

        autoOpenPending = true;
    }

    private void Start()
    {
        if (!initialized) return;
        TryAutoOpenInitial();
    }

    private void TryAutoOpenInitial()
    {
        if (!autoOpenPending) return;
        if (IsBlockedByOtherUi()) return;

        // Wait until gameplay input is active (e.g., after PlayerPauseMenu.Start or passage fade-in veil)
        PlayerInputService input = PlayerInputService.Instance;
        if (input != null && input.Context != PlayerInputContext.Gameplay) return;

        autoOpenPending = false;

        // Open automatically upon entering Level01 fresh (before items are collected or battery inserted).
        bool alreadyProgressed =
            (detector != null && detector.CollectedSearchableCount > 0) ||
            (doorInteraction != null && doorInteraction.IsBatteryInserted);

        if (alreadyProgressed)
        {
            hasDismissedInitial = true;
            return;
        }

        Open(0);
    }

    private void Update()
    {
        if (!initialized) return;

        if (pauseMenu == null && Time.unscaledTime >= nextPauseMenuLookupTime)
        {
            nextPauseMenuLookupTime = Time.unscaledTime + 1.0f;
            CacheSceneReferences(searchPauseMenu: true, searchCompletionView: false);
        }
        if (completionView == null && doorInteraction != null && doorInteraction.IsOpen &&
            Time.unscaledTime >= nextCompletionViewLookupTime)
        {
            nextCompletionViewLookupTime = Time.unscaledTime + 0.5f;
            CacheSceneReferences(searchPauseMenu: false, searchCompletionView: true);
        }

        if (autoOpenPending)
        {
            TryAutoOpenInitial();
            if (isOpen) return;
        }

        PlayerInputService input = PlayerInputService.Instance;

        if (isOpen)
        {
            // Yield gracefully if Pause Menu or Level Completion takes over.
            if (IsBlockedByOtherUi())
            {
                CloseInternal(restoreGameplayInput: false, restoreTimeScale: false);
                return;
            }

            // If external flow (e.g., automated PlayMode tests or PauseMenu.Resume) explicitly restored
            // Gameplay + Locked cursor after our opening frame, yield without fighting input ownership.
            if (Time.frameCount > openedFrame &&
                input != null &&
                input.Context == PlayerInputContext.Gameplay &&
                PlayerCursor.LockState == CursorLockMode.Locked)
            {
                CloseInternal(restoreGameplayInput: false, restoreTimeScale: true);
                return;
            }

            UpdateOpenVisuals();
            HandleOpenKeyboardShortcuts();
            return;
        }

        // Closed state: allow opening anytime during Level01 gameplay by pressing [H].
        Keyboard kb = Keyboard.current;
        if (kb != null && kb.hKey.wasPressedThisFrame && CanOpenFromGameplay(input))
        {
            Open(0);
        }
    }

    public void Open(int startPage = 0)
    {
        if (!initialized || overlayRoot == null) return;
        if (IsBlockedByOtherUi()) return;

        currentPage = Mathf.Clamp(startPage, 0, PageCount - 1);
        if (!isOpen)
        {
            previousTimeScale = Time.timeScale > 0.001f ? Time.timeScale : 1f;
            Time.timeScale = 0f;
            isOpen = true;
            openedFrame = Time.frameCount;
            openAnimT = 0f;

            PlayerInputService input = PlayerInputService.Instance;
            if (input != null)
            {
                input.SetContext(PlayerInputContext.UI);
            }
            PlayerCursor.LockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        overlayRoot.SetActive(true);
        if (tutorialCanvas != null) tutorialCanvas.enabled = true;
        RefreshPageContent();
    }

    public void CloseFromKnowAlreadyButton()
    {
        if (!isOpen) return;
        hasDismissedInitial = true;
        CloseInternal(restoreGameplayInput: true, restoreTimeScale: true);
    }

    public void CloseFromLastPageButton()
    {
        if (!isOpen || currentPage < PageCount - 1) return;
        hasDismissedInitial = true;
        CloseInternal(restoreGameplayInput: true, restoreTimeScale: true);
    }

    public void NextPage()
    {
        if (!isOpen || currentPage >= PageCount - 1) return;
        currentPage++;
        RefreshPageContent();
    }

    public void PreviousPage()
    {
        if (!isOpen || currentPage <= 0) return;
        currentPage--;
        RefreshPageContent();
    }

    private void CloseInternal(bool restoreGameplayInput, bool restoreTimeScale)
    {
        if (!isOpen) return;
        isOpen = false;

        if (overlayRoot != null) overlayRoot.SetActive(false);
        if (tutorialCanvas != null) tutorialCanvas.enabled = false;

        if (restoreTimeScale)
        {
            Time.timeScale = previousTimeScale > 0.001f ? previousTimeScale : 1f;
        }

        if (restoreGameplayInput && !IsBlockedByOtherUi())
        {
            PlayerInputService input = PlayerInputService.Instance;
            if (input != null)
            {
                input.SetContext(PlayerInputContext.Gameplay);
            }
            PlayerCursor.LockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    private bool CanOpenFromGameplay(PlayerInputService input)
    {
        if (IsBlockedByOtherUi()) return false;
        if (input == null) return true;
        return input.Context == PlayerInputContext.Gameplay;
    }

    private bool IsBlockedByOtherUi()
    {
        if (pauseMenu != null && pauseMenu.State != PlayerMenuState.Playing) return true;
        if (completionView != null && completionView.Visible) return true;
        return false;
    }

    private void HandleOpenKeyboardShortcuts()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null || Time.frameCount == openedFrame) return;

        if (kb.leftArrowKey.wasPressedThisFrame && currentPage > 0)
        {
            PreviousPage();
        }
        else if (kb.rightArrowKey.wasPressedThisFrame && currentPage < PageCount - 1)
        {
            NextPage();
        }
        else if (hasDismissedInitial && (kb.hKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame))
        {
            CloseInternal(restoreGameplayInput: true, restoreTimeScale: true);
        }
    }

    private void UpdateOpenVisuals()
    {
        if (overlayGroup != null && openAnimT < 1f)
        {
            openAnimT = Mathf.MoveTowards(openAnimT, 1f, Time.unscaledDeltaTime * 7.5f);
            overlayGroup.alpha = Mathf.SmoothStep(0f, 1f, openAnimT);
        }

        // Subtle pulse on the last-page close button once unlocked
        if (currentPage == PageCount - 1 && lastPageCloseBorder != null)
        {
            float pulse = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 4.5f);
            lastPageCloseBorder.color = new Color(AccentEmerald.r, AccentEmerald.g, AccentEmerald.b, 0.55f + 0.45f * pulse);
        }
    }

    private void CacheSceneReferences(bool searchPauseMenu = true, bool searchCompletionView = true)
    {
        if (!searchPauseMenu && !searchCompletionView) return;
        GameObject[] roots = gameObject.scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (searchPauseMenu && pauseMenu == null)
            {
                pauseMenu = roots[i].GetComponentInChildren<PlayerPauseMenu>(true);
            }
            if (searchCompletionView && completionView == null)
            {
                completionView = roots[i].GetComponentInChildren<Level01CompletionView>(true);
            }
            if ((!searchPauseMenu || pauseMenu != null) && (!searchCompletionView || completionView != null))
            {
                break;
            }
        }
    }

    // -------------------------------------------------------------------------
    // UI Construction
    // -------------------------------------------------------------------------

    private void BuildModalUi()
    {
        GameObject canvasGo = new GameObject(
            "Level01_TriangulationTutorial_Canvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(transform, false);

        tutorialCanvas = canvasGo.GetComponent<Canvas>();
        tutorialCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // Above Level01 HUD (120), below PlayerMenuCanvas (500) and Level01CompletionCanvas (600)
        tutorialCanvas.sortingOrder = 420;
        tutorialCanvas.enabled = false;

        CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        // Fullscreen dimmed modal backdrop
        RectTransform overlayRect = CreateRect("TutorialOverlay", canvasGo.transform);
        StretchFull(overlayRect);
        overlayRoot = overlayRect.gameObject;
        overlayGroup = overlayRoot.AddComponent<CanvasGroup>();
        overlayGroup.alpha = 0f;

        Image dimBg = overlayRoot.AddComponent<Image>();
        dimBg.color = BackdropDimColor;
        dimBg.raycastTarget = true;

        // Center modal panel (940 x 720 at 1920x1080 reference)
        const float modalWidth = 940f;
        const float modalHeight = 720f;
        RectTransform panel = CreateRect("TutorialModalPanel", overlayRect);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
        panel.anchoredPosition = Vector2.zero;
        panel.sizeDelta = new Vector2(modalWidth, modalHeight);

        Image panelBg = panel.gameObject.AddComponent<Image>();
        panelBg.sprite = sprites.RoundedPanel;
        panelBg.type = Image.Type.Sliced;
        panelBg.color = ModalBgColor;

        Image panelBorder = CreateUiChild<Image>("PanelBorder", panel);
        StretchFull(panelBorder.rectTransform);
        panelBorder.sprite = sprites.RoundedBorder;
        panelBorder.type = Image.Type.Sliced;
        panelBorder.color = PanelBorderColor;
        panelBorder.raycastTarget = false;

        // Top accent glow line
        Image accentBar = CreateUiChild<Image>("TopAccentBar", panel);
        accentBar.sprite = sprites.PillPanel;
        accentBar.type = Image.Type.Sliced;
        accentBar.color = new Color(AccentCyan.r, AccentCyan.g, AccentCyan.b, 0.85f);
        accentBar.raycastTarget = false;
        RectTransform barRect = accentBar.rectTransform;
        barRect.anchorMin = new Vector2(0f, 1f);
        barRect.anchorMax = new Vector2(1f, 1f);
        barRect.pivot = new Vector2(0.5f, 1f);
        barRect.offsetMin = new Vector2(36f, -6f);
        barRect.offsetMax = new Vector2(-36f, -2f);

        // --- Header section ---
        RectTransform header = CreateRect("Header", panel);
        header.anchorMin = new Vector2(0f, 1f);
        header.anchorMax = new Vector2(1f, 1f);
        header.pivot = new Vector2(0.5f, 1f);
        header.anchoredPosition = new Vector2(0f, -18f);
        header.sizeDelta = new Vector2(-64f, 82f);

        // Left badge icon
        Image headerIcon = CreateUiChild<Image>("HeaderIcon", header);
        headerIcon.sprite = sprites.SonarIcon;
        headerIcon.color = AccentCyan;
        headerIcon.raycastTarget = false;
        RectTransform iconRect = headerIcon.rectTransform;
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0f, 0.5f);
        iconRect.anchoredPosition = new Vector2(0f, 0f);
        iconRect.sizeDelta = new Vector2(46f, 46f);

        headerCategoryText = CreateCrispText(
            "CategoryLabel", header, "第一關探測教學 · TRILATERATION GUIDE",
            14, FontStyle.Bold, TextAnchor.MiddleLeft,
            new Color(0.45f, 0.86f, 1.0f, 0.88f), new Vector2(540f, 22f), wrap: false);
        RectTransform catRect = headerCategoryText.rectTransform;
        catRect.anchorMin = catRect.anchorMax = new Vector2(0f, 1f);
        catRect.pivot = new Vector2(0f, 1f);
        catRect.anchoredPosition = new Vector2(60f, -6f);

        titleText = CreateCrispText(
            "TitleLabel", header, "什麼是三點定位？",
            30, FontStyle.Bold, TextAnchor.MiddleLeft,
            SoftTextColor, new Vector2(620f, 42f), wrap: false);
        RectTransform titleRect = titleText.rectTransform;
        titleRect.anchorMin = titleRect.anchorMax = new Vector2(0f, 0f);
        titleRect.pivot = new Vector2(0f, 0f);
        titleRect.anchoredPosition = new Vector2(60f, 8f);

        // Right side page counter + indicator dots
        pageCounterText = CreateCrispText(
            "PageCounter", header, "第 1 / 3 頁",
            17, FontStyle.Bold, TextAnchor.MiddleRight,
            AccentCyan, new Vector2(140f, 26f), wrap: false);
        RectTransform counterRect = pageCounterText.rectTransform;
        counterRect.anchorMin = counterRect.anchorMax = new Vector2(1f, 1f);
        counterRect.pivot = new Vector2(1f, 1f);
        counterRect.anchoredPosition = new Vector2(0f, -10f);

        RectTransform dotsRow = CreateRect("PageDots", header);
        dotsRow.anchorMin = dotsRow.anchorMax = new Vector2(1f, 0f);
        dotsRow.pivot = new Vector2(1f, 0f);
        dotsRow.anchoredPosition = new Vector2(0f, 14f);
        dotsRow.sizeDelta = new Vector2(112f, 14f);

        for (int i = 0; i < PageCount; i++)
        {
            Image dot = CreateUiChild<Image>("PageDot_" + (i + 1), dotsRow);
            dot.sprite = sprites.PillPanel;
            dot.type = Image.Type.Sliced;
            dot.raycastTarget = false;
            RectTransform dRect = dot.rectTransform;
            dRect.anchorMin = dRect.anchorMax = new Vector2(0f, 0.5f);
            dRect.pivot = new Vector2(0f, 0.5f);
            dRect.anchoredPosition = new Vector2(i * 38f, 0f);
            dRect.sizeDelta = new Vector2(30f, 8f);
            pageDots[i] = dot;
        }

        // Divider under header
        CreateHorizontalDivider("HeaderDivider", panel, -104f, 32f);

        // --- Diagram container ---
        RectTransform diagramFrame = CreateRect("DiagramFrame", panel);
        diagramFrame.anchorMin = diagramFrame.anchorMax = new Vector2(0.5f, 1f);
        diagramFrame.pivot = new Vector2(0.5f, 1f);
        diagramFrame.anchoredPosition = new Vector2(0f, -120f);
        diagramFrame.sizeDelta = new Vector2(modalWidth - 64f, 290f);

        Image diagBg = diagramFrame.gameObject.AddComponent<Image>();
        diagBg.sprite = sprites.RoundedPanel;
        diagBg.type = Image.Type.Sliced;
        diagBg.color = InnerCardBgColor;
        diagBg.raycastTarget = false;

        // Inner clipped viewport for 640x300 procedural diagram (rendered cleanly at 612x278 centered)
        RectTransform diagramViewport = CreateRect("DiagramViewport", diagramFrame);
        diagramViewport.anchorMin = diagramViewport.anchorMax = new Vector2(0.5f, 0.5f);
        diagramViewport.pivot = new Vector2(0.5f, 0.5f);
        diagramViewport.anchoredPosition = Vector2.zero;
        diagramViewport.sizeDelta = new Vector2(856f, 274f);
        diagramViewport.gameObject.AddComponent<RectMask2D>();

        diagramRawImage = CreateUiChild<RawImage>("DiagramGraphic", diagramViewport);
        StretchFull(diagramRawImage.rectTransform);
        diagramRawImage.raycastTarget = false;

        for (int p = 0; p < PageCount; p++)
        {
            RectTransform overlayGroupRect = CreateRect("DiagramLabels_Page" + (p + 1), diagramViewport);
            StretchFull(overlayGroupRect);
            pageDiagramOverlayGroups[p] = overlayGroupRect.gameObject;
            overlayGroupRect.gameObject.SetActive(false);
        }

        Image diagBorder = CreateUiChild<Image>("DiagramBorder", diagramFrame);
        StretchFull(diagBorder.rectTransform);
        diagBorder.sprite = sprites.RoundedBorder;
        diagBorder.type = Image.Type.Sliced;
        diagBorder.color = SubtleBorderColor;
        diagBorder.raycastTarget = false;

        // --- Explanation text card ---
        RectTransform textCard = CreateRect("ExplanationCard", panel);
        textCard.anchorMin = textCard.anchorMax = new Vector2(0.5f, 1f);
        textCard.pivot = new Vector2(0.5f, 1f);
        textCard.anchoredPosition = new Vector2(0f, -424f);
        textCard.sizeDelta = new Vector2(modalWidth - 64f, 186f);

        Image textCardBg = textCard.gameObject.AddComponent<Image>();
        textCardBg.sprite = sprites.RoundedPanel;
        textCardBg.type = Image.Type.Sliced;
        textCardBg.color = new Color(0.038f, 0.076f, 0.120f, 0.88f);
        textCardBg.raycastTarget = false;

        Image textCardBorder = CreateUiChild<Image>("TextCardBorder", textCard);
        StretchFull(textCardBorder.rectTransform);
        textCardBorder.sprite = sprites.RoundedBorder;
        textCardBorder.type = Image.Type.Sliced;
        textCardBorder.color = SubtleBorderColor;
        textCardBorder.raycastTarget = false;

        bodyHeadlineText = CreateCrispText(
            "BodyHeadline", textCard, "",
            20, FontStyle.Bold, TextAnchor.MiddleLeft,
            AccentCyan, new Vector2(modalWidth - 112f, 30f), wrap: false);
        RectTransform headRect = bodyHeadlineText.rectTransform;
        headRect.anchorMin = headRect.anchorMax = new Vector2(0f, 1f);
        headRect.pivot = new Vector2(0f, 1f);
        headRect.anchoredPosition = new Vector2(24f, -12f);

        bodyDescriptionText = CreateCrispText(
            "BodyDescription", textCard, "",
            17, FontStyle.Normal, TextAnchor.UpperLeft,
            SoftTextColor, new Vector2(modalWidth - 112f, 108f), wrap: true);
        bodyDescriptionText.lineSpacing = 1.26f;
        RectTransform descRect = bodyDescriptionText.rectTransform;
        descRect.anchorMin = descRect.anchorMax = new Vector2(0f, 1f);
        descRect.pivot = new Vector2(0f, 1f);
        descRect.anchoredPosition = new Vector2(24f, -46f);

        // Tip strip inside bottom of text card
        tipBannerText = CreateCrispText(
            "TipBanner", textCard, "",
            15, FontStyle.Bold, TextAnchor.MiddleLeft,
            AccentGold, new Vector2(modalWidth - 112f, 26f), wrap: false);
        RectTransform tipRect = tipBannerText.rectTransform;
        tipRect.anchorMin = tipRect.anchorMax = new Vector2(0f, 0f);
        tipRect.pivot = new Vector2(0f, 0f);
        tipRect.anchoredPosition = new Vector2(24f, 10f);

        // Divider above footer
        CreateHorizontalDivider("FooterDivider", panel, -624f, 32f);

        // --- Footer action bar ---
        RectTransform footer = CreateRect("Footer", panel);
        footer.anchorMin = new Vector2(0f, 0f);
        footer.anchorMax = new Vector2(1f, 0f);
        footer.pivot = new Vector2(0.5f, 0f);
        footer.anchoredPosition = new Vector2(0f, 20f);
        footer.sizeDelta = new Vector2(-64f, 62f);

        // Left button: ALWAYS visible and enabled on EVERY page ("我知道三點定位")
        knowAlreadyButton = CreateStyledButton(
            "KnowTrilaterationButton",
            footer,
            "我知道三點定位",
            new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f),
            Vector2.zero,
            new Vector2(220f, 52f),
            new Color(0.16f, 0.14f, 0.06f, 0.94f),
            new Color(AccentGold.r, AccentGold.g, AccentGold.b, 0.85f),
            AccentGold,
            18,
            out _, out _, out _);
        knowAlreadyButton.onClick.AddListener(CloseFromKnowAlreadyButton);

        // Right group: [上一頁] [下一頁] [完成閱讀・關閉 (僅最後一頁可按)]
        lastPageCloseButton = CreateStyledButton(
            "LastPageCloseButton",
            footer,
            "翻至末頁關閉",
            new Vector2(1f, 0.5f),
            new Vector2(1f, 0.5f),
            Vector2.zero,
            new Vector2(214f, 52f),
            DisabledBtnBg,
            SubtleBorderColor,
            DisabledBtnText,
            18,
            out lastPageCloseBg, out lastPageCloseBorder, out lastPageCloseLabel);
        lastPageCloseButton.onClick.AddListener(CloseFromLastPageButton);

        nextButton = CreateStyledButton(
            "NextPageButton",
            footer,
            "下一頁 >",
            new Vector2(1f, 0.5f),
            new Vector2(1f, 0.5f),
            new Vector2(-228f, 0f),
            new Vector2(140f, 52f),
            new Color(0.06f, 0.22f, 0.30f, 0.96f),
            AccentCyan,
            SoftTextColor,
            18,
            out nextButtonBg, out nextButtonBorder, out nextButtonLabel);
        nextButton.onClick.AddListener(NextPage);

        prevButton = CreateStyledButton(
            "PrevPageButton",
            footer,
            "< 上一頁",
            new Vector2(1f, 0.5f),
            new Vector2(1f, 0.5f),
            new Vector2(-382f, 0f),
            new Vector2(140f, 52f),
            DisabledBtnBg,
            SubtleBorderColor,
            DisabledBtnText,
            18,
            out prevButtonBg, out prevButtonBorder, out prevButtonLabel);
        prevButton.onClick.AddListener(PreviousPage);

        overlayRoot.SetActive(false);
    }

    private void RefreshPageContent()
    {
        if (pageCounterText != null)
        {
            pageCounterText.text = $"第 {currentPage + 1} / {PageCount} 頁";
        }

        for (int i = 0; i < PageCount; i++)
        {
            if (pageDots[i] != null)
            {
                pageDots[i].color = i == currentPage
                    ? AccentCyan
                    : (i < currentPage ? new Color(AccentEmerald.r, AccentEmerald.g, AccentEmerald.b, 0.65f)
                                       : new Color(0.20f, 0.34f, 0.46f, 0.55f));
            }
            if (pageDiagramOverlayGroups[i] != null)
            {
                pageDiagramOverlayGroups[i].SetActive(i == currentPage);
            }
        }

        if (diagramRawImage != null && pageDiagrams[currentPage] != null)
        {
            diagramRawImage.texture = pageDiagrams[currentPage];
        }

        string scanKey = GetBindingOrFallback("ScanAim", "滑鼠右鍵");
        string digKey = GetBindingOrFallback("Fire", "滑鼠左鍵");
        string interactKey = GetBindingOrFallback("Interact", "F");

        if (currentPage == 0)
        {
            titleText.text = "什麼是三點定位？";
            bodyHeadlineText.text = "用 3 個不同位置的距離圓圈，找出唯一共同交點";
            bodyHeadlineText.color = AccentCyan;
            bodyDescriptionText.text =
                "1. 第 1 次掃描（青藍圓）：只知道目標在半徑 d1 的圓周上，還無法確定方向。\n" +
                "2. 第 2 次掃描（翠綠圓）：換個位置再掃描，兩圓會交叉出 2 個可能的候選點。\n" +
                "3. 第 3 次掃描（琥珀圓）：走到不共線的第三點掃描，三圓唯一的共同交點就是目標位置！";
            tipBannerText.text = "[提示] 如果已經熟悉原理，隨時可直接點左下角「我知道三點定位」立即關閉教學。";
        }
        else if (currentPage == 1)
        {
            titleText.text = "看懂小地圖與三個距離";
            bodyHeadlineText.text = "左上角小地圖會自動替你畫出最近 3 次掃描圓";
            bodyHeadlineText.color = AccentEmerald;
            bodyDescriptionText.text =
                "1. 每次掃描後，小地圖會以你的站位為圓心、目標水平距離為半徑畫出彩色圓圈，並同步顯示在下方三格距離。\n" +
                "2. 掃描後請「往不同方向移動數公尺」再掃描，避免停在原地或走成一直線，三圓交點才會清晰。\n" +
                "3. 多個圓重疊處會亮起白色高亮交點；當距離縮短至 2.0 公尺以內時，數字變翠綠色即可挖掘！";
            tipBannerText.text = "[提示] 最多保留最近 3 筆掃描紀錄（藍 -> 綠 -> 黃），第 4 次掃描會自動覆蓋最舊的一筆。";
        }
        else
        {
            titleText.text = "第一關操作與通關流程";
            bodyHeadlineText.text = "掃描 -> 挖掘 9 項材料 -> 合成電池 -> 啟動北側大門";
            bodyHeadlineText.color = AccentGold;
            bodyDescriptionText.text =
                $"1. 聲納掃描：按【{scanKey}】發射掃描波記錄距離（每回收 1 項材料，掃描冷卻縮短 10%）。\n" +
                $"2. 挖掘材料：走到交點、距離小於 2 公尺時按【{digKey}】挖出材料（共 3 液體、3 金屬、3 電路板）。\n" +
                $"3. 合成開門：集齊 9 項材料後前往北側大門旁面板按【{interactKey}】合成電池，再按【{interactKey}】塞入供電！";
            tipBannerText.text = $"[提示] 遊玩途中隨時按【{OpenHotkeyLabel}】鍵，即可重新開啟這份三點定位教學。";

            if (page3ScanKeyLabel != null) page3ScanKeyLabel.text = scanKey;
            if (page3DigKeyLabel != null) page3DigKeyLabel.text = digKey;
            if (page3InteractKeyLabel != null) page3InteractKeyLabel.text = interactKey;
        }

        // Update navigation & last-page-only close button state
        bool hasPrev = currentPage > 0;
        bool isLastPage = currentPage >= PageCount - 1;

        prevButton.interactable = hasPrev;
        prevButtonBg.color = hasPrev ? new Color(0.08f, 0.16f, 0.24f, 0.94f) : DisabledBtnBg;
        prevButtonBorder.color = hasPrev ? PanelBorderColor : SubtleBorderColor;
        prevButtonLabel.color = hasPrev ? SoftTextColor : DisabledBtnText;

        nextButton.interactable = !isLastPage;
        nextButtonBg.color = !isLastPage ? new Color(0.06f, 0.24f, 0.34f, 0.96f) : DisabledBtnBg;
        nextButtonBorder.color = !isLastPage ? AccentCyan : SubtleBorderColor;
        nextButtonLabel.color = !isLastPage ? SoftTextColor : DisabledBtnText;

        lastPageCloseButton.interactable = isLastPage;
        lastPageCloseBg.color = isLastPage ? new Color(0.06f, 0.30f, 0.22f, 0.98f) : DisabledBtnBg;
        lastPageCloseBorder.color = isLastPage ? AccentEmerald : SubtleBorderColor;
        lastPageCloseLabel.color = isLastPage ? new Color(0.88f, 1f, 0.94f, 1f) : DisabledBtnText;
        lastPageCloseLabel.text = isLastPage ? "完成閱讀・關閉" : "翻至末頁關閉";
    }

    private static string GetBindingOrFallback(string actionName, string fallback)
    {
        string value = Level01Input.Binding(actionName);
        return string.IsNullOrEmpty(value) ? fallback : value;
    }

    // -------------------------------------------------------------------------
    // Procedural High-Resolution Diagrams + Crisp uGUI Callout Labels
    // -------------------------------------------------------------------------

    private void BuildAllPageDiagrams()
    {
        pageDiagrams[0] = BuildPage1TrilaterationDiagram(pageDiagramOverlayGroups[0].transform);
        pageDiagrams[1] = BuildPage2MinimapHudDiagram(pageDiagramOverlayGroups[1].transform);
        pageDiagrams[2] = BuildPage3WorkflowDiagram(pageDiagramOverlayGroups[2].transform);
    }

    private Texture2D BuildPage1TrilaterationDiagram(Transform labelsParent)
    {
        Texture2D tex = CreateDiagramTexture();
        Color32[] px = CreateRadarGridBackground();

        // 1:1 pixel geometry in 856x274 space (y=0 bottom, y=274 top) so every circle is mathematically round
        Vector2 target = new Vector2(468f, 140f);
        Vector2 p1 = new Vector2(342f, 192f); // Scan 1 (Cyan)
        Vector2 p2 = new Vector2(354f, 84f);  // Scan 2 (Emerald)
        Vector2 p3 = new Vector2(564f, 96f);  // Scan 3 (Amber)

        float r1 = Vector2.Distance(p1, target);
        float r2 = Vector2.Distance(p2, target);
        float r3 = Vector2.Distance(p3, target);

        // Second intersection of Circle 1 & Circle 2 (eliminated once Scan 3 is drawn)
        Vector2 falseCandidate = ComputeSecondCircleIntersection(p1, r1, p2, r2, target);

        Color c1 = Level01Minimap.ScanRingColors[0];
        Color c2 = Level01Minimap.ScanRingColors[1];
        Color c3 = Level01Minimap.ScanRingColors[2];

        // Dashed radius lines from each scan origin to target
        DrawDashedLine(px, p1, target, new Color(c1.r, c1.g, c1.b, 0.58f), 1.8f, 9f, 7f);
        DrawDashedLine(px, p2, target, new Color(c2.r, c2.g, c2.b, 0.58f), 1.8f, 9f, 7f);
        DrawDashedLine(px, p3, target, new Color(c3.r, c3.g, c3.b, 0.58f), 1.8f, 9f, 7f);

        // Draw 3 anti-aliased glowing scan circles
        DrawCircleRing(px, p1.x, p1.y, r1, c1, 2.2f, 6.0f);
        DrawCircleRing(px, p2.x, p2.y, r2, c2, 2.2f, 6.0f);
        DrawCircleRing(px, p3.x, p3.y, r3, c3, 2.2f, 6.0f);

        // Draw scan origin pins
        DrawPinDot(px, p1.x, p1.y, c1, 6.5f);
        DrawPinDot(px, p2.x, p2.y, c2, 6.5f);
        DrawPinDot(px, p3.x, p3.y, c3, 6.5f);

        // False 2-circle intersection marker (hollow ring + red X)
        DrawCircleRing(px, falseCandidate.x, falseCandidate.y, 10f, new Color(0.70f, 0.78f, 0.86f, 0.84f), 1.6f, 3.0f);
        DrawLine(px, falseCandidate + new Vector2(-5f, -5f), falseCandidate + new Vector2(5f, 5f), new Color(0.95f, 0.42f, 0.42f, 0.92f), 2.0f);
        DrawLine(px, falseCandidate + new Vector2(-5f, 5f), falseCandidate + new Vector2(5f, -5f), new Color(0.95f, 0.42f, 0.42f, 0.92f), 2.0f);

        // True triple intersection target beacon (glowing gold/white crosshair)
        DrawGlowDisc(px, target.x, target.y, 26f, new Color(1.0f, 0.88f, 0.40f, 0.52f));
        DrawCircleRing(px, target.x, target.y, 14f, Color.white, 2.0f, 5.0f);
        DrawPinDot(px, target.x, target.y, AccentGold, 6.0f);
        DrawLine(px, target + new Vector2(-22f, 0f), target + new Vector2(-9f, 0f), Color.white, 2.0f);
        DrawLine(px, target + new Vector2(9f, 0f), target + new Vector2(22f, 0f), Color.white, 2.0f);
        DrawLine(px, target + new Vector2(0f, -22f), target + new Vector2(0f, -9f), Color.white, 2.0f);
        DrawLine(px, target + new Vector2(0f, 9f), target + new Vector2(0f, 22f), Color.white, 2.0f);

        // Leader lines from labels to key points
        DrawLine(px, new Vector2(198f, falseCandidate.y), falseCandidate + new Vector2(-14f, 0f), new Color(0.95f, 0.56f, 0.56f, 0.70f), 1.6f);
        DrawLine(px, target + new Vector2(16f, 16f), new Vector2(594f, 218f), new Color(AccentGold.r, AccentGold.g, AccentGold.b, 0.75f), 1.8f);

        tex.SetPixels32(px);
        tex.Apply(false, false);

        // Crisp overlaid uGUI labels (~1.3x enlarged for easy reading) aligned to exact 856x274 anchors
        AddDiagramBadge(labelsParent, new Vector2(0.30f, 0.875f), "1. 掃描點 1 (d1)", c1);
        AddDiagramBadge(labelsParent, new Vector2(0.30f, 0.125f), "2. 掃描點 2 (d2)", c2);
        AddDiagramBadge(labelsParent, new Vector2(0.81f, 0.25f), "3. 掃描點 3 (d3)", c3);
        AddDiagramBadge(labelsParent, new Vector2(0.125f, falseCandidate.y / DiagramHeight), "僅兩圓交點（排除）", new Color(0.95f, 0.56f, 0.56f, 0.96f));
        AddDiagramBadge(labelsParent, new Vector2(0.815f, 0.80f), "三圓唯一交點 ＝ 目標", AccentGold);

        return tex;
    }

    private Texture2D BuildPage2MinimapHudDiagram(Transform labelsParent)
    {
        Texture2D tex = CreateDiagramTexture();
        Color32[] px = CreateRadarGridBackground();

        // Left side: Square minimap mockup frame (x: 46..240, y: 40..234 -> exact 194x194 square)
        const int mapX = 46;
        const int mapY = 40;
        const int mapSize = 194;
        DrawFilledRect(px, mapX, mapY, mapSize, mapSize, new Color(0.06f, 0.13f, 0.20f, 0.95f));
        DrawRectOutline(px, mapX, mapY, mapSize, mapSize, new Color(0.22f, 0.85f, 1.0f, 0.82f), 2.2f);
        // Inner Area 1 courtyard rectangle
        DrawRectOutline(px, mapX + 20, mapY + 20, mapSize - 40, mapSize - 40, new Color(0.26f, 0.78f, 0.95f, 0.45f), 1.5f);

        // Simulated 3 scan rings inside minimap
        Vector2 mapTarget = new Vector2(mapX + 114f, mapY + 110f);
        Vector2 m1 = new Vector2(mapX + 64f, mapY + 138f);
        Vector2 m2 = new Vector2(mapX + 72f, mapY + 60f);
        Vector2 m3 = new Vector2(mapX + 126f, mapY + 98f);

        Color c1 = Level01Minimap.ScanRingColors[0];
        Color c2 = Level01Minimap.ScanRingColors[1];
        Color c3 = Level01Minimap.ScanRingColors[2];

        DrawClippedCircleRing(px, m1.x, m1.y, Vector2.Distance(m1, mapTarget), c1, 1.8f, 4.5f, mapX + 3, mapY + 3, mapX + mapSize - 3, mapY + mapSize - 3);
        DrawClippedCircleRing(px, m2.x, m2.y, Vector2.Distance(m2, mapTarget), c2, 1.8f, 4.5f, mapX + 3, mapY + 3, mapX + mapSize - 3, mapY + mapSize - 3);
        DrawClippedCircleRing(px, m3.x, m3.y, Vector2.Distance(m3, mapTarget), c3, 2.0f, 4.5f, mapX + 3, mapY + 3, mapX + mapSize - 3, mapY + mapSize - 3);

        DrawPinDot(px, m1.x, m1.y, c1, 4.5f);
        DrawPinDot(px, m2.x, m2.y, c2, 4.5f);
        DrawPinDot(px, m3.x, m3.y, c3, 4.5f);
        DrawGlowDisc(px, mapTarget.x, mapTarget.y, 13f, new Color(1f, 0.98f, 0.85f, 0.86f));
        DrawPinDot(px, mapTarget.x, mapTarget.y, Color.white, 4.2f);

        // Right side: Three distance chips + Legend mapping (x: 298..826)
        Color[] chipColors = { c1, c2, c3 };
        int[] chipY = { 194, 130, 66 };
        const int chipX = 298;
        const int chipW = 528;
        const int chipH = 52;
        for (int i = 0; i < 3; i++)
        {
            DrawFilledRect(px, chipX, chipY[i], chipW, chipH, new Color(0.05f, 0.11f, 0.18f, 0.95f));
            DrawRectOutline(px, chipX, chipY[i], chipW, chipH, new Color(chipColors[i].r, chipColors[i].g, chipColors[i].b, 0.85f), 2.0f);
            DrawPinDot(px, chipX + 24f, chipY[i] + chipH * 0.5f, chipColors[i], 7.0f);
        }

        // Dashed connectors from minimap edge to the 3 distance chips
        DrawDashedLine(px, new Vector2(mapX + mapSize + 6f, 220f), new Vector2(chipX - 8f, 220f), new Color(c1.r, c1.g, c1.b, 0.75f), 1.8f, 7f, 5f);
        DrawDashedLine(px, new Vector2(mapX + mapSize + 6f, 156f), new Vector2(chipX - 8f, 156f), new Color(c2.r, c2.g, c2.b, 0.75f), 1.8f, 7f, 5f);
        DrawDashedLine(px, new Vector2(mapX + mapSize + 6f, 92f), new Vector2(chipX - 8f, 92f), new Color(c3.r, c3.g, c3.b, 0.75f), 1.8f, 7f, 5f);

        tex.SetPixels32(px);
        tex.Apply(false, false);

        float mapCenterX = (mapX + mapSize * 0.5f) / DiagramWidth;
        AddDiagramText(labelsParent, new Vector2(mapCenterX, 0.932f), "N  左上角雷達小地圖", 18, FontStyle.Bold, AccentCyan, TextAnchor.MiddleCenter, new Vector2(260f, 30f));
        AddDiagramText(labelsParent, new Vector2(mapCenterX, 0.072f), "白光交點 ＝ 建議前進方向", 17, FontStyle.Bold, SoftTextColor, TextAnchor.MiddleCenter, new Vector2(280f, 30f));

        float chipTextCenterX = (chipX + 46f + (chipW - 58f) * 0.5f) / DiagramWidth;
        AddDiagramText(labelsParent, new Vector2(chipTextCenterX, (chipY[0] + chipH * 0.5f) / DiagramHeight), "第 1 掃描（青藍圓）  12.4 m", 21, FontStyle.Bold, SoftTextColor, TextAnchor.MiddleLeft, new Vector2(464f, 38f));
        AddDiagramText(labelsParent, new Vector2(chipTextCenterX, (chipY[1] + chipH * 0.5f) / DiagramHeight), "第 2 掃描（翠綠圓）    7.8 m", 21, FontStyle.Bold, SoftTextColor, TextAnchor.MiddleLeft, new Vector2(464f, 38f));
        AddDiagramText(labelsParent, new Vector2(chipTextCenterX, (chipY[2] + chipH * 0.5f) / DiagramHeight), "第 3 掃描（2m 內）  1.6 m 可挖掘!", 21, FontStyle.Bold, AccentEmerald, TextAnchor.MiddleLeft, new Vector2(464f, 38f));

        float rightCenterX = (chipX + chipW * 0.5f) / DiagramWidth;
        AddDiagramText(labelsParent, new Vector2(rightCenterX, 0.105f),
            $"三個距離下方有 [ {OpenHotkeyLabel} ] 提示，隨時可重開本頁",
            18, FontStyle.Bold, AccentGold, TextAnchor.MiddleCenter, new Vector2(530f, 30f));

        return tex;
    }

    private Texture2D BuildPage3WorkflowDiagram(Transform labelsParent)
    {
        Texture2D tex = CreateDiagramTexture();
        Color32[] px = CreateRadarGridBackground();

        // 4 horizontal mission step cards cleanly spaced across 856x274
        Color[] stepColors = { AccentCyan, AccentEmerald, AccentGold, AccentEmerald };
        const int cardW = 184;
        const int cardH = 198;
        const int cardY = 60;
        int[] cardXs = { 18, 228, 438, 648 };

        for (int i = 0; i < 4; i++)
        {
            Color col = stepColors[i];
            DrawFilledRect(px, cardXs[i], cardY, cardW, cardH, new Color(0.05f, 0.10f, 0.16f, 0.96f));
            DrawRectOutline(px, cardXs[i], cardY, cardW, cardH, new Color(col.r, col.g, col.b, 0.80f), 2.0f);
            DrawFilledRect(px, cardXs[i] + 2, cardY + cardH - 7, cardW - 4, 5, new Color(col.r, col.g, col.b, 0.92f));
            DrawGlowDisc(px, cardXs[i] + cardW * 0.5f, cardY + 138f, 32f, new Color(col.r, col.g, col.b, 0.22f));

            if (i < 3)
            {
                float ax0 = cardXs[i] + cardW + 5f;
                float ax1 = cardXs[i + 1] - 5f;
                float ay = cardY + cardH * 0.5f;
                DrawLine(px, new Vector2(ax0, ay), new Vector2(ax1, ay), AccentCyan, 2.5f);
                DrawLine(px, new Vector2(ax1 - 6f, ay + 6f), new Vector2(ax1, ay), AccentCyan, 2.5f);
                DrawLine(px, new Vector2(ax1 - 6f, ay - 6f), new Vector2(ax1, ay), AccentCyan, 2.5f);
            }
        }

        // Bottom hotkey ribbon bar
        DrawFilledRect(px, 18, 10, 814, 38, new Color(0.04f, 0.12f, 0.18f, 0.92f));
        DrawRectOutline(px, 18, 10, 814, 38, new Color(AccentCyan.r, AccentCyan.g, AccentCyan.b, 0.45f), 1.5f);

        tex.SetPixels32(px);
        tex.Apply(false, false);

        Sprite[] stepSprites = { sprites.SonarIcon, sprites.RecycleIcon, sprites.BatteryIcon, sprites.GateIcon };
        string[] stepNums = { "STEP 1", "STEP 2", "STEP 3", "STEP 4" };
        string[] stepTitles = { "聲納掃描", "挖掘材料", "合成電池", "供電開門" };
        string[] stepSub = { "收集 3 筆距離", "距離 2 公尺內", "集齊 9 項材料", "塞入電池通關" };

        for (int i = 0; i < 4; i++)
        {
            float cx = (cardXs[i] + cardW * 0.5f) / DiagramWidth;
            Color col = stepColors[i];

            AddDiagramText(labelsParent, new Vector2(cx, 0.865f), stepNums[i], 17, FontStyle.Bold, col, TextAnchor.MiddleCenter, new Vector2(150f, 26f));

            Image iconImg = CreateUiChild<Image>("StepIcon_" + (i + 1), labelsParent);
            iconImg.sprite = stepSprites[i];
            iconImg.color = col;
            iconImg.raycastTarget = false;
            RectTransform ir = iconImg.rectTransform;
            ir.anchorMin = ir.anchorMax = new Vector2(cx, 0.722f);
            ir.pivot = new Vector2(0.5f, 0.5f);
            ir.anchoredPosition = Vector2.zero;
            ir.sizeDelta = new Vector2(38f, 38f);

            AddDiagramText(labelsParent, new Vector2(cx, 0.555f), stepTitles[i], 22, FontStyle.Bold, SoftTextColor, TextAnchor.MiddleCenter, new Vector2(168f, 32f));
            AddDiagramText(labelsParent, new Vector2(cx, 0.445f), stepSub[i], 17, FontStyle.Normal, MutedTextColor, TextAnchor.MiddleCenter, new Vector2(174f, 26f));

            Text keyLbl = AddDiagramBadge(labelsParent, new Vector2(cx, 0.308f),
                i == 0 ? "滑鼠右鍵" : (i == 1 ? "滑鼠左鍵" : (i == 2 ? "F" : "北側大門")), col);

            if (i == 0) page3ScanKeyLabel = keyLbl;
            else if (i == 1) page3DigKeyLabel = keyLbl;
            else if (i == 2) page3InteractKeyLabel = keyLbl;
        }

        AddDiagramText(labelsParent, new Vector2(0.5f, 0.106f),
            $"遊玩時隨時按 [ {OpenHotkeyLabel} ] 鍵開啟／關閉教學（提示位於小地圖三個距離下方）",
            18, FontStyle.Bold, new Color(0.75f, 0.94f, 1.0f, 0.96f), TextAnchor.MiddleCenter, new Vector2(800f, 30f));

        return tex;
    }

    // -------------------------------------------------------------------------
    // Pixel Drawing Primitives (Anti-aliased Software Vector Renderer)
    // -------------------------------------------------------------------------

    private Texture2D CreateDiagramTexture()
    {
        Texture2D tex = new Texture2D(DiagramWidth, DiagramHeight, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        ownedTextures.Add(tex);
        return tex;
    }

    private static Color32[] CreateRadarGridBackground()
    {
        Color32[] px = new Color32[DiagramWidth * DiagramHeight];
        Color topCol = new Color(0.032f, 0.068f, 0.112f, 1f);
        Color botCol = new Color(0.020f, 0.044f, 0.078f, 1f);
        Color gridCol = new Color(0.18f, 0.56f, 0.74f, 1f);

        for (int y = 0; y < DiagramHeight; y++)
        {
            float vy = (float)y / DiagramHeight;
            Color rowBase = Color.Lerp(botCol, topCol, vy);
            bool gridY = (y % 32 == 0);
            int row = y * DiagramWidth;
            for (int x = 0; x < DiagramWidth; x++)
            {
                Color c = rowBase;
                if (gridY || (x % 32 == 0))
                {
                    c = Color.Lerp(c, gridCol, 0.12f);
                }
                px[row + x] = (Color32)c;
            }
        }
        return px;
    }

    private static Vector2 ComputeSecondCircleIntersection(Vector2 c0, float r0, Vector2 c1, float r1, Vector2 knownHit)
    {
        Vector2 delta = c1 - c0;
        float d = delta.magnitude;
        if (d < 0.001f) return knownHit;
        float a = (r0 * r0 - r1 * r1 + d * d) / (2f * d);
        float hSq = Mathf.Max(0f, r0 * r0 - a * a);
        float h = Mathf.Sqrt(hSq);
        Vector2 mid = c0 + delta * (a / d);
        Vector2 perp = new Vector2(-delta.y, delta.x) * (h / d);
        Vector2 i1 = mid + perp;
        Vector2 i2 = mid - perp;
        return (Vector2.SqrMagnitude(i1 - knownHit) > Vector2.SqrMagnitude(i2 - knownHit)) ? i1 : i2;
    }

    private static void DrawCircleRing(Color32[] px, float cx, float cy, float radius, Color color, float coreHalfW, float glowHalfW)
    {
        DrawClippedCircleRing(px, cx, cy, radius, color, coreHalfW, glowHalfW, 0, 0, DiagramWidth - 1, DiagramHeight - 1);
    }

    private static void DrawClippedCircleRing(
        Color32[] px, float cx, float cy, float radius, Color color, float coreHalfW, float glowHalfW,
        int clipMinX, int clipMinY, int clipMaxX, int clipMaxY)
    {
        int minX = Mathf.Max(clipMinX, Mathf.FloorToInt(cx - radius - glowHalfW - 2f));
        int maxX = Mathf.Min(clipMaxX, Mathf.CeilToInt(cx + radius + glowHalfW + 2f));
        int minY = Mathf.Max(clipMinY, Mathf.FloorToInt(cy - radius - glowHalfW - 2f));
        int maxY = Mathf.Min(clipMaxY, Mathf.CeilToInt(cy + radius + glowHalfW + 2f));

        for (int y = minY; y <= maxY; y++)
        {
            float dy = (y + 0.5f) - cy;
            float dy2 = dy * dy;
            int row = y * DiagramWidth;
            for (int x = minX; x <= maxX; x++)
            {
                float dx = (x + 0.5f) - cx;
                float dist = Mathf.Sqrt(dx * dx + dy2);
                float delta = Mathf.Abs(dist - radius);
                if (delta > glowHalfW) continue;

                float core = 1f - SmoothStep(coreHalfW * 0.45f, coreHalfW + 0.85f, delta);
                float glow = (1f - SmoothStep(coreHalfW * 0.5f, glowHalfW, delta)) * 0.34f;
                float alpha = Mathf.Clamp01(Mathf.Max(core, glow)) * color.a;
                if (alpha <= 0.005f) continue;

                Color shaded = Color.Lerp(color, Color.white, core * 0.28f);
                BlendPixel(px, row + x, shaded, alpha);
            }
        }
    }

    private static void DrawPinDot(Color32[] px, float cx, float cy, Color color, float radius)
    {
        int minX = Mathf.Max(0, Mathf.FloorToInt(cx - radius - 2f));
        int maxX = Mathf.Min(DiagramWidth - 1, Mathf.CeilToInt(cx + radius + 2f));
        int minY = Mathf.Max(0, Mathf.FloorToInt(cy - radius - 2f));
        int maxY = Mathf.Min(DiagramHeight - 1, Mathf.CeilToInt(cy + radius + 2f));

        for (int y = minY; y <= maxY; y++)
        {
            float dy = (y + 0.5f) - cy;
            int row = y * DiagramWidth;
            for (int x = minX; x <= maxX; x++)
            {
                float dx = (x + 0.5f) - cx;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                if (r > radius + 1.5f) continue;

                float fill = 1f - SmoothStep(radius - 1.2f, radius + 0.6f, r);
                float core = 1f - SmoothStep(radius * 0.25f, radius * 0.55f, r);
                Color shaded = Color.Lerp(color, Color.white, core * 0.55f);
                BlendPixel(px, row + x, shaded, fill * color.a);
            }
        }
    }

    private static void DrawGlowDisc(Color32[] px, float cx, float cy, float radius, Color color)
    {
        int minX = Mathf.Max(0, Mathf.FloorToInt(cx - radius));
        int maxX = Mathf.Min(DiagramWidth - 1, Mathf.CeilToInt(cx + radius));
        int minY = Mathf.Max(0, Mathf.FloorToInt(cy - radius));
        int maxY = Mathf.Min(DiagramHeight - 1, Mathf.CeilToInt(cy + radius));

        for (int y = minY; y <= maxY; y++)
        {
            float dy = (y + 0.5f) - cy;
            int row = y * DiagramWidth;
            for (int x = minX; x <= maxX; x++)
            {
                float dx = (x + 0.5f) - cx;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                if (r >= radius) continue;
                float falloff = 1f - (r / radius);
                BlendPixel(px, row + x, color, falloff * falloff * color.a);
            }
        }
    }

    private static void DrawLine(Color32[] px, Vector2 a, Vector2 b, Color color, float thickness)
    {
        float halfW = thickness * 0.5f;
        int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - halfW - 2f));
        int maxX = Mathf.Min(DiagramWidth - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + halfW + 2f));
        int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - halfW - 2f));
        int maxY = Mathf.Min(DiagramHeight - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + halfW + 2f));

        Vector2 ab = b - a;
        float abLenSq = Mathf.Max(0.0001f, ab.sqrMagnitude);

        for (int y = minY; y <= maxY; y++)
        {
            int row = y * DiagramWidth;
            for (int x = minX; x <= maxX; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / abLenSq);
                float dist = Vector2.Distance(p, a + ab * t);
                if (dist > halfW + 1.2f) continue;
                float alpha = (1f - SmoothStep(halfW - 0.5f, halfW + 0.9f, dist)) * color.a;
                BlendPixel(px, row + x, color, alpha);
            }
        }
    }

    private static void DrawDashedLine(Color32[] px, Vector2 a, Vector2 b, Color color, float thickness, float dashLen, float gapLen)
    {
        Vector2 delta = b - a;
        float totalLen = delta.magnitude;
        if (totalLen < 0.01f) return;
        Vector2 dir = delta / totalLen;
        float cursor = 0f;
        while (cursor < totalLen)
        {
            float segEnd = Mathf.Min(totalLen, cursor + dashLen);
            DrawLine(px, a + dir * cursor, a + dir * segEnd, color, thickness);
            cursor = segEnd + gapLen;
        }
    }

    private static void DrawFilledRect(Color32[] px, int x0, int y0, int w, int h, Color color)
    {
        int minX = Mathf.Max(0, x0);
        int maxX = Mathf.Min(DiagramWidth - 1, x0 + w - 1);
        int minY = Mathf.Max(0, y0);
        int maxY = Mathf.Min(DiagramHeight - 1, y0 + h - 1);
        for (int y = minY; y <= maxY; y++)
        {
            int row = y * DiagramWidth;
            for (int x = minX; x <= maxX; x++)
            {
                BlendPixel(px, row + x, color, color.a);
            }
        }
    }

    private static void DrawRectOutline(Color32[] px, int x0, int y0, int w, int h, Color color, float thickness)
    {
        Vector2 bl = new Vector2(x0, y0);
        Vector2 br = new Vector2(x0 + w, y0);
        Vector2 tr = new Vector2(x0 + w, y0 + h);
        Vector2 tl = new Vector2(x0, y0 + h);
        DrawLine(px, bl, br, color, thickness);
        DrawLine(px, br, tr, color, thickness);
        DrawLine(px, tr, tl, color, thickness);
        DrawLine(px, tl, bl, color, thickness);
    }

    private static void BlendPixel(Color32[] px, int idx, Color src, float alpha)
    {
        if (alpha <= 0.002f) return;
        alpha = Mathf.Clamp01(alpha);
        Color32 dst = px[idx];
        float inv = 1f - alpha;
        float r = src.r * alpha + (dst.r / 255f) * inv;
        float g = src.g * alpha + (dst.g / 255f) * inv;
        float b = src.b * alpha + (dst.b / 255f) * inv;
        px[idx] = new Color32(
            (byte)Mathf.RoundToInt(Mathf.Clamp01(r) * 255f),
            (byte)Mathf.RoundToInt(Mathf.Clamp01(g) * 255f),
            (byte)Mathf.RoundToInt(Mathf.Clamp01(b) * 255f),
            255);
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    // -------------------------------------------------------------------------
    // UI Element Helpers (uGUI + 2x Supersampled Noto CJK)
    // -------------------------------------------------------------------------

    private static float EstimateTextWidth(string label, int fontSize)
    {
        if (string.IsNullOrEmpty(label)) return fontSize * 2f;
        float width = 0f;
        for (int i = 0; i < label.Length; i++)
        {
            width += label[i] > 127 ? fontSize * 1.04f : fontSize * 0.60f;
        }
        return width;
    }

    private Text AddDiagramBadge(Transform parent, Vector2 anchor01, string label, Color accent)
    {
        const int badgeFontSize = 17;
        RectTransform badge = CreateRect("Badge_" + label, parent);
        badge.anchorMin = badge.anchorMax = anchor01;
        badge.pivot = new Vector2(0.5f, 0.5f);
        badge.anchoredPosition = Vector2.zero;
        float estWidth = Mathf.Clamp(EstimateTextWidth(label, badgeFontSize) + 28f, 76f, 256f);
        badge.sizeDelta = new Vector2(estWidth, 34f);

        Image bg = badge.gameObject.AddComponent<Image>();
        bg.sprite = sprites.PillPanel;
        bg.type = Image.Type.Sliced;
        bg.color = new Color(0.03f, 0.07f, 0.12f, 0.94f);
        bg.raycastTarget = false;

        Image border = CreateUiChild<Image>("Border", badge);
        StretchFull(border.rectTransform);
        border.sprite = sprites.RoundedBorder;
        border.type = Image.Type.Sliced;
        border.color = new Color(accent.r, accent.g, accent.b, 0.82f);
        border.raycastTarget = false;

        Text txt = CreateCrispText("Text", badge, label, badgeFontSize, FontStyle.Bold, TextAnchor.MiddleCenter,
            accent, new Vector2(estWidth - 10f, 30f), wrap: false);
        txt.rectTransform.anchorMin = txt.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        txt.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        txt.rectTransform.anchoredPosition = Vector2.zero;
        return txt;
    }

    private Text AddDiagramText(
        Transform parent, Vector2 anchor01, string content, int fontSize,
        FontStyle style, Color color, TextAnchor alignment, Vector2 size)
    {
        Text txt = CreateCrispText("Label", parent, content, fontSize, style, alignment, color, size, wrap: false);
        RectTransform rt = txt.rectTransform;
        rt.anchorMin = rt.anchorMax = anchor01;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        return txt;
    }

    private Button CreateStyledButton(
        string name,
        Transform parent,
        string label,
        Vector2 anchor,
        Vector2 pivot,
        Vector2 anchoredPos,
        Vector2 size,
        Color bgColor,
        Color borderColor,
        Color textColor,
        int fontSize,
        out Image bgImage,
        out Image borderImage,
        out Text labelText)
    {
        RectTransform rect = CreateRect(name, parent);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = anchoredPos;
        rect.sizeDelta = size;

        bgImage = rect.gameObject.AddComponent<Image>();
        bgImage.sprite = sprites.RoundedPanel;
        bgImage.type = Image.Type.Sliced;
        bgImage.color = bgColor;
        bgImage.raycastTarget = true;

        borderImage = CreateUiChild<Image>("Border", rect);
        StretchFull(borderImage.rectTransform);
        borderImage.sprite = sprites.RoundedBorder;
        borderImage.type = Image.Type.Sliced;
        borderImage.color = borderColor;
        borderImage.raycastTarget = false;

        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = bgImage;
        ColorBlock cb = button.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(1.16f, 1.16f, 1.16f, 1f);
        cb.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
        cb.selectedColor = new Color(1.08f, 1.08f, 1.08f, 1f);
        cb.disabledColor = new Color(0.85f, 0.85f, 0.85f, 0.85f);
        cb.fadeDuration = 0.08f;
        button.colors = cb;

        labelText = CreateCrispText("Label", rect, label, fontSize, FontStyle.Bold, TextAnchor.MiddleCenter,
            textColor, new Vector2(size.x - 16f, size.y - 8f), wrap: false);
        labelText.rectTransform.anchorMin = labelText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        labelText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        labelText.rectTransform.anchoredPosition = Vector2.zero;

        return button;
    }

    private void CreateHorizontalDivider(string name, Transform parent, float topOffsetY, float horizontalMargin)
    {
        Image line = CreateUiChild<Image>(name, parent);
        line.color = new Color(0.22f, 0.72f, 0.90f, 0.24f);
        line.raycastTarget = false;
        RectTransform rt = line.rectTransform;
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.offsetMin = new Vector2(horizontalMargin, topOffsetY - 1.5f);
        rt.offsetMax = new Vector2(-horizontalMargin, topOffsetY);
    }

    private Text CreateCrispText(
        string name,
        Transform parent,
        string content,
        int visualFontSize,
        FontStyle style,
        TextAnchor alignment,
        Color color,
        Vector2 visualSize,
        bool wrap)
    {
        Text text = CreateUiChild<Text>(name, parent);
        text.font = uiFont;
        text.text = content;
        text.fontSize = visualFontSize * 2;
        text.fontStyle = style;
        text.alignment = alignment;
        text.color = color;
        text.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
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
        if (isOpen)
        {
            isOpen = false;
            if (Time.timeScale <= 0.001f)
            {
                Time.timeScale = previousTimeScale > 0.001f ? previousTimeScale : 1f;
            }
        }

        for (int i = 0; i < ownedTextures.Count; i++)
        {
            if (ownedTextures[i] != null) Destroy(ownedTextures[i]);
        }
        ownedTextures.Clear();
    }
}
