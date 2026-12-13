using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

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
        private int occupiedCount;
        private SDGLoadRowR1 selected;
        private string owner;
        private bool loading;
        private bool navigating;
        private SDGFrontendPageFocus pageFocus;
        private SDGLoadButtonR1[] actions;
        private float Step => template.GetComponent<RectTransform>().rect.height + 14f;
        private float Range => Mathf.Max(0, list.content.rect.height - list.viewport.rect.height);

        private void Awake()
        {
            pageFocus = gameObject.AddComponent<SDGFrontendPageFocus>();
            actions = new[] { (SDGLoadButtonR1)back, (SDGLoadButtonR1)delete, (SDGLoadButtonR1)load };
            Bind(back, Back);
            Bind(delete, AskDelete);
            Bind(cancel, CancelDelete);
            Bind(confirm, ConfirmDelete);
            Bind(load, Load);
            Bind(up, () => ScrollTo(list.content.anchoredPosition.y - Step));
            Bind(down, () => ScrollTo(list.content.anchoredPosition.y + Step));
            Navigate(cancel, confirm, confirm, confirm, confirm);
            Navigate(confirm, cancel, cancel, cancel, cancel);
            for (int i = 0; i <= ManualSlots; i++)
            {
                var row = Instantiate(template, list.content, false);
                var rect = (RectTransform)row.transform;
                rect.anchoredPosition = new Vector2(0, -i * Step);
                Bind(row.button, () => SelectSlot(row));
                row.button.reveal = () => Reveal(row);
                rows.Add(row);
            }
            list.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, rows.Count * Step - 14);
        }

        private void Bind(Button button, UnityEngine.Events.UnityAction action)
        {
            button.onClick.AddListener(() =>
            {
                if (pageFocus.CanActivate) action();
            });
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
            Refresh();
        }

        private void LateUpdate()
        {
            var system = EventSystem.current;
            if (pageFocus.PointerTookOver()) navigating = false;
            if (pageFocus.ReadNavigation(out bool backwards))
            {
                navigating = true;
                if (system && !system.currentSelectedGameObject) FirstNavigationTarget(backwards).Select();
            }
            UpdateButtonModes();
        }

        private Button FirstNavigationTarget(bool backwards)
        {
            if (dialog.activeSelf) return backwards ? confirm : cancel;
            if (backwards) return load.IsInteractable() ? load : back;
            return occupiedCount > 0 ? rows[0].button : back;
        }

        private void UpdateButtonModes()
        {
            foreach (var action in actions) action.SetInputMode(navigating, dialog.activeSelf);
            if (dialog.activeSelf)
            {
                ((SDGLoadButtonR1)cancel).SetInputMode(navigating, false);
                ((SDGLoadButtonR1)confirm).SetInputMode(navigating, false);
            }
        }

        private void ResetPageFocus()
        {
            pageFocus.ResetPage();
            navigating = false;
            UpdateButtonModes();
        }

        private void Refresh(string message = "", bool retainSelection = false)
        {
            string activeOwner = SDGSaveProfilesV2.ActiveId;
            int retainedSlot = retainSelection && selected && owner == activeOwner ? selected.Slot : -1;
            string retainedStamp = retainedSlot >= 0 ? selected.SavedUtc : null;
            owner = activeOwner;
            dialog.SetActive(false);
            selected = null;
            ScrollTo(0);
            // Keep occupied rows together, but always pass the original slot to the API.
            occupiedCount = 0;
            SDGLoadRowR1 retainedRow = null;
            var emptySlots = new List<int>();
            for (int i = 1; i <= ManualSlots + 1; i++)
            {
                int slot = i > ManualSlots ? 0 : i;
                if (SDGSaveProgressRuntimeV1.TryReadSlot(slot, out var record))
                {
                    var row = rows[occupiedCount++];
                    row.Bind(slot, record, covers);
                    if (slot == retainedSlot && record.savedUtc == retainedStamp) retainedRow = row;
                }
                else emptySlots.Add(slot);
            }
            for (int i = 0; i < emptySlots.Count; i++)
                rows[occupiedCount + i].Bind(emptySlots[i], null, covers);

            foreach (var row in rows) row.gameObject.SetActive(true);
            if (noSelection.TryGetComponent<Text>(out var emptyLabel))
                emptyLabel.text = occupiedCount == 0 ? "尚無可讀取的存檔" : "尚未選擇存檔";
            Choose(retainedRow);
            status.text = message;
            if (selected) Reveal(selected);
            ResetPageFocus();
        }

        private static void Navigate(Button b, Button up, Button down, Button left, Button right)
        {
            b.navigation = new Navigation { mode = Navigation.Mode.Explicit,
                selectOnUp = up, selectOnDown = down, selectOnLeft = left, selectOnRight = right };
        }

        private void SelectSlot(SDGLoadRowR1 row)
        {
            if (loading || dialog.activeSelf) return;
            if (!IsCurrent(row)) { Refresh("存檔已變更，請重新選擇。"); return; }
            Choose(row);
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
            Button first = occupiedCount > 0 ? rows[0].button : null;
            Button last = occupiedCount > 0 ? rows[occupiedCount - 1].button : null;
            Navigate(back, row ? target : last, row ? target : first, row ? load : null, row ? delete : null);
            Navigate(delete, target, target, back, load);
            Navigate(load, target, target, delete, back);
            Button rowEnd = row ? load : back;
            for (int i = 0; i < occupiedCount; i++)
                Navigate(rows[i].button, i > 0 ? rows[i - 1].button : back,
                    i + 1 < occupiedCount ? rows[i + 1].button : rowEnd, back, rowEnd);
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
            if (!IsCurrent(selected)) { Refresh("存檔已變更，請重新選擇。"); return; }
            list.StopMovement();
            question.text = $"確定要刪除『{selected.title.text}』？";
            dialog.SetActive(true);
            ResetPageFocus();
        }

        private void CancelDelete()
        {
            if (!IsCurrent(selected)) { Refresh("存檔已變更，請重新選擇。"); return; }
            dialog.SetActive(false);
            ResetPageFocus();
        }

        private bool IsCurrent(SDGLoadRowR1 row)
        {
            return row && owner == SDGSaveProfilesV2.ActiveId &&
                SDGSaveProgressRuntimeV1.TryReadSlot(row.Slot, out var current) &&
                current.savedUtc == row.SavedUtc;
        }

        private void ConfirmDelete()
        {
            if (!dialog.activeSelf || loading) return;
            if (!IsCurrent(selected)) { Refresh("存檔已變更，請重新選擇。"); return; }
            int slot = selected.Slot;
            bool deleted = SDGSaveProfilesV2.DeleteSlot(slot, out string message);
            Refresh(message, retainSelection: !deleted);
        }

        private void Load()
        {
            if (!selected || loading || dialog.activeSelf) return;
            int slot = selected.Slot;
            if (!IsCurrent(selected)) { Refresh("存檔已變更，請重新選擇。"); return; }
            if (!SDGSaveProgressRuntimeV1.TryLoad(slot, out string message))
            {
                if (IsCurrent(selected)) status.text = message;
                else Refresh(message);
                return;
            }
            loading = true;
            SDGSaveProgressRuntimeV1.SelectedSlot = slot;
            status.text = message;
        }
    }
}
