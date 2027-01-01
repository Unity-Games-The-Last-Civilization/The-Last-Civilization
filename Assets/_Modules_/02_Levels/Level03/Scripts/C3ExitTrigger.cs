using SDGAdventure.Shared;
using UnityEngine;

namespace C3TreasurePuzzle
{
    // Keep the serialized trigger and the UI transition guard. Only RollingDoorExit
    // can start a departure. Entering FinishArea never publishes completion.
    [RequireComponent(typeof(Collider))]
    public sealed class C3ExitTrigger : MonoBehaviour
    {
        public static bool TransitionActive => RollingDoorExit.DepartureInProgress;
        public bool TryEnter(Collider other) => false;
    }
}
