using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using C3TreasurePuzzle;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

namespace SDGAdventure.FrontEnd
{
    public sealed class SDGPauseMenuR1 : MonoBehaviour, IPlayerPauseView, IPlayerPauseSettingsView
    {
        private enum Page { Main, Introduction, SwitchList, Switch, Home, Quit }
        private static readonly Color Gold = new Color32(255, 192, 20, 255);
        private static readonly Color Dark = new Color32(13, 14, 15, 255);
        private static readonly string[] Icons = { "Resume", "Save", "Settings", "Introduction", "Restart", "Home", "Quit" };
        private static readonly string[] Names = { "繼續遊戲", "切換存檔", "遊戲設定", "遊戲介紹", "重新開始", "返回主選單", "離開遊戲" };
        private static readonly string[] English = { "RESUME", "SWITCH SAVE", "SETTINGS", "GAME INTRODUCTION", "RESTART", "MAIN MENU", "QUIT GAME" };

        // References are shared with Main Menu R2, including the alpha silhouette of its plate.
        [SerializeField] private Sprite divider, factoryMark, stripes, play, gear, power;
        [SerializeField] private RectTransform settingsBrand;

        private PlayerPauseMenu owner;
        private RectTransform settingsHost;
        private SDGControlsR1 settingsView;
        private CanvasGroup main, dialog;
        [SerializeField] private Sprite warningPanel;
        private Image mission;
        private Text feedback, title, question, note;
        private RectTransform introduction, prompt;
        private Text chapter, story, objective;
        private readonly List<Text> tasks = new List<Text>();
        private readonly List<SDGPauseButtonR1> actions = new List<SDGPauseButtonR1>();
        private readonly List<SDGPauseButtonR1> options = new List<SDGPauseButtonR1>();
        private SDGPauseButtonR1 back, origin, firstAction, lastAction;
        private Page page;
        private static SDGPauseMenuR1 visibleMenu;
        internal static bool Confirming => visibleMenu && visibleMenu.Visible &&
            (visibleMenu.page == Page.Switch || visibleMenu.page == Page.Home || visibleMenu.page == Page.Quit);
        internal static bool PauseVisible => visibleMenu && visibleMenu.Visible;
        private bool slotsOpen, busy;
        private SDGLoadGameR1 picker;
        private SDGSaveProgressRuntimeV1.SlotIdentity switchTarget;
        private int closedFrame = -1;
        private bool waitForNeutralMove, waitForPointerMove;
        private Vector2? pagePointerPosition;
        internal int PageFrame { get; private set; } = -1;

        public Sprite Background => Art("Factory");
        public bool Visible => this && gameObject.activeSelf;
        public bool BlocksTaskList => page != Page.Main || SDGSaveSlotsOverlayV5.IsOpen || slotsOpen;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register() => PlayerMenuCanvas.CreatePauseView = Create;

        private static IPlayerPauseView Create(PlayerPauseMenu menu)
        {
            var template = Resources.Load<SDGPauseMenuR1>("PauseMenuR1/PauseMenuR1");
            var view = Instantiate(template, menu.transform, false);
            var host = view.gameObject;
            host.name = "PauseMenuR1";
            var canvas = host.AddComponent<Canvas>();
            var scaler = host.AddComponent<CanvasScaler>();
            host.AddComponent<GraphicRaycaster>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1672, 941);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            view.owner = menu;
            view.Build();
            return view;
        }

        private static Sprite Art(string key) => Resources.Load<Sprite>("PauseMenuR1/" + key);

        private static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.pivot = rect.anchorMin = rect.anchorMax = Vector2.up;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }

        private static RectTransform Center(Transform parent, string name, float w, float h)
        {
            var rect = Rect(parent, name, 0, 0, w, h);
            rect.pivot = rect.anchorMin = rect.anchorMax = Vector2.one * .5f;
            return rect;
        }

        private static Image Full(Transform parent, string name, Color tint)
        {
            var rect = Rect(parent, name, 0, 0, 0, 0);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            var image = rect.gameObject.AddComponent<Image>();
            image.color = tint;
            return image;
        }

        private static Image ImageAt(Transform parent, string name, float x, float y, float w, float h,
            Color tint, string art = null)
        {
            var image = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.color = tint;
            if (art != null) image.sprite = Art(art);
            return image;
        }

        private static Text Label(Transform parent, string value, float x, float y, float w, float h,
            int size, float spacing = 0, TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            var label = Rect(parent, "Label", x, y, w, h).gameObject.AddComponent<Text>();
            label.font = PlayerGuiFont.Load();
            label.fontSize = size;
            label.alignment = anchor;
            label.raycastTarget = false;
            label.text = value;
            if (spacing > 0) label.gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = spacing;
            return label;
        }

        private SDGPauseButtonR1 Button(Transform parent, string name, string caption, float x, float y,
            float w, float h, Action click, int index = -1)
        {
            var rect = Rect(parent, name, x, y, w, h);
            var button = rect.gameObject.AddComponent<SDGPauseButtonR1>();
            button.Menu = this;
            if (index >= 0)
            {
                // The same textured face stays inside the pause artwork's fixed rim in every state.
                var face = Rect(rect, "Face", 0, 0, w, h).gameObject.AddComponent<SDGPauseFaceR1>();
                face.sprite = Art("Gold");
                button.targetGraphic = face;
                ImageAt(rect, "Rim", 0, 0, w, h, Color.white, "Frame");
                float size = index == 3 ? 38 : index == 0 ? 28 : 31;
                button.icon = ImageAt(rect, "Icon", 35 - size / 2, (h - size) / 2, size, size, Color.white);
                button.icon.preserveAspect = true;
                if (index == 3)
                {
                    // Center the wide Controls sprite within the same square when preserving aspect.
                    RectTransform icon = button.icon.rectTransform;
                    icon.pivot = new Vector2(0f, .5f);
                    icon.anchoredPosition = new Vector2(icon.anchoredPosition.x, -h / 2);
                }
                button.icon.sprite = index == 0 ? play : index == 2 ? gear : index == 6 ? power : Art(index == 3 ? "Controls" : Icons[index]);
                button.caption = Label(rect, caption, 76, -2, 285, 39, 24, 3);
                button.subtitle = Label(rect, English[index], 77, 33, 280, 28, 16, 2);
            }
            else
            {
                button.frame = Art("Frame");
                button.gold = Art("Gold");
                button.fill = Full(rect, "Fill", Color.white);
                button.fill.sprite = button.gold;
                button.fill.raycastTarget = false;
                button.targetGraphic = Full(rect, "Face", Color.white);
                button.caption = Label(rect, caption, 5, 0, w - 10, h, 22, 1, TextAnchor.MiddleCenter);
            }
            button.onClick.AddListener(() =>
            {
                if (!busy && !SDGSaveSlotsOverlayV5.IsOpen && !slotsOpen && closedFrame != Time.frameCount &&
                    PageFrame != Time.frameCount &&
                    owner.State == PlayerMenuState.Paused && button.IsInteractable()) click();
            });
            return button;
        }

        public Button AddSettingsButton(Image surface, Text label)
        {
            var button = surface.gameObject.AddComponent<SDGPauseButtonR1>();
            button.Menu = this;
            button.StartsSettingsNavigation = surface.name == "SettingsBack";
            button.UseDefaultTransition = true;
            button.targetGraphic = surface;
            return button;
        }

        private void Build()
        {
            var photo = Full(transform, "Factory", Color.white);
            photo.sprite = Background;
            photo.rectTransform.pivot = Vector2.one * .5f;
            var fit = photo.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fit.aspectRatio = photo.sprite.rect.width / photo.sprite.rect.height;
            var root = Center(transform, "Main", 1672, 941);
            main = root.gameObject.AddComponent<CanvasGroup>();
            ImageAt(root, "FactoryMark", 95, 51, 91, 52, new Color32(200, 198, 194, 255)).sprite = factoryMark;
            Label(root, "INDUSTRIAL FACTORY", 201, 36, 366, 39, 22, 3).fontStyle = FontStyle.Bold;
            Label(root, "ABANDONED ENVIRONMENT", 201, 75, 366, 30, 16, 3).color = SDGPauseButtonR1.Ink;
            ImageAt(root, "Rule", 96, 114, 350, 1, SDGPauseButtonR1.Ink);
            ImageAt(root, "Stripes", 457, 101, 59, 16, Color.white).sprite = stripes;
            ImageAt(root, "Accent", 96, 182, 12, 74, Gold);
            Label(root, "GAME PAUSED", 118, 155, 455, 80, 46, 8).fontStyle = FontStyle.Bold;
            Label(root, "遊戲暫停", 119, 222, 145, 41, 25, 5);
            ImageAt(root, "Line", 249, 254, 245, 2, Color.white);
            Action[] callbacks = { owner.Resume, OpenSwitch, owner.OpenSettings,
                () => Open(Page.Introduction, 3), RestartGame, () => Open(Page.Home, 5), () => Open(Page.Quit, 6) };
            for (int i = 0; i < Icons.Length; i++)
            {
                float y = i == 6 ? 811 : 308 + i * 78;
                if (i > 0)
                    ImageAt(root, "Divider", 96, i == 6 ? 791 : y - 8, 340, 2,
                        new Color32(212, 197, 182, 79)).sprite = divider;
                actions.Add(Button(root, Icons[i], Names[i], 96, y, 438, 63, callbacks[i], i));
            }
            feedback = Label(root, "", 91, 879, 900, 52, 19);
            feedback.color = Gold;
            mission = ImageAt(root, "Mission", 1265, 42, 367, 188, Color.white, "Mission");
            mission.type = Image.Type.Sliced;
            mission.pixelsPerUnitMultiplier = 3;
            BuildDialogs();
        }

        private void BuildDialogs()
        {
            dialog = Full(transform, "Dialog", new Color(0, 0, 0, .77f)).gameObject.AddComponent<CanvasGroup>();
            introduction = Center(dialog.transform, "IntroductionPanel", 1056, 680);
            Full(introduction, "Surface", Dark);
            ImageAt(introduction, "Accent", 64, 57, 8, 42, Gold);
            Label(introduction, "遊戲介紹    GAME INTRODUCTION", 94, 46, 900, 62, 25, 2).color = Gold;
            ImageAt(introduction, "Rule", 64, 135, 928, 2, new Color(1, 1, 1, .2f));
            chapter = Label(introduction, "", 64, 165, 928, 66, 36, 3);
            chapter.fontStyle = FontStyle.Bold;
            story = Label(introduction, "", 64, 248, 928, 142, 26);
            story.lineSpacing = 1.45f;
            Label(introduction, "行動目標    OBJECTIVE", 64, 415, 928, 40, 21, 2).color = Gold;
            objective = Label(introduction, "", 64, 460, 928, 68, 26);
            back = Button(introduction, "Back", "返回", 378, 566, 300, 56, () => Cancel());

            prompt = Panel("Prompt", 748, 368, warningPanel);
            title = Label(prompt, "", 48, 18, 658, 58, 25, 3);
            title.color = Gold;
            question = Label(prompt, "", 48, 89, 656, 64, 30, 2, TextAnchor.MiddleCenter);
            note = Label(prompt, "", 44, 151, 660, 60, 18, 0, TextAnchor.MiddleCenter);
            note.color = new Color32(211, 210, 202, 255);
            options.Add(Button(prompt, "Yes", "是", 176, 210, 396, 54, ConfirmAction));
            options.Add(Button(prompt, "No", "否", 176, 278, 396, 54, () => Cancel()));
        }

        private static void PanelBackground(RectTransform rect, Sprite artwork)
        {
            if (!artwork)
            {
                Full(rect, "Border", Gold);
                ImageAt(rect, "Surface", 2, 2, rect.rect.width - 4, rect.rect.height - 4, Dark);
                return;
            }

            var image = Full(rect, "Surface", Color.white);
            image.raycastTarget = false;
            image.sprite = artwork;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 3.2f;
            // Offset only the transparent margins of the 1776 x 886 warning sprite.
            image.rectTransform.offsetMin = new Vector2(-112, -118) / image.pixelsPerUnitMultiplier;
            image.rectTransform.offsetMax = new Vector2(114, 139) / image.pixelsPerUnitMultiplier;
        }

        private RectTransform Panel(string name, float width, float height, Sprite artwork = null)
        {
            var rect = Center(dialog.transform, name, width, height);
            PanelBackground(rect, artwork);
            ImageAt(rect, "Rule", 45, 83, width - 90, 1, new Color(1, 1, 1, .4f));
            return rect;
        }

        public void Show()
        {
            if (!Visible)
            {
                gameObject.SetActive(true);
                owner.Journal.Changed += RefreshTasks;
            }
            visibleMenu = this;
            feedback.text = owner.Feedback;
            RefreshTasks();
            ShowMain();
            SyncSlots();
        }

        public void Hide()
        {
            if (!Visible) return;
            if (settingsHost) settingsHost.gameObject.SetActive(false);
            owner.Journal.Changed -= RefreshTasks;
            CloseSwitch();
            ResetPageFocus();
            gameObject.SetActive(false);
            origin = null;
        }

        private void ShowMain()
        {
            if (settingsHost) settingsHost.gameObject.SetActive(false);
            main.gameObject.SetActive(true);
            ResetPageFocus();
            CloseSwitch();
            page = Page.Main;
            dialog.gameObject.SetActive(false);
            main.interactable = main.blocksRaycasts = !slotsOpen;
            Navigate(actions);
        }

        public bool ShowSettings()
        {
            if (!settingsBrand || !PlayerInputService.Instance ||
                PlayerInputService.Instance.Keybindings == null) return false;
            if (!settingsHost)
            {
                settingsHost = Center(transform, "Shared Settings", 1672, 941);
                settingsHost.gameObject.SetActive(false);
                var panel = settingsHost.gameObject.AddComponent<SDGGameSettingsPanelV1>();
                settingsView = SDGControlsR1.Install(settingsHost, panel, settingsBrand, owner.BackToPause);
                panel.controls = settingsView;
            }
            ResetPageFocus();
            main.gameObject.SetActive(false);
            dialog.gameObject.SetActive(false);
            settingsHost.SetAsLastSibling();
            settingsHost.gameObject.SetActive(true);
            return true;
        }

        public bool CancelSettings()
        {
            if (!settingsView || !settingsView.isActiveAndEnabled) return false;
            settingsView.RequestCancel();
            return true;
        }

        private void Open(Page next, int index)
        {
            origin = actions[index];
            ShowPage(next);
        }

        private void ShowPage(Page next)
        {
            ResetPageFocus();
            page = next;
            main.interactable = main.blocksRaycasts = false;
            dialog.gameObject.SetActive(true);
            introduction.gameObject.SetActive(page == Page.Introduction);
            prompt.gameObject.SetActive(page != Page.Introduction);
            if (page == Page.Introduction)
            {
                string path = owner.gameObject.scene.path;
                (chapter.text, story.text, objective.text) =
                    path.Contains("/Level01/") ?
                    ("01    污染之地", "污染蔓延，廢棄物堆積在眼前。\n仔細翻找，這片土地上仍有能再次利用的資源。", "搜尋可回收的資源，展開環境修復行動。") :
                    path.Contains("/Level02/") ?
                    ("02    廢棄倉庫", "倉庫深處散落著工廠修復所需的物資。\n在成排的貨箱之間辨認星星標記，找到需要轉移的那一批。", "將指定貨箱搬到對應平台，為修復工廠做好準備。") :
                    path.Contains("/Level03/") ?
                    ("03    沉寂的淨化工廠", "淨化設備停擺，廠房裡一片昏暗。\n維修所需的零件散落在廠區各處，控制台正等著重新啟動。", "找回三個維修零件，透過控制台恢復工廠運作。") :
                    path.Contains("/Level04/") ?
                    ("04    最後的機械守衛", "資源循環的最後一段路上，失控的機械守衛擋住了去路。\n只有排除眼前的威脅，才能讓回收的資源重新投入使用。", "排除機械守衛的阻礙，完成最後的資源循環任務。") :
                    ("最後的文明", "回收可用的資源，逐步修復受到污染的環境。", "依照所在區域的任務指引行動。");
                Navigate(new List<SDGPauseButtonR1> { back });
                return;
            }

            title.text = origin.caption.text;
            question.text = page == Page.Switch ? "是否儲存並進入？" :
                page == Page.Quit ? "是否儲存並退出？" : "是否儲存並返回？";
            note.text = page == Page.Switch ? "目標　" + SlotName(switchTarget.Slot) : "";
#if UNITY_EDITOR
            if (SDGSaveProgressRuntimeV1.IsEditorPreview)
                question.text = page == Page.Switch ? "不儲存試玩進度並切換？" :
                    page == Page.Quit ? "不儲存試玩進度並退出？" : "不儲存試玩進度並返回？";
#endif
            Navigate(options);
        }

        private static string SlotName(int slot) => slot == 0 ? "自動存檔" : $"存檔 {slot:00}";

        private void RestartGame()
        {
            busy = true;
            if (SDGSaveProgressRuntimeV1.RestartLevel(out string error))
            {
                main.interactable = false;
                return;
            }
            busy = false;
            feedback.text = error;
        }

        private void ConfirmAction()
        {
            if (busy || !Confirming || (page == Page.Switch && switchTarget == null)) return;
            busy = true;
            if (!SDGSaveProgressRuntimeV1.SaveForPause(switchTarget, out string message))
            {
                busy = false;
                if (switchTarget != null && !switchTarget.TryResolve(out _)) ReturnToList(message);
                else
                {
                    note.text = message;
                    ResetPageFocus();
                }
                return;
            }

            note.text = message;
            dialog.interactable = false;
            if (page == Page.Switch) return; // RestoreSwitch owns the pending scene transition.
            if (page == Page.Home)
            {
                owner.ReturnToSelection();
                if (string.IsNullOrEmpty(owner.Feedback)) return;
                // PlayerPauseMenu reports a failed scene request by showing the main pause view.
                Time.timeScale = 0f;
                PlayerInputService.Instance.SetContext(PlayerInputContext.UI);
                Open(Page.Home, 5);
                note.text = owner.Feedback;
            }
            else
            {
                // Keep the departure lock through Editor Play Mode teardown and Player quit.
                SDGFrontEndController.ExitGame();
                return;
            }
            SDGSaveProgressRuntimeV1.CancelDeparture();
            dialog.interactable = true;
            busy = false;
            ResetPageFocus();
        }

        private void OpenSwitch()
        {
            if (!picker)
            {
                // Configure before Awake so the switch instance never binds delete actions.
                var host = Full(transform, "Switch Save", Color.clear).gameObject;
                host.SetActive(false);
                host.transform.SetSiblingIndex(dialog.transform.GetSiblingIndex());
                picker = Instantiate(Resources.Load<SDGLoadGameR1>("SDGLoadGameR1"), host.transform, false);
                picker.ConfigureSwitch(this);
            }
            origin = actions[1];
            main.interactable = main.blocksRaycasts = false;
            main.alpha = 0;
            ResetPageFocus();
            page = Page.SwitchList;
            picker.transform.parent.gameObject.SetActive(true);
        }

        private void CloseSwitch()
        {
            if (picker) picker.transform.parent.gameObject.SetActive(false);
            main.alpha = slotsOpen ? 0 : 1;
            switchTarget = null;
            busy = false;
        }

        internal void ConfirmSwitch(SDGSaveProgressRuntimeV1.SlotIdentity target)
        {
            if (page != Page.SwitchList || busy || owner.State != PlayerMenuState.Paused) return;
            switchTarget = target;
            picker.BlockSwitch(true);
            ShowPage(Page.Switch);
        }

        private void ReturnToList(string message = "")
        {
            ResetPageFocus();
            dialog.gameObject.SetActive(false);
            page = Page.SwitchList;
            switchTarget = null;
            picker.ResumeSwitch(message);
        }

        // After Single activation there is no previous scene to resume safely.
        internal static void ShowSwitchFailure()
        {
            var host = new GameObject("Switch Save Recovery", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = host.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32767;
            var scaler = host.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1672, 941);
            Full(host.transform, "Shade", new Color(0, 0, 0, .92f));
            var panel = Center(host.transform, "Failure", 760, 240);
            PanelBackground(panel, Resources.Load<SDGPauseMenuR1>("PauseMenuR1/PauseMenuR1")?.warningPanel);
            Label(panel, "讀取失敗，無法還原關卡。請返回主選單重新讀取。", 0, 10, 760, 100, 26,
                0, TextAnchor.MiddleCenter).color = Gold;
            var button = Rect(panel, "Home", 200, 132, 360, 62).gameObject.AddComponent<Button>();
            button.targetGraphic = Full(button.transform, "Face", Gold);
            Label(button.transform, "返回主選單", 0, 0, 360, 62, 24, 0, TextAnchor.MiddleCenter).color = Dark;
            var focus = host.AddComponent<SDGFrontendPageFocus>();
            focus.SingleAction = button;
            button.onClick.AddListener(() =>
            {
                if (!focus.CanActivate) return;
                button.interactable = false;
                SceneManager.LoadScene(OfficialFrontEndSession.ScenePath);
            });
            if (PlayerInputService.Instance) PlayerInputService.Instance.SetContext(PlayerInputContext.UI);
            PlayerCursor.LockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public bool Cancel()
        {
            if (busy || SDGSaveSlotsOverlayV5.IsOpen || slotsOpen || closedFrame == Time.frameCount) return true;
            if (page == Page.Main) return false;
            closedFrame = Time.frameCount;
            if (page == Page.Switch) ReturnToList();
            else ShowMain();
            return true;
        }

        private void SyncSlots()
        {
            bool open = SDGSaveSlotsOverlayV5.IsOpen;
            if (slotsOpen == open) return;
            slotsOpen = open;
            main.alpha = dialog.alpha = open ? 0 : 1;
            dialog.interactable = dialog.blocksRaycasts = !open;
            if (open)
            {
                main.interactable = main.blocksRaycasts = false;
                ResetPageFocus();
            }
            else
            {
                closedFrame = Time.frameCount;
                if (page == Page.Switch || page == Page.Main) ShowMain();
                else ShowPage(page);
            }
        }

        private void Navigate(List<SDGPauseButtonR1> buttons)
        {
            var enabledButtons = buttons.FindAll(b => b.gameObject.activeSelf && b.interactable);
            int count = enabledButtons.Count;
            for (int i = 0; i < count; i++)
            {
                var previous = enabledButtons[(i + count - 1) % count];
                var next = enabledButtons[(i + 1) % count];
                enabledButtons[i].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit, selectOnUp = previous, selectOnLeft = previous,
                    selectOnDown = next, selectOnRight = next
                };
            }
            firstAction = count > 0 ? enabledButtons[0] : null;
            lastAction = count > 0 ? enabledButtons[count - 1] : null;
        }

        private void ResetPageFocus()
        {
            PageFrame = Time.frameCount;
            var system = EventSystem.current;
            var ui = system ? system.currentInputModule as InputSystemUIInputModule : null;
            waitForNeutralMove = ui?.move?.action?.ReadValue<Vector2>() is Vector2 move && move != Vector2.zero;
            pagePointerPosition = ui?.point?.action?.ReadValue<Vector2>();
            waitForPointerMove = true;
            if (system) system.SetSelectedGameObject(null);
        }

        internal bool AcceptHover(PointerEventData data)
        {
            if (PageFrame == Time.frameCount) return false;
            if (!waitForPointerMove) return true;
            // A new raycast target can receive PointerEnter under a stationary cursor.
            if (!data.IsPointerMoving() || pagePointerPosition == data.position) return false;
            waitForPointerMove = false;
            return true;
        }

        private bool TryStartNavigation(out bool backwards)
        {
            backwards = false;
            var system = EventSystem.current;
            if (PageFrame == Time.frameCount || !system || !system.sendNavigationEvents ||
                !(system.currentInputModule is InputSystemUIInputModule ui)) return false;

            var action = ui.move?.action;
            if (action == null) return false;
            var move = action.ReadValue<Vector2>();
            if (move == Vector2.zero)
            {
                waitForNeutralMove = false;
                return false;
            }

            if (waitForNeutralMove || system.currentSelectedGameObject || !action.WasPerformedThisFrame())
                return false;

            backwards = Mathf.Abs(move.y) >= Mathf.Abs(move.x) ? move.y > 0 : move.x < 0;
            return true;
        }

        internal void StartSettingsNavigation(SDGPauseButtonR1 settingsBack)
        {
            if (owner.State != PlayerMenuState.Settings || owner.IsRebinding ||
                !TryStartNavigation(out bool backwards)) return;

            // Settings shares this focus lifecycle while the pause canvas is hidden.
            var content = owner.View.Panel.GetComponentInChildren<ScrollRect>().content;
            var target = content.GetComponentInChildren<Selectable>();
            if (backwards || !target || !target.IsInteractable()) target = settingsBack;
            target.Select();
        }

        private void LateUpdate()
        {
            if (settingsHost && settingsHost.gameObject.activeSelf) return;
            SyncSlots();
            if (page == Page.SwitchList || busy || slotsOpen || !TryStartNavigation(out bool backwards)) return;
            var target = backwards ? lastAction : firstAction;
            if (target && target.IsInteractable()) target.Select();
        }

        private void RefreshTasks()
        {
            int count = 0;
            foreach (var task in owner.Journal.Tasks)
            {
                if (task.completed) continue;
                var amount = Regex.Match(task.description ?? "", @"\d+\s*/\s*\d+");
                TaskRow(count++, task.title, amount.Value);
            }

            // Level 03 publishes its optional objectives separately from the shared journal.
            if (owner.gameObject.scene.path == SDGAdventure.C3.C3ModuleAdapter.ScenePath)
            {
                var device = FindFirstObjectByType<C3DeviceState>();
                if (device && device.CanLeave)
                {
                    string[] simulations = { "電壓校準", "管道導通", "垃圾分類供能" };
                    for (int i = 0; i < simulations.Length; i++)
                        if ((device.SimulationMask & (1 << i)) == 0)
                            TaskRow(count++, "彩蛋 · " + simulations[i], "");
                    if (device.HiddenQuestUnlocked)
                    {
                        var guidance = C3StoryV2Hooks.TaskGuidance?.Invoke();
                        if (guidance != null && guidance.StartsWith("隱藏任務：", StringComparison.Ordinal))
                        {
                            var progress = Regex.Match(guidance, @"\d+/\d+");
                            TaskRow(count++, progress.Success ? "選擇性射擊測試" : "取得槍枝", progress.Value);
                        }
                    }
                }
            }
            if (count == 0) TaskRow(count++, owner.Journal.TotalCount == 0 ? "目前沒有任務" : "目前任務已完成", "", false);
            for (int i = count; i < tasks.Count; i++) tasks[i].transform.parent.gameObject.SetActive(false);
            mission.rectTransform.sizeDelta = new Vector2(367, Mathf.Max(188, 86 + count * 42));
        }

        private void TaskRow(int index, string name, string amount, bool active = true)
        {
            if (index == tasks.Count)
            {
                var row = Rect(mission.transform, "Task", 28, 57 + index * 42, 316, 42);
                ImageAt(row, "Status", 2, 11, 20, 20, Color.white, index == 0 ? "Current" : "Pending");
                tasks.Add(Label(row, "", 38, 0, 276, 42, 19, 1));
            }
            var label = tasks[index];
            label.transform.parent.gameObject.SetActive(true);
            label.transform.parent.GetChild(0).gameObject.SetActive(active);
            label.text = name + (amount.Length == 0 ? "" : "    (" + amount + ")");
        }
    }
}
