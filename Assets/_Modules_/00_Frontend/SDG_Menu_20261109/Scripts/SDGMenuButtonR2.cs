using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    // Pointer and navigation share a single EventSystem selection. Hover owns it
    // only while the pointer is over an action, including when dragging out.
    public sealed class SDGMenuButtonR2 : Button, IPointerMoveHandler
    {
        private Image icon;
        private Text caption;
        public bool ActivatedByPointer { get; private set; }

        public override void OnPointerEnter(PointerEventData eventData)
        {
            base.OnPointerEnter(eventData);
            OnPointerMove(eventData);
        }

        public void OnPointerMove(PointerEventData eventData)
        {
            if (IsInteractable() && !eventData.dragging && EventSystem.current &&
                EventSystem.current.currentSelectedGameObject != gameObject)
                Select();
        }

        public override void OnPointerExit(PointerEventData eventData)
        {
            base.OnPointerExit(eventData);
            var system = EventSystem.current;
            if (!system || !system.currentSelectedGameObject) return;
            if (system.currentSelectedGameObject == gameObject ||
                (!eventData.pointerCurrentRaycast.gameObject &&
                 system.currentSelectedGameObject.TryGetComponent<SDGMenuButtonR2>(out _)))
                system.SetSelectedGameObject(null, eventData);
        }

        public override void OnDeselect(BaseEventData eventData)
        {
            base.OnDeselect(eventData);
            // EventSystem still reports the old selection during OnDeselect.
            if (IsPressed()) DoStateTransition(SelectionState.Normal, true);
        }

        public override void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
                ActivatedByPointer = true;
            base.OnPointerClick(eventData);
        }

        public override void OnSubmit(BaseEventData eventData)
        {
            ActivatedByPointer = false;
            base.OnSubmit(eventData);
        }

        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            if (!Application.isPlaying || !image) return;
            if (!icon) icon = transform.Find("Icon").GetComponent<Image>();
            if (!caption) caption = GetComponentInChildren<Text>();

            // uGUI keeps Pressed until release, even outside the button.
            bool pressed = state == SelectionState.Pressed && EventSystem.current &&
                EventSystem.current.currentSelectedGameObject == gameObject;
            bool selected = pressed || state == SelectionState.Selected;
            image.color = pressed ? new Color32(192, 178, 150, 255) :
                selected ? Color.white : Color.clear;
            icon.color = caption.color = selected ? new Color32(12, 11, 9, 255) :
                new Color32(218, 216, 213, state == SelectionState.Disabled ? (byte)105 : (byte)255);
            caption.fontStyle = selected ? FontStyle.Bold : FontStyle.Normal;
        }
    }
}
