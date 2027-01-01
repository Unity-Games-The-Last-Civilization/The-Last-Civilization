using System;
using UnityEngine;

namespace C3TreasurePuzzle
{
    public enum C3DevicePhase { Unrepaired, AwaitingPuzzle, ReadyToActivate, Activated }
    public enum C3FactoryState { Dormant, Starting, Running, Completed }

    // Level03-owned cross-assembly hooks: C3 remains independent of the add-on assembly.
    public static class C3StoryV2Hooks
    {
        public static System.Func<bool> ExitCheck;
        public static System.Func<bool> CraftCheck;
        public static System.Func<string> TaskGuidance;
        public static Action OpenTerminal;
        public static Func<bool> PanelBlocksInput;
        public static bool ExitUnlocked { get { return ExitCheck != null && ExitCheck(); } }
        public static bool InterceptCraft() { return CraftCheck != null && CraftCheck(); }
    }

    // The sole scene-level authority for activation and independent level completion.
    public sealed class C3DeviceState : MonoBehaviour
    {
        [SerializeField] private C3TreasureProgress progress;
        [SerializeField] private C3PuzzleState puzzle;
        [Tooltip("Temporary fallback until the startup animation calls NotifyStartupFinished. Disable for the formal animation event.")]
        [SerializeField] private bool useTestStartupDelay = true;
        [SerializeField, Min(0f)] private float testStartupDelaySeconds = 3f;
        private float startedAt;
        private float startupElapsed;
        public C3FactoryState FactoryState { get; private set; } = C3FactoryState.Dormant;
        public bool IsActivated => FactoryState != C3FactoryState.Dormant;
        public bool LevelCompleted => FactoryState == C3FactoryState.Completed;
        public float CompletionSeconds { get; private set; }
        public float ElapsedSeconds => LevelCompleted ? CompletionSeconds : Mathf.Max(0f, Time.unscaledTime - startedAt);
        public event Action Activated;
        public event Action Running;
        public event Action Completed;

        public C3DevicePhase Phase => IsActivated ? C3DevicePhase.Activated :
            progress == null || !progress.AllPartsCollected ? C3DevicePhase.Unrepaired :
            puzzle == null || !puzzle.PuzzleSolved ? C3DevicePhase.AwaitingPuzzle : C3DevicePhase.ReadyToActivate;

        public void Configure(C3TreasureProgress owner, C3PuzzleState puzzleState)
        {
            progress = owner;
            puzzle = puzzleState;
        }

        private void Awake()
        {
            if (progress == null) progress = GetComponent<C3TreasureProgress>();
            if (puzzle == null) puzzle = GetComponent<C3PuzzleState>();
            startedAt = Time.unscaledTime;
        }

        public bool TryActivate()
        {
            if (Phase != C3DevicePhase.ReadyToActivate || IsActivated || LevelCompleted) return false;
            FactoryState = C3FactoryState.Starting;
            startupElapsed = 0f;
            Activated?.Invoke();
            return true;
        }

        private void Update()
        {
            if (FactoryState != C3FactoryState.Starting || !useTestStartupDelay) return;
            startupElapsed += Time.deltaTime;
            if (startupElapsed >= testStartupDelaySeconds) NotifyStartupFinished();
        }

        // Formal startup animation may call this; disable the test delay when connected.
        public void NotifyStartupFinished()
        {
            if (FactoryState != C3FactoryState.Starting) return;
            FactoryState = C3FactoryState.Running;
            Running?.Invoke();
            if (EcoAdventureRuntime.Instance != null)
                EcoAdventureRuntime.Instance.FactoryPoweredOn();
        }

        public bool CanLeave => (FactoryState == C3FactoryState.Running || LevelCompleted) &&
            progress && progress.AllPartsCollected && puzzle && puzzle.PuzzleSolved;

        // Each bit is a first success in one of the three factory simulations.
        public int SimulationMask { get; private set; }
        public bool HiddenQuestUnlocked => SimulationMask == 7;
        public void RecordSimulation(int index) => RecordSimulation(index, false);

        internal void RecordSimulation(int index, bool useCircuitAudio)
        {
            if (CanLeave && index >= 0 && index < 3)
            {
                bool wasUnlocked = HiddenQuestUnlocked;
                SimulationMask |= 1 << index;
                bool unlocked = !wasUnlocked && HiddenQuestUnlocked;
                if (useCircuitAudio) C3LevelAudio.PlayCircuitCompletion(unlocked);
                else C3LevelAudio.Play(unlocked ? "MissionComplete" : "Confirm", true);
            }
        }

        public long LastPipeMilliseconds { get; private set; }
        public long BestPipeMilliseconds { get; private set; }
        public bool HasPipeTime => BestPipeMilliseconds > 0;

        public void RecordPipeTime(long milliseconds)
        {
            if (!CanLeave || milliseconds <= 0) return;
            LastPipeMilliseconds = milliseconds;
            if (!HasPipeTime || milliseconds < BestPipeMilliseconds) BestPipeMilliseconds = milliseconds;
        }

        internal void RestorePipeTime(bool valid, long last, long best)
        {
            bool hasRecord = valid && best > 0 && best <= last;
            LastPipeMilliseconds = hasRecord ? last : 0;
            BestPipeMilliseconds = hasRecord ? best : 0;
        }

        internal void RestoreSimulations(int mask) => SimulationMask |= mask & 7;

        private bool completionPublished;

        internal bool TryCompleteAtExit()
        {
            if (!CanLeave) return false;
            if (!LevelCompleted)
            {
                FactoryState = C3FactoryState.Completed;
                CompletionSeconds = Mathf.Max(0f, Time.unscaledTime - startedAt);
                C3LevelAudio.Play("Confirm", true);
            }
            // A completed save can be restored after the adapter has subscribed.
            if (!completionPublished)
            {
                completionPublished = true;
                Completed?.Invoke();
            }
            return true;
        }
    }
}
