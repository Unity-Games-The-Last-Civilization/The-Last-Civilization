using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace SDGAdventure.FrontEnd
{
    public sealed class SDGLoadGameR1 : MonoBehaviour
    {
        // TryReadSlot and DeleteSlot accept manual slots 1..12 plus auto slot 0.
        private const int ManualSlots = 12;
        public RectTransform layout;
        public ScrollRect list;
        public SDGLoadRowR1 template;
        public Sprite[] covers;
        public Button back, delete, load, up, down, cancel, confirm;
        public GameObject details, noSelection, dialog;
        public Image preview;
        public Text title, level, duration, recycling, stamp, status, question;

        private readonly List<SDGLoadRowR1> rows = new List<SDGLoadRowR1>();
        private SDGLoadRowR1 selected;
        private string owner;
        private bool loading;
        private bool navigating;
        private Vector2? lastPointer;
        private SDGLoadButtonR1[] actions;
        private float Step => template.GetComponent<RectTransform>().rect.height + 14f;
        private float Range => Mathf.Max(0, list.content.rect.height - list.viewport.rect.height);

        private void Awake()
        {
            actions = new[] { (SDGLoadButtonR1)back, (SDGLoadButtonR1)delete, (SDGLoadButtonR1)load };
            back.onClick.AddListener(Back);
            delete.onClick.AddListener(AskDelete);
            cancel.onClick.AddListener(CancelDelete);
            confirm.onClick.AddListener(ConfirmDelete);
            load.onClick.AddListener(Load);
            up.onClick.AddListener(() => ScrollTo(list.content.anchoredPosition.y - Step));
            down.onClick.AddListener(() => ScrollTo(list.content.anchoredPosition.y + Step));
            for (int i = 0; i <= ManualSlots; i++)
            {
                var row = Instantiate(template, list.content, false);
                var rect = (RectTransform)row.transform;
                rect.anchoredPosition = new Vector2(0, -i * Step);
                row.button.onClick.AddListener(() => Choose(row));
                row.button.reveal = () => Reveal(row);
                rows.Add(row);
            }
            list.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, rows.Count * Step - 14);
        }

        private void OnRectTransformDimensionsChange()
        {
            if (!layout) return;
            Vector2 size = ((RectTransform)transform).rect.size;
            layout.localScale = Vector3.one * Mathf.Min(size.x / layout.rect.width, size.y / layout.rect.height);
        }

        private void OnEnable()
        {
            OnRectTransformDimensionsChange();
            loading = false;
            navigating = false;
            lastPointer = null;
            Refresh(SDGSaveProgressRuntimeV1.SelectedSlot, "");
        }

        private void OnDisable()
        {
            var system = EventSystem.current;
            if (system && system.currentSelectedGameObject &&
                system.currentSelectedGameObject.transform.IsChildOf(transform))
                system.SetSelectedGameObject(null);
        }

        private void LateUpdate()
        {
#if ENABLE_INPUT_SYSTEM
            var system = EventSystem.current;
            if (system && system.currentInputModule is InputSystemUIInputModule ui)
            {
                // Keep the navigation target even when a pointer takes over the visuals.
                var position = ui.point?.action?.ReadValue<Vector2>();
                if ((lastPointer.HasValue && position != lastPointer) ||
                    ui.leftClick?.action?.WasPressedThisFrame() == true)
                    navigating = false;
                lastPointer = position;
                if (ui.move?.action?.WasPerformedThisFrame() == true ||
                    ui.submit?.action?.WasPerformedThisFrame() == true)
                {
                    navigating = true;
                    // A backdrop or scrollbar click can leave the EventSystem without a target.
                    if (!system.currentSelectedGameObject)
                        (dialog.activeSelf ? cancel : selected ? selected.button : back).Select();
                }
            }
#endif
            foreach (var action in actions) action.SetInputMode(navigating, dialog.activeSelf);
            if (dialog.activeSelf)
            {
                // A click on the mask can clear selection. Keep Enter safe even in pointer mode.
                var events = EventSystem.current;
                if (events && events.currentSelectedGameObject != cancel.gameObject &&
                    events.currentSelectedGameObject != confirm.gameObject)
                    cancel.Select();
                ((SDGLoadButtonR1)cancel).SetInputMode(navigating, false);
                ((SDGLoadButtonR1)confirm).SetInputMode(navigating, false);
            }
        }

        private void Refresh(int preferred, string message)
        {
            owner = SDGSaveProfilesV2.ActiveId;
            dialog.SetActive(false);
            selected = null;
            ScrollTo(0);
            // Keep occupied rows together, but always pass the original slot to the API.
            int firstEmpty = 0;
            var emptySlots = new List<int>();
            for (int i = 1; i <= ManualSlots + 1; i++)
            {
                int slot = i > ManualSlots ? 0 : i;
                if (SDGSaveProgressRuntimeV1.TryReadSlot(slot, out var record))
                    rows[firstEmpty++].Bind(slot, record, covers);
                else emptySlots.Add(slot);
            }
            for (int i = 0; i < emptySlots.Count; i++)
                rows[firstEmpty + i].Bind(emptySlots[i], null, covers);

            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                row.gameObject.SetActive(true);
                if (i >= firstEmpty) continue;
                if (row.Slot == preferred) selected = row;
                Navigate(row.button, i > 0 ? rows[i - 1].button : back,
                    i + 1 < firstEmpty ? rows[i + 1].button : load, back, load);
            }
            Choose(selected ? selected : firstEmpty > 0 ? rows[0] : null);
            status.text = message;
            if (selected) Reveal(selected);
            (selected ? selected.button : back).Select();
        }

        private static void Navigate(Button b, Button up, Button down, Button left, Button right)
        {
            b.navigation = new Navigation { mode = Navigation.Mode.Explicit,
                selectOnUp = up, selectOnDown = down, selectOnLeft = left, selectOnRight = right };
        }

        private void Choose(SDGLoadRowR1 row)
        {
            if (selected) selected.button.Mark(false);
            selected = row;
            status.text = "";
            load.interactable = delete.interactable = row != null;
            details.SetActive(row != null);
            noSelection.SetActive(row == null);
            preview.sprite = row ? row.cover.sprite : null;
            title.text = row ? row.title.text : "";
            level.text = row ? row.level.text : "";
            duration.text = row ? row.duration.text : "";
            recycling.text = row ? row.recycling.text : "";
            stamp.text = row ? row.stamp.text : "";
            if (row) row.button.Mark(true);
            Button target = row ? row.button : null;
            Navigate(back, target, target, row ? load : null, row ? delete : null);
            Navigate(delete, target, target, back, load);
            Navigate(load, target, target, delete, back);
        }

        private void ScrollTo(float offset)
        {
            list.StopMovement();
            list.content.anchoredPosition = new Vector2(0, Mathf.Clamp(offset, 0, Range));
        }

        private void Reveal(SDGLoadRowR1 row)
        {
            var rect = (RectTransform)row.transform;
            float top = -rect.anchoredPosition.y;
            ScrollTo(Mathf.Clamp(list.content.anchoredPosition.y,
                top + rect.rect.height - list.viewport.rect.height, top));
        }

        public void Back()
        {
            if (loading) return;
            if (dialog.activeSelf) CancelDelete();
            else gameObject.SetActive(false);
        }

        private void AskDelete()
        {
            if (!selected || loading || dialog.activeSelf) return;
            list.StopMovement();
            question.text = $"確定要刪除『{selected.title.text}』？";
            dialog.SetActive(true);
            cancel.Select();
        }

        private void CancelDelete()
        {
            dialog.SetActive(false);
            delete.Select();
        }

        private bool StillCurrent()
        {
            return selected && owner == SDGSaveProfilesV2.ActiveId &&
                SDGSaveProgressRuntimeV1.TryReadSlot(selected.Slot, out var current) &&
                current.savedUtc == selected.SavedUtc;
        }

        private void ConfirmDelete()
        {
            if (!dialog.activeSelf || loading) return;
            if (!StillCurrent()) { Refresh(-1, "存檔已變更，請重新選擇。"); return; }
            int slot = selected.Slot;
            bool deleted = SDGSaveProfilesV2.DeleteSlot(slot, out string message);
            Refresh(deleted ? -1 : slot, message);
        }

        private void Load()
        {
            if (!selected || loading || dialog.activeSelf) return;
            int slot = selected.Slot;
            if (!StillCurrent()) { Refresh(-1, "存檔已變更，請重新選擇。"); return; }
            if (!SDGSaveProgressRuntimeV1.TryLoad(slot, out string message))
            {
                status.text = message;
                return;
            }
            loading = true;
            SDGSaveProgressRuntimeV1.SelectedSlot = slot;
            status.text = message;
        }
    }
}
