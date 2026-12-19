using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    // A focused row is a navigation target. Only a committed selection gets the gold frame.
    public sealed class SDGLoadButtonR1 : Button
    {
        public Image icon, highlight, fill;
        public Outline selectionGlow;
        public Text caption;
        public Sprite normalFrame, goldFrame, normalIcon, goldIcon;
        public bool primary; // Footer and dialog actions. Availability never implies selection.
        public Action reveal;
        private bool chosen, pointerInside, keyboard, covered;

        public void SetInputMode(bool navigating, bool modal)
        {
            if (keyboard == navigating && covered == modal) return;
            keyboard = navigating;
            covered = modal;
            DoStateTransition(currentSelectionState, true);
        }

        public override void OnPointerEnter(PointerEventData eventData)
        {
            pointerInside = true;
            base.OnPointerEnter(eventData);
        }

        public override void OnPointerExit(PointerEventData eventData)
        {
            pointerInside = false;
            base.OnPointerExit(eventData);
        }

        protected override void OnDisable()
        {
            pointerInside = keyboard = covered = false;
            base.OnDisable();
        }

        public void Mark(bool value)
        {
            chosen = value;
            if (selectionGlow) selectionGlow.enabled = value;
            DoStateTransition(currentSelectionState, true);
        }

        public override void OnSelect(BaseEventData eventData)
        {
            base.OnSelect(eventData);
            if (!(eventData is PointerEventData)) reveal?.Invoke();
        }

        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            if (!image || !normalFrame) return;
            bool disabled = state == SelectionState.Disabled;
            bool pressed = state == SelectionState.Pressed;
            bool focused = state == SelectionState.Selected;
            if (primary)
            {
                // uGUI can keep Selected after a click, or Pressed while dragging outside.
                bool active = !disabled && !covered && (keyboard ? focused || pressed : pointerInside);
                image.sprite = active ? goldFrame : normalFrame;
                image.color = disabled ? new Color32(145, 145, 145, 255) :
                    active && pressed ? new Color32(192, 178, 150, 255) : Color.white;
                fill.color = active ? Color.clear : new Color32(12, 11, 9, 234);
                caption.fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
                caption.color = disabled ? new Color32(143, 143, 143, 255) :
                    active ? new Color32(12, 11, 9, 255) : Color.white;
                if (icon)
                {
                    icon.sprite = normalIcon;
                    icon.color = caption.color;
                }
                return;
            }

            bool hot = pressed || focused || state == SelectionState.Highlighted;
            bool gold = highlight ? chosen : !disabled && hot;
            image.sprite = gold ? goldFrame : normalFrame;
            image.color = pressed ? new Color32(200, 176, 132, 255) :
                disabled && !highlight ? new Color32(255, 255, 255, 105) : Color.white;
            if (highlight)
            {
                highlight.color = pressed ? new Color32(151, 113, 52, 124) :
                    focused && !chosen ? new Color32(146, 138, 121, 40) :
                    hot && !chosen ? new Color32(146, 138, 121, 20) :
                    chosen ? new Color32(77, 59, 29, 12) : Color.clear;
                return;
            }

            Color tint = disabled ? new Color32(153, 151, 145, 255) :
                gold && goldIcon ? new Color32(255, 193, 30, 255) : Color.white;
            if (caption) caption.color = tint;
            if (icon)
            {
                icon.sprite = gold && goldIcon ? goldIcon : normalIcon;
                icon.color = image.color;
            }
            if (fill) fill.color = pressed ? new Color32(170, 125, 38, 112) :
                hot ? new Color32(158, 116, 42, 48) : Color.clear;
        }
    }
}
