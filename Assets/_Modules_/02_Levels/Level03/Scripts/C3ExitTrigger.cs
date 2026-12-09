using System;
using System.Collections;
using SDGAdventure.ModuleSystem;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.UI;

namespace C3TreasurePuzzle
{
    // The existing D exit owns the departure. Crossing its volume cannot finish the level.
    [RequireComponent(typeof(Collider))]
    public sealed class C3ExitTrigger : MonoBehaviour
    {
        [SerializeField] private C3DeviceState device;
        [SerializeField, Min(0.1f)] private float fadeSeconds = 1.5f;
        private static C3ExitTrigger active;
        private GameObject overlay;
        private Image veil;
        private CursorLockMode previousLock;
        private bool previousCursorVisible;
        private PlayerInputService input;
        private PlayerInputContext previousContext;
        internal C3MissionLockedVerticalShutter OpeningGate { get; private set; }
        public static bool TransitionActive => active != null;

        private void Awake()
        {
            if (!device) device = FindFirstObjectByType<C3DeviceState>();
        }

        // Kept for existing callers of the former trigger API.
        public bool TryEnter(Collider other) => false;

        internal void BeginDeparture(C3MissionLockedVerticalShutter gate)
        {
            if (TransitionActive || !device || !gate || !gate.IsUnlocked) return;
            active = this;
            OpeningGate = gate;
            previousLock = PlayerCursor.LockState;
            previousCursorVisible = Cursor.visible;
            input = PlayerInputService.Instance;
            if (input)
            {
                previousContext = input.Context;
                input.SetContext(PlayerInputContext.Inactive);
            }
            overlay = new GameObject("D Exit Fade", typeof(RectTransform), typeof(Canvas));
            overlay.transform.SetParent(transform, false);
            var canvas = overlay.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
            var surface = new GameObject("Black", typeof(RectTransform), typeof(Image));
            surface.transform.SetParent(overlay.transform, false);
            veil = surface.GetComponent<Image>();
            veil.rectTransform.anchorMin = Vector2.zero;
            veil.rectTransform.anchorMax = Vector2.one;
            veil.rectTransform.offsetMin = veil.rectTransform.offsetMax = Vector2.zero;
            veil.color = Color.clear;
            StartCoroutine(FadeAndDepart());
        }

        private IEnumerator FadeAndDepart()
        {
            float elapsed = 0f;
            float duration = Mathf.Max(0.1f, fadeSeconds);
            do
            {
                yield return null;
                if (!OpeningGate || !OpeningGate.isActiveAndEnabled)
                {
                    Recover("The D shutter became unavailable.");
                    yield break;
                }
                elapsed += Time.unscaledDeltaTime;
                veil.color = new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, elapsed / duration));
            } while (elapsed < duration || !OpeningGate.IsOpen);

            // Present at least one fully opaque frame before synchronous scene loading.
            yield return null;
            string error = "Level03 completion or module coordinator unavailable.";
            try
            {
                var coordinator = ModuleCoordinator.Instance;
                if (coordinator && device.TryCompleteAtExit() && coordinator.TryLaunchNext(out error))
                    yield break;
            }
            catch (Exception exception)
            {
                error = exception.ToString();
            }
            Recover(error);
        }

        private void Recover(string error)
        {
            Debug.LogError("Level03 could not enter Level04: " + error, this);
            ReleaseTransition();
            PlayerCursor.LockState = previousLock;
            Cursor.visible = previousCursorVisible;
            if (EcoAdventureRuntime.Instance)
                EcoAdventureRuntime.Instance.Notify("第四關載入失敗。請對準 D 區閘門再次互動。");
        }

        private void OnDisable()
        {
            StopAllCoroutines();
            ReleaseTransition();
        }

        private void ReleaseTransition()
        {
            if (active != this) return;
            active = null;
            OpeningGate = null;
            if (overlay) Destroy(overlay);
            if (input && input.Context == PlayerInputContext.Inactive) input.SetContext(previousContext);
        }
    }
}
