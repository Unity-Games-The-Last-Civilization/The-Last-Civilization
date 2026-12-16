using UnityEngine;

namespace SDGAdventure.Shared
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AudioSource))]
    public sealed class RollingDoor : MonoBehaviour
    {
        [SerializeField] private Transform movingPanel;
        [SerializeField, Min(0.01f)] private float liftHeight = 3.1100001f;
        [SerializeField, Min(0.01f)] private float riseSpeed = 2.4f;
        [SerializeField] private bool startsOpen;

        private AudioSource openingAudio;
        private Vector3 closedLocalPosition;
        private float panelLift;
        private bool targetOpen;
        private bool playOnNextLift;
        private bool initialized;

        public float OpenProgress => initialized ? panelLift / liftHeight : (startsOpen ? 1f : 0f);
        public bool IsOpen => OpenProgress >= 1f;

        private void Awake() => Initialize();

        public void Open()
        {
            if (TryGetComponent<RollingDoorExit>(out _)) return;
            BeginOpening();
        }

        internal bool OwnsPanel(Collider surface) =>
            movingPanel && surface && surface.transform.IsChildOf(movingPanel);

        internal void OpenFromExit() => BeginOpening();

        private void BeginOpening()
        {
            Initialize();
            if (!movingPanel || targetOpen) return;

            targetOpen = true;
            playOnNextLift = panelLift < liftHeight;
        }

        public void Close()
        {
            Initialize();
            if (!targetOpen) return;

            targetOpen = false;
            playOnNextLift = false;
            openingAudio.Stop();
        }

        public void RestoreOpenState(bool isOpen)
        {
            if (isOpen && TryGetComponent<RollingDoorExit>(out _)) return;
            Initialize();
            openingAudio.Stop();
            ApplyRestoredState(isOpen);
        }

        private void Initialize()
        {
            if (initialized) return;

            openingAudio = GetComponent<AudioSource>();
            if (movingPanel) closedLocalPosition = movingPanel.localPosition;
            if (movingPanel && TryGetComponent(out RollingDoorExit mount) && mount.Chapter > 0) FitFrame(mount);
            initialized = true;
            ApplyRestoredState(startsOpen && !TryGetComponent<RollingDoorExit>(out _));
        }

        private void ApplyRestoredState(bool isOpen)
        {
            targetOpen = isOpen;
            playOnNextLift = false;
            panelLift = isOpen ? liftHeight : 0f;
            PositionPanel();
        }

        // A shutter winds into its header. Translate each original rib at the
        // panel speed, trimming only the steel that has passed the intake.
        private Transform[] strips;
        private Vector3[] originalSize;
        private Vector3[] originalCenter;
        private Material dark;
        private GameObject lightTrap;

        private void FitFrame(RollingDoorExit mount)
        {
            int count = movingPanel.childCount;
            strips = new Transform[count];
            originalSize = new Vector3[count];
            originalCenter = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                Transform part = movingPanel.GetChild(i);
                strips[i] = part;
                originalSize[i] = part.localScale;
                originalCenter[i] = part.localPosition;
            }

            Transform leaf = movingPanel.Find("SOLID_IRON_LEAF");
            var steel = leaf.GetComponent<MeshRenderer>().sharedMaterial;
            var trim = movingPanel.Find("HORIZONTAL_RIB_7_1").GetComponent<MeshRenderer>().sharedMaterial;
            var mesh = leaf.GetComponent<MeshFilter>().sharedMesh;
            var scale = transform.localScale;
            float width = leaf.localScale.x * scale.x;
            float height = leaf.localScale.y * scale.y;
            float jamb = (mount.FrameWidth - width) / 2f;
            float head = mount.FrameHeight - height;
            float depth = mount.FrameDepth;
            float centerDepth = (mount.FrameFront + mount.FrameBack) * .5f;
            var frame = new GameObject("Shutter frame").transform;
            frame.SetParent(transform, false);
            frame.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f);
            frame.localPosition = Vector3.down * leaf.localScale.y * .5f;

            GameObject Block(string label, Material material, float x, float y, float z,
                float w, float h, float thickness, bool solid = true)
            {
                var part = new GameObject(label, typeof(MeshFilter), typeof(MeshRenderer));
                part.transform.SetParent(frame, false);
                part.transform.localPosition = new Vector3(x, y, z);
                part.transform.localScale = new Vector3(w, h, thickness);
                part.GetComponent<MeshFilter>().sharedMesh = mesh;
                part.GetComponent<MeshRenderer>().sharedMaterial = material;
                if (solid) part.AddComponent<BoxCollider>().size = Vector3.one;
                return part;
            }

            // The leading and trailing lips bridge the running clearance without
            // intersecting the moving ribs (their outer face is at 0.1395 m).
            foreach (int side in new[] { -1, 1 })
            {
                float x = side * (width + jamb) * .5f;
                Block("Jamb", steel, x, height / 2, centerDepth, jamb, height, depth);
                Block("Guide", trim, side * (width / 2 - .014f), height / 2, -.159f, .078f, height, .035f);
                Block("Rear guide", trim, side * (width / 2 - .014f), height / 2, .159f, .078f, height, .035f);
            }
            Block("Roll housing", steel, 0, height + head / 2, centerDepth, mount.FrameWidth, head, depth);
            Block("Intake", trim, 0, height + .018f, -.168f, mount.FrameWidth, .060f, .032f);
            // These thresholds have no ambient probe. Limit the cone to the opening.
            if (mount.Chapter != 1)
            {
                var lamp = new GameObject("Threshold light").AddComponent<Light>();
                lamp.transform.SetParent(frame, false);
                lamp.transform.localPosition = new Vector3(0f, height / 2 + .7f, -1.9f);
                lamp.transform.localRotation = Quaternion.Euler(18f, 0f, 0f);
                lamp.type = LightType.Spot;
                lamp.spotAngle = 118f;
                lamp.range = 4f;
                lamp.intensity = mount.Chapter == 2 ? 3.2f : mount.Chapter == 4 ? 2.5f : 1.4f;
                lamp.renderMode = LightRenderMode.ForcePixel;
            }
            dark = new Material(Resources.Load<Shader>("C3ExitBlackout"));
            // Only the moving door reveals the dark passage. Its cover cannot hide
            // seams on either side of the closed installation.
            lightTrap = Block("Threshold light trap", dark, 0, height / 2, mount.FrameBack - .008f,
                width + .01f, height, .012f, false);
            lightTrap.SetActive(false);
        }

        private void PositionPanel()
        {
            if (!movingPanel) return;
            if (strips == null)
            {
                movingPanel.localPosition = closedLocalPosition + Vector3.up * panelLift;
                return;
            }
            if (lightTrap) lightTrap.SetActive(panelLift > 0f);
            const float intake = 1.47f;
            float travel = OpenProgress * (2 * intake);
            movingPanel.localPosition = closedLocalPosition + Vector3.up * travel;
            for (int i = 0; i < strips.Length; i++)
            {
                Vector3 size = originalSize[i], center = originalCenter[i];
                float cut = Mathf.Max(0, center.y + size.y * .5f + travel - intake);
                bool visible = cut < size.y && !IsOpen;
                var part = strips[i];
                if (part.gameObject.activeSelf != visible) part.gameObject.SetActive(visible);
                if (!visible) continue;
                center.y -= cut * .5f;
                size.y -= cut;
                part.localScale = size;
                part.localPosition = center;
            }
        }

        private void OnDestroy()
        {
            if (dark) Destroy(dark);
        }


        private void Update()
        {
            if (!movingPanel) return;

            float nextLift = Mathf.MoveTowards(panelLift, targetOpen ? liftHeight : 0f, riseSpeed * Time.deltaTime);
            if (nextLift == panelLift) return;

            panelLift = nextLift;
            PositionPanel();
            if (playOnNextLift)
            {
                playOnNextLift = false;
                if (openingAudio.isActiveAndEnabled && openingAudio.clip) openingAudio.Play();
            }
        }
    }
}
