using UnityEngine;

namespace C3TreasurePuzzle
{
    [DisallowMultipleComponent]
    public sealed class C3MissionLockedVerticalShutter : C3Interactable
    {
        // Preserve the role numbers baked into C_Main.
        public enum UnlockMilestone { PermanentlyClosed = 0, MissionExit = 1 }

        [SerializeField] private UnlockMilestone requirement;
        [SerializeField] private C3DeviceState deviceState;
        [SerializeField] private Transform movingPanel;
        [SerializeField] private Vector3 closedLocalPosition;
        [SerializeField, Min(2f)] private float liftHeight = 3.12f;
        [SerializeField, Min(0.1f)] private float riseSpeed = 2.25f;

        private float panelLift;
        private C3ExitTrigger exit;
        private Material exitBlackoutMaterial;
        public bool IsUnlocked => requirement == UnlockMilestone.MissionExit && deviceState && deviceState.CanLeave;
        public bool IsOpen => panelLift >= liftHeight;
        public UnlockMilestone Requirement => requirement;
        public override string DisplayName => "開啟 D 區閘門，前往第四關";

        public void Configure(UnlockMilestone milestone, C3DeviceState device, Transform panel, float height, float speed)
        {
            requirement = milestone;
            deviceState = device;
            movingPanel = panel;
            closedLocalPosition = panel.localPosition;
            liftHeight = Mathf.Max(2f, height);
            riseSpeed = Mathf.Max(0.1f, speed);
        }

        private void Awake()
        {
            if (!deviceState) deviceState = FindFirstObjectByType<C3DeviceState>();
            if (requirement == UnlockMilestone.MissionExit) exit = FindFirstObjectByType<C3ExitTrigger>();
            if (movingPanel) movingPanel.localPosition = closedLocalPosition;
            if (requirement == UnlockMilestone.MissionExit && movingPanel) CreateExitBlackout();
        }

        private void CreateExitBlackout()
        {
            var leaf = movingPanel.Find("SOLID_IRON_LEAF");
            var shader = Resources.Load<Shader>("C3ExitBlackout");
            if (!leaf || !leaf.TryGetComponent(out MeshFilter leafMesh) || !shader)
            {
                Debug.LogError("Level03 D exit blackout requires the shutter mesh and blackout shader.", this);
                return;
            }

            // The D threshold spans y=0.55 to 3.50. Overlap its jambs and floor
            // behind the rear ribs, with the cover fixed to the gate anchor.
            var cover = new GameObject("D Exit Blackout", typeof(MeshFilter), typeof(MeshRenderer));
            cover.transform.SetParent(transform, false);
            cover.transform.localPosition = new Vector3(0f, 0f, -0.22f);
            cover.transform.localScale = new Vector3(5.6f, 3.24f, 0.1f);
            cover.GetComponent<MeshFilter>().sharedMesh = leafMesh.sharedMesh;
            exitBlackoutMaterial = new Material(shader);
            var renderer = cover.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = exitBlackoutMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        private void OnDestroy()
        {
            if (exitBlackoutMaterial) Destroy(exitBlackoutMaterial);
        }

        public override bool CanInteract(GameObject actor) =>
            movingPanel && exit && exit.isActiveAndEnabled && !C3ExitTrigger.TransitionActive && IsUnlocked;

        public override void Interact(GameObject actor)
        {
            if (CanInteract(actor) && actor && actor.TryGetComponent(out C3PlayerInteractor interactor) &&
                interactor.CurrentTarget == this)
                exit.BeginDeparture(this);
        }

        private void Update()
        {
            if (!movingPanel) return;
            bool opening = requirement == UnlockMilestone.MissionExit && exit && exit.OpeningGate == this;
            panelLift = Mathf.MoveTowards(panelLift, opening ? liftHeight : 0f, riseSpeed * Time.deltaTime);
            Vector3 position = closedLocalPosition + Vector3.up * panelLift;
            if (movingPanel.localPosition != position) movingPanel.localPosition = position;
        }
    }
}
