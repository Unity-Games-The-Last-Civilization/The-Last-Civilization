using System;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 箱子說明機：按互動鍵顯示每種箱子的圖案與作用，不提供任何位置資訊。
/// 類別名稱沿用舊的星星偵測圖，因為場景、星星平台與測試都以這個名稱引用它。
/// </summary>
public sealed class StarDetectorMap : MonoBehaviour, IPlayerInteractable
{
    // 星星平台與 ◇ 指標仍用這個範圍判斷星星箱是否在房間內。
    private const float MinX = 0.496f;
    private const float MaxX = 24.496f;
    private const float MinZ = 5.021f;
    private const float MaxZ = 28.482f;

    private const float PanelWidth = 760f;
    private const float PanelHeight = 660f;
    private const float ReopenDelay = 0.3f;

    private PlayerInputService input;
    private InputAction closeInteract;
    private Canvas canvas;
    private CanvasScaler scaler;
    private RectTransform viewport;
    private RectTransform panel;
    private ScrollRect scroll;
    private EcoAdventureRuntime suppressedQuickbar;
    private int layoutWidth = -1, layoutHeight = -1;
    private float nextOpenTime;
    private float previousTimeScale;
    private int openedFrame;
    private bool isOpen;
    private bool closeRequested;

    public string Prompt => "查看箱子說明";

    public bool CanInteract(GameObject player)
    {
        Level02BoxCarryController interactor = player != null ? player.GetComponent<Level02BoxCarryController>() : null;
        return !isOpen && interactor != null && interactor.HeldBox == null;
    }

    public void Interact(GameObject player)
    {
        // 短暫間隔可避免關閉時的同一次按鍵又把說明打開。
        if (!CanInteract(player) || Time.realtimeSinceStartup < nextOpenTime) return;
        input = PlayerInputService.Instance;
        if (input == null || input.Context != PlayerInputContext.Gameplay) return;
        BuildView();
        previousTimeScale = Time.timeScale;
        isOpen = true;
        openedFrame = Time.frameCount;
        canvas.gameObject.SetActive(true);
        suppressedQuickbar = EcoAdventureRuntime.Instance;
        if (suppressedQuickbar) suppressedQuickbar.SuppressQuickbar(this);
        ResizeView();
        input.UiCancelPressed += Close;
        input.SetContext(PlayerInputContext.UI);
        closeInteract = new InputAction("Level02CloseBoxGuide", InputActionType.Button);
        var interaction = input.Actions.FindAction("Gameplay/Interact", true);
        foreach (var binding in interaction.bindings)
            if (!binding.isComposite && !binding.isPartOfComposite && !string.IsNullOrEmpty(binding.effectivePath))
                closeInteract.AddBinding(binding.effectivePath);
        closeInteract.performed += OnCloseInteract;
        closeInteract.Enable();
        Time.timeScale = 0f;
        PlayerCursor.LockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void Update()
    {
        // Input System callbacks finish before Update; dispose only after the callback returns.
        if (closeRequested) { closeRequested = false; Close(); }
        if (isOpen && (layoutWidth != Screen.width || layoutHeight != Screen.height)) ResizeView();
    }

    private void OnCloseInteract(InputAction.CallbackContext context)
    {
        if (isOpen && Time.frameCount > openedFrame) closeRequested = true;
    }

    private void OnDisable()
    {
        if (isOpen) Close();
    }

    private void OnDestroy()
    {
        if (isOpen) Close();
        if (canvas != null) Destroy(canvas.gameObject);
    }

    private void Close()
    {
        if (!isOpen) return;
        closeRequested = false;
        isOpen = false;
        if (suppressedQuickbar) suppressedQuickbar.RestoreQuickbar(this);
        suppressedQuickbar = null;
        if (closeInteract != null) { closeInteract.performed -= OnCloseInteract; closeInteract.Dispose(); closeInteract = null; }
        if (input != null) input.UiCancelPressed -= Close;
        if (canvas != null) canvas.gameObject.SetActive(false);
        Time.timeScale = previousTimeScale;
        if (input != null && input.Context == PlayerInputContext.UI)
            input.SetContext(PlayerInputContext.Gameplay);
        PlayerCursor.LockState = CursorLockMode.Locked;
        Cursor.visible = false;
        nextOpenTime = Time.realtimeSinceStartup + ReopenDelay;
    }

    public static bool IsInsideRoom(Vector3 point) => point.x >= MinX && point.x <= MaxX &&
        point.z >= MinZ && point.z <= MaxZ;

    private void BuildView()
    {
        if (canvas != null) return;
        GameObject root = new GameObject("Level02BoxGuideCanvas", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;

        Image backdrop = CreateImage("Backdrop", root.transform, new Color(0.015f, 0.025f, 0.03f, 0.94f));
        Stretch(backdrop.rectTransform);
        Image view = CreateImage("GuideViewport", backdrop.transform, new Color(0f, 0f, 0f, 0.01f));
        viewport = view.rectTransform;
        view.gameObject.AddComponent<RectMask2D>();
        scroll = view.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 36f;
        Image board = CreateImage("GuidePanel", view.transform, new Color(0.07f, 0.11f, 0.12f, 1f));
        panel = board.rectTransform;
        SetCentered(panel, new Vector2(PanelWidth, PanelHeight), Vector2.zero);
        scroll.content = panel;

        CreateText("Title", panel, "箱子說明", 34, Color.white,
            new Vector2(700f, 50f), new Vector2(0f, 290f), TextAnchor.MiddleCenter);
        AddRow(0, "TapeSide", "普通箱", "沒有特殊作用，也不能放進循環桶。", new Color(0.86f, 0.80f, 0.70f));
        AddRow(1, "StarSide", "星星箱", "全部放上星星平台，就能開啟出口鐵捲門。", new Color(1f, 0.82f, 0.25f));
        AddRow(2, "LightMark", "環保箱", "放進循環桶，環境會變亮一階，最多 5 階。", new Color(1f, 0.95f, 0.62f));
        AddRow(3, "DetectorMark", "回收箱", "放進循環桶，會用 ◇ 標出一個隨機星星箱的位置。\n按 F2 可隱藏或顯示 ◇。", new Color(0.47f, 1f, 0.81f));
        CreateText("Instructions", panel, "互動鍵 / Esc 關閉", 20, new Color(0.75f, 0.82f, 0.82f),
            new Vector2(700f, 32f), new Vector2(0f, -299f), TextAnchor.MiddleCenter);
        root.SetActive(false);
    }

    private void AddRow(int index, string textureName, string title, string effect, Color titleColor)
    {
        Image row = CreateImage("Row_" + textureName, panel, new Color(0.11f, 0.17f, 0.18f, 1f));
        SetCentered(row.rectTransform, new Vector2(700f, 122f), new Vector2(0f, 192f - index * 132f));
        Texture texture = FindBoxTexture(textureName);
        if (texture != null)
        {
            GameObject picture = new GameObject("Picture", typeof(RectTransform), typeof(RawImage));
            picture.transform.SetParent(row.transform, false);
            RawImage image = picture.GetComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
            SetCentered(image.rectTransform, new Vector2(102f, 102f), new Vector2(-287f, 0f));
        }
        CreateText("Name", row.transform, title, 28, titleColor,
            new Vector2(550f, 40f), new Vector2(60f, 33f), TextAnchor.MiddleLeft);
        CreateText("Effect", row.transform, effect, 21, Color.white,
            new Vector2(550f, 66f), new Vector2(60f, -21f), TextAnchor.MiddleLeft);
    }

    // 直接取用場景內箱子的貼圖，說明圖案就會與實際箱子一致；已投入循環桶的箱子是停用狀態，也要一併搜尋。
    private static Texture FindBoxTexture(string textureName)
    {
        foreach (MeshRenderer candidate in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            foreach (Material material in candidate.sharedMaterials)
            {
                if (material == null || !material.HasProperty("_MainTex")) continue;
                Texture texture = material.mainTexture;
                if (texture != null && string.Equals(texture.name, textureName, StringComparison.Ordinal)) return texture;
            }
        Debug.LogWarning("Box guide picture not found: " + textureName);
        return null;
    }

    private void ResizeView()
    {
        if (!viewport || !panel) return;
        layoutWidth = Screen.width; layoutHeight = Screen.height;
        float availableWidth = Mathf.Max(1f, layoutWidth * 0.9f);
        float availableHeight = Mathf.Max(1f, layoutHeight * 0.9f);
        // 小視窗維持可讀字級；若仍放不下，使用捲動檢視完整內容。
        float scale = Mathf.Clamp(Mathf.Min(availableWidth / PanelWidth, availableHeight / PanelHeight), 0.6f, 2f);
        scaler.scaleFactor = scale;
        SetCentered(viewport, new Vector2(Mathf.Min(availableWidth / scale, PanelWidth),
            Mathf.Min(availableHeight / scale, PanelHeight)), Vector2.zero);
        scroll.StopMovement();
        // 放不下時從標題開始顯示。
        panel.anchoredPosition = new Vector2(0f, (viewport.sizeDelta.y - PanelHeight) * 0.5f);
    }

    private static Image CreateImage(string name, Transform parent, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.color = color;
        return image;
    }

    private static Text CreateText(string name, Transform parent, string content, int size, Color color,
        Vector2 dimensions, Vector2 position, TextAnchor alignment)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        Text label = go.GetComponent<Text>();
        label.font = PlayerGuiFont.Load();
        label.text = content;
        label.fontSize = size;
        label.color = color;
        label.alignment = alignment;
        label.raycastTarget = false;
        // 中文字型行高較大，避免文字框略矮時整行被隱藏。
        label.verticalOverflow = VerticalWrapMode.Overflow;
        SetCentered(label.rectTransform, dimensions, position);
        return label;
    }

    private static void SetCentered(RectTransform rect, Vector2 size, Vector2 position)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
