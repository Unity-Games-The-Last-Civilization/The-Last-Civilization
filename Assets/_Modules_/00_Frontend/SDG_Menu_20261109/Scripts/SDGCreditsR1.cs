using UnityEngine;
using UnityEngine.EventSystems;

namespace SDGAdventure.FrontEnd
{
    [DisallowMultipleComponent]
    public sealed class SDGCreditsR1 : MonoBehaviour
    {
        [SerializeField] private RectTransform layout;
        [SerializeField] private SDGLoadButtonR1 back;
        private SDGFrontendPageFocus pageFocus;
        private bool navigating;

        private void Awake()
        {
            pageFocus = gameObject.AddComponent<SDGFrontendPageFocus>();
            back.onClick.AddListener(Back);
        }

        private void Back()
        {
            if (pageFocus.CanActivate) gameObject.SetActive(false);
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
            navigating = false;
        }

        private void LateUpdate()
        {
            var system = EventSystem.current;
            if (!system) return;
            if (pageFocus.PointerTookOver()) navigating = false;
            if (pageFocus.ReadNavigation(out _))
            {
                navigating = true;
                if (!system.currentSelectedGameObject && back.IsInteractable()) back.Select();
            }
            back.SetInputMode(navigating, false);
        }
    }
}
