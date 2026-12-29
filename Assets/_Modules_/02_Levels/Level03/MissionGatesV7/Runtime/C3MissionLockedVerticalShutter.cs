using UnityEngine;

namespace C3TreasurePuzzle
{
    [DisallowMultipleComponent]
    public sealed class C3MissionLockedVerticalShutter : C3Interactable
    {
        // Preserve the role numbers baked into C_Main.
        public enum UnlockMilestone { PairedEntrance = 0, PermanentlyClosed = PairedEntrance, MissionExit = 1 }

        [SerializeField] private UnlockMilestone requirement;
        [SerializeField] private C3DeviceState deviceState;
        [SerializeField] private Transform movingPanel;
        [SerializeField] private Vector3 closedLocalPosition;
        [SerializeField, Min(2f)] private float liftHeight = 3.12f;
        [SerializeField, Min(0.1f)] private float riseSpeed = 2.25f;

        private SDGAdventure.Shared.RollingDoor sharedDoor;
        private SDGAdventure.Shared.RollingDoorExit passage;
        public bool IsUnlocked => passage && passage.IsUnlocked;
        public bool IsOpen => sharedDoor && sharedDoor.IsOpen;
        public UnlockMilestone Requirement => requirement;
        public override string DisplayName => requirement == UnlockMilestone.MissionExit ? "開啟 D 區閘門，前往第四關" : "開啟 B 區閘門，返回第二關";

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
            // Keep the authored anchor and legacy editor references. Only the paired
            // shutter handles interaction, collision, audio and the rear light trap.
            if (movingPanel) movingPanel.gameObject.SetActive(false);
            foreach (var root in gameObject.scene.GetRootGameObjects())
                if (root.TryGetComponent(out SDGAdventure.Shared.RollingDoorExit gate) &&
                    gate.Entrance == (requirement == UnlockMilestone.PairedEntrance))
                {
                    passage = gate;
                    sharedDoor = gate.GetComponent<SDGAdventure.Shared.RollingDoor>();
                    break;
                }
            enabled = false;
        }

        public override bool CanInteract(GameObject actor) => false;
        public override void Interact(GameObject actor) { }
    }
}
