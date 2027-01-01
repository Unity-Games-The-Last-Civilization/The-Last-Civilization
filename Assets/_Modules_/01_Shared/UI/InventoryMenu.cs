using System;
using System.Collections.Generic;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Item = EcoAdventureRuntime.InventoryItem;

// InventoryItem owns both quantity and location. Widgets never move data before release.
internal sealed class InventoryMenu
{
    private readonly EcoAdventureRuntime owner;
    private readonly RectTransform window, bar, surface, tip;
    private readonly Text tipLabel, carryLabel;
    private readonly RawImage ghost;
    private readonly Button clear;
    private readonly Cell[] cells = new Cell[EcoAdventureRuntime.SlotCount];
    private readonly Cell[] quick = new Cell[EcoAdventureRuntime.QuickCount];
    private readonly Dictionary<string, Texture2D> icons = new Dictionary<string, Texture2D>();
    private int hover = -1, pressed = -1;
    private Item hoveredItem, pressedItem;
    private Mouse gestureMouse;
    private Vector2 origin;
    private float entered;
    private bool dragging;

    private sealed class Cell
    {
        internal readonly RectTransform rect;
        private readonly Image frame, face;
        internal readonly RawImage icon;
        private readonly Text count;
        private int previousCount = -1;
        internal Cell(Transform parent, string name, float x, float y, float size)
        {
            rect = FieldMenu.Rect(parent, name, x, y, size, size);
            frame = rect.gameObject.AddComponent<Image>();
            face = FieldMenu.Rect(rect, "Inset", 3, 3, size-6, size-6).gameObject.AddComponent<Image>();
            icon = FieldMenu.Rect(rect, "Item", 11, 11, size-22, size-22).gameObject.AddComponent<RawImage>();
            count = FieldMenu.Label(rect, "", 3, size-31, size-10, 28, 20, Color.white, TextAnchor.LowerRight);
            count.fontStyle = FontStyle.Bold;
            count.horizontalOverflow = HorizontalWrapMode.Overflow;
            count.gameObject.AddComponent<Outline>().effectColor = Color.black;
            icon.raycastTarget = face.raycastTarget = false;
        }

        internal void Paint(Texture texture, int amount, bool selected, bool over, bool down)
        {
            frame.color = selected ? FieldMenu.Gold : over ? FieldMenu.Muted : new Color32(78,78,74,255);
            face.color = down ? new Color32(101,79,28,255) : over ? new Color32(58,57,51,255) :
                selected ? new Color32(49,43,29,255) : new Color32(29,30,32,255);
            icon.texture = texture;
            icon.enabled = texture;
            if (amount == previousCount) return;
            previousCount = amount;
            count.text = amount > 1 ? amount.ToString() : "";
        }
    }

    private static RectTransform CanvasRoot(Transform parent, string name, int order)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(parent, false);
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = order;
        var scale = go.GetComponent<CanvasScaler>();
        scale.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scale.referenceResolution = new Vector2(1672, 941);
        scale.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        go.SetActive(false);
        return (RectTransform)go.transform;
    }

    public InventoryMenu(EcoAdventureRuntime owner, Action close)
    {
        this.owner = owner;
        bar = CanvasRoot(owner.transform, "InventoryHotbar", 10);
        var strip = FieldMenu.Rect(bar, "Belt", 0, 18, 420, 78);
        strip.anchorMin = strip.anchorMax = strip.pivot = new Vector2(.5f, 0);
        strip.anchoredPosition = new Vector2(0, 18);
        for (int i = 0; i < quick.Length; ++i)
            quick[i] = new Cell(strip, "Quick" + (i+1), i*86, 0, 76);

        window = CanvasRoot(owner.transform, "InventoryMenu", 32000);
        window.gameObject.AddComponent<GraphicRaycaster>();
        window.gameObject.AddComponent<Image>().color = new Color(0,0,0,.79f);
        surface = FieldMenu.Rect(window, "Surface", 0, 0, 1048, 846);
        surface.anchorMin = surface.anchorMax = surface.pivot = Vector2.one * .5f;
        surface.gameObject.AddComponent<Image>().color = new Color32(16,17,18,255);
        FieldMenu.Rect(surface, "Accent", 42, 38, 7, 52).gameObject.AddComponent<Image>().color = FieldMenu.Gold;
        FieldMenu.Label(surface, "背包", 69, 28, 140, 68, 38, FieldMenu.Gold).fontStyle = FontStyle.Bold;
        FieldMenu.Label(surface, "INVENTORY   /   36", 181, 40, 300, 52, 20, FieldMenu.Muted);
        carryLabel = FieldMenu.Label(surface, "", 450, 34, 414, 56, 23, Color.white, TextAnchor.MiddleRight);
        for (int i = 0; i < 5; i++)
        {
            var stripe = FieldMenu.Rect(surface, "Stripe", 916 + i * 19, 48, 11, 32);
            stripe.localRotation = Quaternion.Euler(0, 0, -30);
            stripe.gameObject.AddComponent<Image>().color = new Color32(187, 138, 23, 255);
        }
        for (int i = 0; i < 36; i++)
            cells[5+i] = new Cell(surface, "Pack" + (i+1), 42 + (i%9)*108, 119 + (i/9)*108, 100);
        FieldMenu.Label(surface, "快捷欄    QUICK ACCESS", 42, 563, 500, 42, 21, FieldMenu.Gold);
        FieldMenu.Rect(surface, "Rule", 338, 584, 668, 1).gameObject.AddComponent<Image>().color = new Color(1,1,1,.24f);
        for (int i = 0; i < quick.Length; i++)
            cells[i] = new Cell(surface, "Slot" + (i+1), 42 + i*108, 622, 100);
        clear = FieldMenu.ActionButton(surface, "Unequip", "清空目前快捷欄", 638, 646, 368, 54,
            () => { if (!owner.AssignQuickSlot(owner.selectedSlot, null)) owner.Notify("背包已滿"); });
        FieldMenu.Label(surface, "拖曳移動或交換    /    點選物品裝備", 42, 752, 630, 58, 21, FieldMenu.Muted);
        FieldMenu.ActionButton(surface, "Close", "關閉", 738, 750, 268, 58, close);
        ghost = FieldMenu.Rect(window, "Drag", 0, 0, 80, 80).gameObject.AddComponent<RawImage>();
        ghost.raycastTarget = false;
        ghost.enabled = false;
        tip = FieldMenu.Rect(window, "Tooltip", 0, 0, 340, 64);
        var box = tip.gameObject.AddComponent<Image>();
        box.color = new Color32(5,6,8,252);
        box.raycastTarget = false;
        tipLabel = FieldMenu.Label(tip, "", 16, 0, 308, 64, 23, FieldMenu.Gold, TextAnchor.MiddleCenter);
        tip.gameObject.SetActive(false);
    }

    private Texture Icon(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (!icons.TryGetValue(id, out var image))
            icons[id] = image = Resources.Load<Texture2D>("BagIcons/" + id);
        return image;
    }

    public void Show()
    {
        bar.gameObject.SetActive(false);
        window.gameObject.SetActive(true);
        if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        Paint(cells);
    }

    private void Cancel()
    {
        gestureMouse = null;
        pressed = hover = -1;
        hoveredItem = pressedItem = null;
        dragging = ghost.enabled = false;
        tip.gameObject.SetActive(false);
    }

    public void Hide()
    {
        Cancel();
        window.gameObject.SetActive(false);
    }

    public void Tick(bool visible)
    {
        bool open = window.gameObject.activeSelf;
        bool showBar = !open && visible && !owner.QuickbarSuppressed;
        if (bar.gameObject.activeSelf != showBar) bar.gameObject.SetActive(showBar);
        if (open)
        {
            var mouse = gestureMouse ?? Mouse.current;
            if (mouse == null || !mouse.added || mouse.rightButton.wasPressedThisFrame) Cancel();
            else Pointer(mouse);
            Paint(cells);
        }
        else if (showBar) Paint(quick);
    }

    private void Paint(Cell[] widgets)
    {
        var recycle = SDGAdventure.Level04.Level04RecycleController.Instance;
        var carried = recycle ? recycle.Carried : null;
        if (widgets == cells)
        {
            carryLabel.text = carried ? "任務攜帶中" : "";
            clear.interactable = !carried && owner.ItemAt(owner.selectedSlot) != null;
        }
        for (int i = 0; i < widgets.Length; i++)
        {
            var item = owner.ItemAt(i);
            bool selected = owner.selectedSlot == i;
            bool physical = selected && carried;
            bool hideSource = widgets == cells && dragging && i == pressed;
            widgets[i].Paint(hideSource ? null : Icon(physical ? "carry_" + carried.itemType : item?.id),
                hideSource ? 0 : (physical ? 1 : item?.quantity ?? 0), selected, hover == i, pressed == i);
        }
    }

    // Keep tracking the device that started this gesture until release or cancellation.
    private void Pointer(Mouse mouse)
    {
        var screen = mouse.position.ReadValue();
        int index = -1;
        for (int i = 0; i < cells.Length; i++)
            if (RectTransformUtility.RectangleContainsScreenPoint(cells[i].rect, screen))
            { index = i; break; }
        var item = owner.ItemAt(index);
        var recycler = SDGAdventure.Level04.Level04RecycleController.Instance;
        var carried = recycler ? recycler.Carried : null;
        if (hover != index || hoveredItem != item)
        {
            hover = index;
            hoveredItem = item;
            entered = Time.unscaledTime;
            tip.gameObject.SetActive(false);
        }
        RectTransformUtility.ScreenPointToLocalPointInRectangle(window, screen, null, out var point);
        point -= new Vector2(window.rect.xMin, window.rect.yMax);
        if (mouse.leftButton.wasPressedThisFrame && index >= 0 && !carried)
        {
            gestureMouse = mouse;
            pressed = index;
            pressedItem = item;
            origin = screen;
            tip.gameObject.SetActive(false);
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        }
        if (pressed >= 0)
        {
            if (carried || owner.ItemAt(pressed) != pressedItem) { Cancel(); return; }
            if (pressedItem != null && (screen-origin).sqrMagnitude >= 36) dragging = true;
            if (dragging)
            {
                ghost.texture = Icon(pressedItem.id);
                ghost.enabled = ghost.texture;
                ghost.rectTransform.anchoredPosition = point + new Vector2(-40,40);
            }
            if (mouse.leftButton.wasReleasedThisFrame)
            {
                if (dragging)
                {
                    if (index >= 0) owner.MoveStack(pressed, index);
                    else if (RectTransformUtility.RectangleContainsScreenPoint(window, screen) &&
                        !RectTransformUtility.RectangleContainsScreenPoint(surface, screen))
                        owner.TryDropFromInventory(pressed, pressedItem);
                }
                else if (index == pressed)
                {
                    if (index < quick.Length) owner.selectedSlot = index;
                    else if (item != null) owner.MoveStack(index, owner.selectedSlot);
                }
                Cancel();
            }
            else if (!mouse.leftButton.isPressed) Cancel();
            return;
        }
        if (index < 0 || Time.unscaledTime - entered < .5f) return;
        string name = carried && index == owner.selectedSlot ?
            SDGAdventure.Level04.Level04RecycleController.ItemName(carried.itemType) : item?.name;
        if (string.IsNullOrEmpty(name)) return;
        tipLabel.text = name;
        var center = (Vector2)cells[index].rect.TransformPoint(cells[index].rect.rect.center);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(window, center, null, out var local);
        float x = local.x - window.rect.xMin;
        float y = local.y - window.rect.yMax;
        tip.anchoredPosition = new Vector2(Mathf.Clamp(x-170,8,window.rect.width-348),
            y > -132 ? y-62 : y+126);
        tip.gameObject.SetActive(true);
    }
}
