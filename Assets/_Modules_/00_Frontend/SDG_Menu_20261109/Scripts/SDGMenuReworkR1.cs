using System;
using System.Collections.Generic;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

namespace SDGAdventure.FrontEnd
{
    // R2 uses the scene's six main actions. The original templates still supply
    // the CJK labels, dialogs, profile and save controls.
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(500)]
    public sealed class SDGMenuReworkR1 : MonoBehaviour
    {
        public SDGFrontEndController frontEnd;
        private Transform menu;
        private Button template;
        private Transform mainContent;
        private SDGMainMenuVideoBackground videoBackground;
        private readonly List<SDGMenuButtonR2> mainActions = new List<SDGMenuButtonR2>();
        private SDGFrontendPageFocus mainFocus;
        private SDGFrontendPageFocus startFocus, levelsFocus;
        private SDGMenuButtonR2[] startActions, levelActions;
        private bool resumeStartAfterConfirmation;
        private Text startStatus, levelStatus;
        private Vector2? lastPointerPosition;
        private Text progress;
        private bool SaveOpen => savePopup && savePopup.activeSelf;
        private GameObject startPopup, savePopup, playerPopup, ownerPopup, playerPanel, oldSavePanel;
        private GameObject shade, circle;
        private RectTransform playerSurface;
        private TMP_Text playerStatus, playerHeading, playerSummaryName, playerSummaryStats, ownerPageText, ownerStatus;
        private Button[] owners = new Button[4];
        private Button[] deleteOwners = new Button[4];
        private TMP_Text[] ownerNames = new TMP_Text[4];
        private Image playerSummaryAvatar;
        private SDGFrontEndPlayerProfile profile;
        private string originalName, originalAvatar, originalOwner;
        private int originalSeconds, originalCompleted, ownerPage;
        private bool editingPlayer;
        private Button playerConfirm;
        private TMP_Text playerConfirmText;
        private string pendingOwnerDeletion;
        private float pendingOwnerDeleteUntil;
        private bool installed;

        private void Start()
        {
            try { Install(); }
            catch (Exception e) { Debug.LogError("[SDG Menu R2] UI setup failed; check original front-end assets: " + e); }
        }

        private static Transform FindDeep(Transform parent, string name)
        {
            if (parent == null) return null;
            if (parent.name == name) return parent;
            foreach (Transform child in parent)
            {
                Transform result = FindDeep(child, name);
                if (result != null) return result;
            }
            return null;
        }

        private static Button MainButton(Transform parent, int index)
        {
            foreach (Transform child in parent)
                if (child.name.StartsWith("Button " + index + " - ", StringComparison.Ordinal))
                    return child.GetComponent<Button>();
            return null;
        }

        private void Install()
        {
            if (installed) return;
            if (frontEnd == null) frontEnd = GetComponent<SDGFrontEndController>();
            if (frontEnd == null || frontEnd.mainMenuScreen == null || frontEnd.settingsDialog == null || frontEnd.creditsDialog == null)
                throw new InvalidOperationException("Required front-end screen/dialog is missing");
            menu = frontEnd.mainMenuScreen.transform;
            Button originalStart = MainButton(menu, 1);
            Button originalSettings = MainButton(menu, 4);
            Button originalCredits = MainButton(menu, 5);
            Button originalQuit = MainButton(menu, 6);
            Transform player = FindDeep(menu, "Player information panel");
            Transform save = FindDeep(menu, "SDG Save Progress v2 Tall UI");
            if (originalStart == null || originalSettings == null || originalCredits == null || originalQuit == null || player == null || save == null)
                throw new InvalidOperationException("Original buttons/profile/save panel not found; refusing partial migration");
            template = originalStart;
            playerPanel = player.gameObject;
            oldSavePanel = save.gameObject;
            profile = playerPanel.GetComponentInChildren<SDGFrontEndPlayerProfile>(true);
            if (profile == null) profile = menu.GetComponentInChildren<SDGFrontEndPlayerProfile>(true);
            if (profile == null) throw new InvalidOperationException("Player profile component missing");

            circle = FindDeep(menu, "Center HUD ring") != null ? FindDeep(menu, "Center HUD ring").gameObject : null;
            if (circle != null) circle.SetActive(false);
            playerPanel.SetActive(false);
            oldSavePanel.SetActive(false);
            Transform recent = FindDeep(menu, "Recent save panel");
            if (recent != null) recent.gameObject.SetActive(false);
            for (int i = 1; i <= 6; i++)
            {
                Button original = MainButton(menu, i);
                if (original != null) original.gameObject.SetActive(false);
            }

            Transform mainMenu = menu.Find("Main Menu R2");
            mainContent = mainMenu ? mainMenu.Find("Content") : null;
            if (mainContent == null) throw new InvalidOperationException("Main Menu R2 prefab missing");
            videoBackground = mainMenu.GetComponent<SDGMainMenuVideoBackground>();
            progress = mainContent.Find("Progress").GetComponent<Text>();
            mainFocus = mainContent.gameObject.AddComponent<SDGFrontendPageFocus>();
            BindAction("Start", OpenStart);
            BindAction("Load", OpenSave);
            BindAction("Levels", OpenLevels);
            BindAction("Settings", OpenSettings);
            BindAction("Credits", OpenCredits);
            BindAction("Quit", frontEnd.QuitGame);
            RefreshMainProgress();

            shade = Rect(menu, "SDG R1.3 Legacy Dialog Dim", Vector2.zero, Vector2.zero).gameObject;
            RectTransform dimRect = (RectTransform)shade.transform;
            dimRect.anchorMin = Vector2.zero;
            dimRect.anchorMax = Vector2.one;
            dimRect.offsetMin = dimRect.offsetMax = Vector2.zero;
            Image shadeImage = shade.AddComponent<Image>();
            shadeImage.color = new Color(0f, .022f, .024f, .82f);
            shadeImage.raycastTarget = true;
            shade.SetActive(false);

            BuildStartPopup();
            BuildLevelsPopup();
            BuildPlayerPopup();
            BuildOwnerPopup();
            InstallSettingsPanel();
            installed = true;
        }

        private void BindAction(string name, UnityEngine.Events.UnityAction action)
        {
            var button = mainContent.Find(name).GetComponent<SDGMenuButtonR2>();
            mainActions.Add(button);
            button.onClick.AddListener(() =>
            {
                if (!mainFocus.CanActivate) return;
                action();
                if (!IsMainPageVisible()) mainContent.gameObject.SetActive(false);
            });
        }

        private bool IsMainPageVisible()
        {
            return frontEnd.mainMenuScreen.activeInHierarchy && !frontEnd.ConfirmingLaunch &&
                !frontEnd.settingsDialog.activeSelf && !frontEnd.creditsDialog.activeSelf &&
                !(frontEnd.levelsDialog && frontEnd.levelsDialog.activeSelf) &&
                !(startPopup && startPopup.activeSelf) && !SaveOpen &&
                !(playerPopup && playerPopup.activeSelf) && !(ownerPopup && ownerPopup.activeSelf);
        }

        private void RefreshMainProgress()
        {
            // Same four-level mask as the save summary, including player changes.
            progress.text = (SDGSaveProgressRuntimeV1.CompletedCount * 25) + "%";
        }

        private void UpdateMenuNavigation(bool normalMenu)
        {
            var system = EventSystem.current;
            if (!system) return;
#if ENABLE_INPUT_SYSTEM
            if (!(system.currentInputModule is InputSystemUIInputModule ui)) return;
            var point = ui.point?.action;
            bool moved = false;
            if (point != null && point.enabled)
            {
                // A new input module also reports its initial cursor position.
                Vector2 position = point.ReadValue<Vector2>();
                moved = lastPointerPosition.HasValue && position != lastPointerPosition.Value;
                lastPointerPosition = position;
            }
            if (!normalMenu) return;
            bool navigationStarted = mainFocus.ReadNavigation(out bool backwards);
            var selected = system.currentSelectedGameObject;
            if (selected && selected.activeInHierarchy)
            {
                // A keyboard action may have focused a row while the mouse was
                // already on the background, so there is no pointer exit.
                if (selected.transform.IsChildOf(mainContent) && !system.IsPointerOverGameObject() &&
                    (moved || ui.leftClick?.action?.WasReleasedThisFrame() == true))
                    system.SetSelectedGameObject(null);
                return;
            }
            if (navigationStarted)
            {
                var target = backwards ? mainActions.FindLast(IsAvailable) : mainActions.Find(IsAvailable);
                if (target) target.Select();
            }
#endif
        }

        private static bool IsAvailable(SDGMenuButtonR2 button) => button.IsActive() && button.IsInteractable();

        // UI R1.4: a cloned menu button inherits the original geometric Play icon.
        // In the Windows standalone player this renders as an unrelated white triangle
        // on every submenu, save slot and player-management action.  Remove only the
        // decorative icon on the CLONE; preserve the button, its raycasts and label.
        private static void HideClonedTemplateIcons(Button button)
        {
            if (button == null) return;
            foreach (SDGFrontEndIconGraphic glyph in button.GetComponentsInChildren<SDGFrontEndIconGraphic>(true))
            {
                if (glyph != null) glyph.gameObject.SetActive(false);
            }
            foreach (Transform child in button.GetComponentsInChildren<Transform>(true))
            {
                if (child != button.transform && child.name == "Geometric icon")
                    child.gameObject.SetActive(false);
            }
        }

        private static void CenterLegacyMirror(Transform root, TMP_Text source)
        {
            SDGFrontEndCjkLegacyMirror mirror = root.GetComponentInChildren<SDGFrontEndCjkLegacyMirror>(true);
            if (mirror == null || mirror.legacyText == null) return;
            mirror.source = source as TextMeshProUGUI;
            Text legacy = mirror.legacyText;
            legacy.alignment = TextAnchor.MiddleCenter;
            legacy.horizontalOverflow = HorizontalWrapMode.Overflow;
            legacy.verticalOverflow = VerticalWrapMode.Truncate;
            legacy.resizeTextForBestFit = true;
            legacy.resizeTextMinSize = Mathf.Max(16, (int)source.fontSize - 8);
            legacy.resizeTextMaxSize = Mathf.Max(18, (int)source.fontSize);
            RectTransform rect = legacy.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static RectTransform Rect(Transform parent, string name, Vector2 position, Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
            rt.anchoredPosition = position; rt.sizeDelta = size;
            return rt;
        }

        private TMP_Text Label(Transform parent, string name, string caption, Vector2 position, Vector2 size, int fontSize)
        {
            // The existing buttons use a CJK-safe UnityEngine.UI.Text mirror.
            // Instantiate the WHOLE original label (including the mirror), not a bare TMP component.
            TMP_Text source = template.GetComponentInChildren<TMP_Text>(true);
            if (source == null) throw new InvalidOperationException("No original CJK text label available");
            GameObject labelObject = Instantiate(source.gameObject, parent, false);
            labelObject.name = name;
            RectTransform rt = (RectTransform)labelObject.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
            rt.anchoredPosition = position; rt.sizeDelta = size;
            rt.localScale = Vector3.one;
            TextMeshProUGUI tmp = labelObject.GetComponent<TextMeshProUGUI>();
            if (tmp == null) throw new InvalidOperationException("Original TMP label not found after clone");
            tmp.text = caption;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = new Color(.92f, 1f, .98f, 1f);
            tmp.raycastTarget = false;
            var mirror = labelObject.GetComponentInChildren<SDGFrontEndCjkLegacyMirror>(true);
            if (mirror != null)
            {
                mirror.source = tmp;
                mirror.legacyText = mirror.GetComponent<Text>();
                if (mirror.legacyText != null)
                {
                    mirror.legacyText.raycastTarget = false;
                    mirror.legacyText.fontSize = fontSize;
                    mirror.legacyText.text = caption;
                    mirror.legacyText.color = tmp.color;
                }
            }
            else
            {
                // Do not generate a TMP atlas at runtime. Use a Windows CJK system font.
                RectTransform legacyRect = Rect(rt, "SDG R1.3 CJK Text", Vector2.zero, Vector2.zero);
                legacyRect.anchorMin = Vector2.zero; legacyRect.anchorMax = Vector2.one;
                legacyRect.offsetMin = legacyRect.offsetMax = Vector2.zero;
                Text legacy = legacyRect.gameObject.AddComponent<Text>();
                legacy.font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft JhengHei", "Noto Sans CJK TC", "Microsoft YaHei" }, fontSize);
                legacy.fontSize = fontSize;
                legacy.text = caption;
                legacy.alignment = TextAnchor.MiddleCenter;
                legacy.color = tmp.color;
                legacy.raycastTarget = false;
                tmp.enabled = false;
            }
            CenterLegacyMirror(labelObject.transform, tmp);
            return tmp;
        }

        private Button ActionButton(Transform parent, string caption, Vector2 pos, Vector2 size, Action action)
        {
            // Reuse the actual neon art / 9-slice material from the existing menu.
            // Separate flat teal Image buttons were the reason the styles diverged.
            Button button = Instantiate(template, parent, false);
            HideClonedTemplateIcons(button);
            button.name = "SDG R1.3 Action - " + caption;
            RectTransform rt = (RectTransform)button.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one;
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(() => action());
            TMP_Text text = button.GetComponentInChildren<TMP_Text>(true);
            if (text != null)
            {
                text.text = caption;
                text.fontSize = size.y < 75 ? 23 : 27;
                text.alignment = TextAlignmentOptions.Center;
                RectTransform textRect = text.rectTransform;
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.offsetMin = new Vector2(20, 8);
                textRect.offsetMax = new Vector2(-20, -8);
                CenterLegacyMirror(button.transform, text);
            }
            button.gameObject.SetActive(true);
            return button;
        }

        private GameObject Overlay(string name, out RectTransform surface, Vector2 size)
        {
            RectTransform overlay = Rect(menu, "SDG R1.3 " + name, Vector2.zero, Vector2.zero);
            overlay.anchorMin = Vector2.zero; overlay.anchorMax = Vector2.one;
            overlay.offsetMin = overlay.offsetMax = Vector2.zero;
            Image dim = overlay.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, .018f, .02f, .88f);
            dim.raycastTarget = true;
            surface = Rect(overlay, "Dialog content", Vector2.zero, size);
            Image bg = surface.gameObject.AddComponent<Image>();
            bg.color = new Color(.015f, .1f, .095f, .98f);
            bg.raycastTarget = true;
            Outline edge = surface.gameObject.AddComponent<Outline>();
            edge.effectColor = new Color(.16f, .75f, .60f, .9f);
            overlay.gameObject.SetActive(false);
            return overlay.gameObject;
        }

        private void BuildStartPopup()
        {
            startPopup = BuildIndustrialDialog("SDG R1.3 Start submenu", "開始遊戲", new Vector2(748, 536),
                out var panel, out startFocus);
            startActions = new[]
            {
                DialogAction(panel, startFocus, "Continue", "繼續遊戲", 57, new Vector2(630, 88), ContinueLatest),
                DialogAction(panel, startFocus, "New Game", "新建遊戲", -62, new Vector2(630, 88), StartNewGame),
                DialogBack(panel, startFocus, -194, () => startPopup.SetActive(false))
            };
            startStatus = DialogLabel(panel, "Status", "", new Vector2(0, -136), new Vector2(630, 56), 22);
            LinkDialogActions(startActions);
        }

        private void BuildLevelsPopup()
        {
            if (!frontEnd.levelsDialog) return;
            frontEnd.levelsDialog.SetActive(false);
            frontEnd.levelsDialog = BuildIndustrialDialog("SDG Level Selection R1", "關卡選擇", new Vector2(748, 728),
                out var panel, out levelsFocus);
            levelActions = new SDGMenuButtonR2[5];
            for (int i = 0; i < levelActions.Length - 1; i++)
            {
                int index = i;
                levelActions[i] = DialogAction(panel, levelsFocus, $"Level {i + 1}", $"第 {i + 1} 關",
                    164 - i * 104, new Vector2(630, 88), () =>
                    {
                        levelStatus.text = string.Empty;
                        frontEnd.SelectLevel(index, message => levelStatus.text = message);
                    });
            }
            levelActions[4] = DialogBack(panel, levelsFocus, -300, frontEnd.CloseDialogs);
            levelStatus = DialogLabel(panel, "Status", "", new Vector2(0, -222), new Vector2(630, 56), 22);
            LinkDialogActions(levelActions);
        }

        private GameObject BuildIndustrialDialog(string name, string title, Vector2 size,
            out RectTransform panel, out SDGFrontendPageFocus focus)
        {
            var overlay = Rect(menu, name, Vector2.zero, Vector2.zero);
            overlay.gameObject.SetActive(false);
            overlay.anchorMin = Vector2.zero;
            overlay.anchorMax = Vector2.one;
            overlay.offsetMin = overlay.offsetMax = Vector2.zero;
            overlay.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, .48f);
            focus = overlay.gameObject.AddComponent<SDGFrontendPageFocus>();

            panel = Rect(overlay, "Dialog content", Vector2.zero, size);
            var background = panel.gameObject.AddComponent<Image>();
            background.color = new Color32(12, 11, 10, 250);
            background.raycastTarget = false;
            var frame = Rect(panel, "Panel frame", Vector2.zero, panel.sizeDelta).gameObject.AddComponent<Image>();
            frame.sprite = Resources.Load<Sprite>("ControlsR1/Final_Section_Frame");
            frame.type = Image.Type.Sliced;
            frame.pixelsPerUnitMultiplier = .5f;
            frame.fillCenter = false;
            frame.color = new Color32(145, 142, 135, 255);
            frame.raycastTarget = false;

            float top = size.y * .5f;
            DialogLabel(panel, "Heading", title, new Vector2(0, top - 73), new Vector2(620, 70), 48);
            var rule = Rect(panel, "Heading rule", new Vector2(0, top - 119), new Vector2(444, 3))
                .gameObject.AddComponent<Image>();
            rule.color = new Color32(194, 146, 53, 255);
            rule.raycastTarget = false;
            return overlay.gameObject;
        }

        private static void LinkDialogActions(SDGMenuButtonR2[] actions)
        {
            for (int i = 0; i < actions.Length; i++)
            {
                var previous = actions[(i + actions.Length - 1) % actions.Length];
                var next = actions[(i + 1) % actions.Length];
                actions[i].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit, selectOnUp = previous, selectOnDown = next,
                    selectOnLeft = previous, selectOnRight = next
                };
            }
        }

        private Text DialogLabel(Transform parent, string name, string caption, Vector2 position, Vector2 size, int fontSize)
        {
            // Match the settings UI's 2x glyph rasterization for CJK at 720p.
            var rect = Rect(parent, name, position, size * 2f);
            rect.localScale = new Vector3(.5f, .5f, 1f);
            var label = rect.gameObject.AddComponent<Text>();
            label.font = progress.font;
            label.fontSize = fontSize * 2;
            label.text = caption;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = new Color32(218, 216, 213, 255);
            label.supportRichText = false;
            label.raycastTarget = false;
            return label;
        }

        private SDGMenuButtonR2 DialogBack(Transform panel, SDGFrontendPageFocus focus, float y, Action action)
        {
            return DialogAction(panel, focus, "Back", "BACK 返回", y, new Vector2(320, 56), action,
                Resources.Load<Sprite>("ControlsR1/19_Back_Arrow"));
        }

        private SDGMenuButtonR2 DialogAction(Transform panel, SDGFrontendPageFocus focus, string name, string caption, float y,
            Vector2 size, Action action, Sprite glyph = null)
        {
            var root = Rect(panel, name, new Vector2(0, y), size);
            var face = root.gameObject.AddComponent<SDGSettingsButtonImage>();
            face.normal = Resources.Load<Sprite>("ControlsR1/08_Back_Reset_Button");
            face.selected = mainContent.Find("Settings").GetComponent<SDGMenuButtonR2>().image.sprite;
            face.type = Image.Type.Sliced;
            face.color = Color.clear;
            face.caption = DialogLabel(root, "Caption", caption, glyph ? new Vector2(22, 0) : Vector2.zero,
                new Vector2(size.x - (glyph ? 64 : 28), size.y), glyph ? 27 : 35);
            face.icon = Rect(root, "Icon", new Vector2(-82, 0), new Vector2(22, 22))
                .gameObject.AddComponent<Image>();
            face.icon.sprite = glyph;
            face.icon.preserveAspect = true;
            face.icon.raycastTarget = false;
            face.icon.enabled = glyph;
            var button = root.gameObject.AddComponent<SDGMenuButtonR2>();
            face.button = button;
            button.targetGraphic = face;
            button.onClick.AddListener(() => { if (focus.CanActivate) action(); });
            SDGAdventure.SharedAudio.SharedAudioManager.BindButton(button);
            return button;
        }

        private static void UpdateDialogFocus(SDGFrontendPageFocus focus, SDGMenuButtonR2[] actions)
        {
            var system = EventSystem.current;
            if (!system) return;
#if ENABLE_INPUT_SYSTEM
            if (focus.PointerTookOver() && system.currentSelectedGameObject &&
                Mouse.current != null &&
                !RectTransformUtility.RectangleContainsScreenPoint(
                    (RectTransform)system.currentSelectedGameObject.transform, Mouse.current.position.ReadValue()))
                system.SetSelectedGameObject(null);
#endif
            if (focus.ReadNavigation(out bool backwards) && !system.currentSelectedGameObject)
                actions[backwards ? actions.Length - 1 : 0].Select();
        }

        private void BuildPlayerPopup()
        {
            playerPopup = Overlay("Create or edit player", out playerSurface, new Vector2(940, 740));
            playerHeading = Label(playerSurface, "Heading", "新增玩家｜玩家資訊", new Vector2(0, 299), new Vector2(800, 68), 34);
            RectTransform pr = playerPanel.transform as RectTransform;
            if (pr != null)
            {
                pr.SetParent(playerSurface, false);
                pr.anchorMin = pr.anchorMax = pr.pivot = new Vector2(.5f, .5f);
                pr.anchoredPosition = new Vector2(0, 98);
                pr.localScale = new Vector3(1.18f, 1.18f, 1f);
            }
            playerStatus = Label(playerSurface, "Player status", "請輸入姓名並選擇頭像", new Vector2(0, -147), new Vector2(820, 52), 22);
            ActionButton(playerSurface, "更換頭像", new Vector2(0, -222), new Vector2(380, 70), OpenAvatarPicker);
            playerConfirm = ActionButton(playerSurface, "建立玩家", new Vector2(-215, -315), new Vector2(375, 75), ConfirmPlayer);
            playerConfirmText = playerConfirm.GetComponentInChildren<TMP_Text>(true);
            ActionButton(playerSurface, "取消", new Vector2(215, -315), new Vector2(375, 75), CancelNewPlayer);
        }

        private void BuildOwnerPopup()
        {
            RectTransform p;
            ownerPopup = Overlay("Choose player", out p, new Vector2(870, 890));
            Label(p, "Heading", "切換／刪除玩家", new Vector2(0, 360), new Vector2(735, 70), 35);
            for (int i = 0; i < 4; i++)
            {
                int slot = i;
                float y = 245 - i * 112;
                owners[i] = ActionButton(p, "玩家", new Vector2(-80, y), new Vector2(555, 85), () => ChoosePlayer(slot));
                ownerNames[i] = owners[i].GetComponentInChildren<TMP_Text>(true);
                deleteOwners[i] = ActionButton(p, "刪除", new Vector2(310, y), new Vector2(150, 85), () => DeletePlayer(slot));
            }
            ActionButton(p, "上一頁", new Vector2(-230, -228), new Vector2(190, 63), () => { ownerPage = Mathf.Max(0, ownerPage - 1); RefreshOwners(); });
            ownerPageText = Label(p, "Page", "1 / 1", new Vector2(0, -228), new Vector2(150, 55), 24);
            ActionButton(p, "下一頁", new Vector2(230, -228), new Vector2(190, 63), () => { ownerPage++; RefreshOwners(); });
            ownerStatus = Label(p, "Delete safety notice", "原始玩家受保護；刪除其他玩家需按兩次確認", new Vector2(0, -303), new Vector2(790, 64), 22);
            ActionButton(p, "返回設定", new Vector2(0, -378), new Vector2(355, 68), CloseOwnerPopup);
        }

        private void InstallSettingsPanel()
        {
            RectTransform settingsRect = frontEnd.settingsDialog.transform as RectTransform;
            if (settingsRect == null) throw new InvalidOperationException("Settings rect missing");
            ApplyWindowFrame(settingsRect.gameObject);
            settingsRect.anchorMin = settingsRect.anchorMax = settingsRect.pivot = new Vector2(.5f, .5f);
            settingsRect.anchoredPosition = Vector2.zero;
            settingsRect.sizeDelta = new Vector2(980, 920);
            Transform settingsRoot = FindDeep(frontEnd.settingsDialog.transform, "SDG Settings V1 Root");
            if (settingsRoot != null)
            {
                RectTransform srt = settingsRoot as RectTransform;
                if (srt != null) srt.anchoredPosition = new Vector2(0, 164);
                // UI R1.4: old decorative rails and corner caps belonged to the
                // original 790x540 window.  The R1.3 settings dialog is now larger,
                // making these eight decorations hang inside the expanded frame.
                // Keep the main outer Image + Outline, hide ONLY those decorations.
                foreach (Transform visual in settingsRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (visual == settingsRoot) continue;
                    string n = visual.name;
                    if (n == "Header rail" || n == "Footer rail" ||
                        n == "Left edge trace" || n == "Right edge trace" ||
                        n.StartsWith("Top corner ", StringComparison.Ordinal) ||
                        n.StartsWith("Bottom corner ", StringComparison.Ordinal))
                        visual.gameObject.SetActive(false);
                }
                for (int i = 1; i <= 4; i++)
                {
                    Transform tab = FindDeep(settingsRoot, "Tab " + i);
                    if (tab is RectTransform tabRect) tabRect.sizeDelta = new Vector2(166, 60);
                }
                foreach (string footerName in new[] { "Restore defaults", "Back", "Apply" })
                {
                    Transform footer = FindDeep(settingsRoot, footerName);
                    if (footer is RectTransform footerRect) footerRect.sizeDelta = new Vector2(190, 66);
                }
                SDGGameSettingsPanelV1 component = settingsRoot.GetComponent<SDGGameSettingsPanelV1>();
                if (component != null)
                {
                    // Preserve old controls / bindings. Normalize interactive framing and centered labels.
                    if (component.tabs != null)
                        foreach (Button tab in component.tabs) if (tab != null) AlignExistingButton(tab);
                    foreach (Button b in new[] { component.defaultsButton, component.backButton, component.applyButton })
                        if (b != null) AlignExistingButton(b);
                }
                if (component != null && component.backButton != null)
                    component.backButton.onClick.AddListener(frontEnd.CloseDialogs);
                // The shipped scene keeps its controller on the dialog, above the visual root.
                var panel = settingsRect.GetComponentInChildren<SDGGameSettingsPanelV1>(true);
                if (panel)
                {
                    panel.controls = SDGControlsR1.Install(settingsRect, panel, mainContent);
                    frontEnd.controls = panel.controls;
                }
                Transform oldClose = frontEnd.settingsDialog.transform.Find("Close settings");
                if (oldClose != null) oldClose.gameObject.SetActive(false);
            }
            RectTransform summary = Rect(frontEnd.settingsDialog.transform, "SDG R1.3 Player info in Settings", new Vector2(0, -225), new Vector2(800, 200));
            Image bg = summary.gameObject.AddComponent<Image>();
            bg.color = new Color(.018f, .15f, .135f, .97f);
            bg.raycastTarget = false;
            Outline border = summary.gameObject.AddComponent<Outline>();
            border.effectColor = new Color(.19f, .77f, .64f, .78f);
            Label(summary, "Header", "目前玩家資訊", new Vector2(0, 67), new Vector2(670, 52), 30);
            RectTransform avatarRect = Rect(summary, "Player avatar", new Vector2(-320, 0), new Vector2(118, 118));
            playerSummaryAvatar = avatarRect.gameObject.AddComponent<Image>();
            playerSummaryAvatar.preserveAspect = true;
            playerSummaryAvatar.raycastTarget = false;
            playerSummaryAvatar.color = Color.white;
            playerSummaryName = Label(summary, "Name", "玩家", new Vector2(60, 12), new Vector2(600, 54), 27);
            playerSummaryStats = Label(summary, "Stats", "", new Vector2(60, -52), new Vector2(615, 54), 22);
            ActionButton(frontEnd.settingsDialog.transform, "新增玩家", new Vector2(-294, -386), new Vector2(287, 80), OpenNewPlayer);
            ActionButton(frontEnd.settingsDialog.transform, "編輯／更換頭像", new Vector2(0, -386), new Vector2(287, 80), OpenEditPlayer);
            ActionButton(frontEnd.settingsDialog.transform, "切換／刪除玩家", new Vector2(294, -386), new Vector2(287, 80), OpenOwnerPopup);
        }

        private static void ApplyWindowFrame(GameObject target)
        {
            if (target == null) return;
            Image img = target.GetComponent<Image>();
            if (img != null) img.color = new Color(.015f, .10f, .095f, .98f);
            Outline outline = target.GetComponent<Outline>();
            if (outline == null) outline = target.AddComponent<Outline>();
            outline.effectColor = new Color(.16f, .75f, .60f, .88f);
            outline.effectDistance = new Vector2(2f, -2f);
        }

        private static void AlignExistingButton(Button button)
        {
            if (button == null) return;
            TMP_Text t = button.GetComponentInChildren<TMP_Text>(true);
            if (t != null)
            {
                t.alignment = TextAlignmentOptions.Center;
                RectTransform tr = t.rectTransform;
                tr.anchorMin = Vector2.zero;
                tr.anchorMax = Vector2.one;
                tr.offsetMin = new Vector2(8f, 4f);
                tr.offsetMax = new Vector2(-8f, -4f);
                CenterLegacyMirror(button.transform, t);
            }
        }

        private void OpenCredits()
        {
            // Keep the controller's existing CloseDialogs / Escape path and reuse one full-screen view.
            if (!frontEnd.creditsDialog.TryGetComponent<SDGCreditsR1>(out _))
            {
                var prefab = Resources.Load<SDGCreditsR1>("SDGCreditsR1");
                frontEnd.creditsDialog.SetActive(false);
                frontEnd.creditsDialog = Instantiate(prefab, menu, false).gameObject;
            }
            frontEnd.OpenCredits();
        }

        private void RefreshSettingsInfo()
        {
            if (playerSummaryName == null || playerSummaryStats == null) return;
            SDGSaveOwnerV2 owner = SDGSaveProfilesV2.Active;
            string name = owner != null ? owner.name : PlayerPrefs.GetString("SDG_FE_PlayerName", "回收探險者");
            int hp = PlayerPrefs.GetInt("SDG_FE_PlayerHealth", owner != null ? owner.health : 100);
            int maxHp = Mathf.Max(1, PlayerPrefs.GetInt("SDG_FE_PlayerHealthMax", owner != null ? owner.healthMax : 100));
            int xp = PlayerPrefs.GetInt("SDG_FE_Experience", owner != null ? owner.xp : 0);
            playerSummaryName.text = "玩家：「" + name + "」";
            playerSummaryStats.text = "生命 " + hp + " / " + maxHp + "   ｜   經驗 " + xp + "   ｜   已完成 " + SDGSaveProgressRuntimeV1.CompletedCount + " 關";
            if (playerSummaryAvatar != null && profile != null)
            {
                Sprite portrait = profile.GetActiveAvatarSprite();
                string avatarKey = owner != null ? owner.avatar : PlayerPrefs.GetString("SDG_FE_SelectedAvatar", "builtin:0");
                if (!string.IsNullOrEmpty(avatarKey) && avatarKey.StartsWith("builtin:", StringComparison.Ordinal) && profile.builtInAvatars != null)
                {
                    if (int.TryParse(avatarKey.Substring(8), out int index) && index >= 0 && index < profile.builtInAvatars.Length)
                        portrait = profile.builtInAvatars[index];
                }
                if (playerSummaryAvatar.sprite != portrait) playerSummaryAvatar.sprite = portrait;
            }
        }

        private void ContinueLatest()
        {
            int newest = SDGSaveProgressRuntimeV1.NewestSlot();
            if (newest < 0)
            {
                startStatus.text = "目前玩家尚無有效存檔。請選擇「新建遊戲」。";
                return;
            }
            if (!SDGSaveProgressRuntimeV1.TryLoad(newest, out string result))
                startStatus.text = result;
        }

        private void StartNewGame()
        {
            startStatus.text = string.Empty;
            frontEnd.StartNewGame(message => startStatus.text = message);
            if (!frontEnd.ConfirmingLaunch) return;
            resumeStartAfterConfirmation = true;
            startPopup.SetActive(false);
        }

        private void OpenStart()
        {
            ClosePopups(false);
            frontEnd.CloseDialogs();
            startPopup.SetActive(true);
            startPopup.transform.SetAsLastSibling();
            if (startStatus != null) startStatus.text = "";
        }

        private void OpenLevels()
        {
            if (levelStatus) levelStatus.text = string.Empty;
            frontEnd.OpenLevelSelection();
        }

        private void OpenSave()
        {
            if (!savePopup)
            {
                var prefab = Resources.Load<SDGLoadGameR1>("SDGLoadGameR1");
                savePopup = Instantiate(prefab, menu, false).gameObject;
            }
            startPopup.SetActive(false);
            savePopup.transform.SetAsLastSibling();
            savePopup.SetActive(true);
        }

        private void OpenSettings()
        {
            ClosePopups(false);
            frontEnd.OpenSettings();
            Transform root = FindDeep(frontEnd.settingsDialog.transform, "SDG Settings V1 Root");
            if (root != null && !root.gameObject.activeSelf) root.gameObject.SetActive(true);
            RefreshSettingsInfo();
            var panel = frontEnd.settingsDialog.GetComponentInChildren<SDGGameSettingsPanelV1>(true);
            if (panel && !panel.controls && panel.tabs[2]) panel.tabs[2].Select();
        }

        private void OpenNewPlayer()
        {
            editingPlayer = false;
            originalName = PlayerPrefs.GetString("SDG_FE_PlayerName", "回收探險者");
            originalAvatar = PlayerPrefs.GetString("SDG_FE_SelectedAvatar", "builtin:0");
            originalOwner = SDGSaveProfilesV2.ActiveId;
            SDGSaveOwnerV2 owner = SDGSaveProfilesV2.Active;
            originalSeconds = owner != null ? owner.totalPlaySeconds : 0;
            originalCompleted = owner != null ? owner.completedMask : 0;
            frontEnd.settingsDialog.SetActive(false);
            playerPopup.SetActive(true);
            playerPopup.transform.SetAsLastSibling();
            playerPanel.SetActive(true);
            if (profile.playerNameInput != null) profile.playerNameInput.SetTextWithoutNotify("新玩家");
            if (playerHeading != null) playerHeading.text = "新增玩家｜玩家資訊";
            if (playerConfirmText != null) playerConfirmText.text = "建立玩家";
            if (playerStatus != null) playerStatus.text = "輸入姓名，按更換頭像選擇圖片，再建立玩家";
        }

        private void OpenEditPlayer()
        {
            editingPlayer = true;
            originalName = PlayerPrefs.GetString("SDG_FE_PlayerName", "回收探險者");
            originalAvatar = PlayerPrefs.GetString("SDG_FE_SelectedAvatar", "builtin:0");
            originalOwner = SDGSaveProfilesV2.ActiveId;
            SDGSaveOwnerV2 owner = SDGSaveProfilesV2.Active;
            originalSeconds = owner != null ? owner.totalPlaySeconds : 0;
            originalCompleted = owner != null ? owner.completedMask : 0;
            frontEnd.settingsDialog.SetActive(false);
            playerPopup.SetActive(true);
            playerPopup.transform.SetAsLastSibling();
            playerPanel.SetActive(true);
            profile.RefreshActiveAvatar();
            if (profile.playerNameInput != null) profile.playerNameInput.SetTextWithoutNotify(originalName);
            if (playerHeading != null) playerHeading.text = "編輯目前玩家｜更換頭像";
            if (playerConfirmText != null) playerConfirmText.text = "儲存修改";
            if (playerStatus != null) playerStatus.text = "修改姓名或頭像；儲存後更新目前玩家";
        }

        private void OpenAvatarPicker()
        {
            if (profile == null || profile.avatarOpenButton == null)
            {
                if (playerStatus != null) playerStatus.text = "玩家頭像選擇器未安裝";
                return;
            }
            profile.avatarOpenButton.onClick.Invoke();
        }

        private void ConfirmPlayer()
        {
            if (editingPlayer) ConfirmEditedPlayer();
            else ConfirmNewPlayer();
        }

        private void ConfirmEditedPlayer()
        {
            string name = profile.playerNameInput != null ? profile.playerNameInput.text.Trim() : originalName;
            if (string.IsNullOrEmpty(name)) { playerStatus.text = "請輸入玩家姓名"; return; }
            if (name.Length > 20) name = name.Substring(0, 20);
            PlayerPrefs.SetString("SDG_FE_PlayerName", name);
            PlayerPrefs.Save();
            SDGSaveProfilesV2.CaptureActive(originalSeconds, originalCompleted);
            playerPanel.SetActive(false);
            playerPopup.SetActive(false);
            frontEnd.RefreshUI();
            frontEnd.settingsDialog.SetActive(true);
            RefreshSettingsInfo();
        }

        private void RestoreOldIdentity()
        {
            PlayerPrefs.SetString("SDG_FE_PlayerName", originalName ?? "回收探險者");
            PlayerPrefs.SetString("SDG_FE_SelectedAvatar", originalAvatar ?? "builtin:0");
            PlayerPrefs.Save();
            if (!string.IsNullOrEmpty(originalOwner) && SDGSaveProfilesV2.ActiveId == originalOwner)
                SDGSaveProfilesV2.CaptureActive(originalSeconds, originalCompleted);
            if (profile != null && profile.playerNameInput != null)
                profile.playerNameInput.SetTextWithoutNotify(originalName ?? "回收探險者");
        }

        private void ConfirmNewPlayer()
        {
            string name = profile.playerNameInput != null ? profile.playerNameInput.text.Trim() : "新玩家";
            if (string.IsNullOrEmpty(name)) { playerStatus.text = "請輸入玩家名稱"; return; }
            if (name.Length > 20) name = name.Substring(0, 20);
            string avatar = PlayerPrefs.GetString("SDG_FE_SelectedAvatar", originalAvatar ?? "builtin:0");
            try
            {
                PlayerPrefs.SetString("SDG_FE_PlayerName", name);
                PlayerPrefs.SetString("SDG_FE_SelectedAvatar", avatar);
                SDGSaveOwnerV2 created = SDGSaveProfilesV2.CreateFromCurrentPlayer();
                RestoreOldIdentity();
                if (created == null) { playerStatus.text = "最多只能建立 16 位玩家"; return; }
                if (!SDGSaveProgressRuntimeV1.SwitchOwner(created.id)) SDGSaveProfilesV2.SetActive(created.id);
                playerPanel.SetActive(false);
                playerPopup.SetActive(false);
                frontEnd.RefreshUI();
                frontEnd.settingsDialog.SetActive(true);
                RefreshSettingsInfo();
            }
            catch (Exception e)
            {
                RestoreOldIdentity();
                playerStatus.text = "建立失敗：" + e.Message;
                Debug.LogException(e);
            }
        }

        private void CancelNewPlayer()
        {
            RestoreOldIdentity();
            playerPanel.SetActive(false);
            playerPopup.SetActive(false);
            if (frontEnd != null && frontEnd.mainMenuScreen != null && frontEnd.mainMenuScreen.activeSelf)
            {
                frontEnd.settingsDialog.SetActive(true);
                RefreshSettingsInfo();
            }
        }

        private void OpenOwnerPopup()
        {
            ownerPage = 0;
            pendingOwnerDeletion = null;
            if (ownerStatus != null) ownerStatus.text = "原始玩家受保護；刪除其他玩家需按兩次確認";
            RefreshOwners();
            frontEnd.settingsDialog.SetActive(false);
            ownerPopup.SetActive(true);
            ownerPopup.transform.SetAsLastSibling();
        }

        private void RefreshOwners()
        {
            List<SDGSaveOwnerV2> list = SDGSaveProfilesV2.Owners;
            int pages = Mathf.Max(1, (list.Count + 3) / 4);
            ownerPage = Mathf.Clamp(ownerPage, 0, pages - 1);
            if (ownerPageText != null) ownerPageText.text = (ownerPage + 1) + " / " + pages;
            for (int i = 0; i < 4; i++)
            {
                int index = ownerPage * 4 + i;
                bool valid = index < list.Count;
                owners[i].gameObject.SetActive(valid);
                deleteOwners[i].gameObject.SetActive(valid);
                if (valid) deleteOwners[i].interactable = list[index].id != "original";
                if (valid && ownerNames[i] != null)
                    ownerNames[i].text = (list[index].id == SDGSaveProfilesV2.ActiveId ? "▶ " : "") + list[index].name;
            }
        }

        private void ChoosePlayer(int slot)
        {
            List<SDGSaveOwnerV2> list = SDGSaveProfilesV2.Owners;
            int index = ownerPage * 4 + slot;
            if (index < 0 || index >= list.Count) return;
            if (!SDGSaveProgressRuntimeV1.SwitchOwner(list[index].id) && !SDGSaveProfilesV2.SetActive(list[index].id))
            {
                frontEnd.ShowStatus("切換玩家失敗");
                return;
            }
            frontEnd.RefreshUI();
            CloseOwnerPopup();
        }

        private void DeletePlayer(int slot)
        {
            List<SDGSaveOwnerV2> list = SDGSaveProfilesV2.Owners;
            int index = ownerPage * 4 + slot;
            if (index < 0 || index >= list.Count) return;
            SDGSaveOwnerV2 selected = list[index];
            if (selected.id == "original")
            {
                if (ownerStatus != null) ownerStatus.text = "原始玩家與歷史存檔不可刪除";
                return;
            }
            if (pendingOwnerDeletion != selected.id || Time.unscaledTime > pendingOwnerDeleteUntil)
            {
                pendingOwnerDeletion = selected.id;
                pendingOwnerDeleteUntil = Time.unscaledTime + 7f;
                if (ownerStatus != null) ownerStatus.text = "再按一次「刪除」，封存玩家「" + selected.name + "」及其存檔";
                return;
            }
            pendingOwnerDeletion = null;
            if (SDGSaveProfilesV2.ActiveId == selected.id)
            {
                if (!SDGSaveProgressRuntimeV1.SwitchOwner("original"))
                {
                    if (ownerStatus != null) ownerStatus.text = "無法切回原始玩家，已取消刪除";
                    return;
                }
            }
            if (SDGSaveProfilesV2.ArchiveOwner(selected.id, out string message))
            {
                frontEnd.RefreshUI();
                RefreshSettingsInfo();
                RefreshOwners();
            }
            if (ownerStatus != null) ownerStatus.text = message;
        }

        private void CloseOwnerPopup()
        {
            ownerPopup.SetActive(false);
            pendingOwnerDeletion = null;
            frontEnd.settingsDialog.SetActive(true);
            RefreshSettingsInfo();
        }

        private void ClosePopups(bool restoreSettings)
        {
            if (startPopup != null) startPopup.SetActive(false);
            if (savePopup != null) savePopup.SetActive(false);
            if (playerPopup != null && playerPopup.activeSelf)
            {
                if (restoreSettings) CancelNewPlayer();
                else { RestoreOldIdentity(); playerPanel.SetActive(false); playerPopup.SetActive(false); }
            }
            if (ownerPopup != null) ownerPopup.SetActive(false);
        }

        private static bool Esc()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.Escape)) return true;
#endif
            return false;
        }

        private static void FitToViewport(RectTransform target, float viewportWidth, float viewportHeight)
        {
            if (target == null) return;
            float w = Mathf.Max(1f, target.sizeDelta.x);
            float h = Mathf.Max(1f, target.sizeDelta.y);
            float scale = Mathf.Clamp(Mathf.Min(1f, (viewportWidth - 36f) / w, (viewportHeight - 36f) / h), .48f, 1f);
            target.localScale = new Vector3(scale, scale, 1f);
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [StructLayout(LayoutKind.Sequential)]
        struct WinRect { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo { public int size; public WinRect monitor, work; public int flags; }
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out WinRect rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Vector2Int origin);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        static IntPtr playerWindow;
        static int measuredFrame = -1;
        static Rect viewport;
#endif
        // Window decorations and the taskbar can hide part of a large window. Keep
        // the requested render target and map the visible client back into Unity pixels.
        internal static Rect VisibleViewport()
        {
            var screen = new Rect(0, 0, Screen.width, Screen.height);
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (Screen.fullScreenMode != FullScreenMode.Windowed) return screen;
            if (measuredFrame == Time.frameCount) return viewport;
            measuredFrame = Time.frameCount;
            viewport = screen;
            if (Application.isFocused) playerWindow = GetActiveWindow();
            var info = new MonitorInfo { size = Marshal.SizeOf<MonitorInfo>() };
            var origin = Vector2Int.zero;
            if (playerWindow == IntPtr.Zero || !GetClientRect(playerWindow, out var client) ||
                client.right <= 0 || client.bottom <= 0 || !ClientToScreen(playerWindow, ref origin) ||
                !GetMonitorInfo(MonitorFromWindow(playerWindow, 2), ref info)) return screen;
            var work = info.work;
            float sx = screen.width / client.right;
            float sy = screen.height / client.bottom;
            var area = UnityEngine.Rect.MinMaxRect(Mathf.Max(0, (work.left - origin.x) * sx),
                Mathf.Max(0, screen.height - (work.bottom - origin.y) * sy),
                Mathf.Min(screen.width, (work.right - origin.x) * sx),
                Mathf.Min(screen.height, screen.height - (work.top - origin.y) * sy));
            // Ignore minimised windows or a mostly off-screen client during a drag.
            if (area.width >= screen.width * .5f && area.height >= screen.height * .5f)
                viewport = area;
            return viewport;
#else
            return screen;
#endif
        }

        private RectTransform versionOverlay;

        private void FitDialogsToScreen()
        {
            Canvas canvas = menu != null ? menu.GetComponentInParent<Canvas>() : null;
            float factor = canvas != null ? Mathf.Max(.1f, canvas.scaleFactor) : 1f;
            Rect area = VisibleViewport();
            Vector2 offset = (area.center - new Vector2(Screen.width, Screen.height) * .5f) / factor;
            var contentRect = (RectTransform)mainContent;
            contentRect.anchoredPosition = offset;
            contentRect.localScale = Vector3.one * Mathf.Min(1f, Mathf.Min(area.width / 1920f, area.height / 1080f) / factor);
            if (!versionOverlay) versionOverlay = menu.Find("SDG Version Overlay R2") as RectTransform;
            if (versionOverlay) versionOverlay.offsetMin = area.min / factor;
            float width = Screen.width / factor;
            float height = Screen.height / factor;
            if (frontEnd.settingsDialog != null) FitToViewport(frontEnd.settingsDialog.transform as RectTransform, width, height);
            foreach (GameObject popup in new[] { startPopup, playerPopup, ownerPopup, frontEnd.levelsDialog })
            {
                if (popup == null) continue;
                Transform content = popup.transform.Find("Dialog content");
                FitToViewport(content as RectTransform, width, height);
            }
        }

        private void LateUpdate()
        {
            if (!installed || frontEnd == null || frontEnd.mainMenuScreen == null) return;
            if (frontEnd.OpeningActive) return;
            FitDialogsToScreen();
            if (circle != null && circle.activeSelf) circle.SetActive(false);
            // Original controller handles Escape before this component. Restore main menu
            // if a custom dialog was interrupted by the legacy Escape handler.
            if (!frontEnd.mainMenuScreen.activeSelf)
            {
                resumeStartAfterConfirmation = false;
                // Base controller also handles Escape. If it switched to the start screen
                // while our modal was visible, restore the menu instead of losing modal state.
                if (Esc() && (startPopup.activeSelf || SaveOpen || playerPopup.activeSelf || ownerPopup.activeSelf))
                {
                    bool returnSettings = playerPopup.activeSelf || ownerPopup.activeSelf;
                    frontEnd.ShowMainMenu();
                    ClosePopups(false);
                    if (returnSettings) OpenSettings();
                }
                else if (startPopup.activeSelf || SaveOpen || playerPopup.activeSelf || ownerPopup.activeSelf)
                    ClosePopups(false);
                return;
            }
            bool returningToStart = resumeStartAfterConfirmation && !frontEnd.ConfirmingLaunch;
            if (returningToStart)
            {
                resumeStartAfterConfirmation = false;
                startPopup.transform.SetAsLastSibling();
                startPopup.SetActive(true);
            }
            else if (Esc() && !frontEnd.ConfirmingLaunch)
            {
                if (playerPopup.activeSelf) CancelNewPlayer();
                else if (ownerPopup.activeSelf) CloseOwnerPopup();
                else if (SaveOpen) savePopup.GetComponent<SDGLoadGameR1>().Back();
                else if (startPopup.activeSelf) startPopup.SetActive(false);
            }
            if (startPopup.activeSelf) UpdateDialogFocus(startFocus, startActions);
            bool settings = frontEnd.settingsDialog.activeSelf;
            bool credits = frontEnd.creditsDialog.activeSelf;
            bool levels = frontEnd.levelsDialog != null && frontEnd.levelsDialog.activeSelf;
            if (levels) UpdateDialogFocus(levelsFocus, levelActions);
            bool normalMenu = IsMainPageVisible();
            if (videoBackground) videoBackground.enabled = normalMenu || settings;
            if (mainContent.gameObject.activeSelf != normalMenu)
            {
                mainContent.gameObject.SetActive(normalMenu);
                if (normalMenu) RefreshMainProgress();
            }
            UpdateMenuNavigation(normalMenu);
            // The shared settings view draws its own gradient over the host background.
            bool showShade = credits || (settings && !(frontEnd.controls && frontEnd.controls.isActiveAndEnabled));
            if (shade != null && shade.activeSelf != showShade) shade.SetActive(showShade);
            if (showShade) shade.transform.SetAsLastSibling();
            GameObject active = settings ? frontEnd.settingsDialog : credits ? frontEnd.creditsDialog : levels ? frontEnd.levelsDialog : null;
            if (active != null) active.transform.SetAsLastSibling();
            if (settings) RefreshSettingsInfo();
        }
    }

    // Shared by the three front-end pages. The raycast filter also guards the
    // existing button components when a new page appears under the cursor.
    [DisallowMultipleComponent]
    internal sealed class SDGFrontendPageFocus : MonoBehaviour, ICanvasRaycastFilter
    {
        private int pageFrame = -1;
        internal Button SingleAction { private get; set; }

        private void LateUpdate()
        {
            if (SingleAction && SingleAction.IsInteractable() && ReadNavigation(out _) &&
                !EventSystem.current.currentSelectedGameObject) SingleAction.Select();
        }

#if ENABLE_INPUT_SYSTEM
        private bool waitForMoveRelease, waitForClickRelease, waitForPointer;
        private Vector2? initialPointer, previousPointer;

        private static InputSystemUIInputModule UI
        {
            get
            {
                var system = EventSystem.current;
                return system ? system.GetComponent<InputSystemUIInputModule>() : null;
            }
        }
#endif

        private void OnEnable() => ResetPage();

        private void OnDisable()
        {
            var system = EventSystem.current;
            if (system && system.currentSelectedGameObject &&
                system.currentSelectedGameObject.transform.IsChildOf(transform))
                system.SetSelectedGameObject(null);
        }

        internal void ResetPage()
        {
            pageFrame = Time.frameCount;
#if ENABLE_INPUT_SYSTEM
            var ui = UI;
            waitForMoveRelease = ui?.move?.action?.ReadValue<Vector2>() is Vector2 move && move != Vector2.zero;
            waitForClickRelease = ui?.leftClick?.action?.IsPressed() == true;
            initialPointer = previousPointer = ui?.point?.action?.ReadValue<Vector2>();
            waitForPointer = true;
#endif
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        }

        internal bool CanActivate
        {
            get
            {
                if (pageFrame == Time.frameCount) return false;
#if ENABLE_INPUT_SYSTEM
                return !(waitForClickRelease && UI?.leftClick?.action?.WasReleasedThisFrame() == true);
#else
                return true;
#endif
            }
        }

        internal bool PointerTookOver()
        {
#if ENABLE_INPUT_SYSTEM
            var ui = UI;
            var pointer = ui?.point?.action?.ReadValue<Vector2>();
            bool moved = previousPointer.HasValue && pointer != previousPointer;
            previousPointer = pointer;
            if (!moved && ui?.leftClick?.action?.WasPressedThisFrame() != true) return false;

            // Primary actions stop drawing keyboard focus in pointer mode. Do not
            // leave an invisible submit target, or disturb a save row selection.
            var system = EventSystem.current;
            var selected = system ? system.currentSelectedGameObject : null;
            if (selected && selected.transform.IsChildOf(transform) &&
                selected.TryGetComponent<SDGLoadButtonR1>(out var button) && button.primary)
                system.SetSelectedGameObject(null);
            return true;
#else
            return false;
#endif
        }

        internal bool ReadNavigation(out bool backwards)
        {
            backwards = false;
#if ENABLE_INPUT_SYSTEM
            if (pageFrame == Time.frameCount || !EventSystem.current ||
                !EventSystem.current.sendNavigationEvents) return false;
            var action = UI?.move?.action;
            if (action == null) return false;
            var move = action.ReadValue<Vector2>();
            if (move == Vector2.zero)
            {
                waitForMoveRelease = false;
                return false;
            }
            if (waitForMoveRelease || !action.WasPerformedThisFrame()) return false;
            backwards = Mathf.Abs(move.y) >= Mathf.Abs(move.x) ? move.y > 0 : move.x < 0;
            return true;
#else
            return false;
#endif
        }

        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
        {
            if (pageFrame == Time.frameCount) return false;
#if ENABLE_INPUT_SYSTEM
            if (!waitForClickRelease && !waitForPointer) return true;
            var ui = UI;
            if (!ui) return true;
            var click = ui.leftClick?.action;
            bool pressed = click?.WasPressedThisFrame() == true;
            var position = ui.point?.action?.ReadValue<Vector2>();
            if (waitForClickRelease)
            {
                if (!pressed && (click?.IsPressed() == true || click?.WasReleasedThisFrame() == true))
                {
                    // Movement from the old press must not become a delayed hover
                    // on the next frame after releasing it.
                    initialPointer = position;
                    return false;
                }
                waitForClickRelease = false;
            }
            if (!waitForPointer) return true;

            // A fresh click and an intentional scroll should work at the entry position.
            if (pressed || ui.scrollWheel?.action?.WasPerformedThisFrame() == true ||
                (position.HasValue && initialPointer.HasValue && position != initialPointer))
                waitForPointer = false;
            return !waitForPointer;
#else
            return true;
#endif
        }
    }
}
