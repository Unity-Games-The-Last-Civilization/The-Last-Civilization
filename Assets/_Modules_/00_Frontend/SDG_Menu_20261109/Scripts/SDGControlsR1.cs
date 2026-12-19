using System;
using System.Collections.Generic;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    public sealed partial class SDGControlsR1 : MonoBehaviour
    {
        SDGGameSettingsPanelV1 owner;
        PlayerInputService service;
        PlayerKeybindingController draft;
        InputActionAsset actions;
        InputActionRebindingExtensions.RebindingOperation capture;
        CanvasGroup group;
        Slider sensitivity;
        Text value, status;
        Button off, on, apply, reset, back, previous, next;
        readonly List<Button> keys = new List<Button>();
        readonly List<Selectable> sidebar = new List<Selectable>();
        readonly List<GameObject> rows = new List<GameObject>();
        int page, closedFrame = -1, resumeFrame = -1;
        bool inverted;
        Button lastKey;
        internal bool OwnsEscape => isActiveAndEnabled || closedFrame == Time.frameCount;

        internal static SDGControlsR1 Install(RectTransform dialog, SDGGameSettingsPanelV1 panel, Font font)
        {
            var root = new GameObject("Controls R1", typeof(RectTransform), typeof(CanvasGroup));
            root.SetActive(false);
            root.transform.SetParent(dialog, false);
            var view = root.AddComponent<SDGControlsR1>();
            view.owner = panel;
            view.font = font;
            view.group = root.GetComponent<CanvasGroup>();
            return view;
        }

        internal void Open(SDGSettingsDataV1 settings)
        {
            if (isActiveAndEnabled) return;
            service = PlayerInputService.Instance;
            if (!service || service.Keybindings == null)
            {
                owner.status.text = "找不到玩家輸入服務，無法調整操作。";
                return;
            }
            draft = service.Keybindings.CreateDraft(out actions);
            if (!sensitivity) Build();
            group.interactable = true;
            transform.SetAsLastSibling();
            gameObject.SetActive(true);
            Fit();
            sensitivity.SetValueWithoutNotify(settings.sensitivity);
            Invert(settings.invertY);
            ShowPage(0);
            status.text = "選取按鍵即可變更，按 Esc 取消綁定。未套用的變更會在返回時捨棄。";
            navigating = false;
            sensitivity.Select();
        }

        void Close(int tab)
        {
            if (capture != null) { capture.Cancel(); return; }
            closedFrame = Time.frameCount;
            gameObject.SetActive(false);
            owner.ReturnFromControls(tab);
        }

        void OnDisable()
        {
            capture?.Cancel();
            capture = null;
            resumeFrame = -1;
            lastKey = null;
            if (actions) Destroy(actions);
            actions = null;
            draft = null;
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused) capture?.Cancel();
        }

        void LateUpdate()
        {
            Fit();
            if (resumeFrame >= 0)
            {
                if (Time.frameCount <= resumeFrame) return;
                resumeFrame = -1;
                group.interactable = true;
                if (lastKey) lastKey.Select();
            }
            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                Close(-1);
                return;
            }
            if (capture != null || !EventSystem.current) return;
            UpdateFocus();
        }

        void Fit()
        {
            var canvas = GetComponentInParent<Canvas>().rootCanvas;
            float factor = canvas.scaleFactor * transform.parent.lossyScale.x / canvas.transform.lossyScale.x;
            var rect = (RectTransform)transform;
            float scale = Mathf.Min(Screen.width / 1672f, Screen.height / 941f) / Mathf.Max(.001f, factor);
            rect.localScale = Vector3.one * scale;
            rect.sizeDelta = new Vector2(1672, 941);
            rect.anchoredPosition = Vector2.zero;
        }

        void Invert(bool enabledY)
        {
            inverted = enabledY;
            SetOption(on, inverted);
            SetOption(off, !inverted);
            value.text = sensitivity.value.ToString("0.00");
        }

        void Apply()
        {
            if (!service || service != PlayerInputService.Instance) { status.text = "輸入服務已變更，請重新開啟設定。"; return; }
            // Save the binding overrides with the live hold/toggle preferences.
            service.Actions.LoadBindingOverridesFromJson(actions.SaveBindingOverridesAsJson());
            service.SetMouseSensitivity(sensitivity.value);
            SDGGameSettingsRuntimeV1.ApplyControls(sensitivity.value, inverted);
            owner.SyncControls(sensitivity.value, inverted);
            status.text = "已套用並儲存操作設定。";
        }

        void ResetKeys()
        {
            actions.RemoveAllBindingOverrides();
            ShowPage(page);
            status.text = "已載入全部預設按鍵。按「套用」儲存，滑鼠設定保持不變。";
        }

        void Listen(Button button, string map, string action, int index)
        {
            if (capture != null || !group.interactable) return;
            lastKey = button;
            group.interactable = false;
            status.text = action == "Fire" || action == "ScanAim"
                ? "請按鍵盤或滑鼠按鈕，Esc 取消。" : "請按新的鍵盤按鍵，Esc 取消。";
            capture = draft.BeginInteractiveRebind(map, action, index, (ok, error) =>
            {
                capture = null;
                resumeFrame = Time.frameCount;
                if (!isActiveAndEnabled) return;
                if (ok)
                {
                    ShowPage(page);
                    status.text = "按鍵已變更，按「套用」儲存。";
                }
                else status.text = CaptureMessage(error);
            });
        }

        static string CaptureMessage(string reason)
        {
            if (reason == "Rebind cancelled.") return "已取消綁定，保留原按鍵。";
            if (reason == "Reserved shortcut.") return "按鍵衝突。此鍵為關卡保留快捷鍵，請重新選擇。";
            foreach (var row in bindings)
                if (reason != null && reason.EndsWith("/" + row.action + ".", StringComparison.Ordinal))
                    return "按鍵衝突。此鍵已用於「" + row.label + "」，請重新選擇。";
            return "按鍵衝突或不支援，請重新選擇。";
        }

        static string Caption(InputBinding binding)
        {
            string path = binding.effectivePath;
            if (string.IsNullOrEmpty(path)) return "未綁定";
            switch (path.ToLowerInvariant())
            {
                case "<mouse>/leftbutton": return "滑鼠左鍵   LMB";
                case "<mouse>/rightbutton": return "滑鼠右鍵   RMB";
                case "<mouse>/middlebutton": return "滑鼠中鍵   MMB";
                case "<mouse>/forwardbutton": return "滑鼠前進鍵";
                case "<mouse>/backbutton": return "滑鼠後退鍵";
                case "<keyboard>/escape": return "Esc";
                case "<keyboard>/leftctrl": return "Left Ctrl";
                case "<keyboard>/leftshift": return "Left Shift";
            }
            string key = path.Substring(path.LastIndexOf('/') + 1);
            return char.ToUpperInvariant(key[0]) + key.Substring(1);
        }

        static readonly int[] movementOrder = { 1, 3, 2, 4 };

        void ShowPage(int number)
        {
            page = number;
            foreach (var row in rows) row.SetActive(false);
            keys.Clear();
            int line = 0;
            foreach (var row in bindings)
            {
                if (row.page != page) continue;
                var root = rows[line++];
                root.SetActive(true);
                var labels = root.GetComponentsInChildren<Text>(true);
                labels[0].text = row.label;
                labels[1].text = row.english;
                labels[2].text = row.description;
                var icon = root.transform.Find("Art").GetComponent<Image>();
                icon.enabled = row.action == "Sprint" || row.action == "Crouch" || row.action == "Reload";
                if (icon.enabled) icon.sprite = Art(row.art);
                root.transform.Find("Symbol").GetComponent<SDGControlsGlyph>().Set(icon.enabled ? "" : row.action);
                string map = row.action == "Pause" ? "Global" : "Gameplay";
                var action = actions.FindAction(map + "/" + row.action, true);
                var buttons = root.GetComponentsInChildren<Button>(true);
                int count = row.action == "Move" ? 4 : 1;
                string[] names = new string[count];
                float width = 0;
                for (int j = 0; j < count; j++)
                {
                    names[j] = Caption(action.bindings[count == 4 ? movementOrder[j] : 0]);
                    width += KeyWidth(names[j]);
                }
                bool split = width + (count - 1) * 8 > 242;
                // Give long movement keys the full row instead of clipping the
                // second line or hiding a direction behind an abbreviation.
                root.transform.Find("Divider").gameObject.SetActive(!split);
                if (split)
                {
                    labels[1].text = "前 左 後 右";
                    labels[2].text = "";
                }
                float left = 426 - (width + (count - 1) * 8) / 2;
                for (int j = 0; j < buttons.Length; j++)
                {
                    var button = buttons[j];
                    button.gameObject.SetActive(j < count);
                    if (j >= count) continue;
                    int index = count == 4 ? movementOrder[j] : 0;
                    float w = KeyWidth(names[j]);
                    var rect = (RectTransform)button.transform;
                    float x = split ? 310 + j * 166 : left;
                    if (split) w = 158;
                    Place(rect, x, 6, w, 33);
                    var text = button.GetComponentInChildren<Text>();
                    Place(text.rectTransform, 0, 0, w*2, 66);
                    text.text = split ? Compact(names[j]) : names[j];
                    button.name = row.action + index;
                    button.onClick.RemoveAllListeners();
                    button.onClick.AddListener(() => Listen(button, map, row.action, index));
                    SDGAdventure.SharedAudio.SharedAudioManager.BindButton(button);
                    left += w + 8;
                    keys.Add(button);
                }
            }
            pageLabel.text = (page + 1) + " / 3";
            Navigate();
        }

        static float KeyWidth(string name) => Mathf.Clamp(name.Length * 12 + 24, 38, 222);
        static string Compact(string name) => name.Replace("Numpad", "Num ").Replace("PrintScreen", "PrtSc")
            .Replace("ContextMenu", "Menu").Replace("RightWindows", "Right Win").Replace("LeftWindows", "Left Win");
    }
}
