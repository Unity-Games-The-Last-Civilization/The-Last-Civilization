using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    // One EventSystem selection drives both text lines and the icon.
    public sealed class SDGPauseButtonR1 : Button, IPointerMoveHandler
    {
        public Image fill, icon;
        public Sprite frame, gold;
        public Text caption, subtitle;
        public static readonly Color32 Ink = new Color32(218, 216, 213, 255);
        internal SDGPauseMenuR1 Menu { get; set; }
        internal bool StartsSettingsNavigation { get; set; }
        internal bool UseDefaultTransition { get; set; }
        private int pointerDownFrame = -1;

        public override void OnPointerEnter(PointerEventData data)
        {
            base.OnPointerEnter(data);
            OnPointerMove(data);
        }

        public void OnPointerMove(PointerEventData data)
        {
            if (!data.dragging && IsInteractable() && EventSystem.current &&
                EventSystem.current.currentSelectedGameObject != gameObject &&
                (!Menu || Menu.AcceptHover(data)))
                Select();
        }

        public override void OnPointerDown(PointerEventData data)
        {
            if (Menu && Menu.PageFrame == Time.frameCount) return;
            if (data.button == PointerEventData.InputButton.Left) pointerDownFrame = Time.frameCount;
            base.OnPointerDown(data);
        }

        public override void OnPointerClick(PointerEventData data)
        {
            if (Menu && pointerDownFrame <= Menu.PageFrame) return;
            if (data.clickCount > 1 && SDGPauseMenuR1.Confirming) return;
            base.OnPointerClick(data);
        }

        public override void OnSubmit(BaseEventData data)
        {
            if (Menu && Menu.PageFrame == Time.frameCount) return;
            base.OnSubmit(data);
        }

        private void LateUpdate()
        {
            if (StartsSettingsNavigation && Menu) Menu.StartSettingsNavigation(this);
        }

        public override void OnPointerExit(PointerEventData data)
        {
            base.OnPointerExit(data);
            if (EventSystem.current && EventSystem.current.currentSelectedGameObject == gameObject)
                EventSystem.current.SetSelectedGameObject(null, data);
        }

        public override void OnDeselect(BaseEventData data)
        {
            base.OnDeselect(data);
            if (IsPressed()) DoStateTransition(SelectionState.Normal, true);
        }

        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            if (UseDefaultTransition)
            {
                base.DoStateTransition(state, instant);
                return;
            }
            if (!caption) return;
            bool disabled = state == SelectionState.Disabled;
            bool pressed = state == SelectionState.Pressed && EventSystem.current &&
                           EventSystem.current.currentSelectedGameObject == gameObject;
            bool hot = pressed || state == SelectionState.Selected;
            var pressedTint = new Color32(192, 178, 150, 255);
            var dark = new Color32(12, 11, 9, 255);
            caption.fontStyle = hot ? FontStyle.Bold : FontStyle.Normal;
            if (!fill)
            {
                Color idle = image is SDGPauseFaceR1 ? new Color32(13, 14, 15, 234) : Color.clear;
                image.color = pressed ? pressedTint : hot ? Color.white : idle;
                caption.color = hot ? dark : disabled ? new Color32(218, 216, 213, 105) : Ink;
                if (icon) icon.color = caption.color;
                if (subtitle)
                {
                    subtitle.color = caption.color;
                    subtitle.fontStyle = caption.fontStyle;
                }
                return;
            }

            // Existing confirmation and controls dialogs keep their own framed buttons.
            image.sprite = hot ? gold : frame;
            image.color = disabled ? new Color32(145, 145, 145, 255) : pressed ? pressedTint : Color.white;
            fill.color = hot ? Color.clear : new Color32(10, 10, 10, 234);
            caption.color = disabled ? new Color32(143, 143, 143, 255) : hot ? dark : Color.white;
        }
    }
}
