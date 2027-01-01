using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using C3TreasurePuzzle;
using SDGAdventure.ModuleSystem;
using SDGAdventure.SharedPlayer;
using SDGAdventure.Level04;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SDGAdventure.FrontEnd
{
    // Optional extension to v2. The chapter 4 view remains in its original block.
    [Serializable]
    public sealed class SDGCheckpointM4
    {
        public int schema;
        public bool completedThisVisit, thirdPerson;
        public float pitch, yaw;
        public List<Fence> fences = new List<Fence>();
        public List<EcoAdventureRuntime.WorldDrop> drops;

        [Serializable]
        public sealed class Fence
        {
            public string path;
            public bool open;
            public Quaternion right, left;
        }
    }

    public sealed partial class SDGSaveProgressRuntimeV1
    {
        private SDGCheckpointM4 CaptureCheckpoint(Scene scene, Component player)
        {
            var state = new SDGCheckpointM4
            {
                schema = 1, completedThisVisit = (seen & Checkpoint.Complete) != 0,
                drops = EcoAdventureRuntime.Instance.CaptureWorldDrops(scene)
            };
            if (sessionLevel != 4)
            {
                var rig = player.GetComponent<PlayerPerspectiveRig>();
                var motor = player as SharedFirstPersonController;
                state.thirdPerson = rig && rig.IsThirdPerson;
                state.yaw = rig ? rig.SnapshotOrbitYaw : player.transform.eulerAngles.y;
                state.pitch = motor ? motor.SnapshotViewPitch : state.thirdPerson ? rig.OrbitPitch :
                    Mathf.DeltaAngle(0, player.GetComponentInChildren<Camera>().transform.localEulerAngles.x);
            }
            if (sessionLevel == 1)
            {
                foreach (var gate in FindObjectsByType<NewDoor>(FindObjectsSortMode.None))
                {
                    if (gate.gameObject.scene != scene) continue;
                    if (gate.IsMoving || !gate.RDF || !gate.LDF)
                        throw new InvalidOperationException("圍門尚未穩定，請稍後再試。");
                    state.fences.Add(new SDGCheckpointM4.Fence
                    {
                        path = SDGSceneWorldSaveV5.Key(gate.transform), open = gate.OpenAtCheckpoint,
                        right = gate.RDF.localRotation, left = gate.LDF.localRotation
                    });
                }
            }
            return state;
        }

        private static SDGProgressRecordV1 ReadRecord(string json)
        {
            // Missing numeric fields must not silently inherit a valid slot, version or HP.
            var record = new SDGProgressRecordV1
            {
                slot = -1, version = -1, health = -1, maxHealth = -1,
                position = Vector3.positiveInfinity, rotation = default
            };
            JsonUtility.FromJsonOverwrite(json, record);
            // Inline classes can be materialized even when the key was absent in a pre-M4 file.
            if (json.IndexOf("\"checkpoint\"", StringComparison.Ordinal) < 0) record.checkpoint = null;
            return record;
        }

        internal static bool ValidPose(Vector3 position, Quaternion rotation) =>
            float.IsFinite(position.sqrMagnitude) && Mathf.Abs(1f - Quaternion.Dot(rotation, rotation)) < .0001f;

        private static bool MaterialId(string id) => id == EcoAdventureRuntime.CircuitId ||
            id == EcoAdventureRuntime.PlasticId || id == EcoAdventureRuntime.MetalId;

        private static bool ValidBag(SDGProgressLevel04InventoryV2 bag, int level, string[] workshop)
        {
            if (!ValidInventory(bag) || (workshop != null &&
                (!workshop.All(MaterialId) || workshop.Distinct().Count() != workshop.Length))) return false;
            foreach (var item in bag.items)
                if (item.quantity != 1 || !(IsChapterThreeItem(item.id) ||
                    (level == 4 && item.id == Level04PlasmaPickup.WeaponId))) return false;
            return !bag.items.Exists(x => x.id == EcoAdventureRuntime.WeaponId) || bag.weaponCrafted;
        }

        private static bool CanReconstruct(SDGProgressRecordV1 record) =>
            ValidPassages(record, out bool remoteDrop) && ValidChapter(record, remoteDrop);

        private static bool ValidChapter(SDGProgressRecordV1 record, bool remoteDrop = false, bool archived = false)
        {
            int level = record.levelNumber;
            if (!ModuleRegistry.TryGetByScene(record.scenePath, out var module) ||
                module.ScenePath != record.scenePath || LevelFromModule(module.Id) != level ||
                !ValidPose(record.position, record.rotation) || record.maxHealth <= 0 ||
                record.health < 0 || record.health > record.maxHealth || record.experience < 0 ||
                record.experienceMax <= 0 || record.completedMask < 0 || record.completedMask > 15 ||
                record.totalPlaySeconds < 0 || !DateTime.TryParse(record.savedUtc, out _)) return false;
            var boundary = record.entry;
            if (boundary != null && !string.IsNullOrEmpty(boundary.scenePath) &&
                (boundary.scenePath != record.scenePath || !ValidBag(boundary.inventory, level, boundary.workshop) ||
                !EcoAdventureRuntime.ValidRecyclingLedgerForSaveR1(boundary.ledger) ||
                boundary.healthMax <= 0 || boundary.health < 0 || boundary.health > boundary.healthMax ||
                boundary.xpMax <= 0 || boundary.xp < 0 || boundary.completedMask < 0 || boundary.completedMask > 15))
                return false;

            var world = record.sceneStateV5;
            var fourth = record.level04World;
            var bag = level == 4 ? fourth?.inventory : world?.inventory;
            if (!ValidBag(bag, level, record.workshop)) return false;
            var extra = record.checkpoint;
            if (extra != null)
            {
                if (extra.schema != 1 || extra.drops == null || extra.fences == null ||
                    !float.IsFinite(extra.yaw) || !(Mathf.Abs(extra.pitch) <= 80f) ||
                    (extra.completedThisVisit && (record.completedMask & (1 << (level - 1))) == 0) ||
                    (level != 1 && extra.fences.Count != 0)) return false;
                var keys = new HashSet<string>();
                foreach (var gate in extra.fences)
                    if (gate == null || string.IsNullOrEmpty(gate.path) || !keys.Add(gate.path) ||
                        !ValidPose(Vector3.zero, gate.left) || !ValidPose(Vector3.zero, gate.right)) return false;
                keys.Clear();
                foreach (var drop in extra.drops)
                    if (drop == null || level < 3 || !keys.Add(drop.id) ||
                        !ValidPose(drop.position, drop.rotation) || !float.IsFinite(drop.velocity.sqrMagnitude) ||
                        !float.IsFinite(drop.angularVelocity.sqrMagnitude) || bag.items.Exists(x => x.id == drop.id) ||
                        (drop.id == EcoAdventureRuntime.WeaponId ? !bag.weaponCrafted :
                        level != 3 || !MaterialId(drop.id) || record.workshop == null ||
                        !record.workshop.Contains(drop.id))) return false;
                bool inRoom = keys.Contains(EcoAdventureRuntime.WeaponId) ||
                    bag.items.Exists(x => x.id == EcoAdventureRuntime.WeaponId);
                // Archived inventories are historical. Only the live bag or a single
                // verified world drop can account for the player's earned item.
                if (!archived && ((remoteDrop && inRoom) || bag.weaponCrafted != (remoteDrop || inRoom))) return false;
            }
            if (level < 4)
            {
                if (!SDGSceneWorldSaveV5.Valid(world, level) || world.components.Count == 0 ||
                    world.objects.Count == 0 || world.components.Any(c => c == null || c.values == null) ||
                    world.objects.Any(o => o == null || !ValidPose(o.position, o.rotation) ||
                        !float.IsFinite(o.velocity.sqrMagnitude) || !float.IsFinite(o.angularVelocity.sqrMagnitude))) return false;
                if (!ConsistentWorld(world, extra)) return false;
                var held = world.level02HeldBox;
                if (held != null && (!Enum.IsDefined(typeof(RigidbodyInterpolation), held.previousInterpolation) ||
                    !Enum.IsDefined(typeof(CollisionDetectionMode), held.previousCollisionMode) ||
                    !world.objects.Exists(o => o.path == held.path && o.body && o.active && o.isKinematic))) return false;
                var line = world.level03Production;
                return level != 3 || (line != null && (!line.hasPipeTime ||
                    (line.bestPipeMilliseconds > 0 && line.bestPipeMilliseconds <= line.lastPipeMilliseconds)) &&
                    (line.simulationMask == 0 || bag.factoryPowered) &&
                    (!bag.weaponCrafted || line.simulationMask == 7));
            }
            if (!IsValidLevel04World(fourth) || fourth.battle == null) return false;
            var battle = fourth.battle;
            bool plasma = bag.items.Exists(x => x.id == Level04PlasmaPickup.WeaponId);
            return battle.schema == 2 && battle.phase >= 0 && battle.phase <= 5 &&
                fourth.bossDead == (battle.phase == 5) && ValidPose(battle.position, battle.rotation) &&
                battle.animatorTime >= 0 && battle.animatorTime <= 1 &&
                battle.attackElapsed >= 0 && float.IsFinite(battle.attackElapsed) &&
                battle.attackCooldownRemaining >= 0 && float.IsFinite(battle.attackCooldownRemaining) &&
                float.IsFinite(fourth.viewYaw) && Mathf.Abs(fourth.viewPitch) <= 80 &&
                (fourth.successfullyRecycledMask >> fourth.completedQuestions) == 0 &&
                fourth.items.TrueForAll(x => ValidPose(x.position, x.rotation) &&
                    x.activeSelf == ((fourth.successfullyRecycledMask & (1 << x.itemType)) == 0)) &&
                fourth.worldPlasmaCollected == (plasma || fourth.droppedPlasma) &&
                (!fourth.droppedPlasma || (!plasma && ValidPose(fourth.droppedPlasmaPosition, fourth.droppedPlasmaRotation)));
        }

        // Validate domain relationships before V5 applies any of its legacy fields.
        private static bool ConsistentWorld(SDGSceneWorldV5 world, SDGCheckpointM4 extra)
        {
            string Value(SDGWorldComponentV5 c, string name) => c?.values.Find(x => x?.name == name)?.value;
            SDGWorldComponentV5 ComponentOf<T>() => world.components.Find(x => x.type == typeof(T).FullName);
            if (world.level == 1)
            {
                var target = ComponentOf<TreasureDetector>();
                var door = ComponentOf<DoorInteraction>();
                return int.TryParse(Value(target, "currentIndex"), out int count) && count >= 0 && count <= 10 &&
                    Value(target, "isAnimating") == "0" && Value(door, "<IsBusy>k__BackingField") == "0" &&
                    Value(door, "<IsOpen>k__BackingField") == Value(door, "isOpenTriggered") &&
                    (Value(door, "isOpenTriggered") == "1" ? count == 10 : extra?.completedThisVisit != true);
            }
            if (world.level == 2)
            {
                var plate = ComponentOf<StarGoalPlate>();
                var gate = ComponentOf<SlidingStarGate>();
                if (!int.TryParse(Value(plate, "<TotalStars>k__BackingField"), out int total) || total <= 0 ||
                    !int.TryParse(Value(plate, "<PlacedStars>k__BackingField"), out int placed) || placed < 0 || placed > total ||
                    !int.TryParse(Value(gate, "state"), out int phase) || phase < 0 || phase > 4 ||
                    !float.TryParse(Value(gate, "progress"), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float fraction) || !(fraction >= 0 && fraction <= 1))
                    return false;
                bool complete = Value(plate, "complete") == "1";
                return complete == (phase != 0) && (!complete || total == placed) &&
                    (extra == null || extra.completedThisVisit == (phase == 4));
            }
            var line = world.level03Production;
            var story = world.components.Find(x => x.type == "SDGAdventure.Level03StoryV2.SDGLevel03StoryV2Controller");
            if (line == null || Value(story, "screen") != "0" || Value(story, "assemblyAuthorized") != "0" ||
                !int.TryParse(Value(story, "quest"), out int stage) ||
                !int.TryParse(Value(story, "completedTargets"), out int hits) ||
                !int.TryParse(Value(story, "assemblyStage"), out int assembly) || assembly < 0 || assembly > 3 ||
                (line.supplied && line.simulationMask != 7) || (stage >= 6 && !world.inventory.weaponCrafted) ||
                (extra != null && (Value(story, "gridComplete") == "1") != (line.simulationMask == 7))) return false;
            var flags = Value(story, "targetCompleted")?.Split(',');
            if (flags == null || flags.Length != 3 || flags.Count(x => x == "1") != hits ||
                Value(story, "targetHomes")?.Split('|').Length != 3 ||
                Value(story, "targetDirections")?.Split('|').Length != 3) return false;
            var receipts = Value(ComponentOf<C3TreasureProgress>(), "collected");
            if (receipts == null) return false;
            string[] ids = receipts.Length == 0 ? Array.Empty<string>() : receipts.Split('|');
            if (ids.Distinct().Count() != ids.Length || ids.Any(id => id != C3TreasureProgress.FuseId &&
                id != C3TreasureProgress.FilterId && id != C3TreasureProgress.ChipId)) return false;
            bool submitted = Value(ComponentOf<C3TreasureProgress>(), "<PartsSubmitted>k__BackingField") == "1";
            foreach (var c in world.components)
            {
                if (c.type != typeof(C3CollectiblePart).FullName && c.type != typeof(EcoEnergyPickup).FullName) continue;
                var obj = world.objects.Find(x => x.path == c.path);
                if (obj == null || obj.active == (Value(c, "collected") == "1")) return false;
                if (c.type == typeof(EcoEnergyPickup).FullName) continue;
                if (c.path == null || !c.path.StartsWith("@C3Part:", StringComparison.Ordinal)) return false;
                string id = c.path.Substring("@C3Part:".Length);
                bool dropped = Value(c, "dropped") == "1";
                if (dropped && (!obj.active || !obj.body || submitted)) return false;
                if (ids.Contains(id) != (!obj.active || dropped) ||
                    world.inventory.items.Exists(x => x.id == id) != (!submitted && !obj.active)) return false;
            }
            return true;
        }

        private static void SuspendGameplay()
        {
            Time.timeScale = 0;
            var input = PlayerInputService.Instance;
            if (input && input.Context == PlayerInputContext.Gameplay) input.SetContext(PlayerInputContext.Inactive);
        }

        private static bool Ready(Scene scene, int level, Component player)
        {
            if (!scene.isLoaded || !player || !PlayerInputService.Instance || !EcoAdventureRuntime.Instance ||
                !ModuleCoordinator.Instance || LevelFromModule(ModuleCoordinator.Instance.CurrentModuleId) != level ||
                !player.GetComponentInChildren<Camera>() || !player.GetComponent<PlayerTaskJournal>()) return false;
            string path = scene.path;
            switch (level)
            {
                case 1: return FindSceneComponent<Level01ModuleAdapter>(path) && FindSceneComponent<DoorInteraction>(path)
                    && FindSceneComponent<TreasureDetector>(path)?.TotalCount == 10;
                // TotalStars belongs to FixedUpdate, which is suspended during reconstruction.
                case 2: return FindSceneComponent<Level02ModuleAdapter>(path) && player.GetComponent<Level02BoxCarryController>()
                    && FindSceneComponent<StarGoalPlate>(path) && FindSceneComponent<SlidingStarGate>(path);
                case 3: return FindSceneComponent<C3.C3ModuleAdapter>(path) && FindSceneComponent<C3RecyclingLine>(path)
                    && FindSceneComponent<C3DeviceState>(path) && C3StoryV2Hooks.TaskGuidance != null;
                case 4: return player.GetComponent<Level04PlayerHealth>() && Level04RecycleController.Instance &&
                    Level04RecycleController.Instance.gameObject.scene == scene && FindSceneComponent<RecycleHouse>(path)
                    && FindSceneComponent<BossHealth>(path)?.bossAI;
                default: return false;
            }
        }

        private IEnumerator RestoreAfterSpawn(Scene scene, SDGProgressRecordV1 record)
        {
            var source = new SlotIdentity(record);
            // Awake/Start must have run. Frame budget is a failure timeout, not a readiness signal.
            for (int frame = 0; frame < 300; frame++)
            {
                yield return null;
                SuspendGameplay();
                var player = FindLocalPlayer(scene.path);
                if (!Ready(scene, record.levelNumber, player)) continue;
                try
                {
                    Require(scene == SceneManager.GetActiveScene() && source.Unchanged(), "source");
                    CaptureBootstrap();
                    var boundary = ResolveEntry(record);
                    bool completed = RestoreLive(scene, player, record, boundary);
                    Require(source.Unchanged(), "slot changed during restore");
                    ApplyLoadedSummary(record);
                    SelectedSlot = record.slot;
                    playing = source;
                    entry = boundary;
                    autoSlot = source.Slot == 0 ? source : SlotIdentity.ObserveAuto();
                    ObserveScene(scene, false);
                    if (completed) seen |= Checkpoint.Complete;
                    Require(BindProgress(true), "checkpoint observers");
                    switching = restoreHealthPending = false;
                    restoreRoutine = null;
                    // A saved receipt does not reopen a completion screen. Leave the exit usable.
                    bool paused = record.levelNumber == 4 && record.health == 0;
                    Time.timeScale = paused ? 0f : 1f;
                    PlayerInputService.Instance.SetContext(paused ? PlayerInputContext.UI : PlayerInputContext.Gameplay);
                    PlayerCursor.LockState = paused ? CursorLockMode.None : CursorLockMode.Locked;
                    Cursor.visible = paused;
                    Debug.Log("[SDG FullScene R4] RESTORED slot=" + record.slot + " level=" + record.levelNumber);
                }
                catch (Exception error)
                {
                    Debug.LogError("[SDG M4] RESTORE FAILED: " + error);
                    FailSwitch();
                }
                yield break;
            }
            Debug.LogError("[SDG M4] RESTORE FAILED: controllers not ready.");
            FailSwitch();
        }

        private static void Require(bool value, string context)
        {
            if (!value) throw new InvalidDataException("Checkpoint mismatch: " + context);
        }

        private static bool RestoreLive(Scene scene, Component player, SDGProgressRecordV1 record, SDGLevelEntryV1 boundary)
        {
            string path = scene.path;
            var bag = EcoAdventureRuntime.Instance;
            var extra = record.checkpoint;
            var world = record.sceneStateV5;
            bool fourth = record.levelNumber == 4;
            var inventory = fourth ? record.level04World.inventory : world.inventory;
            var motor = player as SharedFirstPersonController;
            var capsule = player.GetComponent<CharacterController>();
            // Reject coordinates outside the loaded level's physical extent.
            var bounds = new Bounds(player.transform.position, Vector3.zero);
            foreach (var root in scene.GetRootGameObjects())
                foreach (var col in root.GetComponentsInChildren<Collider>())
                    if (col.enabled && !col.isTrigger) bounds.Encapsulate(col.bounds);
            bounds.Expand(2 * capsule.height);
            Require(bounds.Contains(record.position), "outside scene");
            if (motor) motor.Teleport(record.position, record.rotation);
            else
            {
                capsule.enabled = false;
                player.transform.SetPositionAndRotation(record.position, record.rotation);
                capsule.enabled = true;
            }
            bag.RestoreLevelBoundary(record.workshop, fourth && boundary != null ? boundary.ledger : new SDGC3ReceiptLedgerR1());
            RestoreLevel04Inventory(inventory);
            RestoreDoors(record, path);
            if (fourth)
            {
                var hp = player.GetComponent<Level04PlayerHealth>();
                Require(hp.MaxHealth == record.maxHealth && hp.isActiveAndEnabled, "health configuration");
                hp.RestoreFromSave(record.health);
                Require(hp.CurrentHealth == record.health && hp.IsDead == (record.health == 0), "HP");
                RestoreLevel04World(path, record.level04World);
            }
            else SDGSceneWorldSaveV5.Restore(scene, world);

            if (extra != null) bag.RestoreWorldDrops(extra.drops, capsule);
            if (fourth || extra != null)
            {
                float pitch = fourth ? record.level04World.viewPitch : extra.pitch;
                float yaw = fourth ? record.level04World.viewYaw : extra.yaw;
                bool third = fourth ? record.level04World.thirdPerson : extra.thirdPerson;
                PlayerViewPreference.Mode = third ? PlayerViewMode.ThirdPerson : PlayerViewMode.FirstPerson;
                var rig = player.GetComponent<PlayerPerspectiveRig>();
                if (rig) rig.ApplyMode();
                if (motor) motor.RestoreViewFromSave(pitch, yaw);
                else rig.RestoreOrbitFromSave(yaw, pitch);
                player.transform.rotation = record.rotation;
                Require(Mathf.Abs((motor ? motor.SnapshotViewPitch : rig.OrbitPitch) - pitch) < .01f &&
                    (!rig || (rig.IsThirdPerson == third && Mathf.Abs(Mathf.DeltaAngle(rig.SnapshotOrbitYaw, yaw)) < .01f)), "view");
            }
            Physics.SyncTransforms();
            Require(Vector3.Distance(player.transform.position, record.position) <= .001f &&
                Quaternion.Angle(player.transform.rotation, record.rotation) <= .05f, "pose");
            Require(JsonUtility.ToJson(CaptureLevel04Inventory()) == JsonUtility.ToJson(inventory), "inventory");
            if (extra != null)
            {
                var actual = bag.CaptureWorldDrops(scene);
                Require(actual.Count == extra.drops.Count, "drop count");
                for (int i = 0; i < actual.Count; i++)
                    Require(actual[i].id == extra.drops[i].id &&
                        Vector3.Distance(actual[i].position, extra.drops[i].position) <= .001f, "drop");
            }
            var journal = player.GetComponent<PlayerTaskJournal>();
            switch (record.levelNumber)
            {
                case 1:
                    return RestoreFirst(scene, record, journal);
                case 2:
                    var plate = FindSceneComponent<StarGoalPlate>(path);
                    var gate = FindSceneComponent<SlidingStarGate>(path);
                    var carry = player.GetComponent<Level02BoxCarryController>();
                    var adapter = FindSceneComponent<Level02ModuleAdapter>(path);
                    adapter.UpdateTasks();
                    Require(plate.TotalStars > 0 && plate.PlacedStars >= 0 && plate.PlacedStars <= plate.TotalStars &&
                        (!plate.IsComplete || plate.PlacedStars == plate.TotalStars) &&
                        (!gate.IsLocked || plate.IsComplete) && journal.TotalCount == 1 &&
                        journal.Tasks[0].completed == plate.IsComplete &&
                        (carry.HeldBox ? SDGSceneWorldSaveV5.Key(carry.HeldBox.transform) : null) == world.level02HeldBox?.path,
                        "star boxes");
                    if (gate.IsLocked) adapter.RestoreCompletion();
                    return gate.IsLocked;
                case 3:
                    VerifyFactory(path, world, journal);
                    return extra != null && extra.completedThisVisit;
                default:
                    VerifyFourth(path, record.level04World, journal);
                    if (record.checkpoint == null || !record.checkpoint.completedThisVisit) return false;
                    FindSceneComponent<Level04ModuleAdapter>(path).RestoreCompletion();
                    return true;
            }
        }

        private static bool RestoreFirst(Scene scene, SDGProgressRecordV1 record, PlayerTaskJournal journal)
        {
            var detector = FindSceneComponent<TreasureDetector>(scene.path);
            var door = FindSceneComponent<DoorInteraction>(scene.path);
            var adapter = FindSceneComponent<Level01ModuleAdapter>(scene.path);
            Require(!door.IsBusy && !detector.IsAnimating && detector.CollectedCount >= 0 &&
                detector.CollectedCount <= detector.TotalCount, "collection");
            for (int i = 0; i < detector.TotalCount; i++)
                Require(detector.targetBottles[i].gameObject.activeSelf == (i >= detector.CollectedCount), "target " + i);
            if (door.IsOpen)
            {
                Require(detector.IsAllTreasuresFound() && door.doorObject, "power door");
                door.doorObject.position -= Vector3.up * door.openMoveDistance;
                if (door.powerLowPlane && door.powerHighPlane)
                {
                    Vector3 low = door.powerLowPlane.position;
                    door.powerLowPlane.position = door.powerHighPlane.position;
                    door.powerHighPlane.position = low;
                }
            }
            var extra = record.checkpoint;
            if (extra != null)
            {
                var gates = FindObjectsByType<NewDoor>(FindObjectsSortMode.None).Where(g => g.gameObject.scene == scene).ToArray();
                Require(gates.Length == extra.fences.Count, "fences");
                foreach (var gate in gates)
                {
                    var state = extra.fences.Single(g => g.path == SDGSceneWorldSaveV5.Key(gate.transform));
                    gate.RestoreCheckpoint(state.open, state.right, state.left);
                }
            }
            adapter.UpdateTasks();
            Require(journal.TotalCount == 1 && journal.Tasks[0].completed == detector.IsAllTreasuresFound(), "journal");
            bool done = extra != null ? extra.completedThisVisit :
                door.IsOpen && (record.completedMask & 1) != 0 && record.entry != null &&
                record.entry.scenePath == scene.path && (record.entry.completedMask & 1) == 0;
            if (done) adapter.RestoreCompletion();
            return done;
        }

        private static void VerifyFactory(string path, SDGSceneWorldV5 world, PlayerTaskJournal journal)
        {
            var device = FindSceneComponent<C3DeviceState>(path);
            var progress = FindSceneComponent<C3TreasureProgress>(path);
            var puzzle = FindSceneComponent<C3PuzzleState>(path);
            var line = FindSceneComponent<C3RecyclingLine>(path);
            var production = world.level03Production;
            var bag = EcoAdventureRuntime.Instance;
            FindSceneComponent<C3.C3ModuleAdapter>(path).RefreshTasks();
            Require(progress.CollectedCount <= 3 && (!progress.PartsSubmitted || progress.AllPartsCollected) &&
                (!puzzle.PuzzleSolved || progress.AllPartsCollected) && puzzle.SubmissionCount >= 0 &&
                (!device.IsActivated || puzzle.PuzzleSolved) && device.CanLeave == bag.factoryPowered &&
                journal.TotalCount == 5 && journal.CompletedCount == progress.CollectedCount +
                    (puzzle.PuzzleSolved ? 1 : 0) + (device.CanLeave ? 1 : 0), "factory tasks");
            foreach (var part in FindObjectsByType<C3CollectiblePart>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (part.gameObject.scene.path != path) continue;
                bool owned = bag.Has(part.PartId);
                Require((!owned || progress.HasPart(part.PartId)) &&
                    part.gameObject.activeSelf == (!progress.PartsSubmitted && !owned) &&
                    (!progress.PartsSubmitted || !owned), "part " + part.PartId);
            }
            foreach (var cache in FindObjectsByType<EcoWorkshopInteractable>(FindObjectsSortMode.None))
                if (cache.gameObject.scene.path == path && cache.IsMaterialCache)
                    Require(!bag.WasWorkshopMaterialCollected(cache.MaterialItemId), "duplicate workshop pickup");
            Require((device.SimulationMask & production.simulationMask) == production.simulationMask &&
                (!production.hasPipeTime || (device.LastPipeMilliseconds == production.lastPipeMilliseconds &&
                device.BestPipeMilliseconds == production.bestPipeMilliseconds)) &&
                line.AcceptedUnits == (production.schema == 2 ? production.activeRaw.Length : production.materials.Count) &&
                line.ProcessedBatches == production.batches.Count &&
                bag.RecyclingReceiptCount == world.level03Ledger.materialIds.Count, "production");
        }

        private static void VerifyFourth(string path, SDGProgressLevel04WorldV1 state, PlayerTaskJournal journal)
        {
            var boss = FindSceneComponent<BossHealth>(path);
            var house = FindSceneComponent<RecycleHouse>(path);
            var recycler = Level04RecycleController.Instance;
            Require(boss.CurrentHealth == state.bossHealth && boss.IsDead == state.bossDead &&
                boss.bossAI.CaptureBattleState().phase == state.battle.phase &&
                recycler.RecycleMode == state.bossDead && house.CompletedQuestions == state.completedQuestions &&
                house.CorrectlyRecycledMask == state.successfullyRecycledMask &&
                (recycler.Carried ? (int)recycler.Carried.itemType : -1) == state.carriedItemType &&
                Level04PlasmaPickup.WorldPickupCollected == state.worldPlasmaCollected &&
                Level04PlasmaPickup.HasDroppedWeapon == state.droppedPlasma && journal.TotalCount == 2 &&
                journal.Tasks[0].completed == state.bossDead && journal.Tasks[1].completed == (state.completedQuestions == 5),
                "battle and recycling");
            foreach (var item in state.items)
            {
                var live = recycler.FindItemByType(item.itemType);
                Require((live && live.gameObject.activeSelf) == item.activeSelf, "recycle item");
            }
        }
    }

    public static partial class SDGSceneWorldSaveV5
    {
        // A valid scene path is not permission to transform an arbitrary object.
        private static void ValidateBindings(Scene scene, SDGSceneWorldV5 state,
            Dictionary<string, MonoBehaviour> map, Dictionary<string, Transform> objects)
        {
            var remaining = new HashSet<string>(map.Keys, StringComparer.Ordinal);
            var allowed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var target in map.Values)
            {
                if (PhysicalTypes.Contains(Name(target))) allowed.Add(Key(target.transform));
                if (target is TreasureDetector detector)
                    foreach (var bottle in detector.targetBottles) if (bottle) allowed.Add(Key(bottle));
            }
            foreach (var root in scene.GetRootGameObjects())
                foreach (var body in root.GetComponentsInChildren<Rigidbody>(true)) allowed.Add(Key(body.transform));
            foreach (var component in state.components)
                if (!remaining.Remove(component.path + "|" + component.type + "|" + component.ordinal))
                    throw new InvalidDataException("Unknown or repeated component: " + component.path);
            foreach (var key in state.removedAuthoredObjects)
            {
                if (!authoredObjects.Contains(key) || !objects.ContainsKey(key) || !allowed.Remove(key))
                    throw new InvalidDataException("Invalid removed pickup.");
                remaining.RemoveWhere(id => id.StartsWith(key + "|", StringComparison.Ordinal));
            }
            foreach (var item in state.objects)
                if (!allowed.Remove(item.path) || !objects.TryGetValue(item.path, out var t) ||
                    (!t.GetComponent<C3CollectiblePart>() && item.body != (t.GetComponent<Rigidbody>() != null)))
                    throw new InvalidDataException("Invalid physical object: " + item.path);
            if (remaining.Count != 0 || allowed.Count != 0)
                throw new InvalidDataException("Incomplete scene snapshot: " + (remaining.FirstOrDefault() ?? allowed.FirstOrDefault()));
        }
    }
}
