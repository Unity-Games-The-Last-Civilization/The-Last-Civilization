using System.Collections.Generic;
using SDGAdventure.SharedPlayer;
using SDGAdventure.SharedAudio;
using UnityEngine;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    public sealed partial class SDGControlsR1
    {
        Font font;
        Text pageLabel;
        Text menuMusicReading;
        static readonly Color gold = new Color32(245, 190, 60, 255);
        static readonly Color ink = new Color32(13, 13, 14, 227);
        static readonly Color line = new Color32(223, 220, 210, 105);
        // Keep separators at least one physical pixel wide at 1280 x 720.
        const float ruleThickness = 1.35f;
        readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
        static readonly (int page, string action, string label, string english, string description, string art)[] bindings =
        {
            (0, "Move", "移動", "Move", "依序為前進、左移、後退、右移。", "Icon_Move"),
            (0, "Interact", "互動", "Interact", "與場景物件互動、拾取或操作設備。", "Icon_Interact"),
            (0, "Jump", "跳躍", "Jump", "讓角色跳躍並跨越障礙。", "Icon_Jump"),
            (0, "Crouch", "蹲下", "Crouch", "降低身高，通過低矮空間。", "10_Crouch_White"),
            (0, "Sprint", "衝刺", "Sprint", "加快角色移動速度。", "09_Sprint_White"),
            (0, "Inventory", "背包", "Inventory", "開啟或關閉背包，管理物品。", "Icon_Inventory"),
            (0, "TaskList", "任務", "Tasks", "開啟或關閉任務清單。", null),
            (0, "Pause", "暫停", "Pause", "開啟暫停選單。選單內按 Esc 返回。", "Icon_Pause"),
            (0, "Fire", "攻擊", "Fire", "使用裝備挖掘或射擊。", "Icon_Fire"),
            (0, "ScanAim", "掃描／開鏡", "Scan / Aim", "按下掃描；持槍瞄準、搬箱旋轉須按住。", "Icon_ScanAim"),
            (1, "Prone", "趴下", "Prone", "切換趴下姿勢。", null),
            (1, "LeanLeft", "左探頭", "Lean left", "向左側探頭。", null),
            (1, "LeanRight", "右探頭", "Lean right", "向右側探頭。", null),
            (1, "Headlamp", "頭燈", "Headlamp", "開啟或關閉頭燈。", null),
            (1, "Reload", "裝填", "Reload", "為使用中的武器裝填彈藥。", "Icon_Reload"),
            (1, "Drop", "丟棄", "Drop", "放下或丟棄目前物品。", "Icon_Drop"),
            (2, "Slot1", "物品欄 1", "Slot 1", "選取第一格物品。", null),
            (2, "Slot2", "物品欄 2", "Slot 2", "選取第二格物品。", null),
            (2, "Slot3", "物品欄 3", "Slot 3", "選取第三格物品。", null),
            (2, "Slot4", "物品欄 4", "Slot 4", "選取第四格物品。", null),
            (2, "Slot5", "物品欄 5", "Slot 5", "選取第五格物品。", null)
        };

        Sprite Art(string name)
        {
            if (!sprites.TryGetValue(name, out var sprite))
                sprites[name] = sprite = Resources.Load<Sprite>("ControlsR1/" + name);
            return sprite;
        }

        static void Place(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = r.pivot = Vector2.up;
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(x, -y);
        }

        static RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
        {
            var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            r.SetParent(parent, false);
            r.gameObject.layer = parent.gameObject.layer;
            Place(r, x, y, w, h);
            return r;
        }

        Image Picture(Transform p, string art, float x, float y, float w, float h, Color? tint = null)
        {
            var image = Box(p, art ?? "Surface", x, y, w, h).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            if (art != null)
            {
                image.sprite = Art(art);
                if (image.sprite && image.sprite.border != Vector4.zero)
                {
                    image.type = Image.Type.Sliced;
                    image.pixelsPerUnitMultiplier = 1.35f;
                }
            }
            image.color = tint ?? Color.white;
            return image;
        }

        Text Label(Transform p, string caption, float x, float y, float w, float h, int size,
            Color? tint = null, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var label = Box(p, "Label", x, y, w, h).gameObject.AddComponent<Text>();
            label.font = font;
            // Render at double resolution with a uniform scale for fine strokes.
            label.fontSize = size * 2;
            label.fontStyle = FontStyle.Normal;
            label.rectTransform.localScale = Vector3.one * .5f;
            label.rectTransform.sizeDelta *= 2;
            label.text = caption;
            label.color = tint ?? Color.white;
            label.alignment = align;
            label.raycastTarget = false;
            label.supportRichText = false;
            return label;
        }

        static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
        }

        RectTransform table, tableFrame, notice;
        SDGFrontendPageFocus focus;
        bool navigating, returnToPlayer;
        int category = -1, openedFrame;
        Image headingRule;
        readonly SDGSettingsButtonImage[] categoryFaces = new SDGSettingsButtonImage[4];
        Sprite menuPlate;
        Text title, subtitle, invertReading, autoReading, screenReading, qualityReading, modeReading;
        Text sprintReading, crouchReading, perspectiveReading, pausedPlayerName;
        readonly RectTransform[] sections = new RectTransform[4];
        readonly Image[] volumeFocus = new Image[4];
        readonly Slider[] volumes = new Slider[4];
        readonly Text[] volumeLabels = new Text[4];

        SDGSettingsButtonImage Action(Transform p, string name, float x, float y, float w, float h,
            UnityEngine.Events.UnityAction click, bool menu = false)
        {
            var surface = Box(p, name, x, y, w, h);
            var face = surface.gameObject.AddComponent<SDGSettingsButtonImage>();
            face.normal = Art(w < 90 ? "06_Keycap" : "08_Back_Reset_Button");
            face.selected = menu ? menuPlate : Art(w < 135 ? "03_Hold_Selected" : "05_Apply");
            face.sprite = face.normal;
            face.caption = Label(surface, "", 0, 0, w, h, 18, null, TextAnchor.MiddleCenter);
            face.icon = Picture(surface, null, 0, 0, 1, 1);
            face.icon.name = "Icon";
            face.icon.preserveAspect = true;
            face.icon.enabled = false;
            var b = surface.gameObject.AddComponent<SDGMenuButtonR2>();
            face.button = b;
            b.targetGraphic = face;
            if (click != null) b.onClick.AddListener(() => { if (focus.CanActivate) click(); });
            SDGAdventure.SharedAudio.SharedAudioManager.BindButton(b);
            return face;
        }

        void SetIcon(SDGSettingsButtonImage face, string art, float x, float y, float w, float h)
        {
            Place(face.icon.rectTransform, x, y, w, h);
            face.icon.sprite = Art(art);
            face.icon.enabled = true;
        }

        void Brand()
        {
            // Keep the original child order, transforms, materials and tracking.
            var content = brandSource;
            menuPlate = content.Find("Settings").GetComponent<SDGMenuButtonR2>().image.sprite;
            var header = Box(transform, "Brand", 7, 3, 1920, 1080);
            var footer = Box(transform, "Signature", 12, 199, 1920, 1080);
            header.localScale = Vector3.one * .65f;
            footer.localScale = Vector3.one * .69f;
            foreach (RectTransform item in content)
            {
                Vector2 pos = item.anchoredPosition;
                bool title = pos.x <= 540 && pos.y < -70 && pos.y > -310;
                bool signature = pos.x <= 605 && pos.y < -920;
                if (!title && !signature) continue;
                var copy = Instantiate(item, title ? header : footer, false);
                copy.name = item.name;
                foreach (var g in copy.GetComponentsInChildren<Graphic>(true)) g.raycastTarget = false;
            }
        }

        RectTransform sidebarSurface, sidebarFill;

        void Build()
        {
            gameObject.layer = transform.parent.gameObject.layer;
            // Keep modal input blocking while the host supplies the visible background.
            Picture(transform, null, -3000, -2000, 8000, 5000, Color.clear).raycastTarget = true;
            // Extend only the paint behind the controls, never the hit targets.
            sidebarSurface = Box(transform, "Sidebar background", 0, 0, 453, 941);
            sidebarFill = Picture(sidebarSurface, null, 0, 0, 405, 941, new Color(.025f,.025f,.025f,.94f)).rectTransform;
            for (int i = 0; i < 16; i++)
                Picture(sidebarSurface, null, 405 + i * 3, 0, 3, 941, new Color(.025f,.025f,.025f,.94f * (16 - i) / 16));
            Brand();
            // The front-end version overlay sits above the dialog in the main menu.
            if (returnToPause != null)
            {
                var version = Label(transform, SDGFrontEndController.MenuVersionLabel, 19, 899, 195, 36, 19);
                version.fontStyle = FontStyle.Bold;
                version.verticalOverflow = VerticalWrapMode.Overflow;
            }
            focus = gameObject.AddComponent<SDGFrontendPageFocus>();
            string[] categories = { "遊 戲", "畫 面", "音 效", "操 作", "語 言" };
            string[] icons = { "02_Gamepad", "03_Display", "04_Audio", "08_Mouse_White", "06_Language" };
            for (int j = 0; j < 5; j++)
            {
                int tab = new[] { 3, 1, 0, 2, -1 }[j];
                int y = 253 + j * 62;
                var face = Action(transform, categories[j], 76, y + 1, 322, 54,
                    tab >= 0 ? () => SelectCategory(tab) : null, true);
                SetIcon(face, icons[j], 23, 11, 33, 32);
                Place(face.caption.rectTransform, 78, 0, 450, 108);
                face.caption.alignment = TextAnchor.MiddleLeft;
                face.caption.fontSize = 56;
                face.caption.text = categories[j];
                if (tab >= 0)
                {
                    categoryFaces[tab] = face;
                    sidebar.Add(face.button);
                }
                else
                {
                    face.button.navigation = new Navigation { mode = Navigation.Mode.None };
                    face.raycastTarget = false;
                    face.button.interactable = false;
                }
            }
            title = Label(transform, "", 451, 52, 370, 53, 35);
            title.gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 4;
            subtitle = Label(transform, "", 452, 98, 175, 29, 16);
            headingRule = Picture(transform, null, 575, 122, 856, ruleThickness, line);
            for (int j = 0; j < sections.Length; j++)
                sections[j] = Box(transform, "Section " + j, 0, 0, 1672, 941);
            BuildOptions();
            BuildTable();
            BuildSettings();
            notice = Picture(transform, null, 456, 783, 975, 47, ink).rectTransform;
            status = Label(transform, "", 466, 783, 955, 46, 17, gold, TextAnchor.MiddleCenter);
            apply = Footer("Apply", "✓   套用    APPLY", 527, 233, null, ApplyPage);
            reset = Footer("Reset", "重設按鍵  RESET KEYS", 805, 262, "13_Reset", ResetPageValues);
            back = Footer("Back", "返回    BACK", 1107, 230, "19_Back_Arrow", Close);
        }

        void SetContentVisible(bool visible)
        {
            title.gameObject.SetActive(visible);
            subtitle.gameObject.SetActive(visible);
            headingRule.gameObject.SetActive(visible);
            notice.gameObject.SetActive(visible);
            status.gameObject.SetActive(visible);
            apply.gameObject.SetActive(visible);
            reset.gameObject.SetActive(visible);
            // Keep Back accessible without putting controls in the empty content area.
            ((RectTransform)back.transform).anchoredPosition =
                visible ? new Vector2(1107, -847) : new Vector2(76, -625);
        }

        void SelectCategory(int index)
        {
            if (category == index) return;
            if (category < 0) SetContentVisible(true);
            category = index;
            for (int i = 0; i < sections.Length; i++) sections[i].gameObject.SetActive(i == index);
            title.text = new[] { "音效設定", "畫面設定", "操作設定", "遊戲設定" }[index];
            subtitle.text = new[] { "A U D I O", "D I S P L A Y", "C O N T R O L S", "G A M E" }[index];
            reset.GetComponentInChildren<Text>(true).text = index == 2 ? "重設按鍵  RESET KEYS" : "預設設定  DEFAULTS";
            status.text = index == 2 ? "選取按鍵即可變更。Esc 取消綁定，返回會捨棄未套用的變更。" :
                index == 0 ? "即時預聽，0% 為靜音。按「套用」儲存遊戲、畫面與音效設定。" :
                "按「套用」儲存遊戲、畫面與音效設定。操作設定請在操作頁另行套用。";
            RenderSettings();
            if (index == 2 && page < 0) ShowPage(0);
            else Navigate();
        }

        void ApplyPage()
        {
            if (category == 2) { Apply(); return; }
            owner.Save();
            appliedInvert = owner.Draft.invertY;
            RenderSettings();
            status.text = "遊戲、畫面與音效設定已儲存。";
        }

        void ResetPageValues()
        {
            if (category == 2) { ResetKeys(); return; }
            owner.Defaults();
            RenderSettings();
            sensitivity.SetValueWithoutNotify(owner.Draft.sensitivity);
            Invert(owner.Draft.invertY);
            status.text = "已載入預設設定（含滑鼠），按「套用」才會儲存。按鍵配置保持原值。";
        }

        void RenderSettings()
        {
            var d = owner.Draft;
            autoReading.text = d.autoSave ? "開  ON" : "關  OFF";
            modeReading.text = d.fullscreen ? "全螢幕" : "視窗";
            screenReading.text = owner.ResolutionCaption;
            qualityReading.text = owner.QualityCaption;
            sprintReading.text = "奔跑模式　" + ModeCaption(service.Keybindings.Settings.sprintMode);
            crouchReading.text = "蹲下模式　" + ModeCaption(service.Keybindings.Settings.crouchMode);
            perspectiveReading.text = "視角　" + (PlayerViewPreference.Mode == PlayerViewMode.FirstPerson ? "第一人稱" : "第三人稱");
            if (pausedPlayerName)
                pausedPlayerName.text = "玩家：「" + (SDGSaveProfilesV2.Active?.name ??
                    PlayerPrefs.GetString("SDG_FE_PlayerName", "回收探險者")) + "」";
            volumes[0].SetValueWithoutNotify(d.master);
            volumes[1].SetValueWithoutNotify(d.music);
            volumes[2].SetValueWithoutNotify(d.ui);
            volumes[3].SetValueWithoutNotify(d.effects);
            for (int j = 0; j < volumes.Length; j++)
                volumeLabels[j].text = Mathf.RoundToInt(volumes[j].value * 100) + "%";
            if (menuMusicReading)
                menuMusicReading.text = d.useAlternateMenuMusic ? "新版 BGM" : "原版 BGM";
        }

        void ChangeVolume(int index, float volume)
        {
            var d = owner.Draft;
            switch (index)
            {
                case 0: d.master = volume; break;
                case 1: d.music = volume; break;
                case 2: d.ui = volume; break;
                case 3: d.effects = volume; break;
            }
            owner.PreviewAudio();
            RenderSettings();
            status.text = "正在預聽。按「套用」儲存，返回將還原已儲存的音量。";
        }

        void ChangeDisplay(int index, int delta)
        {
            if (index == 0) owner.Draft.fullscreen = !owner.Draft.fullscreen;
            else if (index == 1) owner.SelectResolution(delta);
            else owner.SelectQuality(delta);
            RenderSettings();
            status.text = "畫面設定尚未套用。";
        }

        void BuildSettings()
        {
            // Keep the serialized controller and its data bindings alive, but retire the old window.
            var dialog = transform.parent;
            if (returnToPause == null)
            {
                var legacy = dialog.Find("SDG Settings V1 Root");
                foreach (var g in dialog.GetComponents<Graphic>()) g.enabled = false;
                foreach (Transform item in dialog)
                    if (item != transform && item != legacy) item.gameObject.SetActive(false);
                // OpenSettings may reactivate this container. Its V1 pages and tabs must stay retired.
                foreach (Transform item in legacy) item.gameObject.SetActive(false);
                foreach (var tab in owner.tabs) tab.interactable = false;
            }

            Text SettingRow(int tab, int index, string label, string english)
            {
                var root = sections[tab];
                int y = 164 + index * 116;
                Picture(root, null, 456, y, 975, 94, ink);
                SectionFrame("Setting Frame", 456, y, 975, 94, root);
                Label(root, label, 499, y + 9, 300, 40, 24);
                Label(root, english, 500, y + 47, 300, 32, 16);
                bool volume = tab == 0 && index < volumes.Length;
                return Label(root, "", volume ? 1310 : 900, y, volume ? 92 : 385, 94, 21, gold,
                    volume ? TextAnchor.MiddleRight : TextAnchor.MiddleCenter);
            }

            var game = sections[3];
            autoReading = SettingRow(3, 0, "自動儲存", "Auto Save");
            Action(game, "AutoSave", 1265, 187, 130, 48, () =>
            {
                owner.Draft.autoSave = !owner.Draft.autoSave;
                RenderSettings();
                status.text = "自動儲存設定尚未套用。";
            }).caption.text = "切換";
            Picture(game, null, 456, 292, 975, 410, ink);
            SectionFrame("Player Frame", 456, 292, 975, 410, game);
            var summary = dialog.Find("SDG R1.3 Player info in Settings");
            if (summary)
            {
                summary.SetParent(game, false);
                summary.GetComponent<Image>().enabled = false;
                summary.GetComponent<RectTransform>().anchoredPosition = new Vector2(107, 41);
                summary.gameObject.SetActive(true);
            }
            else
            {
                Label(game, "目前玩家資訊", 499, 332, 883, 55, 27, null, TextAnchor.MiddleCenter);
                pausedPlayerName = Label(game, "", 499, 413, 883, 59, 25, null, TextAnchor.MiddleCenter);
                Label(game, "玩家管理請從主選單開啟", 499, 491, 883, 49, 20, null, TextAnchor.MiddleCenter);
            }
            string[] players = { "新增玩家", "編輯／更換頭像", "切換／刪除玩家" };
            for (int i = 0; i < players.Length; i++)
            {
                var entry = dialog.Find("SDG R1.3 Action - " + players[i]);
                var original = entry ? entry.GetComponent<Button>() : null;
                var face = Action(game, players[i], 500 + i * 303, 587, 280, 56, original ? () =>
                {
                    returnToPlayer = true;
                    original.onClick.Invoke();
                } : null);
                face.button.interactable = original != null;
                face.raycastTarget = original != null;
                face.caption.text = players[i];
            }
            sprintReading = Action(game, "Sprint Mode", 456, 715, 228, 48, () =>
            {
                service.SetSprintMode(OtherMode(service.Keybindings.Settings.sprintMode));
                SavedControlMode();
            }).caption;
            crouchReading = Action(game, "Crouch Mode", 705, 715, 228, 48, () =>
            {
                service.SetCrouchMode(OtherMode(service.Keybindings.Settings.crouchMode));
                SavedControlMode();
            }).caption;
            perspectiveReading = Action(game, "Perspective Mode", 954, 715, 228, 48, () =>
            {
                PlayerViewPreference.Mode = PlayerViewPreference.Mode == PlayerViewMode.FirstPerson
                    ? PlayerViewMode.ThirdPerson : PlayerViewMode.FirstPerson;
                SavedControlMode();
            }).caption;
            Action(game, "Restore Player Controls", 1203, 715, 228, 48, RestorePlayerControls)
                .caption.text = "恢復操作預設";

            modeReading = SettingRow(1, 0, "顯示模式", "Display Mode");
            screenReading = SettingRow(1, 1, "解析度", "Resolution");
            qualityReading = SettingRow(1, 2, "畫質", "Quality");
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                foreach (int step in new[] { -1, 1 })
                {
                    var button = Action(sections[1], "Display" + i + (step > 0 ? "Next" : "Prev"),
                        step > 0 ? 1328 : 800, 186 + i * 116, 58, 50, () => ChangeDisplay(index, step));
                    SetIcon(button, step > 0 ? "21_Chevron_Right" : "20_Chevron_Left", 21, 13, 16, 24);
                }
            }

            string[] labels = { "主音量", "背景音樂", "介面音效", "遊戲音效" };
            string[] english = { "Master Volume", "Music", "Interface", "Sound Effects" };
            for (int i = 0; i < volumes.Length; i++)
            {
                int index = i;
                volumeLabels[i] = SettingRow(0, i, labels[i], english[i]);
                var slider = Instantiate(sensitivity, sections[0], false);
                slider.name = "Volume" + i;
                Place((RectTransform)slider.transform, 853, 189 + i * 116, 441, 43);
                slider.minValue = 0;
                slider.maxValue = 1;
                slider.onValueChanged = new Slider.SliderEvent();
                slider.onValueChanged.AddListener(v => ChangeVolume(index, v));
                volumes[i] = slider;
                volumeFocus[i] = slider.transform.GetChild(sliderFocus.transform.GetSiblingIndex()).GetComponent<Image>();
            }
            if (owner.CanSelectMenuMusic)
            {
                menuMusicReading = SettingRow(0, volumes.Length, "主畫面音樂", "Menu Music");
                menuMusicReading.name = "Menu Music Value";
                var previousMusic = Action(sections[0], "Menu Music Previous", 800, 650, 58, 50, ChangeMenuMusic);
                var nextMusic = Action(sections[0], "Menu Music Next", 1328, 650, 58, 50, ChangeMenuMusic);
                SetIcon(previousMusic, "20_Chevron_Left", 21, 13, 16, 24);
                SetIcon(nextMusic, "21_Chevron_Right", 21, 13, 16, 24);
            }
            Action(sections[0], "Restore Audio", 1091, owner.CanSelectMenuMusic ? 730 : 644, 340, 50, RestoreAudioDefaults)
                .caption.text = "恢復預設音量  DEFAULT VOLUME";
        }

        void ChangeMenuMusic()
        {
            owner.Draft.useAlternateMenuMusic = !owner.Draft.useAlternateMenuMusic;
            owner.PreviewMenuMusic();
            RenderSettings();
            status.text = "正在預聽主畫面音樂。按「套用」儲存，返回將還原已儲存的選擇。";
        }

        void RestoreAudioDefaults()
        {
            var defaults = SharedAudioSettings.Defaults;
            var settings = owner.Draft;
            settings.master = defaults.master;
            settings.music = defaults.music;
            settings.ui = defaults.ui;
            settings.effects = defaults.effects;
            owner.PreviewAudio();
            RenderSettings();
            status.text = "已預聽預設音量。按「套用」儲存。";
        }

        static string ModeCaption(ButtonMode mode) => mode == ButtonMode.Hold ? "按住" : "切換";
        static ButtonMode OtherMode(ButtonMode mode) => mode == ButtonMode.Hold ? ButtonMode.Toggle : ButtonMode.Hold;

        void SavedControlMode()
        {
            RenderSettings();
            status.text = "操作模式已儲存。";
        }

        void BuildOptions()
        {
            for (int j = 0; j < 2; j++)
            {
                int y = 143 + j * 55;
                Picture(sections[2], null, 456, y, 975, 52, ink);
                SectionFrame("Option Frame", 456, y, 975, 52);
                Picture(sections[2], j == 0 ? "Icon_Sensitivity" : "Icon_Invert", 474, y + 10, 32, 32).preserveAspect = true;
                Label(sections[2], j == 0 ? "滑鼠靈敏度" : "反轉 Y 軸", 522, y, 128, 49, 22);
                Label(sections[2], j == 0 ? "Mouse Sensitivity" : "Invert Y-Axis", 660, y, 212, 51, 16);
            }
            var track = Picture(sections[2], null, 897, 148, 441, 43);
            track.raycastTarget = true;
            sensitivity = track.gameObject.AddComponent<Slider>();
            sensitivity.name = "Sensitivity";
            track.color = Color.clear;
            sensitivity.transition = Selectable.Transition.None;
            sliderFocus = Picture(track.transform, null, 4, 35, 433, 2, gold);
            sliderFocus.enabled = false;
            Picture(track.transform, null, 4, 16, 433, 11, line);
            var area = Box(track.transform, "Travel", 5, 16, 431, 11);
            var fill = Picture(area, null, 0, 0, 431, 11, gold);
            Stretch(fill.rectTransform);
            sensitivity.fillRect = fill.rectTransform;
            var handle = Picture(area, null, 0, 0, 14, 23).rectTransform;
            handle.pivot = Vector2.one * .5f;
            handle.sizeDelta = new Vector2(14, 12);
            handle.anchoredPosition = Vector2.zero;
            sensitivity.handleRect = handle;
            sensitivity.minValue = .1f;
            sensitivity.maxValue = 10;
            value = Label(sections[2], "", 1347, 142, 70, 50, 21, null, TextAnchor.MiddleRight);
            sensitivity.onValueChanged.AddListener(ShowSensitivityDraft);
            invertReading = Label(sections[2], "", 897, 198, 240, 52, 18, gold, TextAnchor.MiddleRight);
            off = Option("關  OFF", 1179, false);
            on = Option("開  ON", 1300, true);
        }

        Button Option(string caption, int x, bool state)
        {
            var b = Action(sections[2], caption, x, 207, 109, 34, () =>
            {
                Invert(state);
                status.text = inverted == appliedInvert ? "反轉 Y 軸與已套用的設定一致。" :
                    "反轉 Y 軸尚未套用。目前生效：" + (appliedInvert ? "開 ON" : "關 OFF");
            });
            b.caption.text = caption;
            return b.button;
        }

        Image sliderFocus;
        void UpdateFocus()
        {
            var system = UnityEngine.EventSystems.EventSystem.current;
            var target = system.currentSelectedGameObject;
            // The outer menu may have selected its now inactive V1 tab on entry.
            if (target && !target.activeInHierarchy)
            {
                system.SetSelectedGameObject(null);
                target = null;
            }
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (focus.PointerTookOver())
            {
                navigating = false;
                if (target && mouse != null && target.transform.IsChildOf(transform) &&
                    !RectTransformUtility.RectangleContainsScreenPoint((RectTransform)target.transform, mouse.position.ReadValue()))
                    system.SetSelectedGameObject(null);
            }
            if (focus.ReadNavigation(out bool backwards))
            {
                navigating = true;
                if (!system.currentSelectedGameObject) sidebar[backwards ? sidebar.Count - 1 : 0].Select();
            }
            // R2 owns transient pointer/keyboard focus and pressed feedback. Only
            // show the confirmed category when no sidebar button owns that focus.
            var current = system.currentSelectedGameObject;
            var temporary = current ? current.GetComponent<SDGMenuButtonR2>() : null;
            bool sidebarFocus = temporary && sidebar.Contains(temporary);
            for (int i = 0; i < categoryFaces.Length; i++)
            {
                var face = categoryFaces[i];
                if (face.button != temporary)
                    face.ShowConfirmed(!sidebarFocus && category == i);
            }
            sliderFocus.enabled = navigating ? sensitivity.gameObject == system.currentSelectedGameObject :
                mouse != null && RectTransformUtility.RectangleContainsScreenPoint(
                    (RectTransform)sensitivity.transform, mouse.position.ReadValue());
            for (int i = 0; i < volumes.Length; i++)
                volumeFocus[i].enabled = navigating && volumes[i].gameObject == system.currentSelectedGameObject;
        }

        void SetMouseIcon(SDGSettingsButtonImage key, bool visible)
        {
            if (visible) SetIcon(key, "08_Mouse_White", 7, 3, 21, 27);
            else key.icon.enabled = false;
        }

        void ResizeTable(float bottom)
        {
            float extra = Mathf.Max(0, bottom - 769);
            table.sizeDelta = new Vector2(975, 509 + extra);
            tableFrame.sizeDelta = new Vector2(975, 509 + extra);
            float top = 783 + extra * .8f;
            float height = 838 - top;
            Place(notice, 456, top, 975, height);
            Place(status.rectTransform, 466, top, 1910, height * 2);
        }

        static void LayoutRow(RectTransform row, Text[] labels, float top, float height, bool wrap)
        {
            Place(row, 456, top, 975, height);
            float center = (height - 46) / 2;
            foreach (string child in new[] { "Art", "Symbol" })
                Place((RectTransform)row.Find(child), 38, center + 7, 32, 32);
            Place((RectTransform)row.Find("Action divider"), wrap ? 220 : 302, 5, ruleThickness, height - 10);
            Place((RectTransform)row.Find("Divider"), wrap ? 656 : 556, 5, ruleThickness, height - 10);
            bool wide = labels[0].text.Length >= 4;
            Place(labels[0].rectTransform, 98, center, 216, 90);
            Place(labels[1].rectTransform, wide ? 211 : 166, center, wide ? 180 : 264, 90);
            Place(labels[2].rectTransform, wrap ? 669 : 590, 0, wrap ? 604 : 762, height * 2);
        }

        RectTransform SectionFrame(string name, float x, float y, float width, float height, Transform root = null)
        {
            var frame = Picture(root ? root : sections[2], "Final_Section_Frame", x, y, width, height, line);
            frame.name = name;
            frame.fillCenter = false;
            // Preserve a full pixel of the sampled straight edge at 720p.
            frame.pixelsPerUnitMultiplier = 1f / ruleThickness;
            return frame.rectTransform;
        }

        void BuildTable()
        {
            table = Picture(sections[2], null, 456, 264, 975, 509, ink).rectTransform;
            tableFrame = SectionFrame("Bindings Frame", 456, 264, 975, 509);
            Picture(sections[2], "12_Keyboard_Gold", 474, 275, 31, 23);
            Label(sections[2], "按鍵綁定", 522, 262, 114, 45, 23);
            Label(sections[2], "Key Bindings", 640, 264, 146, 43, 17);
            Label(sections[2], "功能說明", 1046, 262, 95, 48, 20);
            Label(sections[2], "Description", 1144, 262, 230, 48, 17).gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 2;
            previous = Action(sections[2], "Previous", 802, 267, 46, 38, () => ShowPage((page + 2) % 3)).button;
            next = Action(sections[2], "Next", 918, 267, 46, 38, () => ShowPage((page + 1) % 3)).button;
            foreach (var arrow in new[] {previous, next})
                SetIcon(arrow.GetComponent<SDGSettingsButtonImage>(), arrow == previous ? "20_Chevron_Left" : "21_Chevron_Right", 16, 8, 14, 21);
            pageLabel = Label(sections[2], "", 849, 264, 66, 44, 17, gold, TextAnchor.MiddleCenter);
            for (int j = 0; j < 10; j++)
            {
                var row = Box(sections[2], "Row " + j, 456, 309 + j * 46, 975, 46);
                rows.Add(row.gameObject);
                Picture(row, null, 0, 0, 975, ruleThickness, line);
                Picture(row, null, 302, 5, ruleThickness, 36, line).name = "Action divider";
                Picture(row, null, 556, 5, ruleThickness, 36, line).name = "Divider";
                Picture(row, null, 38, 7, 32, 32).name = "Art";
                row.Find("Art").GetComponent<Image>().preserveAspect = true;
                Label(row, "", 98, 0, 107, 44, 20).gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 2;
                Label(row, "", 211, 0, 90, 45, 15).gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 1.6f;
                Label(row, "", 590, 0, 381, 44, 18).gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 2;
                Box(row, "Symbol", 38, 7, 32, 32).gameObject.AddComponent<SDGControlsGlyph>().raycastTarget = false;
                for (int k = 0; k < 4; k++)
                {
                    Action(row, "Key", 0, 0, 45, 34, null);
                }
            }
        }

        Button Footer(string name, string text, int x, int w, string icon, UnityEngine.Events.UnityAction click)
        {
            var b = Action(transform, name, x, 847, w, 46, click);
            b.caption.text = text;
            b.caption.gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 2;
            b.caption.fontSize = 38;
            if (icon != null)
            {
                SetIcon(b, icon, name == "Back" ? 30 : 10, 12, 25, 22);
                Place(b.caption.rectTransform, 42, 0, (w-52)*2, 92);
            }
            return b.button;
        }

        void Navigate()
        {
            var path = new List<Selectable>();
            if (category == 2)
            {
                path.AddRange(new Selectable[] { sensitivity, off, on, previous, next });
                path.AddRange(keys);
            }
            else if (category >= 0)
                foreach (var selectable in sections[category].GetComponentsInChildren<Selectable>(true))
                    if (selectable.IsInteractable()) path.Add(selectable);
            if (category >= 0) path.AddRange(new Selectable[] { apply, reset });
            path.Add(back);
            path.AddRange(sidebar);
            for (int j = 0; j < path.Count; j++)
            {
                var before = path[(j+path.Count-1)%path.Count];
                var after = path[(j+1)%path.Count];
                path[j].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit, selectOnUp = before, selectOnDown = after,
                    selectOnLeft = path[j] is Slider ? null : before, selectOnRight = path[j] is Slider ? null : after
                };
            }
        }
    }

    // R2 writes clear, white or its pressed tint to one target Graphic.
    // Use that same transition to swap whole sprites on the settings frame.
    internal sealed class SDGSettingsButtonImage : Image
    {
        internal Sprite normal, selected;
        internal SDGMenuButtonR2 button;
        internal Image icon;
        internal Text caption;

        // Persistent selection uses the same complete Plate and text/icon palette
        // as R2. Never transfer EventSystem focus or dispatch a second select event.
        internal void ShowConfirmed(bool confirmed)
        {
            if (!button.IsInteractable() || sprite == (confirmed ? selected : normal)) return;
            color = confirmed ? Color.white : Color.clear;
            icon.color = caption.color = confirmed ? new Color32(12, 11, 9, 255) : new Color32(218, 216, 213, 255);
            caption.fontStyle = confirmed ? FontStyle.Bold : FontStyle.Normal;
        }

        public override Color color
        {
            get => base.color;
            set
            {
                bool active = value.a > 0 && button && button.IsInteractable();
                sprite = active ? selected : normal;
                base.color = active ? value : new Color(1, 1, 1, button && !button.IsInteractable() ? .34f : .75f);
            }
        }
    }
}
