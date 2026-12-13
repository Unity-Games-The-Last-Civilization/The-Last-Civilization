using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using C3TreasurePuzzle;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    public sealed class SDGPauseMenuR1 : MonoBehaviour, IPlayerPauseView
    {
        private enum Page { Main, Controls, Switch, Home, Quit, Save }
        private static readonly Color Gold = new Color32(255, 192, 20, 255);
        private static readonly Color Dark = new Color32(13, 14, 15, 255);
        private static readonly string[] Icons = { "Resume", "Save", "Settings", "Controls", "Restart", "Home", "Quit" };
        private static readonly string[] Names = { "繼續遊戲", "切換存檔", "遊戲設定", "操作說明", "重新開始", "返回主選單", "離開遊戲" };
        private static readonly string[] English = { "RESUME", "SWITCH SAVE", "SETTINGS", "CONTROLS", "RESTART", "MAIN MENU", "QUIT GAME" };

        // References are shared with Main Menu R2, including the alpha silhouette of its plate.
        [SerializeField] private Sprite divider, factoryMark, stripes, play, gear, power;

        private PlayerPauseMenu owner;
        private CanvasGroup main, dialog;
        private Image mission;
        private Text feedback, title, question, note;
        private RectTransform controls, prompt;
        private readonly List<Text> keys = new List<Text>();
        private readonly List<Text> tasks = new List<Text>();
        private readonly List<SDGPauseButtonR1> actions = new List<SDGPauseButtonR1>();
        private readonly List<SDGPauseButtonR1> options = new List<SDGPauseButtonR1>();
        private SDGPauseButtonR1 back, origin, firstAction, lastAction;
        private Page page, pending;
        private bool slotsOpen;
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
                button.icon.sprite = index == 0 ? play : index == 2 ? gear : index == 6 ? power : Art(Icons[index]);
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
                if (!SDGSaveSlotsOverlayV5.IsOpen && !slotsOpen && closedFrame != Time.frameCount &&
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
            Action[] callbacks = { owner.Resume, () => Open(Page.Switch, 1), owner.OpenSettings,
                () => Open(Page.Controls, 3), owner.RestartLevel, () => Open(Page.Home, 5), () => Open(Page.Quit, 6) };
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
            controls = Panel("ControlsPanel", 1130, 816);
            Label(controls, "操作說明    CONTROLS", 52, 24, 840, 58, 28, 2).color = Gold;
            int i = 0;
            foreach (var row in PlayerMenuCanvas.CurrentBindings(PlayerInputService.Instance))
            {
                float x = 54 + i / 12 * 533, y = 98 + i % 12 * 51;
                Label(controls, row.label, x, y, 180, 48, 21);
                var key = Label(controls, "", x + 180, y, 303, 48, 20, 0, TextAnchor.MiddleRight);
                key.color = Gold;
                keys.Add(key);
                ImageAt(controls, "Rule", x, y + 48, 483, 1, new Color(1, 1, 1, .22f));
                i++;
            }
            back = Button(controls, "Back", "返回", 415, 731, 300, 56, () => Cancel());

            prompt = Panel("Prompt", 748, 490);
            title = Label(prompt, "", 48, 18, 658, 58, 25, 3);
            title.color = Gold;
            question = Label(prompt, "", 48, 89, 656, 64, 30, 2, TextAnchor.MiddleCenter);
            note = Label(prompt, "", 44, 151, 660, 60, 18, 0, TextAnchor.MiddleCenter);
            note.color = new Color32(211, 210, 202, 255);
            options.Add(Button(prompt, "Yes", "是", 176, 218, 396, 54, ChooseSave));
            options.Add(Button(prompt, "No", "否", 176, 282, 396, 54, WithoutSave));
            options.Add(Button(prompt, "Cancel", "取消", 176, 346, 396, 54, () => Cancel()));
            options.Add(Button(prompt, "Manual", "手動儲存", 176, 410, 396, 54, () => Slots(true)));
        }

        private RectTransform Panel(string name, float width, float height)
        {
            var rect = Center(dialog.transform, name, width, height);
            Full(rect, "Border", Gold);
            ImageAt(rect, "Surface", 2, 2, width - 4, height - 4, Dark);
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
            feedback.text = owner.Feedback;
            RefreshTasks();
            ShowMain();
            SyncSlots();
        }

        public void Hide()
        {
            if (!Visible) return;
            owner.Journal.Changed -= RefreshTasks;
            ResetPageFocus();
            gameObject.SetActive(false);
            origin = null;
        }

        private void ShowMain()
        {
            ResetPageFocus();
            page = Page.Main;
            dialog.gameObject.SetActive(false);
            main.interactable = main.blocksRaycasts = !slotsOpen;
            Navigate(actions);
        }

        private void Open(Page next, int index)
        {
            origin = actions[index];
            pending = next;
            ShowPage(next);
        }

        private void ShowPage(Page next)
        {
            ResetPageFocus();
            page = next;
            main.interactable = main.blocksRaycasts = false;
            dialog.gameObject.SetActive(true);
            controls.gameObject.SetActive(page == Page.Controls);
            prompt.gameObject.SetActive(page != Page.Controls);
            if (page == Page.Controls)
            {
                int i = 0;
                foreach (var row in PlayerMenuCanvas.CurrentBindings(PlayerInputService.Instance))
                    keys[i++].text = row.key;
                Navigate(new List<SDGPauseButtonR1> { back });
                return;
            }

            bool save = page == Page.Save;
            bool load = page == Page.Switch;
            bool quit = page == Page.Quit;
            title.text = save ? "儲存遊戲進度" : origin.caption.text;
            question.text = save ? "請選擇儲存方式" : load ? "是否儲存並進入？" :
                quit ? "是否儲存並退出？" : "是否儲存並返回？";
            options[0].caption.text = save ? "另存新檔" : "是";
            options[1].caption.text = save ? "覆蓋目前存檔" : "否";
            // V5 cannot report a committed save or preserve ownership for Save As.
            // Keep its manual entry independent of all pending actions.
            options[0].interactable = !save;
            options[1].interactable = !save && (!quit || CanQuitWithoutSave) &&
                                      (!load || SDGSaveSlotsOverlayV5.Instance);
            options[3].gameObject.SetActive(load && SDGSaveSlotsOverlayV5.Instance);
            note.text = save ? "尚未支援儲存後繼續。請取消後從「切換存檔」手動儲存。" :
                load ? "選擇「否」可開啟存檔清單。手動儲存後會留在暫停畫面。" :
                quit && !CanQuitWithoutSave ? (SDGSaveProgressRuntimeV1.AutoSaveEnabled ?
                    "目前退出會觸發自動儲存，無法略過儲存。" : "編輯器中無法退出遊戲。") :
                "選擇「否」會失去尚未儲存的進度。";
            Navigate(options);
        }

        // The existing runtime writes slot zero on application quit when autosave is enabled.
        private static bool CanQuitWithoutSave => !Application.isEditor && !SDGSaveProgressRuntimeV1.AutoSaveEnabled;

        private void ChooseSave()
        {
            if (page != Page.Save) ShowPage(Page.Save);
        }

        private void WithoutSave()
        {
            switch (page)
            {
                case Page.Switch: Slots(false); break;
                case Page.Home:
                    ShowMain();
                    owner.ReturnToSelection();
                    break;
                case Page.Quit:
                    if (CanQuitWithoutSave) Application.Quit();
                    break;
            }
        }

        private void Slots(bool manual)
        {
            if (page != Page.Switch || !SDGSaveSlotsOverlayV5.Instance) return;
            if (manual) SDGSaveSlotsOverlayV5.OpenSave();
            else SDGSaveSlotsOverlayV5.OpenLoad();
            SyncSlots();
        }

        public bool Cancel()
        {
            if (SDGSaveSlotsOverlayV5.IsOpen || slotsOpen || closedFrame == Time.frameCount) return true;
            if (page == Page.Main) return false;
            closedFrame = Time.frameCount;
            if (page == Page.Save) ShowPage(pending);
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
            SyncSlots();
            if (slotsOpen || !TryStartNavigation(out bool backwards)) return;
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
            if (owner.UsesExternalTaskView && owner.gameObject.scene.path == SDGAdventure.C3.C3ModuleAdapter.ScenePath)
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
