using System;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.UI;

namespace SDGAdventure.Shared
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Canvas))]
    public sealed class DynamicCompass : MonoBehaviour
    {
        private static readonly string[] DirectionNames =
        {
            "北 N", "東北 NE", "東 E", "東南 SE", "南 S", "西南 SW", "西 W", "西北 NW"
        };

        [SerializeField] private Transform directionSource;
        [SerializeField, Range(-180f, 180f)] private float northYawDegrees;
        [SerializeField] private RectTransform compassPanel;
        [SerializeField] private Text facing;
        [SerializeField] private RectTransform[] ticks;
        private Func<Camera> gameplayView;
        private Func<bool> hudVisible;
        private Func<float> reservedTopPixels;
        private Canvas host;

        private void Awake() => host = GetComponent<Canvas>();

        // Reserve only visible HUD space, in screen pixels before CanvasScaler.
        internal static Func<float> BelowHud(Func<RectTransform> current)
        {
            var corners = new Vector3[4];
            return () =>
            {
                var occupied = current();
                if (!occupied || !occupied.gameObject.activeInHierarchy) return 0f;
                occupied.GetWorldCorners(corners);
                return Screen.height - corners[0].y + 6f;
            };
        }

        // Use the live view after respawn, restore and perspective changes.
        public void BindGameplay(Func<Camera> view, Func<bool> visible = null,
            Func<float> topInsetPixels = null)
        {
            gameplayView = view ?? throw new ArgumentNullException(nameof(view));
            hudVisible = visible;
            reservedTopPixels = topInsetPixels;
            UpdateHeading();
        }

        public void SetDirectionSource(Transform source)
        {
            gameplayView = null;
            hudVisible = null;
            reservedTopPixels = null;
            if (compassPanel) compassPanel.anchoredPosition = Vector2.zero;
            directionSource = source;
            UpdateHeading();
        }

        public float NorthYawDegrees
        {
            get => northYawDegrees;
            set => northYawDegrees = value;
        }

        private void OnEnable()
        {
            UpdateHeading();
            Canvas.preWillRenderCanvases += UpdateHeading;
        }

        private void OnDisable() => Canvas.preWillRenderCanvases -= UpdateHeading;

        private void UpdateHeading()
        {
            if (!compassPanel) return;

            if (gameplayView != null)
            {
                var input = PlayerInputService.Instance;
                bool playing = input && input.Context == PlayerInputContext.Gameplay &&
                    PlayerCursor.LockState == CursorLockMode.Locked && Time.timeScale > 0f &&
                    (hudVisible == null || hudVisible());
                Camera camera = playing ? gameplayView() : null;
                directionSource = camera && camera.isActiveAndEnabled ? camera.transform : null;
                // Occupied HUD space is measured in screen pixels, before CanvasScaler.
                float inset = directionSource && reservedTopPixels != null ? reservedTopPixels() : 0f;
                if (host) compassPanel.anchoredPosition = Vector2.down * (Mathf.Max(0f, inset) / host.scaleFactor);
            }

            bool hasSource = directionSource != null && LevelUISettings.Current?.showDynamicCompass != false;
            if (compassPanel.gameObject.activeSelf != hasSource) compassPanel.gameObject.SetActive(hasSource);
            if (!hasSource) return;

            Vector3 horizontal = Vector3.ProjectOnPlane(directionSource.forward, Vector3.up);
            if (horizontal.sqrMagnitude < 0.000001f)
                horizontal = Vector3.Cross(directionSource.right, Vector3.up);

            float yaw = Mathf.Atan2(horizontal.x, horizontal.z) * Mathf.Rad2Deg;
            float heading = Mathf.Repeat(yaw - northYawDegrees, 360f);
            int nearest = Mathf.FloorToInt((heading + 22.5f) / 45f) % DirectionNames.Length;
            facing.text = DirectionNames[nearest];

            for (int i = 0; i < ticks.Length; ++i)
            {
                float x = Mathf.DeltaAngle(heading, i * 15f) * 3f;
                ticks[i].anchoredPosition = new Vector2(x, -1f);
            }
        }
    }
}
