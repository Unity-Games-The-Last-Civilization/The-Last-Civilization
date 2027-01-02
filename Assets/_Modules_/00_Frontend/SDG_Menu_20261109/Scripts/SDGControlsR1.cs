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
        Transform brandSource;
        Action returnToPause;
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
        bool inverted, appliedInvert;
        bool cancelRequested;
        Button lastKey;
        internal bool OwnsEscape => isActiveAndEnabled || closedFrame == Time.frameCount;

        internal static SDGControlsR1 Install(RectTransform dialog, SDGGameSettingsPanelV1 panel,
            Transform brand, Action returnToPause = null)
        {
            var root = new GameObject("Controls R1", typeof(RectTransform), typeof(CanvasGroup));
            root.SetActive(false);
            root.transform.SetParent(dialog, false);
            var view = root.AddComponent<SDGControlsR1>();
            view.owner = panel;
            view.brandSource = brand;
            view.font = brand.Find("Progress").GetComponent<Text>().font;
            view.returnToPause = returnToPause;
            view.group = root.GetComponent<CanvasGroup>();
            return view;
        }

        internal void Open(SDGSettingsDataV1 settings)
        {
            if (actions) return;
            service = PlayerInputService.Instance;
            if (!service || service.Keybindings == null)
            {
                if (owner.status) owner.status.text = "找不到玩家輸入服務，無法調整操作。";
                return;
            }
            draft = service.Keybindings.CreateDraft(out actions);
            if (!sensitivity) Build();
            group.interactable = true;
            transform.SetAsLastSibling();
            // Clear the previous visit before any section can receive OnEnable or input.
            category = -1;
            page = -1;
            SetContentVisible(false);
            foreach (var section in sections) section.gameObject.SetActive(false);
            gameObject.SetActive(true);
            Fit();
            sensitivity.SetValueWithoutNotify(settings.sensitivity);
            appliedInvert = SDGGameSettingsRuntimeV1.InvertY;
            Invert(settings.invertY);
            navigating = false;
            openedFrame = Time.frameCount;
            // Returning from player management continues a previously confirmed Game tab.
            if (returnToPlayer) SelectCategory(3);
            else Navigate();
            returnToPlayer = false;
        }

        internal void Close()
        {
            // The rebind operation and the UI cancel action may see the same Escape.
            if (!isActiveAndEnabled || openedFrame == Time.frameCount || resumeFrame == Time.frameCount) return;
            if (capture != null) { capture.Cancel(); return; }
            closedFrame = Time.frameCount;
            gameObject.SetActive(false);
            transform.parent.gameObject.SetActive(false);
            returnToPause?.Invoke();
        }

        void OnDisable()
        {
            cancelRequested = false;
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

        internal void RequestCancel() => cancelRequested = true;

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
            if (Time.frameCount == openedFrame) return;
            if (cancelRequested || Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                cancelRequested = false;
                Close();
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
            var screen = new Rect(0, 0, Screen.width, Screen.height);
            Rect visible = returnToPause == null ? SDGMenuReworkR1.VisibleViewport() : screen;
            float pixels = Mathf.Max(.001f, Mathf.Min(visible.width / 1672f, visible.height / 941f));
            factor = Mathf.Max(.001f, factor);
            float scale = pixels / factor;
            rect.localScale = Vector3.one * scale;
            rect.sizeDelta = new Vector2(1672, 941);
            rect.anchoredPosition = (visible.center - screen.center) / factor;
            if (returnToPause != null || !sidebarSurface) return;

            // The design is centred in the visible client. Paint through to the actual edges.
            float left = Mathf.Max(0f, visible.center.x / pixels - 836f);
            float top = (screen.height - visible.center.y) / pixels - 470.5f;
            sidebarSurface.anchoredPosition = new Vector2(0, top);
            sidebarSurface.localScale = new Vector3(1, screen.height / (941f * pixels), 1);
            sidebarFill.anchoredPosition = new Vector2(-left, 0);
            sidebarFill.sizeDelta = new Vector2(405f + left, 941);
        }

        void Invert(bool enabledY)
        {
            inverted = enabledY;
            invertReading.text = "目前選擇　" + (inverted ? "開  ON" : "關  OFF");
            value.text = sensitivity.value.ToString("0.00");
        }

        void ShowSensitivityDraft(float proposed)
        {
            value.text = proposed.ToString("0.00");
            status.text = Mathf.Approximately(proposed, SDGGameSettingsRuntimeV1.Current.sensitivity)
                ? "滑鼠靈敏度與已套用的設定一致。"
                : "滑鼠靈敏度尚未套用，按「套用」儲存。";
        }

        void Apply()
        {
            if (!service || service != PlayerInputService.Instance) { status.text = "輸入服務已變更，請重新開啟設定。"; return; }
            // Save the binding overrides with the live hold/toggle preferences.
            service.Actions.LoadBindingOverridesFromJson(actions.SaveBindingOverridesAsJson());
            service.SetMouseSensitivity(sensitivity.value);
            SDGGameSettingsRuntimeV1.ApplyControls(sensitivity.value, inverted);
            owner.SyncControls(sensitivity.value, inverted);
            appliedInvert = inverted;
            status.text = "已套用並儲存操作設定。";
        }

        void ResetKeys()
        {
            actions.RemoveAllBindingOverrides();
            ShowPage(page);
            status.text = "草稿已載入預設按鍵。按「套用」儲存，滑鼠草稿保持原值。";
        }

        void RestorePlayerControls()
        {
            if (!service || service != PlayerInputService.Instance) return;
            service.RestoreDefaults();
            PlayerViewPreference.Mode = PlayerViewMode.FirstPerson;
            float restoredSensitivity = service.Keybindings.Settings.mouseSensitivity;
            SDGGameSettingsRuntimeV1.ApplyControls(restoredSensitivity, appliedInvert);
            owner.SyncControls(restoredSensitivity, appliedInvert);
            Destroy(actions);
            draft = service.Keybindings.CreateDraft(out actions);
            sensitivity.SetValueWithoutNotify(restoredSensitivity);
            Invert(appliedInvert);
            if (page >= 0) ShowPage(page);
            RenderSettings();
            status.text = "已恢復預設按鍵、靈敏度、控制模式與第一人稱視角。";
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
            float top = 309;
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
                icon.enabled = row.art != null;
                if (icon.enabled) icon.sprite = Art(row.art);
                root.transform.Find("Symbol").GetComponent<SDGControlsGlyph>().Set(icon.enabled ? "" : row.action);
                string map = row.action == "Pause" ? "Global" : "Gameplay";
                var action = actions.FindAction(map + "/" + row.action, true);
                var buttons = root.GetComponentsInChildren<Button>(true);
                int count = row.action == "Move" ? 4 : 1;
                var widths = new float[count];
                float total = 0;
                for (int j = 0; j < count; j++)
                {
                    int index = count == 4 ? movementOrder[j] : 0;
                    var key = buttons[j].GetComponent<SDGSettingsButtonImage>();
                    key.caption.text = Caption(action.bindings[index]);
                    bool mouseBinding = action.bindings[index].effectivePath?.StartsWith("<Mouse>/") == true;
                    SetMouseIcon(key, mouseBinding);
                    widths[j] = MeasureKey(key.caption) + (mouseBinding ? 26 : 0);
                    total += widths[j];
                }

                bool wrap = count == 4 && total + 24 > 242;
                float height = wrap ? 80 : 46;
                LayoutRow((RectTransform)root.transform, labels, top, height, wrap);
                top += height;
                float left = 426 - (total + (count - 1) * 8) / 2;
                for (int j = 0; j < buttons.Length; j++)
                {
                    var button = buttons[j];
                    var face = button.GetComponent<SDGSettingsButtonImage>();
                    button.gameObject.SetActive(j < count);
                    if (j >= count) continue;
                    int index = count == 4 ? movementOrder[j] : 0;
                    float w = widths[j];
                    float x = left;
                    float y = 6;
                    if (wrap)
                    {
                        // Read across each pair in the same order as the direction legend.
                        w = 204;
                        x = 230 + (j % 2) * 212;
                        y = 5 + (j / 2) * 37;
                    }
                    face.normal = Art(w > 100 ? "08_Back_Reset_Button" : "06_Keycap");
                    face.selected = Art(w > 135 ? "05_Apply" : "03_Hold_Selected");
                    face.sprite = EventSystem.current && EventSystem.current.currentSelectedGameObject == button.gameObject
                        ? face.selected : face.normal;
                    Place((RectTransform)button.transform, x, y, w, 33);
                    float inset = face.icon.enabled ? 26 : 0;
                    Place(face.caption.rectTransform, inset, 0, (w - inset) * 2, 66);
                    button.name = row.action + index;
                    button.onClick.RemoveAllListeners();
                    button.onClick.AddListener(() => { if (focus.CanActivate) Listen(button, map, row.action, index); });
                    SDGAdventure.SharedAudio.SharedAudioManager.BindButton(button);
                    left += w + 8;
                    keys.Add(button);
                }
            }
            ResizeTable(top);
            pageLabel.text = (page + 1) + " / 3";
            Navigate();
        }

        static float MeasureKey(Text caption)
        {
            // Include the bold hover face, even if a different row currently owns focus.
            var settings = caption.GetGenerationSettings(Vector2.zero);
            settings.fontStyle = FontStyle.Bold;
            // Measure in layout units so the parent Canvas cannot change key widths.
            settings.scaleFactor = 1f;
            float width = caption.cachedTextGeneratorForLayout.GetPreferredWidth(caption.text, settings);
            return Mathf.Max(34, Mathf.Ceil(width * .5f) + 18);
        }
    }
}
