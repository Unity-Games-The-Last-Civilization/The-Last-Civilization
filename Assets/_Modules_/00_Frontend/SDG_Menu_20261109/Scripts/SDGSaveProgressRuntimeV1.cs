using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using SDGAdventure.ModuleSystem;
using SDGAdventure.Level04;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SDGAdventure.FrontEnd
{
    // Independent v2 save format: does not overwrite the earlier SDG_Adventure_LastSave_v1.json.
    [Serializable]
    public sealed class SDGProgressDoorV1
    {
        public string hierarchyPath;
        public bool isOpen;
    }

    // Optional v2 extension. Legacy save slots without this block remain readable,
    // but cannot restore a Boss defeat that was never recorded.
    [Serializable]
    public sealed class SDGProgressLevel04ItemV1
    {
        public int itemType;
        public bool activeSelf;
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
    }

    [Serializable]
    public sealed class SDGProgressLevel04BossBattleV2
    {
        public int schema = 2;
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public int phase;
        public int animatorState;
        public float animatorTime;
        public float attackCooldownRemaining;
        public float attackElapsed;
        public bool attackStateStarted;
        public bool hitAttempted;
    }

    [Serializable]
    public sealed class SDGProgressInventoryItemV2
    {
        public string id;
        public string name;
        public int quantity;
    }

    [Serializable]
    public sealed class SDGProgressLevel04InventoryV2
    {
        public int schema = 2;
        public List<SDGProgressInventoryItemV2> items = new List<SDGProgressInventoryItemV2>();
        public string[] quickSlots = new string[5];
        public int selectedSlot;
        public int ammoInMagazine;
        public int reserveAmmo;
        public bool factoryPowered;
        public bool weaponCrafted;
    }

    [Serializable]
    public sealed class SDGProgressLevel04WorldV1
    {
        public int schema = 1;
        public int bossHealth;
        public int bossMaxHealth;
        public bool bossDead;
        public bool recyclePartsVisible;
        public int completedQuestions;
        public int successfullyRecycledMask;
        public string feedback;
        public int carriedItemType = -1;
        public List<SDGProgressLevel04ItemV1> items = new List<SDGProgressLevel04ItemV1>();
        // R4: exact battle-state snapshot, player viewpoint and weapon/inventory.
        public SDGProgressLevel04BossBattleV2 battle;
        public SDGProgressLevel04InventoryV2 inventory;
        public float viewYaw;
        public float viewPitch;
        public bool thirdPerson;
        public bool worldPlasmaCollected;
        public bool droppedPlasma;
        public Vector3 droppedPlasmaPosition;
        public Quaternion droppedPlasmaRotation = Quaternion.identity;
    }

    // Optional on existing v2 saves. Captured before gameplay, separate from the live checkpoint.
    [Serializable]
    public sealed class SDGLevelEntryV1
    {
        public string scenePath;
        public SDGProgressLevel04InventoryV2 inventory;
        public SDGC3ReceiptLedgerR1 ledger;
        public string[] workshop;
        public int completedMask, xp, xpMax, health, healthMax;
    }

    [Serializable]
    public sealed class SDGProgressRecordV1
    {
        public int version = 2;
        public int slot;
        public string ownerId;
        public string scenePath;
        public int levelNumber;
        public string playerName;
        public string avatarKey;
        public string savedUtc;
        public int totalPlaySeconds;
        public int completedMask;
        public int experience;
        public int experienceMax = 100;
        public int health = 100;
        public int maxHealth = 100;
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public bool hasPlayerPosition;
        public List<SDGProgressDoorV1> doors = new List<SDGProgressDoorV1>();
        public SDGProgressLevel04WorldV1 level04World;
        // All-level v5 world snapshot; old slots remain readable but cannot claim full restore.
        public SDGSceneWorldV5 sceneStateV5;
        public SDGLevelEntryV1 entry;
        public string[] workshop;
        [NonSerialized] internal string fileHash;
    }

    /// <summary>
    /// Level and checkpoint persistence for the frontend and pause menu.
    /// One auto slot (0) and twelve manual slots (1-12). Four-level progress is based
    /// on actual ModuleCoordinator.Completed events, not on level visits.
    /// Inventory, per-mission object flags and puzzle states need dedicated adapters;
    /// they are deliberately NOT guessed or pretended to be fully serialized.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SDGSaveProgressRuntimeV1 : MonoBehaviour
    {
        public const string AutoPref = "SDG_SP_AutoEnabled";
        public const string SlotPref = "SDG_SP_SelectedSlot";
        public const string SecondsPref = "SDG_SP_AccumulatedSeconds";
        public const string CompletedPref = "SDG_SP_CompletedLevelMask";
        internal static event Action SlotWritten;
        private static SDGSaveProgressRuntimeV1 instance;
        private static SDGProgressRecordV1 pendingRestore;
        private static bool restoreHealthPending;
        public static bool IsRestoringHealth { get { return restoreHealthPending; } }
        public static bool IsRestoringWorld { get { return restoreHealthPending; } }
        private ModuleCoordinator subscribedCoordinator;
        private float playSeconds;
        private float nextPrefsSave;
        private Coroutine restoreRoutine;
        private int completedMask;

        // SelectedSlot is a legacy picker preference. Session ownership follows a restored
        // checkpoint or the active player’s auto slot on a fresh launch, never a UI highlight.
        private SlotIdentity playing;
        private bool switching, switchFailed;
        internal static int PlayingSlot => instance && instance.playing != null && instance.playing.Owned
            ? instance.playing.Slot : -1;

        private bool departing;
        private SlotIdentity autoSlot;
        private SDGLevelEntryV1 entry;
        private SDGLevelEntryV1 bootstrap;
        private enum Launch { None, NewGame, Selection, Restart }
        private Launch launch;
        private string launchPath;
        private SlotIdentity launchAuto;

        internal static bool StartFresh(string path, bool newGame, SlotIdentity consent, out string error)
        {
            error = "自動存檔已變更或無法讀取，請重新選擇。";
            if (consent == null || consent.Slot != 0 || !consent.Unchanged()) return false;
            return LaunchScene(path, newGame ? Launch.NewGame : Launch.Selection, consent, out error);
        }

        internal static bool RestartLevel(out string error)
        {
            string path = SceneManager.GetActiveScene().path;
            error = "缺少可驗證的關卡入場資料，無法安全重新開始。";
            if (!instance || instance.entry == null || instance.entry.scenePath != path ||
                instance.playing == null || !instance.playing.Owned ||
                TerminalBlocksSave(LevelOf(path))) return false;
            return LaunchScene(path, Launch.Restart, null, out error);
        }

        private static bool LaunchScene(string path, Launch action, SlotIdentity consent, out string error)
        {
            error = "無法啟動關卡，請確認場景及玩家資料。";
            var coordinator = ModuleCoordinator.Instance;
            bool restart = action == Launch.Restart;
            if (!instance || instance.departing || instance.switching || instance.switchFailed ||
                restoreHealthPending || !coordinator || !EcoAdventureRuntime.Instance ||
                string.IsNullOrEmpty(path) || !ModuleRegistry.TryGetByScene(path, out var module) ||
                (restart && coordinator.CurrentModuleId != module.Id) ||
                !Application.CanStreamedLevelBeLoaded(path)) return false;

            // Bind the player/file observed at the request, but commit only on scene activation.
            instance.launchAuto = consent;
            instance.departing = true;
            instance.launch = action;
            instance.launchPath = path;
            try
            {
                if (restart ? coordinator.RestartCurrent(out _) : coordinator.TryLaunch(module.Id, out _))
                    return true;
            }
            catch (Exception ex)
            {
                Debug.LogError("[SDG Launch] " + ex);
                if (restart) Time.timeScale = 0f;
            }
            instance.departing = false;
            instance.launch = Launch.None;
            instance.launchAuto = null;
            return false;
        }

        // BeforeSceneLoad services may receive Awake in either order. Snapshot
        // the pristine bag once, before the first restore or chapter launch.
        private void Start()
        {
            CaptureBootstrap();
        }

        private void CaptureBootstrap()
        {
            if (bootstrap != null || !EcoAdventureRuntime.Instance || playing != null) return;
            bootstrap = CaptureEntry(string.Empty);
            var defaults = new SDGSaveOwnerV2();
            bootstrap.health = defaults.health;
            bootstrap.healthMax = defaults.healthMax;
        }

        private void BeginSession(Scene scene)
        {
            pendingRestore = null;
            playing = autoSlot = launchAuto;
            if (launch == Launch.NewGame)
            {
                playSeconds = 0;
                completedMask = 0;
                PlayerPrefs.SetInt(SDGFrontEndSaveBridge.KeyPlayerLevel, 1);
                var defaults = new SDGSaveOwnerV2();
                PlayerPrefs.SetInt(SDGFrontEndSaveBridge.KeyXP, defaults.xp);
                PlayerPrefs.SetInt(SDGFrontEndSaveBridge.KeyXPMax, defaults.xpMax);
            }
            // Direct chapter selection has no predecessor. Do not carry another
            // player's live bag from the last visit to the main menu.
            EcoAdventureRuntime.Instance.ResetForNewGame();
            var initial = new SDGSaveOwnerV2();
            SDGFrontEndPlayerVitals.ReportHealth(initial.health, initial.healthMax);
            entry = CaptureEntry(scene.path);
            PersistSummary();
        }

        private SDGLevelEntryV1 CaptureEntry(string path)
        {
            var bag = EcoAdventureRuntime.Instance;
            return new SDGLevelEntryV1
            {
                scenePath = path, inventory = CaptureLevel04Inventory(),
                ledger = bag.CaptureRecyclingLedgerForSaveR1(), workshop = bag.CaptureWorkshopAtBoundary(),
                completedMask = completedMask,
                xp = PlayerPrefs.GetInt(SDGFrontEndSaveBridge.KeyXP, 0),
                xpMax = PlayerPrefs.GetInt(SDGFrontEndSaveBridge.KeyXPMax, 100),
                health = PlayerPrefs.GetInt(SDGFrontEndPlayerVitals.HealthKey, 100),
                healthMax = PlayerPrefs.GetInt(SDGFrontEndPlayerVitals.MaxHealthKey, 100)
            };
        }

        private void RestartAtEntry(Scene scene)
        {
            pendingRestore = null;
            var bag = EcoAdventureRuntime.Instance;
            bag.RestoreLevelBoundary(entry.workshop, entry.ledger);
            RestoreLevel04Inventory(entry.inventory);
            completedMask = entry.completedMask;
            PlayerPrefs.SetInt(SDGFrontEndSaveBridge.KeyXP, entry.xp);
            PlayerPrefs.SetInt(SDGFrontEndSaveBridge.KeyXPMax, entry.xpMax);
            SDGFrontEndPlayerVitals.ReportHealth(entry.health, entry.healthMax);
            PersistSummary();
        }

        // Old v2 records lack an entry snapshot. Chapters 1 and 2 have no shared
        // inventory grants. C3's quest/workshop items originate there. Only the
        // plasma pickup is chapter-local in L4. Never discard an unknown C3 item.
        private SDGLevelEntryV1 ResolveEntry(SDGProgressRecordV1 record)
        {
            var saved = record.entry;
            if (saved != null && !string.IsNullOrEmpty(saved.scenePath))
            {
                if (saved.scenePath != record.scenePath || !ValidInventory(saved.inventory) ||
                    !EcoAdventureRuntime.ValidRecyclingLedgerForSaveR1(saved.ledger) ||
                    saved.healthMax <= 0 || saved.xpMax <= 0) return null;
                return saved;
            }
            if (bootstrap == null) return null;
            var legacy = JsonUtility.FromJson<SDGLevelEntryV1>(JsonUtility.ToJson(bootstrap));
            legacy.scenePath = record.scenePath;
            legacy.completedMask = record.completedMask & ~(1 << (record.levelNumber - 1));
            legacy.xp = record.experience;
            legacy.xpMax = record.experienceMax;
            if (record.levelNumber == 4)
            {
                var inventory = JsonUtility.FromJson<SDGProgressLevel04InventoryV2>(
                    JsonUtility.ToJson(record.level04World.inventory));
                inventory.items.RemoveAll(item => item.id == Level04PlasmaPickup.WeaponId);
                for (int i = 0; i < inventory.quickSlots.Length; i++)
                    if (inventory.quickSlots[i] == Level04PlasmaPickup.WeaponId) inventory.quickSlots[i] = null;
                legacy.inventory = inventory;
            }
            else if (record.sceneStateV5.inventory.items.Exists(item => !IsChapterThreeItem(item.id)))
                return null;
            return legacy;
        }

        private static bool IsChapterThreeItem(string id) =>
            id == C3TreasurePuzzle.C3TreasureProgress.FuseId || id == C3TreasurePuzzle.C3TreasureProgress.ChipId ||
            id == C3TreasurePuzzle.C3TreasureProgress.FilterId || id == EcoAdventureRuntime.WeaponId ||
            id == EcoAdventureRuntime.MetalId || id == EcoAdventureRuntime.PlasticId || id == EcoAdventureRuntime.CircuitId;

        internal sealed class SlotIdentity
        {
            internal readonly int Slot;
            private readonly string owner;
            private readonly string fingerprint;
            internal bool Missing { get; }

            internal SlotIdentity(SDGProgressRecordV1 record)
            {
                Slot = record.slot;
                owner = SDGSaveProfilesV2.ActiveId;
                fingerprint = record.fileHash;
            }

            private SlotIdentity(bool missing)
            {
                Slot = 0;
                owner = SDGSaveProfilesV2.ActiveId;
                Missing = missing;
            }

            internal static SlotIdentity ObserveAuto()
            {
                if (TryReadLoadable(0, out var record, out _)) return new SlotIdentity(record);
                // An unreadable or corrupt file is never an empty slot.
                return new SlotIdentity(!File.Exists(SlotPath(0)) && !Directory.Exists(SlotPath(0)));
            }

            internal bool Owned => owner == SDGSaveProfilesV2.ActiveId;
            internal bool Matches(SDGProgressRecordV1 record) => Owned && record.slot == Slot &&
                fingerprint != null && fingerprint == record.fileHash;

            internal bool Unchanged() => Owned && (Missing ?
                !File.Exists(SlotPath(Slot)) && !Directory.Exists(SlotPath(Slot)) :
                TryReadSlot(Slot, out var record) && Matches(record));

            internal bool TryResolve(out SDGProgressRecordV1 record)
            {
                record = null;
                return instance && Slot != PlayingSlot && TryReadLoadable(Slot, out record, out _) && Matches(record);
            }
        }

        private static string Fingerprint(byte[] bytes)
        {
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(bytes));
        }

        private static bool Refuse(string reason, string text, out string message)
        {
            message = text;
            Debug.LogWarning("[SDG Pause Save] rejected=" + reason + " slot=" + PlayingSlot +
                " scale=" + Time.timeScale + " pending=" + restoreHealthPending +
                " scene=" + SceneManager.GetActiveScene().name);
            return false;
        }

        internal static bool SaveForPause(SlotIdentity target, out string message)
        {
            if (!instance) return Refuse("service", "儲存服務尚未就緒。", out message);
            if (instance.departing) return Refuse("departing", "正在離開關卡，請稍候。", out message);
            if (instance.switching) return Refuse("switching", "正在切換存檔，請稍候。", out message);
            if (instance.switchFailed) return Refuse("switchFailed", "還原失敗，請返回主選單。", out message);
            if (restoreHealthPending) return Refuse("restoreHealthPending", "正在還原遊戲進度，請稍候。", out message);
            if (Time.timeScale != 0f) return Refuse("timeScale", "遊戲尚未暫停，請重新開啟暫停選單。", out message);
            if (TerminalBlocksSave(LevelOf(SceneManager.GetActiveScene().path)))
                return Refuse("terminal", "請先離開工廠電網終端，再儲存進度。", out message);
            if (target != null && !target.TryResolve(out _))
                return Refuse("target", "目標存檔已變更，請重新選擇。", out message);
            var source = instance.playing;
            if (source == null || !source.Owned)
                return Refuse("owner", "無法確認目前玩家的存檔歸屬。", out message);
            if (!source.Unchanged())
                return Refuse("source", "目前存檔已變更或無法讀取，未覆寫任何存檔。", out message);
            if (!SaveCore(source.Slot, source, out message))
                return Refuse("write", "儲存失敗，請確認遊戲狀態和可用空間後再試。", out message);
            if (target == null)
            {
                instance.departing = true;
                return true;
            }
            if (!target.TryResolve(out var record))
                return Refuse("target-after-write", "已儲存，但目標已變更，請重新選擇。", out message);
            return StartLoad(record, true, out message);
        }

        internal static void CancelDeparture()
        {
            if (instance) instance.departing = false;
        }

        public static bool AutoSaveEnabled
        {
            get { return PlayerPrefs.GetInt(AutoPref, 1) != 0; }
            set { PlayerPrefs.SetInt(AutoPref, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static int SelectedSlot
        {
            get { return Mathf.Clamp(PlayerPrefs.GetInt(SlotPref, -1), -1, 12); }
            set { PlayerPrefs.SetInt(SlotPref, Mathf.Clamp(value, 0, 12)); PlayerPrefs.Save(); }
        }

        public static int CompletedCount
        {
            get
            {
                int mask = instance != null ? instance.completedMask : PlayerPrefs.GetInt(CompletedPref, 0);
                int count = 0;
                for (int i = 0; i < 4; i++) if ((mask & (1 << i)) != 0) count++;
                return count;
            }
        }

        public static int CurrentPlaySeconds
        {
            get { return Mathf.RoundToInt(instance != null ? instance.playSeconds : PlayerPrefs.GetInt(SecondsPref, 0)); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            SlotWritten = null;
            pendingRestore = null;
            restoreHealthPending = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            if (instance != null) return;
            var host = new GameObject("SDG Save Progress v2 Service");
            DontDestroyOnLoad(host);
            host.AddComponent<SDGSaveProgressRuntimeV1>();
            host.AddComponent<SDGSavePauseButtonsV1>();
            host.AddComponent<SDGSaveSlotsOverlayV5>();
        }

        private void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
            DontDestroyOnLoad(gameObject);
            SDGSaveProfilesV2.Ensure();
            playSeconds = Mathf.Max(0, SDGSaveProfilesV2.Active.totalPlaySeconds);
            completedMask = SDGSaveProfilesV2.Active.completedMask & 15;
            nextPrefsSave = Time.unscaledTime + 10f;
            SceneManager.sceneLoaded += SceneLoaded;
        }

        private void OnDestroy()
        {
            if (instance != this) return;
            ClearCheckpoints();
            SceneManager.sceneLoaded -= SceneLoaded;
            if (subscribedCoordinator != null)
                subscribedCoordinator.Completed -= OnModuleCompleted;
            instance = null;
        }

        private void Update()
        {
            Scene scene = SceneManager.GetActiveScene();
            int level = LevelOf(scene.path);
            bool inLevel = level != 0;
            if (departing || switching || switchFailed || restoreHealthPending) return;
            if (inLevel && Time.timeScale > 0f)
                playSeconds += Time.unscaledDeltaTime;

            if (Time.unscaledTime >= nextPrefsSave)
            {
                nextPrefsSave = Time.unscaledTime + 10f;
                PersistSummary();
            }
        }

        // The terminal owns this state through camera return and releases it on disable or unload.
        private static bool TerminalBlocksSave(int level) =>
            level == 3 && C3TreasurePuzzle.C3GridTerminal.IsViewing;

        private void ConnectCompletionEvent()
        {
            var coordinator = ModuleCoordinator.Instance;
            if (coordinator == subscribedCoordinator) return;
            if (subscribedCoordinator != null)
                subscribedCoordinator.Completed -= OnModuleCompleted;
            subscribedCoordinator = coordinator;
            if (subscribedCoordinator != null)
                subscribedCoordinator.Completed += OnModuleCompleted;
        }

        // Scene-local subscriptions. Queue reasons, never snapshots: the next safe frame
        // captures the current world once, including every change from this frame.
        [Flags]
        private enum Checkpoint { None = 0, Entry = 1, Objective = 2, Puzzle = 4, Power = 8, Complete = 16 }
        private Checkpoint seen, pending;
        private Scene sessionScene;
        private int sessionLevel;
        private PlayerTaskJournal journal;
        private TreasureDetector detector;
        private DoorInteraction door;
        private StarGoalPlate plate;
        private C3TreasurePuzzle.C3TreasureProgress parts;
        private C3TreasurePuzzle.C3PuzzleState puzzle;
        private C3TreasurePuzzle.C3DeviceState factory;
        private BossHealth boss;
        private bool binding;
        private int sceneFrame;

        private void ClearCheckpoints()
        {
            if (journal) journal.Changed -= ProgressChanged;
            journal = null;
            detector = null;
            door = null;
            plate = null;
            parts = null;
            puzzle = null;
            factory = null;
            boss = null;
            binding = false;
            sessionScene = default;
            sessionLevel = 0;
            seen = pending = Checkpoint.None;
        }

        private void ObserveScene(Scene scene, bool saveEntry)
        {
            sessionScene = scene;
            sessionLevel = LevelOf(scene.path);
            sceneFrame = Time.frameCount;
            binding = true;
            if (saveEntry) Queue(Checkpoint.Entry);
        }

        private bool ModuleReady() => sessionLevel != 0 && sessionScene == SceneManager.GetActiveScene() &&
            sessionScene.isLoaded && playing != null && playing.Owned && EcoAdventureRuntime.Instance &&
            subscribedCoordinator && LevelFromModule(subscribedCoordinator.CurrentModuleId) == sessionLevel &&
            ModuleRegistry.TryGetByScene(sessionScene.path, out var module) &&
            module.Id == subscribedCoordinator.CurrentModuleId;

        private bool BindProgress()
        {
            // Start, the module adapter, and the first task population must all have run.
            if (Time.frameCount <= sceneFrame || !ModuleReady()) return false;
            var player = FindLocalPlayer(sessionScene.path);
            if (!player || !player.gameObject.activeInHierarchy) return false;
            var tasks = player.GetComponent<PlayerTaskJournal>();
            if (!tasks || tasks.TotalCount == 0) return false;
            string path = sessionScene.path;
            switch (sessionLevel)
            {
                case 1:
                    detector = FindSceneComponent<TreasureDetector>(path);
                    door = FindSceneComponent<DoorInteraction>(path);
                    if (!detector || detector.TotalCount == 0 || !door) return false;
                    break;
                case 2:
                    plate = FindSceneComponent<StarGoalPlate>(path);
                    if (!plate || plate.TotalStars == 0) return false;
                    break;
                case 3:
                    parts = FindSceneComponent<C3TreasurePuzzle.C3TreasureProgress>(path);
                    puzzle = FindSceneComponent<C3TreasurePuzzle.C3PuzzleState>(path);
                    factory = FindSceneComponent<C3TreasurePuzzle.C3DeviceState>(path);
                    if (!parts || !puzzle || !factory || !FindSceneComponent<C3TreasurePuzzle.C3RecyclingLine>(path))
                        return false;
                    break;
                case 4:
                    boss = FindSceneComponent<BossHealth>(path);
                    var recycler = Level04RecycleController.Instance;
                    if (!boss || !recycler || recycler.gameObject.scene != sessionScene ||
                        !FindSceneComponent<RecycleHouse>(path)) return false;
                    break;
            }
            // Read the authoritative controllers, not cached task titles or restore notifications.
            journal = tasks;
            seen |= Objectives();
            journal.Changed += ProgressChanged;
            binding = false;
            return true;
        }

        private Checkpoint Objectives()
        {
            Checkpoint current = Checkpoint.None;
            if ((detector && detector.TotalCount == 10 && detector.IsAllTreasuresFound()) ||
                (plate && plate.IsComplete) || (parts && parts.AllPartsCollected) || (boss && boss.IsDead))
                current |= Checkpoint.Objective;
            if (puzzle && puzzle.PuzzleSolved) current |= Checkpoint.Puzzle;
            if (factory && factory.CanLeave) current |= Checkpoint.Power;
            return current;
        }

        private void ProgressChanged()
        {
            if (journal && journal.gameObject.scene == sessionScene) Queue(Objectives());
        }

        private void Queue(Checkpoint reason)
        {
            var added = reason & ~seen;
            seen |= reason;
            if (AutoSaveEnabled && !restoreHealthPending && !switching && !switchFailed && !departing)
                pending |= added;
        }

        private void FlushCheckpoint()
        {
            if (departing || switching || switchFailed || restoreHealthPending) return;
            if (binding && !BindProgress()) return;
            if (pending == Checkpoint.None) return;
            if (!AutoSaveEnabled || !ModuleReady() || !journal)
            {
                pending = Checkpoint.None;
                return;
            }
            // A completion screen pauses the game in the same callback as ReportCompletion.
            if ((Time.timeScale <= 0 && (pending & Checkpoint.Complete) == 0) ||
                SDGPauseMenuR1.PauseVisible || SDGLoadGameR1.SwitchOpen || SDGSaveSlotsOverlayV5.IsOpen ||
                TerminalBlocksSave(sessionLevel) || (detector && detector.IsAnimating) || (door && door.IsBusy) ||
                (sessionLevel == 3 && (C3TreasurePuzzle.C3PuzzleConsole.BlocksGameplayInputThisFrame ||
                    C3TreasurePuzzle.C3ExitTrigger.TransitionActive ||
                    (factory.CanLeave && !EcoAdventureRuntime.Instance.factoryPowered)))) return;

            var reasons = pending;
            pending = Checkpoint.None;
            if (TrySave(0, out string message))
                Debug.Log("[SDG Checkpoint] saved " + reasons + " level=" + sessionLevel);
            else Debug.LogWarning("[SDG Checkpoint] skipped " + reasons + " " + message);
        }

        private void OnModuleCompleted(ModuleResult result)
        {
            if (!result.Completed || departing || switching || switchFailed || restoreHealthPending ||
                !ModuleReady() || result.ModuleId != subscribedCoordinator.CurrentModuleId ||
                (seen & Checkpoint.Complete) != 0) return;
            completedMask |= 1 << (sessionLevel - 1);
            PersistSummary();
            // D gate immediately loads the next module. Never capture a black transition.
            if (sessionLevel == 3)
            {
                seen |= Checkpoint.Complete;
                pending = Checkpoint.None;
            }
            else Queue(Checkpoint.Complete);
        }

        private void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;
            CaptureBootstrap();
            departing = false;
            ConnectCompletionEvent();
            int level = LevelOf(scene.path);
            bool transfer = sessionLevel > 0 && level == sessionLevel + 1 &&
                (seen & Checkpoint.Complete) != 0;
            ClearCheckpoints();
            if (scene.path == OfficialFrontEndSession.ScenePath) switchFailed = false;
            if (switching) Time.timeScale = 0f;
            // Register authored pickups before gameplay can destroy/consume them.
            SDGSceneWorldSaveV5.NoteSceneLoaded(scene);
            if (restoreRoutine != null) StopCoroutine(restoreRoutine);
            restoreRoutine = null;
            if (launch != Launch.None && launchPath == scene.path &&
                (launch == Launch.Restart || (launchAuto != null && launchAuto.Owned)))
            {
                if (launch == Launch.Restart) RestartAtEntry(scene);
                else BeginSession(scene);
                ObserveScene(scene, launch != Launch.Restart);
            }
            else if (pendingRestore == null && playing != null && playing.Owned && launch == Launch.None &&
                     (transfer || (entry != null && entry.scenePath == scene.path)))
            {
                // Completion-screen restart calls the coordinator directly.
                if (transfer) entry = CaptureEntry(scene.path);
                else RestartAtEntry(scene);
                ObserveScene(scene, transfer);
            }
            else if (pendingRestore == null)
            {
                playing = autoSlot = null;
                entry = null;
            }
            launch = Launch.None;
            launchAuto = null;
            launchPath = null;
            if (level == 4 && pendingRestore == null && playing != null)
                Level04PlasmaPickup.RestorePickupFromSave(scene, false, false, Vector3.zero, Quaternion.identity);
            if (pendingRestore != null)
            {
                var snapshot = pendingRestore;
                pendingRestore = null;
                if (snapshot.scenePath == scene.path)
                    restoreRoutine = StartCoroutine(switching ? RestoreSwitch(scene.path, snapshot) :
                        RestoreAfterSpawn(scene.path, snapshot));
                else
                {
                    restoreHealthPending = false;
                    if (switching) FailSwitch();
                    else Time.timeScale = 1f;
                    Debug.LogError("[SDG FullScene R4] RESTORE ABORTED: loaded different scene");
                }
            }
        }

        // Single-mode scene activation destroys the old pause menu. Keep the transaction
        // on the persistent service until the existing world restore reaches its success path.
        private IEnumerator RestoreSwitch(string scenePath, SDGProgressRecordV1 record)
        {
            var restore = RestoreAfterSpawn(scenePath, record);
            try
            {
                while (restore.MoveNext()) yield return restore.Current;
            }
            finally
            {
                if (switching) FailSwitch();
            }
        }

        private void LateUpdate()
        {
            FlushCheckpoint();
            if (!switching && !switchFailed) return;
            Time.timeScale = 0f;
            var service = PlayerInputService.Instance;
            if (service && service.Context == PlayerInputContext.Gameplay)
                service.SetContext(switchFailed ? PlayerInputContext.UI : PlayerInputContext.Inactive);
        }

        private void FailSwitch()
        {
            switching = restoreHealthPending = false;
            switchFailed = true;
            Time.timeScale = 0f;
            restoreRoutine = null;
            SDGPauseMenuR1.ShowSwitchFailure();
        }

        private IEnumerator RestoreAfterSpawn(string scenePath, SDGProgressRecordV1 record)
        {
            var source = new SlotIdentity(record);
            for (int i = 0; i < 180; i++)
            {
                Component player = FindLocalPlayer(scenePath);
                if (player != null)
                {
                    yield return null; // Scene Awake/Start and spawn-point initialization must finish.
                    CaptureBootstrap();
                    var boundary = ResolveEntry(record);
                    if (!TryTeleport(player, record.position, record.rotation))
                    {
                        Debug.LogWarning("[SDG Progress] Could not restore player transform.");
                        if (switching) yield break;
                    }
                    if (!TryRestorePlayerHealth(player, record.health))
                    {
                        // Levels without an actual HP component have only a UI health mirror.
                        if (!switching) SDGFrontEndPlayerVitals.ReportHealth(record.health, record.maxHealth);
                        Debug.LogWarning("[SDG Progress R2] No restorable HP component on the player in Level0"
                            + record.levelNumber + "; showing saved HP in UI only.");
                    }
                    RestoreDoors(record, scenePath);
                    if (record.levelNumber <= 3)
                    {
                        try
                        {
                            if (!SDGSceneWorldSaveV5.Valid(record.sceneStateV5, record.levelNumber))
                                throw new InvalidDataException("舊存檔沒有本關完整世界快照。");
                            EcoAdventureRuntime.Instance.RestoreLevelBoundary(record.workshop, new SDGC3ReceiptLedgerR1());
                            RestoreLevel04Inventory(record.sceneStateV5.inventory);
                            SDGSceneWorldSaveV5.Restore(SceneManager.GetActiveScene(), record.sceneStateV5);
                        }
                        catch (Exception ex)
                        {
                            restoreHealthPending = false;
                            Time.timeScale = 0f;
                            Debug.LogError("[SDG Save V5] WORLD RESTORE FAILED; gameplay remains paused: " + ex);
                            restoreRoutine = null;
                            yield break;
                        }
                    }
                    if (record.levelNumber == 4 && record.level04World != null)
                    {
                        // ModuleCoordinator/Level04ModuleAdapter configure the recycle
                        // system after scene load. Never restore Boss during its Start().
                        bool worldReady = false;
                        for (int wait = 0; wait < 300; wait++)
                        {
                            var controller = Level04RecycleController.Instance;
                            if (controller != null && controller.gameObject.scene.path == scenePath &&
                                FindSceneComponent<BossHealth>(scenePath) != null &&
                                FindSceneComponent<RecycleHouse>(scenePath) != null)
                            { worldReady = true; break; }
                            yield return null;
                        }
                        if (!worldReady)
                        {
                            restoreHealthPending = false;
                            Time.timeScale = 0f;
                            Debug.LogError("[SDG Progress R3] WORLD RESTORE FAILED: Level04 module not initialized; saved slot remains unchanged.");
                            restoreRoutine = null;
                            yield break;
                        }
                        try
                        {
                            EcoAdventureRuntime.Instance.RestoreLevelBoundary(record.workshop,
                                boundary?.ledger ?? new SDGC3ReceiptLedgerR1());
                            RestoreLevel04Inventory(record.level04World.inventory);
                            RestoreLevel04World(scenePath, record.level04World);
                            RestoreLevel04View(player, record.level04World, record.rotation);
                        }
                        catch (Exception error)
                        {
                            restoreHealthPending = false;
                            Time.timeScale = 0f; // Stay paused on failed reconstruction; do not resume a corrupted encounter.
                            Debug.LogError("[SDG FullScene R4] WORLD RESTORE FAILED; gameplay left paused: " + error);
                            restoreRoutine = null;
                            yield break;
                        }
                        Debug.Log("[SDG Progress R3] WORLD RESTORED slot=" + record.slot
                            + " BossDead=" + record.level04World.bossDead
                            + " BossHP=" + record.level04World.bossHealth
                            + " Recycle=" + record.level04World.completedQuestions + "/5"
                            + " Mask=" + record.level04World.successfullyRecycledMask);
                    }
                    else if (record.levelNumber == 4)
                    {
                        Debug.LogWarning("[SDG Progress R3] LEGACY LEVEL04 SLOT: saved HP and position restored, but this old slot has NO Boss/recycle world state. Re-save with R3 to include it.");
                    }
                    if (!source.Unchanged())
                    {
                        if (!switching) FailSwitch();
                        yield break;
                    }
                    ApplyLoadedSummary(record);
                    SelectedSlot = record.slot;
                    switching = false;
                    playing = source;
                    entry = boundary;
                    autoSlot = source.Slot == 0 ? source : SlotIdentity.ObserveAuto();
                    ObserveScene(SceneManager.GetActiveScene(), false);
                    restoreHealthPending = false;
                    // Completed or failed level may show a paused UI instead of gameplay.
                    bool needsPausedState = record.levelNumber == 4 &&
                        (record.health <= 0 || (record.level04World != null && record.level04World.completedQuestions >= 5));
                    Time.timeScale = needsPausedState ? 0f : 1f;
                    var service = PlayerInputService.Instance;
                    if (!needsPausedState)
                    {
                        if (service != null) service.SetContext(PlayerInputContext.Gameplay);
                        PlayerCursor.LockState = CursorLockMode.Locked;
                        Cursor.visible = false;
                    }
                    Debug.Log("[SDG FullScene R4] RESTORED slot=" + record.slot
                        + " level=" + record.levelNumber + " HP=" + record.health + "/" + record.maxHealth
                        + " position=" + record.position + " scene=" + record.scenePath);
                    restoreRoutine = null;
                    yield break;
                }
                yield return null;
            }
            restoreHealthPending = false;
            Time.timeScale = 0f; // Refuse to resume a scene with no controlled player.
            Debug.LogWarning("[SDG Progress] Loaded level but player controller was not found. " +
                             "Inventory/mission flags are not supported by this patch.");
            restoreRoutine = null;
        }

        // Called only from main menu, before switching save-owner identity.
        public static bool SwitchOwner(string ownerId)
        {
            if (!instance || instance.departing || instance.switching || restoreHealthPending ||
                SceneManager.GetActiveScene().path != OfficialFrontEndSession.ScenePath) return false;
            instance.ClearCheckpoints();
            instance.PersistSummary();
            if (!SDGSaveProfilesV2.SetActive(ownerId)) return false;
            // A launch may occur before the settings service's next owner scan.
            AutoSaveEnabled = SDGGameSettingsRuntimeV1.Load().autoSave;
            instance.playSeconds = Mathf.Max(0, SDGSaveProfilesV2.Active.totalPlaySeconds);
            instance.completedMask = SDGSaveProfilesV2.Active.completedMask & 15;
            instance.playing = instance.autoSlot = null;
            instance.entry = null;
            SelectedSlot = 1;
            return true;
        }

        public static bool TrySave(int slot, out string message)
        {
            if (slot == 0 && (!instance || !instance.ModuleReady() || instance.binding ||
                instance.autoSlot == null || (instance.playing != instance.autoSlot && !instance.playing.Unchanged())))
            {
                message = "無法確認目前遊玩存檔或關卡狀態。";
                return false;
            }
            var expected = !instance ? null : slot == 0 ? instance.autoSlot :
                PlayingSlot == slot ? instance.playing : null;
            if (expected != null && !expected.Unchanged())
            {
                message = "存檔在遊玩期間已變更，暫停寫入。";
                Debug.LogWarning("[SDG Progress] External change, skipped slot=" + slot);
                return false;
            }
            return SaveCore(slot, expected, out message);
        }

        private static bool SaveCore(int slot, SlotIdentity expected, out string message)
        {
            message = "";
            if (slot < 0 || slot > 12) { message = "不支援的存檔欄位"; return false; }
            if (instance == null) { message = "存檔服務尚未啟動"; return false; }
            if (restoreHealthPending || instance.departing || instance.switchFailed || instance.switching) { message = "正在還原存檔，禁止覆寫欄位。"; return false; }
            Scene scene = SceneManager.GetActiveScene();
            int level = LevelOf(scene.path);
            if (level == 0 || !Application.CanStreamedLevelBeLoaded(scene.path))
            {
                message = "請在已加入 Build Settings 的正式關卡中儲存。";
                return false;
            }
            if (TerminalBlocksSave(level) || (level == 3 && C3TreasurePuzzle.C3ExitTrigger.TransitionActive) ||
                (instance.playing != null && (!instance.ModuleReady() || instance.binding)))
            {
                message = "關卡尚未就緒，請稍後再試。";
                return false;
            }
            Component player = FindLocalPlayer(scene.path);
            if (player == null)
            {
                message = "找不到本關玩家控制器，拒絕建立無法恢復位置的存檔。";
                return false;
            }
            try
            {
                int liveHealth = Mathf.Clamp(PlayerPrefs.GetInt(SDGFrontEndPlayerVitals.HealthKey, 100), 0,
                    Mathf.Max(1, PlayerPrefs.GetInt(SDGFrontEndPlayerVitals.MaxHealthKey, 100)));
                int liveMaxHealth = Mathf.Max(1, PlayerPrefs.GetInt(SDGFrontEndPlayerVitals.MaxHealthKey, 100));
                TryCapturePlayerHealth(player, ref liveHealth, ref liveMaxHealth);
                SDGProgressRecordV1 record = new SDGProgressRecordV1
                {
                    slot = slot,
                    ownerId = SDGSaveProfilesV2.ActiveId,
                    scenePath = scene.path,
                    levelNumber = level,
                    playerName = PlayerPrefs.GetString("SDG_FE_PlayerName", "回收探險者"),
                    avatarKey = PlayerPrefs.GetString("SDG_FE_SelectedAvatar", ""),
                    savedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    totalPlaySeconds = CurrentPlaySeconds,
                    completedMask = instance.completedMask,
                    experience = PlayerPrefs.GetInt("SDG_FE_Experience", 0),
                    experienceMax = Mathf.Max(1, PlayerPrefs.GetInt("SDG_FE_ExperienceMax", 100)),
                    health = liveHealth,
                    maxHealth = liveMaxHealth,
                    position = player.transform.position,
                    rotation = player.transform.rotation,
                    hasPlayerPosition = true,
                    entry = instance.entry,
                    workshop = EcoAdventureRuntime.Instance.CaptureWorkshopAtBoundary(),
                    doors = CaptureDoors(scene.path),
                    level04World = level == 4 ? CaptureLevel04World(scene.path, player) : null,
                    sceneStateV5 = level <= 3 ? SDGSceneWorldSaveV5.Capture(scene, level, CaptureLevel04Inventory()) : null
                };
                // R3: Never replace a working save with a JSON snapshot that fails
                // Unity's own deserializer / world-state validation.
                string savedPath = SlotPath(slot);
                string stagedPath = savedPath + ".C3R3.validate.tmp";
                string serialized = JsonUtility.ToJson(record, true);
                Directory.CreateDirectory(Path.GetDirectoryName(savedPath));
                try
                {
                    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(serialized);
                    File.WriteAllBytes(stagedPath, bytes);
                    string readbackIssue;
                    if (!ValidateStagedSaveR3(stagedPath, slot, record, out readbackIssue))
                        throw new InvalidDataException("R3 暫存驗證失敗（未覆寫舊存檔）：" + readbackIssue);
                    if (expected != null && ((slot == 0 ? instance.autoSlot : instance.playing) != expected ||
                        !expected.Unchanged() || (slot == 0 && instance.playing != expected && !instance.playing.Unchanged())))
                    {
                        message = "目前存檔已變更，無法覆寫。";
                        return false;
                    }
                    var committed = CommitStaged(stagedPath, savedPath, record, expected, Fingerprint(bytes));
                    var updated = new SlotIdentity(committed);
                    if (slot == 0) instance.autoSlot = updated;
                    if (PlayingSlot == slot || (slot > 0 && instance.playing == null))
                        instance.playing = updated;
                }
                finally
                {
                    if (File.Exists(stagedPath)) File.Delete(stagedPath);
                }
                Debug.Log("[SDG Progress R3] SAVED slot=" + slot + " level=" + level
                    + " HP=" + record.health + "/" + record.maxHealth
                    + (record.level04World != null ? (" BossDead=" + record.level04World.bossDead
                        + " BossHP=" + record.level04World.bossHealth
                        + " Recycle=" + record.level04World.completedQuestions + "/5") : "")
                    + " position=" + record.position + " path=" + savedPath);
                // Update the profile and menu from the exact HP committed to the save slot.
                SDGFrontEndPlayerVitals.ReportHealth(record.health, record.maxHealth);
                instance.PersistSummary();
                UpdateFrontEndBridge(record);
                try { SlotWritten?.Invoke(); }
                catch (Exception error) { Debug.LogException(error); }
                message = (slot == 0 ? "自動存檔" : "手動存檔 " + slot) + " 已完成（第 " + level + " 關）。";
                return true;
            }
            catch (Exception ex)
            {
                message = "儲存失敗：" + ex.Message;
                Debug.LogError("[SDG Progress] " + ex);
                return false;
            }
        }


        // R3: explicit read-back diagnostics. This uses the SAME Unity JsonUtility
        // serializer as normal saves, not a PowerShell/third-party JSON parser.
        // Validation happens on an isolated temporary file BEFORE committing a slot.
        private static bool ValidateStagedSaveR3(string path, int slot,
            SDGProgressRecordV1 original, out string reason)
        {
            reason = "";
            SDGProgressRecordV1 back;
            try
            {
                if (!File.Exists(path)) { reason = "missing-stage"; return false; }
                long length = new FileInfo(path).Length;
                if (length <= 0 || length > 4L * 1024L * 1024L)
                {
                    reason = "size-limit: " + length + " bytes"; return false;
                }
                back = JsonUtility.FromJson<SDGProgressRecordV1>(File.ReadAllText(path));
            }
            catch (Exception ex)
            {
                reason = "JsonUtility-or-disk: " + ex.GetType().Name + ": " + ex.Message;
                return false;
            }
            if (back == null) { reason = "root-null"; return false; }
            if (back.version != 2) { reason = "version"; return false; }
            if (back.slot != slot) { reason = "slot"; return false; }
            if (string.IsNullOrEmpty(back.ownerId)
                ? SDGSaveProfilesV2.ActiveId != "original"
                : back.ownerId != SDGSaveProfilesV2.ActiveId)
            { reason = "owner-identity"; return false; }
            if (!back.hasPlayerPosition) { reason = "player-position-missing"; return false; }
            if (back.levelNumber < 1 || back.levelNumber > 4) { reason = "level-range"; return false; }
            if (LevelOf(back.scenePath) != back.levelNumber) { reason = "scene-path-level"; return false; }
            if (string.IsNullOrEmpty(back.savedUtc)) { reason = "saved-time"; return false; }
            if (back.levelNumber == 4 && back.level04World != null && !IsValidLevel04World(back.level04World))
            { reason = "level04-world"; return false; }
            if (back.health != original.health || back.maxHealth != original.maxHealth)
            { reason = "health-roundtrip"; return false; }
            if (back.position != original.position) { reason = "position-roundtrip"; return false; }
            int level = original.levelNumber;
            if (level <= 3)
            {
                if (back.sceneStateV5 == null) { reason = "world-null"; return false; }
                if (original.sceneStateV5 == null) { reason = "captured-world-null"; return false; }
                if (back.sceneStateV5.components == null || back.sceneStateV5.objects == null ||
                    original.sceneStateV5.components == null || original.sceneStateV5.objects == null)
                { reason = "world-list-null"; return false; }
                if (back.sceneStateV5.components.Count != original.sceneStateV5.components.Count)
                { reason = "components-count"; return false; }
                if (back.sceneStateV5.objects.Count != original.sceneStateV5.objects.Count)
                { reason = "objects-count"; return false; }
                if (level == 3)
                {
                    C3TreasurePuzzle.SDGC3ProductionCheckpointR1 p = back.sceneStateV5.level03Production;
                    SDGC3ReceiptLedgerR1 ledger = back.sceneStateV5.level03Ledger;
                    if (p == null) { reason = "production-null"; return false; }
                    if (ledger == null) { reason = "ledger-null"; return false; }
                    if (!C3TreasurePuzzle.C3RecyclingLine.ValidCompletedCheckpointR1(p))
                    { reason = "production-schema-or-batch-invariants"; return false; }
                    if (!EcoAdventureRuntime.ValidRecyclingLedgerForSaveR1(ledger))
                    { reason = "ledger-schema-or-duplicate-receipts"; return false; }
                    if (!C3TreasurePuzzle.C3RecyclingLine.CoveredByLedgerR1(p, ledger))
                    { reason = "ledger-not-covering-production"; return false; }
                    if (original.sceneStateV5.level03Production == null ||
                        original.sceneStateV5.level03Ledger == null ||
                        p.materials == null || p.batches == null || ledger.materialIds == null)
                    { reason = "production-lists-null"; return false; }
                    if (p.materials.Count != original.sceneStateV5.level03Production.materials.Count)
                    { reason = "production-material-count"; return false; }
                    if (p.batches.Count != original.sceneStateV5.level03Production.batches.Count)
                    { reason = "production-batch-count"; return false; }
                    if (ledger.materialIds.Count != original.sceneStateV5.level03Ledger.materialIds.Count)
                    { reason = "ledger-material-count"; return false; }
                }
                SDGSceneWorldSaveV5.NormalizeEmptyBlocks(back.sceneStateV5);
                if (original.sceneStateV5.level02HeldBox != null && back.sceneStateV5.level02HeldBox == null)
                { reason = "held-box-lost"; return false; }
                if (!SDGSceneWorldSaveV5.Valid(back.sceneStateV5, level))
                {
                    reason = "world-v5-validation:" + SDGSceneWorldSaveV5.ExplainInvalidR4(back.sceneStateV5, level);
                    return false;
                }
            }
            else if (level == 4)
            {
                if (back.level04World == null || original.level04World == null)
                { reason = "level04-world-null"; return false; }
                if (back.level04World.bossHealth != original.level04World.bossHealth ||
                    back.level04World.bossDead != original.level04World.bossDead ||
                    back.level04World.completedQuestions != original.level04World.completedQuestions ||
                    back.level04World.successfullyRecycledMask != original.level04World.successfullyRecycledMask ||
                    back.level04World.battle == null || back.level04World.inventory == null ||
                    original.level04World.battle == null || original.level04World.inventory == null ||
                    back.level04World.battle.phase != original.level04World.battle.phase ||
                    back.level04World.battle.position != original.level04World.battle.position ||
                    back.level04World.inventory.items == null || original.level04World.inventory.items == null ||
                    back.level04World.inventory.items.Count != original.level04World.inventory.items.Count)
                { reason = "level04-roundtrip"; return false; }
            }
            return true;
        }

        public static bool TryReadSlot(int slot, out SDGProgressRecordV1 record)
        {
            record = null;
            if (slot < 0 || slot > 12) return false;
            string path = SlotPath(slot);
            if (!File.Exists(path)) return false;
            try
            {
                var info = new FileInfo(path);
                if (info.Length <= 0 || info.Length > 4 * 1024 * 1024) return false;
                byte[] bytes = File.ReadAllBytes(path);
                using (var reader = new StreamReader(new MemoryStream(bytes)))
                    record = JsonUtility.FromJson<SDGProgressRecordV1>(reader.ReadToEnd());
                if (record != null) record.fileHash = Fingerprint(bytes);
                if (record != null && record.levelNumber <= 3)
                    SDGSceneWorldSaveV5.NormalizeEmptyBlocks(record.sceneStateV5);
                return record != null && record.version == 2 && record.slot == slot &&
                       (string.IsNullOrEmpty(record.ownerId) ? SDGSaveProfilesV2.ActiveId == "original" : record.ownerId == SDGSaveProfilesV2.ActiveId) &&
                       record.hasPlayerPosition &&
                       record.levelNumber >= 1 && record.levelNumber <= 4 &&
                       LevelOf(record.scenePath) == record.levelNumber &&
                       !string.IsNullOrEmpty(record.savedUtc) &&
                       (record.levelNumber != 4 || record.level04World == null || IsValidLevel04World(record.level04World));
            }
            catch (Exception) { record = null; return false; }
        }

        public static int NewestSlot()
        {
            int best = -1;
            DateTime bestDate = DateTime.MinValue;
            for (int i = 0; i <= 12; i++)
            {
                if (!TryReadSlot(i, out SDGProgressRecordV1 record)) continue;
                // A legacy HP-only slot must not be advertised as a working Continue checkpoint.
                if (record.levelNumber <= 3 && !SDGSceneWorldSaveV5.Valid(record.sceneStateV5, record.levelNumber)) continue;
                if (record.levelNumber == 4 &&
                    (record.level04World == null || record.level04World.battle == null || record.level04World.inventory == null)) continue;
                if (!DateTime.TryParse(record.savedUtc, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out DateTime parsed)) continue;
                if (best == -1 || parsed.ToUniversalTime() > bestDate)
                {
                    best = i;
                    bestDate = parsed.ToUniversalTime();
                }
            }
            return best;
        }

        public static bool TryLoad(int slot, out string message)
        {
            if (TerminalBlocksSave(LevelOf(SceneManager.GetActiveScene().path)))
            {
                message = "請先離開工廠電網終端，再讀取存檔。";
                return false;
            }
            if (!TryReadLoadable(slot, out var record, out message)) return false;
            return StartLoad(record, false, out message);
        }

        internal static bool TryReadLoadable(int slot, out SDGProgressRecordV1 record, out string message)
        {
            if (!TryReadSlot(slot, out record))
            {
                message = "這個欄位沒有有效存檔。";
                return false;
            }
            if (record.levelNumber <= 3 &&
                !SDGSceneWorldSaveV5.Valid(record.sceneStateV5, record.levelNumber))
            {
                message = "此舊存檔沒有第 " + record.levelNumber + " 關完整場景狀態，拒絕假恢復。請使用新版重新建立存檔。";
                return false;
            }
            if (record.levelNumber == 4 &&
                (record.level04World == null || record.level04World.battle == null ||
                 record.level04World.inventory == null))
            {
                message = "舊存檔沒有 Boss 戰鬥位置／AI／武器快照，不能完整恢復。請先備份舊欄，再用 R4 建立新存檔。";
                if (!SDGLoadGameR1.SwitchOpen)
                    Debug.LogWarning("[SDG FullScene R4] LEGACY SLOT REJECTED: slot=" + slot);
                return false;
            }
            if (!Application.CanStreamedLevelBeLoaded(record.scenePath))
            {
                message = "存檔關卡未加入 Build Settings：" + record.scenePath;
                return false;
            }
            message = "";
            return true;
        }

        private static void ApplyLoadedSummary(SDGProgressRecordV1 record)
        {
            PlayerPrefs.SetString("SDG_FE_PlayerName", record.playerName ?? "回收探險者");
            if (!string.IsNullOrEmpty(record.avatarKey))
                PlayerPrefs.SetString("SDG_FE_SelectedAvatar", record.avatarKey);
            PlayerPrefs.SetInt("SDG_FE_Experience", Mathf.Max(0, record.experience));
            PlayerPrefs.SetInt("SDG_FE_ExperienceMax", Mathf.Max(1, record.experienceMax));
            PlayerPrefs.SetInt("SDG_FE_PlayerHealth", Mathf.Clamp(record.health, 0, Mathf.Max(1, record.maxHealth)));
            PlayerPrefs.SetInt("SDG_FE_PlayerHealthMax", Mathf.Max(1, record.maxHealth));
            instance.completedMask = record.completedMask & 15;
            // Loading the slot restores its recorded summary, not the later in-memory value.
            instance.playSeconds = Mathf.Max(0, record.totalPlaySeconds);
            instance.PersistSummary();
            UpdateFrontEndBridge(record);
        }

        private static bool StartLoad(SDGProgressRecordV1 record, bool isSwitch, out string message)
        {
            if (instance == null) { message = "存檔服務尚未啟動。"; return false; }
            if (restoreHealthPending || instance.switchFailed || instance.departing || instance.switching) { message = "目前無法讀取。"; return false; }
            int slot = record.slot;
            try
            {
                instance.switching = isSwitch;
                pendingRestore = record;
                restoreHealthPending = true;
                Debug.Log("[SDG Progress R2] LOADING slot=" + slot + " level=" + record.levelNumber
                    + " HP=" + record.health + "/" + record.maxHealth
                    + " position=" + record.position + " scene=" + record.scenePath);
                Time.timeScale = 0f; // Awake/Start still run; gameplay timers and physics are suspended.
                SceneManager.LoadScene(record.scenePath, LoadSceneMode.Single);
                message = "正在讀取第 " + record.levelNumber + " 關。";
                return true;
            }
            catch (Exception ex)
            {
                pendingRestore = null;
                restoreHealthPending = false;
                instance.switching = false;
                Time.timeScale = isSwitch ? 0f : 1f;
                message = isSwitch ? "讀取失敗，請稍後再試。" : "讀取失敗：" + ex.Message;
                Debug.LogError("[SDG Progress] " + ex);
                return false;
            }
        }

        public static void SaveFromPauseMenu()
        {
            SDGSaveSlotsOverlayV5.OpenSave();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus) FlushSummary();
        }
        private void OnApplicationPause(bool paused)
        {
            if (paused) FlushSummary();
        }
        private void OnApplicationQuit() => FlushSummary();

        private void FlushSummary()
        {
            if (!departing && !switching && !switchFailed && !restoreHealthPending)
                PersistSummary();
        }

        private void PersistSummary()
        {
            PlayerPrefs.SetInt(SecondsPref, CurrentPlaySeconds);
            PlayerPrefs.SetInt(CompletedPref, completedMask & 15);
            PlayerPrefs.Save();
            SDGSaveProfilesV2.CaptureActive(CurrentPlaySeconds, completedMask);
        }

        private static void UpdateFrontEndBridge(SDGProgressRecordV1 record)
        {
            string scene = record.scenePath;
            if (scene.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                scene = scene.Substring(0, scene.Length - 6);
            PlayerPrefs.SetString("SDG_FE_LastSaveScene", scene);
            PlayerPrefs.SetString("SDG_FE_LastSaveTitle", "第 " + record.levelNumber + " 關");
            PlayerPrefs.SetFloat("SDG_FE_LastSaveProgress01", CountBits(record.completedMask) / 4f);
            PlayerPrefs.SetInt("SDG_FE_LastSaveSeconds", record.totalPlaySeconds);
            PlayerPrefs.Save();
        }

        private static int CountBits(int mask)
        {
            int count = 0;
            for (int i = 0; i < 4; i++) if ((mask & (1 << i)) != 0) count++;
            return count;
        }

        private static int LevelOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return 0;
            path = path.Replace('\\', '/');
            for (int i = 1; i <= 4; i++)
                if (path.IndexOf("/_Modules_/02_Levels/Level0" + i + "/", StringComparison.OrdinalIgnoreCase) >= 0)
                    return i;
            return 0;
        }

        private static int LevelFromModule(string id)
        {
            switch (id)
            {
                case "level01": return 1;
                case "level02": return 2;
                case "c3_treasure_puzzle": return 3;
                case "level04": return 4;
                default: return 0;
            }
        }

        private static string SlotPath(int slot)
        {
            return SDGSaveProfilesV2.SlotPath(slot);
        }

        private static SDGProgressRecordV1 CommitStaged(string stage, string path, SDGProgressRecordV1 record,
            SlotIdentity expected, string hash)
        {
            if (Fingerprint(File.ReadAllBytes(stage)) != hash)
                throw new IOException("驗證後暫存內容已變更。");
            bool existed = expected != null ? !expected.Missing : File.Exists(path);
            string backup = path + ".bak";
            // Only promote the exact validated file. Never delete an existing slot as a fallback.
            if (existed) File.Replace(stage, path, backup);
            else File.Move(stage, path);
            try
            {
                if (TryReadSlot(record.slot, out var committed) && committed.savedUtc == record.savedUtc &&
                    committed.fileHash == hash) return committed;
                throw new IOException("存檔寫入後驗證失敗。");
            }
            catch
            {
                // Do not roll back over a different writer's file.
                if (File.Exists(path) && Fingerprint(File.ReadAllBytes(path)) == hash)
                {
                    if (existed) File.Replace(backup, path, null);
                    else File.Move(path, stage);
                }
                throw;
            }
        }

        private static T FindSceneComponent<T>(string scenePath) where T : Component
        {
            foreach (T candidate in FindObjectsOfType<T>(true))
                if (candidate != null && candidate.gameObject.scene.path == scenePath) return candidate;
            return null;
        }

        private static bool IsValidLevel04World(SDGProgressLevel04WorldV1 value)
        {
            if (value == null || value.schema != 1 || value.bossMaxHealth < 1 ||
                value.bossHealth < 0 || value.bossHealth > value.bossMaxHealth ||
                value.bossDead != (value.bossHealth == 0) ||
                value.completedQuestions < 0 || value.completedQuestions > 5 ||
                value.successfullyRecycledMask < 0 || value.successfullyRecycledMask > 31 ||
                value.carriedItemType < -1 || value.carriedItemType > 4 ||
                value.items == null || value.items.Count != 5) return false;
            int found = 0;
            foreach (var item in value.items)
            {
                if (item == null || item.itemType < 0 || item.itemType > 4) return false;
                int bit = 1 << item.itemType;
                if ((found & bit) != 0) return false;
                found |= bit;
            }
            if (found != 31 || (value.carriedItemType >= 0 &&
                (value.successfullyRecycledMask & (1 << value.carriedItemType)) != 0)) return false;
            int successCount = 0;
            for (int i = 0; i < 5; i++) if ((value.successfullyRecycledMask & (1 << i)) != 0) successCount++;
            return successCount <= value.completedQuestions &&
                (!value.bossDead ? (value.completedQuestions == 0 && value.successfullyRecycledMask == 0 && value.carriedItemType == -1) : true);
        }

        private static SDGProgressLevel04WorldV1 CaptureLevel04World(string scenePath, Component player)
        {
            var boss = FindSceneComponent<BossHealth>(scenePath);
            var house = FindSceneComponent<RecycleHouse>(scenePath);
            var recycler = Level04RecycleController.Instance;
            if (!boss || !house || recycler == null || recycler.gameObject.scene.path != scenePath)
                throw new InvalidOperationException("Level04 state not initialized. Refusing a partial world save.");
            var saved = new SDGProgressLevel04WorldV1
            {
                bossHealth = boss.CurrentHealth,
                bossMaxHealth = boss.maxHealth,
                bossDead = boss.IsDead,
                recyclePartsVisible = boss.recycleParts && boss.recycleParts.activeSelf,
                completedQuestions = house.CompletedQuestions,
                successfullyRecycledMask = house.CorrectlyRecycledMask,
                feedback = house.Feedback,
                carriedItemType = recycler.Carried ? (int)recycler.Carried.itemType : -1,
                battle = boss.bossAI ? boss.bossAI.CaptureBattleState() : null,
                inventory = CaptureLevel04Inventory(),
                worldPlasmaCollected = Level04PlasmaPickup.WorldPickupCollected,
                droppedPlasma = Level04PlasmaPickup.HasDroppedWeapon,
                droppedPlasmaPosition = Level04PlasmaPickup.DroppedPosition,
                droppedPlasmaRotation = Level04PlasmaPickup.DroppedRotation
            };
            var motor = player as SharedFirstPersonController;
            if (!motor || saved.battle == null || saved.inventory == null)
                throw new InvalidOperationException("Level04 combat, player or inventory unavailable: save refused.");
            saved.viewPitch = motor.SnapshotViewPitch;
            saved.viewYaw = motor.SnapshotViewYaw;
            saved.thirdPerson = PlayerViewPreference.Mode == PlayerViewMode.ThirdPerson;
            if (saved.droppedPlasma && saved.inventory.items.Exists(x => x.id == Level04PlasmaPickup.WeaponId))
                throw new InvalidOperationException("Dropped plasma cannot also be in inventory.");
            for (int i = 0; i < 5; i++)
            {
                var item = recycler.FindItemByType(i);
                bool consumed = (saved.successfullyRecycledMask & (1 << i)) != 0;
                if (!item && !consumed)
                    throw new InvalidOperationException("Unconsumed Level04 item " + i + " missing. Save refused.");
                saved.items.Add(new SDGProgressLevel04ItemV1
                {
                    itemType = i,
                    activeSelf = !consumed && item && item.gameObject.activeSelf,
                    position = item ? item.transform.position : Vector3.zero,
                    rotation = item ? item.transform.rotation : Quaternion.identity
                });
            }
            if (!IsValidLevel04World(saved))
                throw new InvalidDataException("Level04 Boss/recycle state is inconsistent. Save refused.");
            return saved;
        }

        private static void RestoreLevel04World(string scenePath, SDGProgressLevel04WorldV1 state)
        {
            if (!IsValidLevel04World(state))
                throw new InvalidDataException("Level04 world state in slot is invalid.");
            var boss = FindSceneComponent<BossHealth>(scenePath);
            var house = FindSceneComponent<RecycleHouse>(scenePath);
            var recycler = Level04RecycleController.Instance;
            if (!boss || !house || recycler == null || recycler.gameObject.scene.path != scenePath)
                throw new InvalidOperationException("Level04 module is not ready for world restore.");
            if (boss.maxHealth != state.bossMaxHealth)
                throw new InvalidDataException("Level04 Boss maximum health changed since the slot was saved.");
            if (state.battle == null || boss.bossAI == null)
                throw new InvalidOperationException("R4 combat snapshot or Boss AI missing.");
            boss.RestoreFromSave(state.bossHealth, state.bossDead, state.recyclePartsVisible);
            boss.bossAI.RestoreBattleState(state.battle, state.bossDead);
            house.RestoreFromSave(state.completedQuestions, state.successfullyRecycledMask, state.feedback);
            recycler.RestoreItemsFromSave(state.items, state.successfullyRecycledMask, state.carriedItemType);
            Level04PlasmaPickup.RestorePickupFromSave(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),
                state.worldPlasmaCollected, state.droppedPlasma,
                state.droppedPlasmaPosition, state.droppedPlasmaRotation);
            // Last: only now allow Level04ModuleAdapter to update its task list
            // (and, for 5/5, show the normal completion screen).
            restoreHealthPending = false;
            house.NotifyRestored();
        }

        private static SDGProgressLevel04InventoryV2 CaptureLevel04Inventory()
        {
            EcoAdventureRuntime bag = EcoAdventureRuntime.Instance;
            if (!bag || bag.quickSlots == null || bag.quickSlots.Length != 5)
                throw new InvalidOperationException("Persistent inventory not ready. Save refused.");
            var state = new SDGProgressLevel04InventoryV2
            {
                selectedSlot = bag.selectedSlot,
                ammoInMagazine = bag.ammoInMagazine,
                reserveAmmo = bag.reserveAmmo,
                factoryPowered = bag.factoryPowered,
                weaponCrafted = bag.weaponCrafted,
                quickSlots = (string[])bag.quickSlots.Clone()
            };
            foreach (var entry in bag.inventory)
            {
                if (entry == null || string.IsNullOrEmpty(entry.id) || entry.quantity <= 0)
                    throw new InvalidOperationException("Invalid inventory item. Save refused.");
                state.items.Add(new SDGProgressInventoryItemV2
                { id = entry.id, name = entry.name, quantity = entry.quantity });
            }
            return state;
        }

        private static bool ValidInventory(SDGProgressLevel04InventoryV2 state)
        {
            if (state == null || state.schema != 2 || state.items == null ||
                state.quickSlots == null || state.quickSlots.Length != 5 ||
                state.selectedSlot < 0 || state.selectedSlot >= 5 ||
                state.ammoInMagazine < 0 || state.ammoInMagazine > 24 ||
                state.reserveAmmo < 0 || state.reserveAmmo > 120)
                return false;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in state.items)
                if (item == null || string.IsNullOrEmpty(item.id) || item.quantity < 1 ||
                    item.quantity > 100000 || !ids.Add(item.id))
                    return false;
            var slotIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in state.quickSlots)
                if (!string.IsNullOrEmpty(id) && (!ids.Contains(id) || !slotIds.Add(id)))
                    return false;
            return true;
        }

        private static void RestoreLevel04Inventory(SDGProgressLevel04InventoryV2 state)
        {
            if (!ValidInventory(state)) throw new InvalidDataException("Invalid inventory snapshot.");
            EcoAdventureRuntime bag = EcoAdventureRuntime.Instance;
            if (!bag || bag.quickSlots == null || bag.quickSlots.Length != 5)
                throw new InvalidOperationException("Persistent inventory unavailable for restoration.");
            // This list is the live owner of inventory quantities; reconstruct it
            // atomically from validated slot data instead of calling AddItem (which
            // could auto-equip or refuse world-unique items).
            bag.inventory.Clear();
            foreach (var item in state.items)
                bag.inventory.Add(new EcoAdventureRuntime.InventoryItem
                { id = item.id, name = item.name, quantity = item.quantity });
            Array.Copy(state.quickSlots, bag.quickSlots, 5);
            bag.selectedSlot = state.selectedSlot;
            bag.ammoInMagazine = state.ammoInMagazine;
            bag.reserveAmmo = state.reserveAmmo;
            bag.factoryPowered = state.factoryPowered;
            bag.weaponCrafted = state.weaponCrafted;
            bag.RepairQuickSlots();
            bag.RefreshInventoryPresentation();
            Debug.Log("[SDG FullScene R4] INVENTORY RESTORED items=" + state.items.Count
                + " slot=" + state.selectedSlot + " ammo=" + state.ammoInMagazine
                + "/" + state.reserveAmmo);
        }

        private static void RestoreLevel04View(Component player, SDGProgressLevel04WorldV1 state, Quaternion playerRotation)
        {
            var motor = player as SharedFirstPersonController;
            if (!motor) throw new InvalidOperationException("Player view controller missing.");
            PlayerViewPreference.Mode = state.thirdPerson ? PlayerViewMode.ThirdPerson : PlayerViewMode.FirstPerson;
            var rig = motor.GetComponent<PlayerPerspectiveRig>();
            if (rig) rig.ApplyMode();
            motor.RestoreViewFromSave(state.viewPitch, state.viewYaw);
            motor.transform.rotation = playerRotation;
            Debug.Log("[SDG FullScene R4] VIEW RESTORED pitch=" + state.viewPitch
                + " yaw=" + state.viewYaw);
        }

        private static bool TryCapturePlayerHealth(Component player, ref int current, ref int maximum)
        {
            // Read the live player health, rather than a possibly delayed HUD/PlayerPrefs mirror.
            foreach (Component component in player.GetComponents<Component>())
            {
                if (component == null) continue;
                Type type = component.GetType();
                PropertyInfo hp = type.GetProperty("CurrentHealth", BindingFlags.Public | BindingFlags.Instance);
                PropertyInfo max = type.GetProperty("MaxHealth", BindingFlags.Public | BindingFlags.Instance);
                if (hp == null || max == null || !hp.CanRead || !max.CanRead) continue;
                try
                {
                    int valueMax = Mathf.Max(1, Convert.ToInt32(max.GetValue(component, null)));
                    int valueCurrent = Mathf.Clamp(Convert.ToInt32(hp.GetValue(component, null)), 0, valueMax);
                    maximum = valueMax;
                    current = valueCurrent;
                    return true;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[SDG Progress] Live HP capture failed: " + ex.Message);
                }
            }
            return false;
        }

        private static bool TryRestorePlayerHealth(Component player, int savedHealth)
        {
            foreach (Component component in player.GetComponents<Component>())
            {
                if (component == null) continue;
                Type type = component.GetType();
                MethodInfo method = type.GetMethod("RestoreFromSave", BindingFlags.Public | BindingFlags.Instance,
                    null, new Type[] { typeof(int) }, null);
                PropertyInfo hp = type.GetProperty("CurrentHealth", BindingFlags.Public | BindingFlags.Instance);
                PropertyInfo max = type.GetProperty("MaxHealth", BindingFlags.Public | BindingFlags.Instance);
                if (method == null || hp == null || max == null || !hp.CanRead || !max.CanRead) continue;
                try
                {
                    method.Invoke(component, new object[] { savedHealth });
                    int actualMax = Mathf.Max(1, Convert.ToInt32(max.GetValue(component, null)));
                    int actualHP = Mathf.Clamp(Convert.ToInt32(hp.GetValue(component, null)), 0, actualMax);
                    SDGFrontEndPlayerVitals.ReportHealth(actualHP, actualMax);
                    return true;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[SDG Progress] Player HP restoration failed: " + ex.Message);
                }
            }
            return false;
        }

        private static Component FindLocalPlayer(string scenePath)
        {
            var behaviours = FindObjectsOfType<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                var candidate = behaviours[i];
                if (candidate != null && candidate.gameObject.scene.path == scenePath &&
                    (candidate.GetType().Name == "SharedFirstPersonController" ||
                     candidate.GetType().Name == "C3FirstPersonController"))
                    return candidate;
            }
            return null;
        }

        private static bool TryTeleport(Component player, Vector3 position, Quaternion rotation)
        {
            try
            {
                var method = player.GetType().GetMethod("Teleport", BindingFlags.Instance | BindingFlags.Public,
                    null, new[] { typeof(Vector3), typeof(Quaternion) }, null);
                if (method != null)
                    method.Invoke(player, new object[] { position, rotation });
                else
                {
                    CharacterController controller = player.GetComponent<CharacterController>();
                    if (controller != null) controller.enabled = false;
                    player.transform.SetPositionAndRotation(position, rotation);
                    if (controller != null) controller.enabled = true;
                }
                return true;
            }
            catch (Exception ex) { Debug.LogWarning("[SDG Progress] Teleport: " + ex.Message); return false; }
        }

        private static List<SDGProgressDoorV1> CaptureDoors(string scenePath)
        {
            var saved = new List<SDGProgressDoorV1>();
            foreach (var behaviour in FindObjectsOfType<MonoBehaviour>())
            {
                if (behaviour == null || behaviour.gameObject.scene.path != scenePath ||
                    behaviour.GetType().Name != "SDGVerticalShutterDoor") continue;
                PropertyInfo p = behaviour.GetType().GetProperty("IsOpen", BindingFlags.Instance | BindingFlags.Public);
                if (p == null || p.PropertyType != typeof(bool)) continue;
                try
                {
                    saved.Add(new SDGProgressDoorV1
                    {
                        hierarchyPath = HierarchyPath(behaviour.transform),
                        isOpen = (bool)p.GetValue(behaviour, null)
                    });
                }
                catch (Exception ex) { Debug.LogWarning("[SDG Progress] Door capture: " + ex.Message); }
            }
            return saved;
        }

        private static void RestoreDoors(SDGProgressRecordV1 record, string scenePath)
        {
            if (record.doors == null || record.doors.Count == 0) return;
            foreach (var behaviour in FindObjectsOfType<MonoBehaviour>())
            {
                if (behaviour == null || behaviour.gameObject.scene.path != scenePath ||
                    behaviour.GetType().Name != "SDGVerticalShutterDoor") continue;
                string path = HierarchyPath(behaviour.transform);
                for (int i = 0; i < record.doors.Count; i++)
                {
                    SDGProgressDoorV1 state = record.doors[i];
                    if (state == null || state.hierarchyPath != path) continue;
                    try
                    {
                        MethodInfo m = behaviour.GetType().GetMethod("SetInstantOpen", BindingFlags.Instance | BindingFlags.Public,
                            null, new[] { typeof(bool) }, null);
                        if (m != null) m.Invoke(behaviour, new object[] { state.isOpen });
                    }
                    catch (Exception ex) { Debug.LogWarning("[SDG Progress] Door restore: " + ex.Message); }
                    break;
                }
            }
        }

        private static string HierarchyPath(Transform t)
        {
            string path = t.name + "[" + t.GetSiblingIndex() + "]";
            while (t.parent != null)
            {
                t = t.parent;
                path = t.name + "[" + t.GetSiblingIndex() + "]/" + path;
            }
            return path;
        }
    }

    // R5.1: world save bridge kept in this compilation unit to avoid missing-type CS0246.

    // Opt-in, narrowly scoped state bridge.  This is NOT a generic Unity object serializer.
    // The supported field list is deliberately explicit: engine references and event handlers
    // cannot safely be round-tripped through JsonUtility.
    [Serializable]
    public sealed class SDGWorldFieldV5
    {
        public string name;
        public string kind;
        public string value;
    }
    [Serializable]
    public sealed class SDGWorldComponentV5
    {
        public string path;
        public string type;
        public int ordinal;
        public List<SDGWorldFieldV5> values = new List<SDGWorldFieldV5>();
    }
    [Serializable]
    public sealed class SDGWorldObjectV5
    {
        public string path;
        public bool active;
        public Vector3 position;
        public Quaternion rotation;
        public bool body;
        public Vector3 velocity;
        public Vector3 angularVelocity;
        public bool isKinematic;
        public bool useGravity;
    }
    [Serializable]
    public sealed class SDGWorldLevel02HeldBoxV5
    {
        // Same ordinal-safe transform key as the V5 Rigidbody snapshot.
        public string path;
        public bool previousKinematic;
        public bool previousGravity;
        public bool previousDetectCollisions;
        public int previousInterpolation;
        public int previousCollisionMode;
        public bool[] previousPlayerIgnores;
    }

    [Serializable]
    public sealed class SDGSceneWorldV5
    {
        public int schema = 5;
        public int level;
        public List<SDGWorldComponentV5> components = new List<SDGWorldComponentV5>();
        public List<SDGWorldObjectV5> objects = new List<SDGWorldObjectV5>();
        public SDGProgressLevel04InventoryV2 inventory;
        public List<string> removedAuthoredObjects = new List<string>();
        // Optional: older V5 slots omit this field and remain loadable.
        public SDGWorldLevel02HeldBoxV5 level02HeldBox;
        // Optional R1 safe-completed level-3 production snapshot and its receipt ledger.
        public C3TreasurePuzzle.SDGC3ProductionCheckpointR1 level03Production;
        public SDGC3ReceiptLedgerR1 level03Ledger;
    }

    public static class SDGSceneWorldSaveV5
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static string authoredScene;
        private static HashSet<string> authoredObjects = new HashSet<string>(StringComparer.Ordinal);
        public static void NoteSceneLoaded(Scene scene)
        {
            authoredScene = scene.path;
            authoredObjects.Clear();
            if (!scene.IsValid() || !scene.isLoaded) return;
            foreach (MonoBehaviour c in AllBehaviours(scene))
                if (c && PhysicalTypes.Contains(Name(c))) authoredObjects.Add(Key(c.transform));
        }
        private static readonly Dictionary<string, string[]> Fields = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "TreasureDetector", new[] { "currentIndex", "isAnimating" } },
            { "DoorInteraction", new[] { "isOpenTriggered", "<IsOpen>k__BackingField", "<IsBusy>k__BackingField" } },
            { "SlidingStarGate", new[] { "state", "progress", "approachSide" } },
            { "StarGoalPlate", new[] { "complete", "settledFor", "<TotalStars>k__BackingField", "<PlacedStars>k__BackingField" } },
            { "C3FirstPersonController", new[] { "lookPitch", "verticalSpeed", "isCrouching", "isProne" } },
            { "C3CollectiblePart", new[] { "collected", "dropped" } },
            { "EcoEnergyPickup", new[] { "collected" } },
            { "C3TreasureProgress", new[] { "collected", "<PartsSubmitted>k__BackingField", "<LastFeedback>k__BackingField" } },
            { "C3PuzzleState", new[] { "<PuzzleSolved>k__BackingField", "<SubmissionCount>k__BackingField" } },
            { "C3DeviceState", new[] { "<FactoryState>k__BackingField", "startupElapsed", "<CompletionSeconds>k__BackingField" } },
            { "SDGLevel03StoryV2Controller", new[] { "quest", "screen", "gridComplete", "assemblyAuthorized", "assemblyStage",
                "tracing", "segmentProgress", "runningNotified", "waitingForScreen", "completedTargets", "rangePlaced",
                "targetCompleted", "targetHomes", "targetDirections", "calibrationRound", "calibrationMisses", "traceStepIndex" } },
            { "SDGLevel03R5SortingEnergyGame", new[] { "phase", "timeRemaining", "processed", "correct", "wrong",
                "combo", "bestCombo", "power", "loadSelected", "shuffledItems", "finishedCallback" } }
        };
        private static readonly HashSet<string> PhysicalTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "C3CollectiblePart", "EcoLootPickup", "EcoEnergyPickup", "Level04PlasmaPickup",
            "WeaponPickup", "RecycleItem"
        };
        private static List<MonoBehaviour> AllBehaviours(Scene scene)
        {
            var result = new List<MonoBehaviour>();
            foreach (var root in scene.GetRootGameObjects())
                result.AddRange(root.GetComponentsInChildren<MonoBehaviour>(true));
            return result;
        }
        private static List<Transform> AllTransforms(Scene scene)
        {
            var result = new List<Transform>();
            foreach (var root in scene.GetRootGameObjects())
                result.AddRange(root.GetComponentsInChildren<Transform>(true));
            return result;
        }
        private static string Key(Transform obj)
        {
            var part = obj.GetComponent<C3TreasurePuzzle.C3CollectiblePart>();
            if (part && !string.IsNullOrEmpty(part.PartId)) return "@C3Part:" + part.PartId;
            // Same-name ordinal rather than absolute sibling index: destroying an unrelated
            // pickup cannot change the keys of all later scene objects.
            string path = Segment(obj);
            while (obj.parent != null)
            { obj = obj.parent; path = Segment(obj) + "/" + path; }
            return path;
        }
        private static string Segment(Transform obj)
        {
            int ordinal = 0;
            if (obj.parent != null)
            {
                for (int i = 0; i < obj.GetSiblingIndex(); i++)
                    if (obj.parent.GetChild(i).name == obj.name) ordinal++;
            }
            else
            {
                foreach (GameObject root in obj.gameObject.scene.GetRootGameObjects())
                {
                    if (root.transform == obj) break;
                    if (root.name == obj.name) ordinal++;
                }
            }
            return obj.name + "[" + ordinal + "]";
        }
        private static string Name(MonoBehaviour c) { return c.GetType().Name; }
        private static string PrimitiveKind(Type t)
        {
            if (t == typeof(bool)) return "bool";
            if (t == typeof(int)) return "int";
            if (t == typeof(float)) return "float";
            if (t == typeof(string)) return "string";
            if (t == typeof(bool[])) return "bool[]";
            if (t == typeof(int[])) return "int[]";
            if (t == typeof(Vector3[])) return "vector3[]";
            if (t == typeof(HashSet<string>)) return "string-set";
            if (t.IsEnum) return "enum";
            return null;
        }
        private static string Encode(object value, string kind)
        {
            if (value == null) return "";
            if (kind == "bool[]")
            {
                var array = (bool[])value;
                var parts = new string[array.Length];
                for (int i = 0; i < parts.Length; i++) parts[i] = array[i] ? "1" : "0";
                return string.Join(",", parts);
            }
            if (kind == "int[]") return string.Join(",", (int[])value);
            if (kind == "vector3[]")
            {
                var vectors = (Vector3[])value;
                var parts = new string[vectors.Length];
                for (int i = 0; i < parts.Length; i++)
                    parts[i] = vectors[i].x.ToString("R", CultureInfo.InvariantCulture) + "," +
                        vectors[i].y.ToString("R", CultureInfo.InvariantCulture) + "," +
                        vectors[i].z.ToString("R", CultureInfo.InvariantCulture);
                return string.Join("|", parts);
            }
            if (kind == "string-set")
            {
                var values = new List<string>((HashSet<string>)value);
                values.Sort(StringComparer.Ordinal);
                return string.Join("|", values);
            }
            if (kind == "bool") return (bool)value ? "1" : "0";
            if (kind == "enum") return Convert.ToInt32(value).ToString(CultureInfo.InvariantCulture);
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }
        private static object Decode(string value, string kind, Type type)
        {
            switch (kind)
            {
                case "bool": return value == "1";
                case "int": return int.Parse(value, CultureInfo.InvariantCulture);
                case "float": return float.Parse(value, CultureInfo.InvariantCulture);
                case "string": return value ?? "";
                case "enum": return Enum.ToObject(type, int.Parse(value, CultureInfo.InvariantCulture));
                case "bool[]":
                    if (string.IsNullOrEmpty(value)) return new bool[0];
                    var b = value.Split(','); var result = new bool[b.Length];
                    for (int i = 0; i < result.Length; i++) result[i] = b[i] == "1";
                    return result;
                case "int[]":
                    if (string.IsNullOrEmpty(value)) return new int[0];
                    var parts = value.Split(','); var ints = new int[parts.Length];
                    for (int i = 0; i < ints.Length; i++) ints[i] = int.Parse(parts[i], CultureInfo.InvariantCulture);
                    return ints;
                case "vector3[]":
                    if (string.IsNullOrEmpty(value)) return new Vector3[0];
                    var entries = value.Split('|'); var vectors = new Vector3[entries.Length];
                    for (int i = 0; i < entries.Length; i++)
                    {
                        var coordinates = entries[i].Split(',');
                        if (coordinates.Length != 3) throw new FormatException("Invalid saved vector.");
                        vectors[i] = new Vector3(
                            float.Parse(coordinates[0], CultureInfo.InvariantCulture),
                            float.Parse(coordinates[1], CultureInfo.InvariantCulture),
                            float.Parse(coordinates[2], CultureInfo.InvariantCulture));
                    }
                    return vectors;
                case "string-set": return new HashSet<string>(string.IsNullOrEmpty(value)
                    ? new string[0] : value.Split('|'), StringComparer.Ordinal);
                default: throw new InvalidOperationException("Unsupported field kind: " + kind);
            }
        }
        private static int Ordinal(MonoBehaviour behaviour)
        {
            int index = 0;
            foreach (var component in behaviour.GetComponents<MonoBehaviour>())
                if (component && component.GetType() == behaviour.GetType())
                { if (component == behaviour) return index; index++; }
            return -1;
        }
        private static void RequireStable(Scene scene, int level, List<MonoBehaviour> behaviours)
        {
            var present = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in behaviours)
            {
                if (!c || c.gameObject.scene != scene) continue;
                string name = Name(c);
                present.Add(name);
                if (level == 1 && name == "TreasureDetector" && ReadBool(c, "isAnimating"))
                    throw new InvalidOperationException("第一關挖掘動畫進行中，請等待物品完成回收後再存檔。此動畫尚不支援逐影格還原。");
                if (level == 1 && name == "DoorInteraction" && ReadBool(c, "<IsBusy>k__BackingField"))
                    throw new InvalidOperationException("第一關開門動畫進行中，請等待動畫完成後再存檔。");
                if (level == 2 && name == "Level02BoxCarryController")
                {
                    var carrier = c as Level02BoxCarryController;
                    if (carrier == null || (carrier.HeldBox != null &&
                        carrier.HeldBox.gameObject.scene != scene))
                        throw new InvalidOperationException("第二關箱子控制器或場景不一致；拒絕建立不完整存檔。");
                }
                if (level == 3 && name == "SDGLevel03StoryV2Controller")
                {
                    FieldInfo screen = c.GetType().GetField("screen", Flags);
                    if (screen != null && Convert.ToInt32(screen.GetValue(c)) != 0)
                        throw new InvalidOperationException("第三關小遊戲畫面仍開啟，這個畫面尚無安全的逐步還原器；請先完成或關閉該操作再存檔。");
                    FieldInfo quest = c.GetType().GetField("quest", Flags);
                    int stage = quest == null ? -1 : Convert.ToInt32(quest.GetValue(c));
                    if (stage >= 1 && stage <= 3)
                        throw new InvalidOperationException("第三關電網互動進度尚無完整還原器；請完成該電網階段後再存檔。");
                }
                if (level == 3 && name == "C3RecyclingLine")
                {
                    var line = c as C3TreasurePuzzle.C3RecyclingLine;
                    if (!line) throw new InvalidOperationException("第三關產線控制器無效。");
                    line.CaptureCompletedCheckpointR1(); // refuses in-flight and presentation states
                }
            }
            string[] required = level == 1 ? new[] { "TreasureDetector", "DoorInteraction" } :
                level == 2 ? new[] { "StarGoalPlate", "SlidingStarGate" } :
                level == 3 ? new[] { "C3TreasureProgress", "C3PuzzleState", "C3DeviceState", "SDGLevel03StoryV2Controller" } :
                new string[0];
            foreach (string name in required)
                if (!present.Contains(name))
                    throw new InvalidOperationException("缺少本關世界狀態控制器：" + name + "；拒絕建立不完整存檔。");
        }
        private static bool ReadBool(MonoBehaviour c, string field)
        {
            FieldInfo f = c.GetType().GetField(field, Flags);
            return f != null && f.FieldType == typeof(bool) && (bool)f.GetValue(c);
        }
        public static SDGSceneWorldV5 Capture(Scene scene, int level, SDGProgressLevel04InventoryV2 inventory)
        {
            if (!scene.IsValid() || !scene.isLoaded || level < 1 || level > 4)
                throw new InvalidOperationException("World capture invoked for invalid scene.");
            var behaviours = AllBehaviours(scene);
            RequireStable(scene, level, behaviours);
            if (authoredScene != scene.path)
                throw new InvalidOperationException("Scene baseline was not registered: refusing partial save.");
            var state = new SDGSceneWorldV5 { level = level, inventory = inventory };
            if (level == 3)
            {
                C3TreasurePuzzle.C3RecyclingLine line = null;
                foreach (MonoBehaviour b in behaviours)
                    if (b is C3TreasurePuzzle.C3RecyclingLine candidate)
                    {
                        if (line != null) throw new InvalidOperationException("第三關有多個產線控制器，拒絕存檔。");
                        line = candidate;
                    }
                EcoAdventureRuntime runtime = EcoAdventureRuntime.Instance;
                if (!line || !runtime)
                    throw new InvalidOperationException("第三關產線或背包尚未準備完成，拒絕存檔。");
                state.level03Production = line.CaptureCompletedCheckpointR1();
                state.level03Ledger = runtime.CaptureRecyclingLedgerForSaveR1();
                if (!C3TreasurePuzzle.C3RecyclingLine.CoveredByLedgerR1(state.level03Production, state.level03Ledger))
                    throw new InvalidOperationException("第三關加工紀錄與玩家收據不一致，拒絕存檔。");
            }
            if (level == 2)
            {
                foreach (MonoBehaviour item in behaviours)
                {
                    var carrier = item as Level02BoxCarryController;
                    if (!carrier || carrier.HeldBox == null) continue;
                    if (state.level02HeldBox != null)
                        throw new InvalidOperationException("第二關發現多個搬箱控制器，拒絕儲存含糊的持有狀態。");
                    bool[] collisionFlags = carrier.SavePreviousPlayerIgnores;
                    if (collisionFlags == null || collisionFlags.Length == 0 ||
                        carrier.HeldBox.GetComponentsInChildren<Collider>().Length != collisionFlags.Length)
                        throw new InvalidOperationException("第二關持有箱子的碰撞設定不完整，拒絕儲存。");
                    state.level02HeldBox = new SDGWorldLevel02HeldBoxV5
                    {
                        path = Key(carrier.HeldBox.transform),
                        previousKinematic = carrier.SavePreviousKinematic,
                        previousGravity = carrier.SavePreviousGravity,
                        previousDetectCollisions = carrier.SavePreviousDetectCollisions,
                        previousInterpolation = carrier.SavePreviousInterpolation,
                        previousCollisionMode = carrier.SavePreviousCollisionMode,
                        previousPlayerIgnores = collisionFlags
                    };
                }
            }
            var stillPresent = new HashSet<string>(StringComparer.Ordinal);
            foreach (MonoBehaviour c in behaviours)
                if (c && PhysicalTypes.Contains(Name(c))) stillPresent.Add(Key(c.transform));
            foreach (string id in authoredObjects)
                if (!stillPresent.Contains(id)) state.removedAuthoredObjects.Add(id);
            var capturePaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var behaviour in behaviours)
            {
                if (!behaviour || !Fields.TryGetValue(Name(behaviour), out string[] selected)) continue;
                var entry = new SDGWorldComponentV5
                { path = Key(behaviour.transform), type = behaviour.GetType().FullName, ordinal = Ordinal(behaviour) };
                foreach (string name in selected)
                {
                    FieldInfo field = behaviour.GetType().GetField(name, Flags);
                    if (field == null) throw new MissingFieldException(entry.type, name);
                    string kind = PrimitiveKind(field.FieldType);
                    if (kind == null) throw new InvalidOperationException("Unsupported field: " + entry.type + "." + name);
                    entry.values.Add(new SDGWorldFieldV5 { name = name, kind = kind, value = Encode(field.GetValue(behaviour), kind) });
                }
                state.components.Add(entry);
                if (PhysicalTypes.Contains(Name(behaviour))) capturePaths.Add(Key(behaviour.transform));
            }
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (Rigidbody body in root.GetComponentsInChildren<Rigidbody>(true))
                    if (body) capturePaths.Add(Key(body.transform));
                if (level == 1)
                {
                    foreach (TreasureDetector detector in root.GetComponentsInChildren<TreasureDetector>(true))
                        foreach (Transform treasure in detector.targetBottles)
                            if (treasure) capturePaths.Add(Key(treasure));
                }
            }
            var transforms = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (Transform t in AllTransforms(scene))
            {
                string key = Key(t);
                if (capturePaths.Contains(key)) transforms[key] = t;
            }
            if (transforms.Count != capturePaths.Count || transforms.Count > 2048 || state.components.Count > 512)
                throw new InvalidOperationException("Scene identity incomplete or snapshot exceeds safety limits.");
            foreach (var t in transforms)
            {
                Rigidbody b = t.Value.GetComponent<Rigidbody>();
                state.objects.Add(new SDGWorldObjectV5
                {
                    path = t.Key, active = t.Value.gameObject.activeSelf,
                    position = t.Value.position, rotation = t.Value.rotation,
                    body = b != null, velocity = b ? b.velocity : Vector3.zero,
                    angularVelocity = b ? b.angularVelocity : Vector3.zero,
                    isKinematic = b && b.isKinematic, useGravity = b && b.useGravity
                });
            }
            return state;
        }
        // JsonUtility writes null inline records as objects. Compare against the
        // exact round-trip of an absent field, including every flag and array.
        // Never discard actual cargo, production progress, or receipts.
        private static readonly SDGSceneWorldV5 EmptyBlocks =
            JsonUtility.FromJson<SDGSceneWorldV5>(JsonUtility.ToJson(new SDGSceneWorldV5()));

        internal static void NormalizeEmptyBlocks(SDGSceneWorldV5 state)
        {
            if (state == null) return;
            if (state.level02HeldBox != null &&
                JsonUtility.ToJson(state.level02HeldBox) == JsonUtility.ToJson(EmptyBlocks.level02HeldBox))
                state.level02HeldBox = null;
            if (state.level != 1 && state.level != 2) return;
            if (state.level03Production != null &&
                JsonUtility.ToJson(state.level03Production) == JsonUtility.ToJson(EmptyBlocks.level03Production))
                state.level03Production = null;
            if (state.level03Ledger != null &&
                JsonUtility.ToJson(state.level03Ledger) == JsonUtility.ToJson(EmptyBlocks.level03Ledger))
                state.level03Ledger = null;
        }

        // Explicit, read-only diagnostics: never change the validity policy
        // simply because data from a save failed its safety invariants.
        public static string ExplainInvalidR4(SDGSceneWorldV5 state, int level)
        {
            if (state == null) return "world-null";
            if (state.schema != 5) return "world-schema=" + state.schema;
            if (state.level != level) return "world-level=" + state.level + "-expected=" + level;
            if (state.components == null) return "components-null";
            if (state.objects == null) return "objects-null";
            if (state.components.Count > 512) return "components-over-limit";
            if (state.objects.Count > 2048) return "objects-over-limit";
            if (state.removedAuthoredObjects == null) return "removed-authored-list-null";
            if (state.removedAuthoredObjects.Count > 2048) return "removed-authored-over-limit";
            if (state.inventory == null) return "inventory-null";
            if (state.inventory.schema != 2) return "inventory-schema=" + state.inventory.schema;
            if (state.level02HeldBox != null)
            {
                if (level != 2) return "unexpected-level02-held-box-in-level-" + level;
                if (string.IsNullOrEmpty(state.level02HeldBox.path)) return "held-box-path-empty";
                if (state.level02HeldBox.previousPlayerIgnores == null) return "held-box-ignores-null";
                if (state.level02HeldBox.previousPlayerIgnores.Length == 0) return "held-box-ignores-empty";
                if (state.level02HeldBox.previousPlayerIgnores.Length > 64) return "held-box-ignores-over-limit";
            }
            if (state.level03Production != null)
            {
                if (level != 3) return "unexpected-level03-production-in-level-" + level;
                if (!C3TreasurePuzzle.C3RecyclingLine.ValidCompletedCheckpointR1(state.level03Production))
                    return "production-invalid";
                if (!EcoAdventureRuntime.ValidRecyclingLedgerForSaveR1(state.level03Ledger))
                    return "ledger-invalid";
                if (!C3TreasurePuzzle.C3RecyclingLine.CoveredByLedgerR1(state.level03Production, state.level03Ledger))
                    return "production-ledger-coverage-invalid";
            }
            if (state.level03Ledger != null && state.level03Production == null)
                return "ledger-without-production";
            return "world-unknown-constraint";
        }

        public static bool Valid(SDGSceneWorldV5 state, int level)
        {
            return state != null && state.schema == 5 && state.level == level &&
                state.components != null && state.objects != null &&
                state.components.Count <= 512 && state.objects.Count <= 2048 &&
                state.removedAuthoredObjects != null && state.removedAuthoredObjects.Count <= 2048 &&
                state.inventory != null && state.inventory.schema == 2 &&
                (state.level02HeldBox == null || (level == 2 &&
                    !string.IsNullOrEmpty(state.level02HeldBox.path) &&
                    state.level02HeldBox.previousPlayerIgnores != null &&
                    state.level02HeldBox.previousPlayerIgnores.Length > 0 &&
                    state.level02HeldBox.previousPlayerIgnores.Length <= 64)) &&
                (state.level03Production == null || (level == 3 &&
                    C3TreasurePuzzle.C3RecyclingLine.ValidCompletedCheckpointR1(state.level03Production) &&
                    EcoAdventureRuntime.ValidRecyclingLedgerForSaveR1(state.level03Ledger) &&
                    C3TreasurePuzzle.C3RecyclingLine.CoveredByLedgerR1(state.level03Production, state.level03Ledger))) &&
                (state.level03Ledger == null || state.level03Production != null);
        }
        public static void Restore(Scene scene, SDGSceneWorldV5 state)
        {
            if (!Valid(state, state == null ? 0 : state.level)) throw new InvalidOperationException("Invalid world snapshot version.");
            var objects = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (Transform t in AllTransforms(scene)) objects[Key(t)] = t;
            var behaviours = AllBehaviours(scene);
            var behaviourMap = new Dictionary<string, MonoBehaviour>(StringComparer.Ordinal);
            foreach (MonoBehaviour b in behaviours)
            {
                if (!b || !Fields.ContainsKey(Name(b))) continue;
                behaviourMap[Key(b.transform) + "|" + b.GetType().FullName + "|" + Ordinal(b)] = b;
            }
            // Validate level-3 production and ledger BEFORE any field mutation.
            C3TreasurePuzzle.C3RecyclingLine level03Line = null;
            EcoAdventureRuntime level03Runtime = null;
            if (state.level == 3 && state.level03Production != null)
            {
                foreach (MonoBehaviour c in behaviours)
                    if (c is C3TreasurePuzzle.C3RecyclingLine line)
                    {
                        if (level03Line != null) throw new InvalidOperationException("第三關有重複產線控制器。");
                        level03Line = line;
                    }
                level03Runtime = EcoAdventureRuntime.Instance;
                if (!level03Line || !level03Runtime ||
                    !C3TreasurePuzzle.C3RecyclingLine.CoveredByLedgerR1(state.level03Production, state.level03Ledger))
                    throw new InvalidOperationException("第三關產線還原所需的場景或收據資料不完整。");
            }
            // Fail before modifying any state if a required authored object is missing.
            Level02BoxCarryController level02Carrier = null;
            Rigidbody carriedBody = null;
            if (state.level02HeldBox != null)
            {
                Transform heldTransform;
                if (!objects.TryGetValue(state.level02HeldBox.path, out heldTransform) ||
                    !heldTransform || !(carriedBody = heldTransform.GetComponent<Rigidbody>()))
                    throw new InvalidOperationException("第二關存檔的持有箱子不在原場景中。");
                foreach (MonoBehaviour candidate in behaviours)
                {
                    var matching = candidate as Level02BoxCarryController;
                    if (matching == null) continue;
                    if (level02Carrier != null)
                        throw new InvalidOperationException("第二關有多個搬箱控制器，無法確定存檔持有者。");
                    level02Carrier = matching;
                }
                if (!level02Carrier || !level02Carrier.isActiveAndEnabled ||
                    carriedBody.GetComponentsInChildren<Collider>().Length !=
                    state.level02HeldBox.previousPlayerIgnores.Length)
                    throw new InvalidOperationException("第二關搬箱控制器或碰撞器與存檔不相容。");
            }
            foreach (string gone in state.removedAuthoredObjects)
                if (string.IsNullOrEmpty(gone) || !objects.ContainsKey(gone))
                    throw new InvalidOperationException("Authored item removal could not be replayed: " + gone);
            foreach (var o in state.objects)
                if (o == null || string.IsNullOrEmpty(o.path) || !objects.ContainsKey(o.path))
                    throw new InvalidOperationException("World restore object missing: " + (o == null ? "null" : o.path));
            foreach (var c in state.components)
            {
                if (c == null || string.IsNullOrEmpty(c.path) || string.IsNullOrEmpty(c.type) || c.values == null ||
                    !behaviourMap.ContainsKey(c.path + "|" + c.type + "|" + c.ordinal))
                    throw new InvalidOperationException("World restore component missing: " + (c == null ? "null" : c.type));
                MonoBehaviour target = behaviourMap[c.path + "|" + c.type + "|" + c.ordinal];
                if (!Fields.TryGetValue(Name(target), out string[] allowed) || c.values.Count != allowed.Length)
                    throw new InvalidOperationException("World component schema mismatch: " + c.type);
                foreach (var item in c.values)
                {
                    if (item == null || Array.IndexOf(allowed, item.name) < 0) throw new InvalidOperationException("Unknown saved field.");
                    FieldInfo f = target.GetType().GetField(item.name, Flags);
                    if (f == null || PrimitiveKind(f.FieldType) != item.kind) throw new InvalidOperationException("Saved field type mismatch.");
                    Decode(item.value, item.kind, f.FieldType); // validation pass
                }
            }
            foreach (var c in state.components)
            {
                MonoBehaviour target = behaviourMap[c.path + "|" + c.type + "|" + c.ordinal];
                foreach (var item in c.values)
                {
                    FieldInfo f = target.GetType().GetField(item.name, Flags);
                    object decoded = Decode(item.value, item.kind, f.FieldType);
                    if (item.kind == "string-set")
                    {
                        var original = (HashSet<string>)f.GetValue(target);
                        if (original == null) throw new InvalidOperationException("Readonly quest collection unavailable.");
                        original.Clear(); original.UnionWith((HashSet<string>)decoded);
                    }
                    else if (f.IsInitOnly && (item.kind == "int[]" || item.kind == "bool[]" || item.kind == "vector3[]"))
                    {
                        Array original = f.GetValue(target) as Array;
                        Array clone = decoded as Array;
                        if (original == null || clone == null || original.Length != clone.Length)
                            throw new InvalidOperationException("Readonly mission array dimensions changed.");
                        Array.Copy(clone, original, original.Length);
                    }
                    else f.SetValue(target, decoded);
                }
            }
            foreach (MonoBehaviour target in behaviours)
            {
                if (!target || Name(target) != "SDGLevel03StoryV2Controller") continue;
                MethodInfo rebuild = target.GetType().GetMethod("RebuildRangeAfterSaveV5", Flags, null, Type.EmptyTypes, null);
                if (rebuild == null) throw new MissingMethodException(target.GetType().FullName, "RebuildRangeAfterSaveV5");
                rebuild.Invoke(target, null);
            }
            foreach (string gone in state.removedAuthoredObjects)
                objects[gone].gameObject.SetActive(false);
            foreach (var s in state.objects)
            {
                Transform t = objects[s.path];
                Rigidbody b = s.body ? t.GetComponent<Rigidbody>() : null;
                if (s.body && !b)
                {
                    if (t.GetComponent<C3TreasurePuzzle.C3CollectiblePart>() != null)
                        b = t.gameObject.AddComponent<Rigidbody>();
                    else throw new InvalidOperationException("Missing physics component: " + s.path);
                }
                if (b) b.isKinematic = true;
                t.SetPositionAndRotation(s.position, s.rotation);
                if (b)
                {
                    b.isKinematic = s.isKinematic;
                    b.useGravity = s.useGravity;
                    if (!b.isKinematic) { b.velocity = s.velocity; b.angularVelocity = s.angularVelocity; }
                }
                if (t.gameObject.activeSelf != s.active) t.gameObject.SetActive(s.active);
            }
            // Rebuild ignore-collision relationships only AFTER Rigidbody poses have
            // been reconstructed. This avoids loading a kinematic held box with no owner.
            if (state.level02HeldBox != null)
            {
                var held = state.level02HeldBox;
                if (!level02Carrier.RestoreCarryFromWorldSave(carriedBody,
                    held.previousKinematic, held.previousGravity, held.previousDetectCollisions,
                    held.previousInterpolation, held.previousCollisionMode, held.previousPlayerIgnores))
                    throw new InvalidOperationException("第二關持有箱子的物理狀態恢復失敗；已停止遊戲以保護存檔。");
            }
            // Recreate official finished bales without replaying transactions or achievements.
            if (level03Line != null)
            {
                level03Runtime.RestoreRecyclingLedgerFromSaveR1(state.level03Ledger);
                level03Line.RestoreCompletedCheckpointR1(state.level03Production);
            }
            // Refresh only proven non-mutating display / visuals routines after field reconstruction.
            foreach (MonoBehaviour target in behaviours)
            {
                if (!target) continue;
                string name = Name(target);
                string method = name == "TreasureDetector" ? "UpdateDistanceUI" :
                    name == "SlidingStarGate" ? "MoveLeaves" :
                    name == "SDGLevel03StoryV2Controller" ? "RefreshTask" : null;
                if (method == null) continue;
                MethodInfo refresh = target.GetType().GetMethod(method, Flags, null, Type.EmptyTypes, null);
                if (refresh != null) refresh.Invoke(target, null);
            }
        }
    }
}
