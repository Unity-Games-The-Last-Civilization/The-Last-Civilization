#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using C3TreasurePuzzle;
using SDGAdventure.C3;
using SDGAdventure.FrontEnd;
using SDGAdventure.Level04;
using SDGAdventure.ModuleSystem;
using SDGAdventure.Shared;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SDGAdventure.DeveloperDebug
{
    public sealed class MainlineShortcut : MonoBehaviour
    {
        public const string Company = "TLC Developer Debug";
        public const string Marker = "DeveloperDebug.session";
        private bool running;
        private Scene scene;
        private int loadedFrame;

        private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
        private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        private void OnSceneLoaded(Scene loaded, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) loadedFrame = Time.frameCount;
        }

        public static bool IsIsolated()
        {
            if (Application.companyName != Company || !Guid.TryParseExact(Application.productName, "N", out _))
                return false;
            var project = Directory.GetParent(Application.dataPath);
            var data = new DirectoryInfo(Application.persistentDataPath);
            if (project == null || project.Name != Application.productName ||
                data.Name != Application.productName || data.Parent?.Name != Company)
                return false;
            var marker = Path.Combine(project.FullName, Marker);
            return File.Exists(marker) && File.ReadAllText(marker) == Application.productName;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!Application.isPlaying || !IsIsolated()) return;
            var host = new GameObject("Developer Debug F10");
            DontDestroyOnLoad(host);
            host.AddComponent<MainlineShortcut>();
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            // A key queued during synchronous loading can arrive on the first gameplay tick.
            if (running || Time.frameCount <= loadedFrame + 1 || keyboard == null || !keyboard.f10Key.wasPressedThisFrame ||
                keyboard.ctrlKey.isPressed || keyboard.shiftKey.isPressed || keyboard.altKey.isPressed ||
                keyboard.leftMetaKey.isPressed || keyboard.rightMetaKey.isPressed) return;

            scene = SceneManager.GetActiveScene();
            if (!IsIsolated() || !Ready() || PlayerInputService.Instance.GameplayActionsBlocked || !ModuleRegistry.TryGetByScene(scene.path, out var module) ||
                module.Id != ModuleCoordinator.Instance.CurrentModuleId) return;

            IEnumerator work;
            switch (module.Id)
            {
                case "level01": work = RecycleAndPower(); break;
                case Level02ModuleAdapter.Id: work = PlaceStars(); break;
                case C3ModuleAdapter.Id: work = StartFactory(); break;
                case Level04ModuleAdapter.Id: work = RecycleBossParts(); break;
                default: return;
            }
            StartCoroutine(Run(work, module.Id));
        }

        private bool Ready()
        {
            var input = PlayerInputService.Instance;
            var menu = InScene<PlayerPauseMenu>();
            return Application.isPlaying && scene.isLoaded && scene == SceneManager.GetActiveScene() &&
                OfficialFrontEndSession.Active && ModuleCoordinator.Instance &&
                SDGSaveProgressRuntimeV1.PlayingSlot >= 0 && !SDGSaveProgressRuntimeV1.IsRestoringWorld &&
                !RollingDoorExit.DepartureInProgress && Time.timeScale > 0f &&
                input && input.Context == PlayerInputContext.Gameplay &&
                PlayerCursor.LockState == CursorLockMode.Locked && menu && menu.State == PlayerMenuState.Playing &&
                EcoAdventureRuntime.Instance && EcoAdventureRuntime.Instance.IsGameplayInputAllowed &&
                !C3PuzzleConsole.BlocksGameplayInputThisFrame && !SDGPauseMenuR1.PauseVisible &&
                !SDGLoadGameR1.SwitchOpen && !SDGSaveSlotsOverlayV5.IsOpen;
        }

        private T InScene<T>() where T : Component =>
            Object.FindObjectsByType<T>(FindObjectsSortMode.None).FirstOrDefault(item => item.gameObject.scene == scene);

        private IEnumerator Run(IEnumerator work, string module)
        {
            running = true;
            Debug.Log("[Developer Debug] F10 " + module);
            try
            {
                while (scene.isLoaded && scene == SceneManager.GetActiveScene())
                {
                    if (!Ready()) yield break;
                    if (!work.MoveNext()) yield break;
                    yield return work.Current;
                }
            }
            finally
            {
                running = false;
            }
        }

        private IEnumerator RecycleAndPower()
        {
            var detector = InScene<TreasureDetector>();
            var power = InScene<DoorInteraction>();
            if (!detector || !power || power.treasureDetector != detector || detector.TotalCount != 10 ||
                power.IsOpen || Level01Input.IsBusy) yield break;

            // Use the authored sequences after the proximity checks, without moving the player.
            while (!detector.IsAllTreasuresFound())
            {
                int index = detector.CollectedCount;
                var target = detector.targetBottles[index];
                if (!target || !target.gameObject.activeSelf || detector.IsAnimating) yield break;
                detector.StartCoroutine("FloatAndDisappearSequence", target);
                yield return new WaitUntil(() => !detector || !detector.IsAnimating);
                if (!detector || detector.CollectedCount != index + 1) yield break;
            }
            if (power && !power.IsOpen && !power.IsBusy && power.doorObject)
                power.StartCoroutine("InsertItemAndOpenDoorSequence");
        }

        private IEnumerator PlaceStars()
        {
            var plate = InScene<StarGoalPlate>();
            if (!plate || plate.IsComplete || plate.TotalStars <= 0) yield break;
            var zone = plate.GetComponents<BoxCollider>().FirstOrDefault(c => c.isTrigger && c.enabled);
            if (!zone) yield break;
            var stars = Object.FindObjectsByType<Transform>(FindObjectsSortMode.None)
                .Where(t => t.gameObject.scene == scene &&
                    (t.name == "StarBox" || t.name.StartsWith("StarBox (", StringComparison.Ordinal)))
                .Select(t => t.GetComponentInParent<Rigidbody>() ?? t.GetComponentInChildren<Rigidbody>())
                .Where(body => body && !body.isKinematic).Distinct().ToArray();
            if (stars.Length != plate.TotalStars) yield break;
            var boxes = stars.Select(body => body.GetComponentInChildren<BoxCollider>()).ToArray();
            if (boxes.Any(box => !box || !box.enabled || box.isTrigger)) yield break;

            int side = Mathf.CeilToInt(Mathf.Sqrt(stars.Length));
            Bounds deck = zone.bounds;
            for (int i = 0; i < stars.Length; i++)
            {
                var box = boxes[i];
                var center = new Vector3(
                    Mathf.Lerp(deck.min.x, deck.max.x, (i % side + .5f) / side),
                    deck.min.y + box.bounds.extents.y + .05f,
                    Mathf.Lerp(deck.min.z, deck.max.z, (i / side + .5f) / side));
                stars[i].position += center - box.bounds.center;
                stars[i].velocity = stars[i].angularVelocity = Vector3.zero;
                stars[i].WakeUp();
            }
            Physics.SyncTransforms();
            float deadline = Time.unscaledTime + 8f;
            while (plate && !plate.IsComplete && Time.unscaledTime < deadline) yield return null;
        }

        private IEnumerator StartFactory()
        {
            var device = InScene<C3DeviceState>();
            var progress = InScene<C3TreasureProgress>();
            var console = InScene<C3PuzzleConsole>();
            var player = InScene<C3FirstPersonController>();
            if (!device || !progress || !console || !player || device.IsActivated || console.PanelOpen) yield break;
            foreach (var part in Object.FindObjectsByType<C3CollectiblePart>(FindObjectsSortMode.None))
                if (part.gameObject.scene == scene && part.CanInteract(player.gameObject))
                    part.Interact(player.gameObject);
            if (!console.OpenPanel()) yield break;
            if (console.Mode == C3PuzzleConsole.ConsoleMode.Puzzle)
            {
                console.SelectStep(C3ProcessingStep.Sorting);
                console.SelectStep(C3ProcessingStep.Recycling);
                console.SelectStep(C3ProcessingStep.PollutionTreatment);
                if (!console.Confirm())
                {
                    console.ClosePanel();
                    yield break;
                }
            }
            if (!console.ConfirmActivation()) console.ClosePanel();
        }

        private IEnumerator RecycleBossParts()
        {
            var boss = InScene<BossHealth>();
            var house = InScene<RecycleHouse>();
            var recycle = InScene<Level04RecycleController>();
            var health = InScene<Level04PlayerHealth>();
            if (!boss || !house || !recycle || !health || health.IsDead ||
                house.CompletedQuestions >= house.TotalQuestions || recycle.Carried) yield break;
            if (!boss.IsDead) boss.TakeDamage(boss.CurrentHealth);
            if (!recycle.RecycleMode) yield break;
            // The controller accepts one interaction per frame, including the final submission.
            while (house && house.CompletedQuestions < house.TotalQuestions)
            {
                int index = house.CompletedQuestions;
                var item = recycle.FindItemByType(index);
                if (!item || !recycle.CanInteract(item)) yield break;
                recycle.Interact(item);
                if (recycle.Carried != item) yield break;
                yield return null;
                recycle.Interact(null);
                if (house.CompletedQuestions != index + 1) yield break;
                yield return null;
            }
        }
    }
}
#endif
