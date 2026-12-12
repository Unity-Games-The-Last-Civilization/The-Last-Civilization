using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace SDGAdventure.FrontEnd
{
    [DisallowMultipleComponent]
    public sealed class SDGCreditsR1 : MonoBehaviour
    {
        [SerializeField] private RectTransform layout;
        [SerializeField] private SDGLoadButtonR1 back;
        private Vector2? lastPointer;
        private bool navigating;

        private void Awake()
        {
            back.onClick.AddListener(Back);
        }

        private void Back()
        {
            gameObject.SetActive(false);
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
            lastPointer = null;
            navigating = false;
            back.Select();
        }

        private void OnDisable()
        {
            var system = EventSystem.current;
            if (system && system.currentSelectedGameObject == back.gameObject)
                system.SetSelectedGameObject(null);
        }

        private void LateUpdate()
        {
            var system = EventSystem.current;
            if (!system) return;
#if ENABLE_INPUT_SYSTEM
            if (system.currentInputModule is InputSystemUIInputModule ui)
            {
                var position = ui.point?.action?.ReadValue<Vector2>();
                if ((lastPointer.HasValue && position != lastPointer) ||
                    ui.leftClick?.action?.WasPressedThisFrame() == true)
                    navigating = false;
                lastPointer = position;
                if (ui.move?.action?.WasPerformedThisFrame() == true ||
                    ui.submit?.action?.WasPerformedThisFrame() == true)
                    navigating = true;
            }
#endif
            // A background click clears selection. Keep Submit available without pointer-mode gold.
            if (back.IsInteractable() && system.currentSelectedGameObject != back.gameObject)
                back.Select();
            back.SetInputMode(navigating, false);
        }
    }
}
