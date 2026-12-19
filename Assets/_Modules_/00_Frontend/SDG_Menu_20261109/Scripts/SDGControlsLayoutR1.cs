using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    public sealed partial class SDGControlsR1
    {
        Font font;
        Text pageLabel;
        static readonly Color gold = new Color32(245, 190, 60, 255);
        static readonly Color ink = new Color32(10, 10, 11, 222);
        static readonly Color line = new Color32(223, 220, 210, 105);
        readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
        static readonly (int page, string action, string label, string english, string description, string art)[] bindings =
        {
            (0, "Move", "移動", "Move", "依序為前進、左移、後退、右移。", null),
            (0, "Interact", "互動", "Interact", "與場景物件互動、拾取或操作設備。", null),
            (0, "Jump", "跳躍", "Jump", "讓角色跳躍並跨越障礙。", null),
            (0, "Crouch", "蹲下", "Crouch", "降低身高，通過低矮空間。", "10_Crouch_White"),
            (0, "Sprint", "衝刺", "Sprint", "加快角色移動速度。", "09_Sprint_White"),
            (0, "Inventory", "背包", "Inventory", "開啟或關閉背包，管理物品。", null),
            (0, "TaskList", "任務", "Tasks", "開啟或關閉任務清單。", null),
            (0, "Pause", "暫停", "Pause", "開啟暫停選單。選單內按 Esc 返回。", null),
            (0, "Fire", "攻擊", "Fire", "使用裝備挖掘或射擊。", null),
            (0, "ScanAim", "掃描／開鏡", "Scan / Aim", "使用掃描器或瞄準，搬箱時按住旋轉。", null),
            (1, "Prone", "趴下", "Prone", "切換趴下姿勢。", "10_Crouch_White"),
            (1, "LeanLeft", "左探頭", "Lean left", "向左側探頭。", null),
            (1, "LeanRight", "右探頭", "Lean right", "向右側探頭。", null),
            (1, "Headlamp", "頭燈", "Headlamp", "開啟或關閉頭燈。", null),
            (1, "Reload", "裝填", "Reload", "為使用中的武器裝填彈藥。", "13_Reset"),
            (1, "Drop", "丟棄", "Drop", "放下或丟棄目前物品。", null),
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

        SDGLoadButtonR1 prototype;
        SDGFrontendPageFocus focus;
        bool navigating;
        readonly List<SDGLoadButtonR1> buttons = new List<SDGLoadButtonR1>();

        SDGLoadButtonR1 Action(Transform p, string name, float x, float y, float w, float h, UnityEngine.Events.UnityAction click)
        {
            var surface = Box(p, name, x, y, w, h);
            var fill = Picture(surface, null, 0, 0, w, h);
            Stretch(fill.rectTransform);
            var rim = Picture(surface, null, 0, 0, w, h);
            Stretch(rim.rectTransform);
            rim.raycastTarget = true;
            var b = surface.gameObject.AddComponent<SDGLoadButtonR1>();
            b.targetGraphic = rim;
            b.primary = true;
            b.fill = fill;
            b.goldFrame = name == "Key" || name == "Previous" || name == "Next"
                ? Art("03_Hold_Selected") : prototype.goldFrame;
            b.normalFrame = name == "Key" ? Art("06_Keycap") : prototype.normalFrame;
            rim.sprite = b.normalFrame;
            if (name == "Key" || name == "Previous" || name == "Next")
            {
                rim.type = Image.Type.Sliced;
                rim.pixelsPerUnitMultiplier = 1.35f;
            }
            b.caption = Label(surface, "", 0, 0, w, h, 18, null, TextAnchor.MiddleCenter);
            if (click != null) b.onClick.AddListener(() => { if (focus.CanActivate) click(); });
            buttons.Add(b);
            return b;
        }

        void Brand()
        {
            // Keep the original child order, transforms, materials and tracking.
            var content = FindFirstObjectByType<SDGFrontEndController>().mainMenuScreen.transform.Find("Main Menu R2/Content");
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

        void Build()
        {
            gameObject.layer = transform.parent.gameObject.layer;
            Picture(transform, null, -3000, -2000, 8000, 5000, Color.black).raycastTarget = true;
            Picture(transform, "Background", 0, 0, 1672, 941, new Color(.82f,.82f,.82f));
            Picture(transform, null, 0, 0, 441, 941, new Color(.03f,.03f,.03f,.96f));
            Brand();
            focus = gameObject.AddComponent<SDGFrontendPageFocus>();
            prototype = Resources.Load<GameObject>("SDGCreditsR1").GetComponentInChildren<SDGLoadButtonR1>(true);
            string[] categories = { "遊 戲", "畫 面", "音 效", "操 作", "語 言" };
            string[] icons = { "02_Gamepad", "03_Display", "04_Audio", "05_Mouse_Black", "06_Language" };
            for (int j = 0; j < 5; j++)
            {
                int tab = new[] { 3, 1, 0, 2, -1 }[j];
                int y = 251 + j * 62;
                if (j == 3) Picture(transform, "02_Nav_Selected", 75, y, 327, 58);
                if (j < 3)
                {
                    var b = Action(transform, categories[j], 76, y, 321, 57, () => Close(tab));
                    sidebar.Add(b);
                    b.fill.raycastTarget = true;
                    b.normalFrame = Art("05_Unselected_Button");
                    // Only the current category has diagonal stripes. Hover uses
                    // the shared arrow so it cannot look like a second open page.
                    b.goldFrame = prototype.goldFrame;
                    b.icon = Picture(b.transform, icons[j], 23, 13, 33, 32);
                    b.icon.preserveAspect = true;
                    b.normalIcon = b.icon.sprite;
                    Place(b.caption.rectTransform, 78, 0, 450, 112);
                    b.caption.alignment = TextAnchor.MiddleLeft;
                    b.caption.fontSize = 56;
                    b.caption.text = categories[j];
                }
                else
                {
                    Picture(transform, icons[j], 99, y + 13, 33, 32, j == 4 ? Color.gray : Color.white).preserveAspect = true;
                    Label(transform, categories[j], 154, y, 225, 56, 28, j == 3 ? Color.black : Color.gray);
                }
                Picture(transform, null, 76, y + 59, 308, 1, line);
            }
            Label(transform, "操作設定", 451, 52, 370, 53, 35).gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 4;
            Label(transform, "C O N T R O L S", 452, 98, 175, 29, 16);
            Picture(transform, null, 591, 122, 840, 1, line);
            BuildOptions();
            BuildTable();
            Picture(transform, null, 456, 783, 975, 47, ink);
            status = Label(transform, "", 466, 783, 955, 46, 17, gold, TextAnchor.MiddleCenter);
            apply = Footer("Apply", "✓   套用    APPLY", 527, 233, null, Apply);
            reset = Footer("Reset", "重設按鍵   RESET KEYS", 795, 286, "13_Reset", ResetKeys);
            back = Footer("Back", "返回    BACK", 1107, 230, "19_Back_Arrow", () => Close(-1));
        }

        void BuildOptions()
        {
            for (int j = 0; j < 2; j++)
            {
                int y = 143 + j * 55;
                Picture(transform, null, 456, y, 975, 52, ink);
                Picture(transform, "02_White_Setting_Frame", 453, y - 1, 981, 55, line);
                Box(transform, "Parameter", 474, y+10, 32, 32).gameObject.AddComponent<SDGControlsGlyph>().Set(j == 0 ? "Fire" : "Invert");
                Label(transform, j == 0 ? "滑鼠靈敏度" : "反轉 Y 軸", 522, y, 128, 49, 22);
                Label(transform, j == 0 ? "Mouse Sensitivity" : "Invert Y-Axis", 660, y, 212, 51, 16);
            }
            var track = Picture(transform, null, 897, 148, 441, 43);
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
            value = Label(transform, "", 1347, 142, 70, 50, 21, null, TextAnchor.MiddleRight);
            sensitivity.onValueChanged.AddListener(v => value.text = v.ToString("0.00"));
            off = Option("關  OFF", 1179, false);
            on = Option("開  ON", 1300, true);
        }

        Button Option(string caption, int x, bool state)
        {
            var b = Action(transform, caption, x, 205, 109, 38, () => Invert(state));
            b.caption.text = caption;
            b.normalFrame = Art("05_Unselected_Button");
            Picture(b.transform, null, 9, 32, 91, 3, Color.black).name = "Value";
            return b;
        }

        void SetOption(Button button, bool selected)
        {
            button.transform.Find("Value").gameObject.SetActive(selected);
            var b = (SDGLoadButtonR1)button;
            b.normalFrame = Art(selected ? "03_Hold_Selected" : "05_Unselected_Button");
            b.Mark(selected);
        }

        Image sliderFocus;
        void UpdateFocus()
        {
            if (focus.PointerTookOver()) navigating = false;
            if (focus.ReadNavigation(out _)) navigating = true;
            var target = UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject;
            if (navigating && !target) sensitivity.Select();
            var mouse = UnityEngine.InputSystem.Mouse.current;
            sliderFocus.enabled = navigating ? sensitivity.gameObject == target :
                mouse != null && RectTransformUtility.RectangleContainsScreenPoint(
                    (RectTransform)sensitivity.transform, mouse.position.ReadValue());
            foreach (var b in buttons)
            {
                if (!b.isActiveAndEnabled) continue;
                b.SetInputMode(navigating, false);
                if (sidebar.Contains(b))
                    b.image.enabled = b.image.sprite == b.goldFrame;
                if ((b == on && inverted || b == off && !inverted) && b.IsInteractable())
                    b.caption.color = Color.black;
            }
        }

        void BuildTable()
        {
            Picture(transform, null, 456, 264, 975, 509, ink);
            // The texture includes a header separator 62 pixels below the top.
            Picture(transform, "03_Key_Bindings_Main_Frame", 455, 263, 977, 511, new Color(1,1,1,.68f));
            Picture(transform, "12_Keyboard_Gold", 474, 275, 31, 23);
            Label(transform, "按鍵綁定", 522, 262, 114, 45, 23);
            Label(transform, "Key Bindings", 640, 264, 146, 43, 17);
            Label(transform, "功能說明", 1046, 262, 95, 48, 20);
            Label(transform, "Description", 1144, 262, 230, 48, 17).gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 2;
            previous = Action(transform, "Previous", 802, 267, 46, 38, () => ShowPage((page + 2) % 3));
            next = Action(transform, "Next", 918, 267, 46, 38, () => ShowPage((page + 1) % 3));
            foreach (SDGLoadButtonR1 arrow in new[] {previous, next})
            {
                arrow.normalFrame = Art("06_Keycap");
                arrow.icon = Picture(arrow.transform, arrow == previous ? "20_Chevron_Left" : "21_Chevron_Right", 16, 8, 14, 21);
                arrow.normalIcon = arrow.icon.sprite;
            }
            pageLabel = Label(transform, "", 849, 264, 66, 44, 17, gold, TextAnchor.MiddleCenter);
            for (int j = 0; j < 10; j++)
            {
                var row = Box(transform, "Row " + j, 456, 309 + j * 46, 975, 46);
                rows.Add(row.gameObject);
                Picture(row, null, 0, 0, 975, 1, line);
                Picture(row, null, 302, 5, 1, 36, line);
                Picture(row, null, 556, 5, 1, 36, line).name = "Divider";
                Picture(row, null, 38, 7, 32, 32).name = "Art";
                row.Find("Art").GetComponent<Image>().preserveAspect = true;
                Label(row, "", 98, 0, 107, 44, 20).gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 2;
                Label(row, "", 211, 0, 90, 45, 15).gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 1.6f;
                Label(row, "", 590, 0, 381, 44, 18).gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 2;
                Box(row, "Symbol", 38, 7, 32, 32).gameObject.AddComponent<SDGControlsGlyph>().raycastTarget = false;
                for (int k = 0; k < 4; k++)
                {
                    var b = Action(row, "Key", 0, 0, 45, 34, null);
                    b.caption.rectTransform.pivot = new Vector2(.5f, .5f);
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
                b.icon = Picture(b.transform, icon, 12, 11, 27, 24);
                b.normalIcon = name == "Back" ? prototype.normalIcon : b.icon.sprite;
                b.icon.preserveAspect = true;
                Place(b.caption.rectTransform, 30, 0, (w-44)*2, 92);
            }
            return b;
        }

        void Navigate()
        {
            var path = new List<Selectable> { sensitivity, off, on, previous, next };
            path.AddRange(keys);
            path.AddRange(new Selectable[] { apply, reset, back });
            path.AddRange(sidebar);
            for (int j = 0; j < path.Count; j++)
            {
                var before = path[(j+path.Count-1)%path.Count];
                var after = path[(j+1)%path.Count];
                path[j].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit, selectOnUp = before, selectOnDown = after,
                    selectOnLeft = j == 0 ? null : before, selectOnRight = j == 0 ? null : after
                };
            }
        }
    }
}
