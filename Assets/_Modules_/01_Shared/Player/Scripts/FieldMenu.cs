using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SDGAdventure.SharedPlayer
{
    // Both panels use the same reference resolution and artwork as the pause screen.
    public sealed class FieldMenu
    {
        public static readonly Color Gold = new Color32(255, 194, 30, 255);
        public static readonly Color Muted = new Color32(194, 193, 184, 255);
        public readonly RectTransform Panel, Content;
        public readonly GameObject Root;
        private readonly ScrollRect scroll;
        private readonly Text status;

        public FieldMenu(Transform parent, string name, string title, string english, Action close)
        {
            Root = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            Root.transform.SetParent(parent, false);
            Root.SetActive(false);
            Canvas canvas = Root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var scaler = Root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1672, 941);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            var shade = Root.AddComponent<Image>();
            shade.color = new Color(0, 0, 0, .78f);
            Panel = Rect(Root.transform, "Surface", 0, 0, 1056, 800);
            Panel.pivot = Panel.anchorMin = Panel.anchorMax = Vector2.one * .5f;
            Panel.gameObject.AddComponent<Image>().color = new Color32(17, 18, 19, 255);
            Rect(Panel, "Accent", 52, 44, 8, 66).gameObject.AddComponent<Image>().color = Gold;
            Label(Panel, title, 82, 30, 520, 54, 36, Gold).fontStyle = FontStyle.Bold;
            Label(Panel, english, 83, 86, 480, 30, 18, Muted);
            status = Label(Panel, "", 460, 40, 544, 68, 22, Color.white, TextAnchor.MiddleRight);
            Rect(Panel, "Divider", 52, 137, 952, 2).gameObject.AddComponent<Image>().color = new Color(1,1,1,.2f);
            var viewport = Rect(Panel, "List", 52, 160, 952, 524);
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 42;
            Content = Rect(viewport, "Content", 0, 0, 952, 0);
            scroll.content = Content;
            ActionButton(Panel, "Close", "關閉", 724, 710, 280, 56, close);
        }

        public void Show(string info, float height)
        {
            status.text = info;
            Content.sizeDelta = new Vector2(952, height);
            if (Root.activeSelf) return;
            scroll.StopMovement();
            Content.anchoredPosition = Vector2.zero;
            Root.SetActive(true);
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        }

        public void ClearRows()
        {
            for (int i = Content.childCount - 1; i >= 0; --i)
            {
                var row = Content.GetChild(i).gameObject;
                row.SetActive(false);
                UnityEngine.Object.Destroy(row);
            }
        }

        public static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }

        public static Text Label(Transform parent, string text, float x, float y, float w, float h,
            int size, Color color, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var label = Rect(parent, "Label", x, y, w, h).gameObject.AddComponent<Text>();
            label.raycastTarget = false;
            label.font = PlayerGuiFont.Load();
            label.fontSize = size;
            label.alignment = align;
            label.color = color;
            label.text = text;
            return label;
        }

        public static Button ActionButton(Transform parent, string name, string text,
            float x, float y, float w, float h, Action action)
        {
            var rect = Rect(parent, name, x, y, w, h);
            var image = rect.gameObject.AddComponent<Image>();
            var button = rect.gameObject.AddComponent<FieldMenuButton>();
            button.targetGraphic = image;
            button.Caption = Label(rect, text, 8, 0, w - 16, h, 21, Color.white, TextAnchor.MiddleCenter);
            button.onClick.AddListener(() => action());
            button.Refresh();
            return button;
        }
    }

    internal sealed class FieldMenuButton : Button, IPointerMoveHandler
    {
        internal Text Caption;
        internal void Refresh() => DoStateTransition(currentSelectionState, true);

        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            if (!Caption || !targetGraphic) return;
            bool focus = state == SelectionState.Selected ||
                state == SelectionState.Pressed;
            targetGraphic.color = state == SelectionState.Pressed ? new Color32(207, 145, 9, 255) :
                focus ? FieldMenu.Gold : new Color32(43, 44, 45, 255);
            Caption.color = focus ? Color.black : state == SelectionState.Disabled ? Color.gray : Color.white;
        }

        public override void OnPointerEnter(PointerEventData data)
        {
            base.OnPointerEnter(data);
            OnPointerMove(data);
        }

        public void OnPointerMove(PointerEventData data)
        {
            if (data.delta.sqrMagnitude > 0 && IsInteractable() && EventSystem.current &&
                EventSystem.current.currentSelectedGameObject != gameObject)
                EventSystem.current.SetSelectedGameObject(gameObject);
        }

        public override void OnPointerExit(PointerEventData data)
        {
            base.OnPointerExit(data);
            if (EventSystem.current && EventSystem.current.currentSelectedGameObject == gameObject)
                EventSystem.current.SetSelectedGameObject(null);
        }
    }
}
