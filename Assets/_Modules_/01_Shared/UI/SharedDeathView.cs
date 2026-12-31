using System;
using SDGAdventure.FrontEnd;
using SDGAdventure.SharedAudio;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SDGAdventure.UI
{
    public sealed class SharedDeathView : MonoBehaviour
    {
        [SerializeField] private Sprite warningPanel;

        private bool transitioning;
        private Text actionFeedback;
        private Selectable homeButton, retryButton;
        private SDGFrontendPageFocus focus;

        public static SharedDeathView Open(Transform owner, string title, string reason,
            Func<bool> returnToMainMenu, Func<bool> retry)
        {
            var template = Resources.Load<SharedDeathView>("SharedDeathUI/SharedDeathCanvas");
            var view = Instantiate(template, owner, false);
            view.name = "SharedDeathCanvas";
            view.Build(title, reason, returnToMainMenu, retry);
            return view;
        }

        public void Close()
        {
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        private void OnDisable()
        {
            var system = EventSystem.current;
            var selected = system ? system.currentSelectedGameObject : null;
            if (selected && selected.transform.IsChildOf(transform))
                system.SetSelectedGameObject(null);
        }

        private void LateUpdate()
        {
            if (transitioning || !focus.ReadNavigation(out bool backwards) ||
                EventSystem.current.currentSelectedGameObject) return;
            (backwards ? retryButton : homeButton).Select();
        }

        private void Build(string title, string reason, Func<bool> returnToMainMenu, Func<bool> retry)
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32001;
            gameObject.AddComponent<GraphicRaycaster>();
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1672, 941);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            AddFullImage(transform, "Dim", new Color(0, 0, 0, .77f));
            var panel = Place(transform, "DeathPanel", 0, 0, 748, 368);
            panel.pivot = panel.anchorMin = panel.anchorMax = Vector2.one * .5f;
            // Use the front-end modal's focus gate when gameplay input is still being released.
            focus = panel.gameObject.AddComponent<SDGFrontendPageFocus>();
            var surface = AddFullImage(panel, "Surface", Color.white);
            surface.raycastTarget = false;
            surface.sprite = warningPanel;
            surface.type = Image.Type.Sliced;
            surface.pixelsPerUnitMultiplier = 3.2f;
            // Match the warning frame's visible edge by offsetting the artwork's transparent margins.
            surface.rectTransform.offsetMin = new Vector2(-112, -118) / surface.pixelsPerUnitMultiplier;
            surface.rectTransform.offsetMax = new Vector2(114, 139) / surface.pixelsPerUnitMultiplier;
            var rule = Place(panel, "Rule", 45, 83, 658, 1).gameObject.AddComponent<Image>();
            rule.color = new Color(1, 1, 1, .4f);
            rule.raycastTarget = false;
            var heading = AddLabel(panel, "Heading", title, 48, 18, 658, 58, 25);
            heading.alignment = TextAnchor.MiddleLeft;
            heading.color = new Color32(255, 192, 20, 255);
            heading.gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 3;
            var detail = AddLabel(panel, "FailureReason", reason, 48, 99, 656, 64, 30);
            detail.gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 2;
            actionFeedback = AddLabel(panel, "ActionFeedback", "", 48, 164, 656, 38, 18);
            actionFeedback.color = new Color32(211, 210, 202, 255);

            homeButton = AddButton(panel, "ReturnToMainMenu", "返回主選單", 210, returnToMainMenu,
                "無法返回主選單，請再試一次。");
            retryButton = AddButton(panel, "Retry", "重新挑戰", 278, retry,
                "無法重新挑戰，請再試一次。");
            LinkNavigation(homeButton, retryButton);
            LinkNavigation(retryButton, homeButton);
            gameObject.SetActive(true);
        }

        private SDGPauseButtonR1 AddButton(Transform parent, string name, string label, float y,
            Func<bool> action, string error)
        {
            var rect = Place(parent, name, 176, y, 396, 54);
            var button = rect.gameObject.AddComponent<SDGPauseButtonR1>();
            button.frame = Resources.Load<Sprite>("PauseMenuR1/Frame");
            button.gold = Resources.Load<Sprite>("PauseMenuR1/Gold");
            button.fill = AddFullImage(rect, "Fill", new Color32(10, 10, 10, 234));
            button.fill.sprite = button.gold;
            button.fill.raycastTarget = false;
            var face = AddFullImage(rect, "Face", Color.white);
            face.sprite = button.frame;
            button.targetGraphic = face;
            button.caption = AddLabel(rect, "Label", label, 5, 0, 386, 54, 22);
            button.caption.gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = 1;
            button.onClick.AddListener(() => RunAction(action, error));
            return button;
        }

        private void RunAction(Func<bool> action, string error)
        {
            if (transitioning || !isActiveAndEnabled) return;
            transitioning = true;
            SharedAudioManager.PlayButton();
            try
            {
                if (action()) return;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
            transitioning = false;
            if (actionFeedback) actionFeedback.text = error;
        }

        private static void LinkNavigation(Selectable from, Selectable to)
        {
            from.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = to,
                selectOnDown = to,
                selectOnLeft = to,
                selectOnRight = to
            };
        }

        private static RectTransform Place(Transform parent, string name, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.pivot = rect.anchorMin = rect.anchorMax = Vector2.up;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        private static Image AddFullImage(Transform parent, string name, Color tint)
        {
            var rect = Place(parent, name, 0, 0, 0, 0);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            var image = rect.gameObject.AddComponent<Image>();
            image.color = tint;
            return image;
        }

        private static Text AddLabel(Transform parent, string name, string value, float x, float y,
            float width, float height, int size)
        {
            var text = Place(parent, name, x, y, width, height).gameObject.AddComponent<Text>();
            text.font = PlayerGuiFont.Load();
            text.fontSize = size;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            text.color = Color.white;
            text.text = value;
            return text;
        }
    }
}
