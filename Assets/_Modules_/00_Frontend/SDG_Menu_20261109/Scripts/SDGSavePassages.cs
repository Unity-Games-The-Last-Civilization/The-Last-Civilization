using System;
using System.Collections;
using System.Collections.Generic;
using SDGAdventure.ModuleSystem;
using SDGAdventure.Level04;
using SDGAdventure.Shared;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SDGAdventure.FrontEnd
{
    public sealed partial class SDGSaveProgressRuntimeV1
    {
        // Only inactive rooms live here. A disk save always captures the active room
        // afresh, so no record can recursively contain its own history.
        private readonly Dictionary<int, string> rooms = new Dictionary<int, string>();
        private int passageMask;
        // A legacy L4 save has no C3 world. Its factory receipts belong to that
        // missing world and must not be merged into an unstarted factory.
        private bool separateLegacyFactory;
        private Passage arrival;
        private sealed class Passage
        {
            internal int from, to;
            internal string door;
            internal Image veil;
            internal SDGProgressRecordV1 source, target;
            internal bool rollback;
        }

        internal static bool HasReceipt(int chapter) => instance && instance.sessionLevel == chapter &&
            (instance.seen & Checkpoint.Complete) != 0;
        internal static bool Arriving => instance && instance.arrival != null;
        internal static bool PassageOpen(int edge) => edge >= 1 && edge <= 3 && instance &&
            instance.playing != null && instance.playing.Owned && (instance.passageMask & (1 << (edge - 1))) != 0;

        private void ResetPassages()
        {
            rooms.Clear();
            passageMask = 0;
            separateLegacyFactory = false;
        }

        private static SDGProgressRecordV1 ReadRoom(string json)
        {
            var room = ReadRecord(json);
            if (room.levelNumber <= 3) SDGSceneWorldSaveV5.NormalizeEmptyBlocks(room.sceneStateV5);
            return room;
        }

        private static bool ValidPassages(SDGProgressRecordV1 record, out bool remoteDrop)
        {
            remoteDrop = false;
            if (record.routeVersion == 0)
                return record.passageMask == 0 && !(record.otherChapters?.Length > 0);
            if (record.routeVersion != 1 || record.otherChapters == null || record.otherChapters.Length > 3 ||
                (record.passageMask & ~7) != 0 || (record.passageMask & record.completedMask) != record.passageMask)
                return false;
            var distinct = new HashSet<int> { record.levelNumber };
            foreach (string json in record.otherChapters)
            {
                if (string.IsNullOrEmpty(json)) return false;
                var room = ReadRoom(json);
                if (room.version != record.version || room.ownerId != record.ownerId || !room.hasPlayerPosition ||
                    room.routeVersion != 0 || room.passageMask != 0 || room.otherChapters?.Length > 0 ||
                    !distinct.Add(room.levelNumber) || !ValidChapter(room, archived: true)) return false;
                if (HasWorldWeapon(room))
                {
                    if (remoteDrop) return false;
                    remoteDrop = true;
                }
            }
            return true;
        }

        private static bool HasWorldWeapon(SDGProgressRecordV1 record) =>
            record.checkpoint?.drops?.Exists(drop => drop.id == EcoAdventureRuntime.WeaponId) == true;

        private bool StoredDropOutside(int level)
        {
            foreach (var room in rooms)
                if (room.Key != level && room.Key >= 3 && HasWorldWeapon(ReadRoom(room.Value))) return true;
            return false;
        }

        // Restore each room's controllers and world objects, but keep one current
        // inventory. Never replay an old quantity, quick slot or ammunition count.
        private static void CarryInventory(SDGProgressRecordV1 source, SDGProgressRecordV1 target)
        {
            var current = source.levelNumber == 4 ? source.level04World.inventory : source.sceneStateV5.inventory;
            var bag = JsonUtility.FromJson<SDGProgressLevel04InventoryV2>(JsonUtility.ToJson(current));
            string local = Level04PlasmaPickup.WeaponId;
            bag.items.RemoveAll(item => item.id == local);
            for (int i = 0; i < bag.quickSlots.Length; i++)
                if (bag.quickSlots[i] == local)
                {
                    bag.quickSlots[i] = null;
                    if (i == bag.selectedSlot) bag.selectedSlot = Math.Max(0, Array.IndexOf(bag.quickSlots, EcoAdventureRuntime.WeaponId));
                }
            if (target.levelNumber == 4)
            {
                var prior = target.level04World.inventory;
                var pickup = prior.items.Find(item => item.id == local);
                if (pickup != null)
                {
                    // The returning local weapon must not displace a stack moved in another level.
                    pickup = JsonUtility.FromJson<SDGProgressInventoryItemV2>(JsonUtility.ToJson(pickup));
                    if (pickup.bagPosition > 0 && bag.items.Exists(x => x.bagPosition == pickup.bagPosition))
                        pickup.bagPosition = 0;
                    bag.items.Add(pickup);
                    int index = Array.IndexOf(prior.quickSlots, local);
                    if (index >= 0 && !string.IsNullOrEmpty(bag.quickSlots[index]))
                        index = Array.FindIndex(bag.quickSlots, string.IsNullOrEmpty);
                    if (index >= 0) bag.quickSlots[index] = local;
                }
                target.level04World.inventory = bag;
                target.entry.ledger = source.sceneStateV5.level03Ledger;
            }
            else target.sceneStateV5.inventory = bag;
            target.workshop = source.workshop;
        }

        private void AttachPassages(SDGProgressRecordV1 record)
        {
            record.routeVersion = 1;
            record.passageMask = passageMask;
            record.separateLegacyFactory = separateLegacyFactory;
            record.otherChapters = new List<string>(rooms.Values).ToArray();
        }

        private void ReadPassages(SDGProgressRecordV1 record)
        {
            ResetPassages();
            // Legacy saves can prove prior completions but cannot supply missing
            // scenes. Never borrow a different slot or manufacture quest receipts.
            passageMask = record.routeVersion == 0 ? record.completedMask & 7 : record.passageMask;
            separateLegacyFactory = record.separateLegacyFactory;
            if (record.otherChapters == null) return;
            foreach (string json in record.otherChapters) rooms.Add(ReadRoom(json).levelNumber, json);
        }

        private SDGProgressRecordV1 Snapshot(int level)
        {
            var scene = SceneManager.GetActiveScene();
            var player = FindLocalPlayer(scene.path);
            Require(ModuleReady() && sessionLevel == level && Ready(scene, level, player) &&
                !binding && playing.Unchanged() && !TerminalBlocksSave(level) &&
                !(level == 1 && Level01Input.IsBusy) &&
                !(level == 3 && C3TreasurePuzzle.C3PuzzleConsole.BlocksGameplayInputThisFrame), "unstable scene");
            var state = CaptureCurrent(playing.Slot, scene, level, player);
            Require(ValidChapter(state, StoredDropOutside(level)) && state.health > 0, "unsafe chapter state");
            return state;
        }

        internal static bool CheckDeparture(RollingDoorExit gate, out string error)
        {
            error = "Session unavailable";
            if (!instance || Arriving || restoreHealthPending || instance.switching || instance.switchFailed ||
                instance.departing || instance.sessionScene != gate.gameObject.scene || !gate.IsUnlocked) return false;
            if (gate.Destination == 0) return gate.Chapter == 4 && !gate.Entrance;
            if (!ModuleRegistry.TryGet(RollingDoorExit.ModuleId(gate.Destination), out var module) ||
                !module.IsValid(out error) || !Application.CanStreamedLevelBeLoaded(module.ScenePath)) return false;
            try
            {
                // Refuse transient work (dig, production, etc.) before audio or a receipt.
                instance.Snapshot(gate.Chapter);
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        internal static bool Travel(RollingDoorExit gate, Image veil, out string error)
        {
            error = "Passage unavailable";
            if (!instance || Arriving || !veil || !gate || !gate.TransitionActive || !gate.IsUnlocked) return false;
            var source = instance.Snapshot(gate.Chapter);
            int edge = Math.Min(gate.Chapter, gate.Destination);
            Require((source.completedMask & (1 << (edge - 1))) != 0, "no passage receipt");
            var destination = instance.rooms.TryGetValue(gate.Destination, out var saved) ? ReadRoom(saved) : null;
            if (destination != null)
            {
                if (!instance.separateLegacyFactory || (gate.Chapter != 4 && gate.Destination != 4))
                    CarryInventory(source, destination);
                Require(destination.ownerId == source.ownerId && ValidChapter(destination,
                    HasWorldWeapon(source) || instance.StoredDropOutside(destination.levelNumber)), "destination state");
            }
            var trip = new Passage { from = gate.Chapter, to = gate.Destination, door = gate.PairedDoor,
                source = source, target = destination, veil = veil };
            var canvas = veil.transform.parent;
            canvas.SetParent(instance.transform, false);
            instance.arrival = trip;
            try
            {
                if (ModuleCoordinator.Instance.TryLaunch(RollingDoorExit.ModuleId(trip.to), out error)) return true;
            }
            catch (Exception ex) { error = ex.Message; }
            instance.arrival = null;
            canvas.SetParent(gate.transform, false);
            return false;
        }

        private void StartArrival(Scene scene)
        {
            try { PrepareArrival(scene); }
            catch (Exception error)
            {
                Debug.LogWarning("Passage initialization failed: " + error);
                ReturnToSource(arrival);
            }
        }

        private void PrepareArrival(Scene scene)
        {
            var target = arrival.target;
            restoreHealthPending = target != null;
            SuspendGameplay();
            if (target != null && target.levelNumber == 3)
                EcoAdventureRuntime.Instance.RestoreLevelBoundary(target.workshop, new SDGC3ReceiptLedgerR1());
            if (target == null)
            {
                // An older one-way slot may have no predecessor snapshot. The
                // current inventory is preserved in source, including L4-local items.
                if (arrival.from == 4)
                {
                    Require(bootstrap != null, "legacy inventory boundary");
                    EcoAdventureRuntime.Instance.RestoreLevelBoundary(bootstrap.workshop, bootstrap.ledger);
                    RestoreLevel04Inventory(bootstrap.inventory);
                }
                entry = CaptureEntry(scene.path);
                if (arrival.to == 4)
                    Level04.Level04PlasmaPickup.RestorePickupFromSave(scene, false, false, Vector3.zero, Quaternion.identity);
            }
            StartCoroutine(Arrive(scene, arrival));
        }

        private void ReturnToSource(Passage trip)
        {
            if (!trip.rollback)
            {
                trip.rollback = true;
                trip.door = trip.from + (trip.from < trip.to ? ".out" : ".in");
                trip.to = trip.from;
                trip.target = trip.source;
                try
                {
                    if (ModuleCoordinator.Instance.TryLaunch(RollingDoorExit.ModuleId(trip.from), out _)) return;
                }
                catch (Exception error) { Debug.LogWarning("Passage rollback failed: " + error); }
            }
            // Both scenes failed. Leave the existing recovery UI reachable.
            if (trip.veil) Destroy(trip.veil.transform.parent.gameObject);
            arrival = null;
            FailSwitch();
        }

        private IEnumerator Arrive(Scene scene, Passage trip)
        {
            bool ready = false;
            for (int frame = 0; frame < 300; frame++)
            {
                yield return null;
                SuspendGameplay();
                var player = FindLocalPlayer(scene.path);
                if (!Ready(scene, trip.to, player)) continue;
                try
                {
                    Require(LevelOf(scene.path) == trip.to && playing != null && playing.Unchanged(), "destination");
                    bool receipt = false;
                    if (trip.target != null)
                    {
                        entry = ResolveEntry(trip.target);
                        Require(entry != null, "room boundary");
                        receipt = RestoreLive(scene, player, trip.target, entry);
                    }
                    RollingDoorExit landing = null;
                    foreach (var root in scene.GetRootGameObjects())
                        if (root.TryGetComponent(out RollingDoorExit gate) && gate.DoorId == trip.door)
                            landing = gate;
                    Require(landing && (trip.rollback || landing.PlacePlayer()), "blocked landing");
                    ObserveScene(scene, false);
                    if (receipt) seen |= Checkpoint.Complete;
                    if (trip.target != null) Require(BindProgress(true), "restored journal");
                    if (!trip.rollback)
                    {
                        if (trip.from == 4 && trip.target == null) separateLegacyFactory = true;
                        if (trip.from == 4)
                            SDGFrontEndPlayerVitals.ReportHealth(trip.source.health, trip.source.maxHealth);
                        rooms[trip.from] = JsonUtility.ToJson(trip.source);
                        rooms.Remove(trip.to);
                        passageMask |= 1 << (Math.Min(trip.from, trip.to) - 1);
                    }
                    ready = true;
                }
                catch (Exception error) { Debug.LogWarning("Passage recovery: " + error); }
                break;
            }
            if (!ready)
            {
                ReturnToSource(trip);
                yield break;
            }
            // Render a fully initialized frame behind the opaque overlay.
            yield return null;
            for (float elapsed = 0; elapsed < .4f; elapsed += Time.unscaledDeltaTime)
            {
                SuspendGameplay();
                trip.veil.color = new Color(0, 0, 0, 1 - Mathf.SmoothStep(0, 1, elapsed / .4f));
                yield return null;
            }
            Destroy(trip.veil.transform.parent.gameObject);
            arrival = null;
            restoreHealthPending = false;
            Time.timeScale = 1;
            PlayerInputService.Instance.SetContext(PlayerInputContext.Gameplay);
            PlayerCursor.LockState = CursorLockMode.Locked;
            Cursor.visible = false;
            if (!trip.rollback) Queue(Checkpoint.Entry);
        }
    }
}
