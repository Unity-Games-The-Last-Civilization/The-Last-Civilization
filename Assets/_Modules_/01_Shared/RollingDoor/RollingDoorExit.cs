using System;
using Saves = SDGAdventure.FrontEnd.SDGSaveProgressRuntimeV1;
using System.Collections;
using SDGAdventure.ModuleSystem;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.UI;

namespace SDGAdventure.Shared
{
    // Opt in on an exit instance only. Ordinary shutters require no gameplay services.
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RollingDoor))]
    [DefaultExecutionOrder(350)]
    public sealed class RollingDoorExit : MonoBehaviour
    {
        [SerializeField, Range(1, 4)] private int chapter;
        [SerializeField] private bool entrance;
        [SerializeField] private float frameWidth, frameHeight, frameFront, frameBack, landingDistance;
        public int Chapter => chapter;
        public bool Entrance => entrance;
        public string DoorId => chapter + (entrance ? ".in" : ".out");
        public int Destination => entrance ? (chapter > 1 ? chapter - 1 : 0) : (chapter < 4 ? chapter + 1 : 0);
        public string PairedDoor => Destination == 0 ? null : Destination + (entrance ? ".out" : ".in");
        internal float FrameWidth => frameWidth;
        internal float FrameHeight => frameHeight;
        internal float FrameFront => frameFront;
        internal float FrameBack => frameBack;
        internal float FrameDepth => frameBack - frameFront;
        internal static string ModuleId(int number) => number switch
        {
            1 => "level01", 2 => Level02ModuleAdapter.Id, 3 => C3.C3ModuleAdapter.Id,
            4 => Level04.Level04ModuleAdapter.Id, _ => null
        };

        // Local +Z points outwards. Prefer the axis, then try clear spots inside
        // the jambs if a saved box or a combatant occupies the landing.
        internal bool PlacePlayer()
        {
            if (!player || !capsule || !getView()) return false;
            Physics.SyncTransforms();
            var rotation = Quaternion.LookRotation(-transform.forward);
            foreach (float lateral in new[] { 0f, .85f, -.85f, 1.45f, -1.45f })
            foreach (float offset in new[] { 0f, .65f, -.65f })
            {
                Vector3 p = transform.position - transform.forward * (landingDistance + offset) +
                    transform.right * lateral;
                float floor = transform.position.y - 1.47f * transform.localScale.y;
                p.y = floor + .055f + capsule.height / 2 - capsule.center.y;
                var center = p + rotation * capsule.center;
                float half = capsule.height * .5f - capsule.radius;
                bool blocked = false;
                foreach (var obstacle in Physics.OverlapCapsule(center - Vector3.up * half,
                    center + Vector3.up * half, capsule.radius, ~0, QueryTriggerInteraction.Ignore))
                    if (!obstacle.transform.IsChildOf(player)) { blocked = true; break; }
                if (blocked || !Physics.Raycast(p + Vector3.up * .1f, Vector3.down, .35f,
                    ~0, QueryTriggerInteraction.Ignore)) continue;
                if (player.TryGetComponent(out SharedFirstPersonController motor))
                {
                    motor.Teleport(p, rotation);
                    motor.RestoreViewFromSave(0, rotation.eulerAngles.y);
                }
                else
                {
                    capsule.enabled = false;
                    player.SetPositionAndRotation(p, rotation);
                    capsule.enabled = true;
                    if (rig) rig.RestoreOrbitFromSave(rotation.eulerAngles.y, 0);
                }
                Physics.SyncTransforms();
                return true;
            }
            return false;
        }

        private const float Reach = 3f;
        private const float OrbitAllowance = 4.5f;
        private const float FadeSeconds = 1.5f;
        private const float AudioFadeSeconds = 0.45f;
        private readonly RaycastHit[] hits = new RaycastHit[32];

        private RollingDoor door;
        private AudioSource openingAudio;
        private PlayerInputService input;
        private Transform player;
        private PlayerPerspectiveRig rig;
        private CharacterController capsule;
        private Func<Camera> getView;
        private Func<bool> canLeave;
        private Func<bool> reportCompletion;
        private Action showEnding;
        private string description;
        private Text prompt;
        private GameObject backing;
        private Image veil;
        private PassageCinematic cinematic;
        private bool reported;
        private bool finished;
        private bool previousCursorVisible;
        private float initialVolume;
        private int pressedFrame = -1;

        public bool TransitionActive { get; private set; }
        public bool IsUnlocked => canLeave != null && canLeave();
        public bool PromptVisible => prompt && prompt.gameObject.activeInHierarchy;
        public event Action InteractionRejected;

        private static RollingDoorExit departing;
        public static bool DepartureInProgress => (departing && departing.TransitionActive) || Saves.Arriving;
        private string restoredDestination;

        // A loaded result is already recorded in the save. The new coordinator session
        // has no LastResult, so resume its original route without publishing again.
        internal void RestoreReceipt(string destination)
        {
            restoredDestination = destination;
            reported = true;
        }

        internal static RollingDoorExit BindLevel(Transform actor, Func<bool> unlocked = null,
            Func<bool> report = null, string description = null,
            Func<Camera> camera = null, Func<bool> visible = null, float north = 0f,
            Func<float> topInset = null)
        {
            RollingDoorExit exit = null, entry = null;
            DynamicCompass compass = null;
            foreach (var root in actor.gameObject.scene.GetRootGameObjects())
            {
                if (root.TryGetComponent(out RollingDoorExit foundExit))
                {
                    if (foundExit.entrance)
                    {
                        if (entry) throw new InvalidOperationException("Duplicate level entrance.");
                        entry = foundExit;
                        continue;
                    }
                    if (exit) throw new InvalidOperationException("Duplicate level exit.");
                    exit = foundExit;
                }
                if (root.TryGetComponent(out DynamicCompass foundCompass))
                {
                    if (compass) throw new InvalidOperationException("Duplicate level compass.");
                    compass = foundCompass;
                }
            }
            int chapter = exit ? exit.chapter : entry ? entry.chapter : 0;
            if (chapter < 1 || chapter > 4 || !compass ||
                (entry != null) != (chapter > 1) || (exit != null) != (chapter < 4) ||
                (entry && entry.chapter != chapter) || ModuleId(chapter) != ModuleCoordinator.Instance.CurrentModuleId)
                throw new InvalidOperationException("Unexpected chapter door roles or compass missing.");

            Camera cached = null;
            Camera CurrentView()
            {
                if (camera != null) return camera();
                if (!actor) return null;
                if (cached && cached.isActiveAndEnabled && cached.transform.IsChildOf(actor)) return cached;
                foreach (var candidate in actor.GetComponentsInChildren<Camera>())
                    if (candidate.isActiveAndEnabled) return cached = candidate;
                return null;
            }

            if (exit)
                exit.Bind(actor, CurrentView, () => Saves.PassageOpen(chapter) || unlocked(), report, description);
            if (entry)
                entry.Bind(actor, CurrentView, () => Saves.PassageOpen(entry.Destination), () => true,
                    entry.chapter == 3 ? "開啟 B 區閘門，返回第二關" :
                    entry.chapter == 2 ? "開啟入口鐵捲門，返回第一關" : "開啟入口鐵捲門，返回第三關");
            compass.NorthYawDegrees = north;
            compass.BindGameplay(CurrentView, () => !DepartureInProgress && (visible == null || visible()), topInset);
            return exit;
        }

        // report returns true when the adapter has published (or restored) its result.
        // The final level supplies its existing settlement action instead of a next level.
        public void Bind(Transform actor, Func<Camera> view, Func<bool> unlocked,
            Func<bool> report, string promptText, Action ending = null)
        {
            if (TransitionActive || finished)
                throw new InvalidOperationException("Cannot change the exit during departure.");
            if (!actor) throw new ArgumentNullException(nameof(actor));
            getView = view ?? throw new ArgumentNullException(nameof(view));
            canLeave = unlocked ?? throw new ArgumentNullException(nameof(unlocked));
            reportCompletion = report ?? throw new ArgumentNullException(nameof(report));
            showEnding = ending;
            description = promptText;
            player = actor;
            rig = player.GetComponent<PlayerPerspectiveRig>();
            capsule = player.GetComponent<CharacterController>();
            pressedFrame = -1;
            if (isActiveAndEnabled) ConnectInput();
        }

        private void Awake()
        {
            door = GetComponent<RollingDoor>();
            openingAudio = GetComponent<AudioSource>();
            door.RestoreOpenState(false);
            BuildOverlay();
        }

        private void OnEnable()
        {
            if (player) ConnectInput();
        }

        private void ConnectInput()
        {
            if (input) input.InteractPressed -= QueueInteraction;
            input = PlayerInputService.Instance;
            if (input) input.InteractPressed += QueueInteraction;
        }

        private void QueueInteraction()
        {
            if (!TransitionActive && !finished && (InteractionRejected != null || IsUnlocked) && CanUseHud())
                pressedFrame = Time.frameCount;
        }

        private bool CanUseHud() => !DepartureInProgress && player && player.gameObject.activeInHierarchy &&
            input && input.Context == PlayerInputContext.Gameplay && !input.GameplayActionsBlocked &&
            PlayerCursor.LockState == CursorLockMode.Locked && Time.timeScale > 0f;

        private void LateUpdate()
        {
            if (cinematic != null)
            {
                if (input && input.Context != PlayerInputContext.Inactive)
                    input.SetContext(PlayerInputContext.Inactive);
                if (PlayerCursor.LockState != CursorLockMode.Locked)
                    PlayerCursor.LockState = CursorLockMode.Locked;
                if (Cursor.visible) Cursor.visible = false;
            }
            if (TransitionActive || finished) return;
            if (!input && player) ConnectInput();
            bool attempted = pressedFrame == Time.frameCount;
            bool canInteract = CanUseHud() && door && door.isActiveAndEnabled && door.OpenProgress == 0f;
            bool unlocked = canInteract && IsUnlocked;
            bool aimed = canInteract && (unlocked || (attempted && InteractionRejected != null)) && AimedAtDoor();
            bool visible = aimed && unlocked;
            if (backing.activeSelf != visible) backing.SetActive(visible);
            if (!visible)
            {
                if (aimed && attempted) InteractionRejected?.Invoke();
                return;
            }

            string key = input.Keybindings.BindingDisplay("Gameplay", "Interact", 0);
            prompt.text = description + "  [" + key + "] 互動";
            if (!attempted) return;
            if (chapter > 0 && !Saves.CheckDeparture(this, out string why))
            {
                Debug.LogWarning("Passage unavailable: " + why, this);
                InteractionRejected?.Invoke();
                return;
            }
            StartCoroutine(Depart());
        }

        private bool AimedAtDoor()
        {
            Camera view = getView();
            if (!view || !view.isActiveAndEnabled) return false;
            bool third = rig && rig.IsThirdPerson;
            int count = Physics.RaycastNonAlloc(view.transform.position, view.transform.forward,
                hits, third ? Reach + OrbitAllowance : Reach, ~0, QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return false;

            // NonAlloc hits are unordered. The first non-player surface must be the leaf.
            int nearest = -1;
            for (int i = 0; i < count; i++)
            {
                if (hits[i].collider.transform.IsChildOf(player)) continue;
                if (nearest < 0 || hits[i].distance < hits[nearest].distance) nearest = i;
            }
            if (nearest < 0 || !door.OwnsPanel(hits[nearest].collider)) return false;
            if (!third) return true;

            Vector3 origin = capsule ? player.TransformPoint(capsule.center) : player.position + Vector3.up;
            Vector3 delta = hits[nearest].point - origin;
            if (delta.sqrMagnitude > Reach * Reach) return false;
            if (delta.sqrMagnitude < 0.0001f) return true;
            count = Physics.RaycastNonAlloc(origin, delta.normalized, hits, delta.magnitude,
                ~0, QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return false;
            for (int i = 0; i < count; i++)
            {
                Transform surface = hits[i].collider.transform;
                if (!surface.IsChildOf(player) && !surface.IsChildOf(transform)) return false;
            }
            return true;
        }

        private IEnumerator Depart()
        {
            departing = this;
            TransitionActive = true;
            pressedFrame = -1;
            backing.SetActive(false);
            previousCursorVisible = Cursor.visible;
            initialVolume = openingAudio.volume;
            input.SetContext(PlayerInputContext.Inactive);
            veil.color = Color.clear;
            veil.gameObject.SetActive(true);
            door.OpenFromExit();

            float elapsed = 0f;
            do
            {
                yield return null;
                elapsed += Time.unscaledDeltaTime;
                if (!door || !door.isActiveAndEnabled || !player || !input ||
                    !IsUnlocked || (elapsed > FadeSeconds + 5f && !door.IsOpen))
                {
                    Recover("Departure interrupted.");
                    yield break;
                }
                veil.color = new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, elapsed / FadeSeconds));
                if (elapsed > FadeSeconds - AudioFadeSeconds)
                    openingAudio.volume = initialVolume * Mathf.Clamp01((FadeSeconds - elapsed) / AudioFadeSeconds);
            } while (elapsed < FadeSeconds || !door.IsOpen);

            // Present an opaque frame before reporting completion.
            yield return null;
            string error = "The current level could not confirm completion.";
            bool confirmed = false;
            try
            {
                confirmed = IsUnlocked && (reported || Saves.PassageOpen(chapter) ||
                    Saves.HasReceipt(chapter) || reportCompletion());
            }
            catch (Exception exception)
            {
                error = exception.ToString();
            }
            if (!confirmed)
            {
                Recover(error);
                yield break;
            }

            reported = true;
            if (showEnding == null && !entrance && chapter >= 1 && chapter <= 3)
            {
                cinematic = new PassageCinematic();
                if (cinematic.Begin(chapter, veil.transform))
                {
                    while (cinematic.ContinuePlayback())
                        yield return null;
                }
                bool skipped = cinematic.Skipped;
                StopCinematic();
                if (skipped) yield return null;
            }

            try
            {
                if (showEnding != null)
                {
                    showEnding();
                    finished = true;
                    Release(false);
                    yield break;
                }

                if (chapter > 0)
                {
                    if (Saves.Travel(this, veil, out error))
                    {
                        veil = null; // The save session owns the opaque overlay until arrival.
                        finished = true;
                        yield break;
                    }
                }
                else
                {
                    var coordinator = ModuleCoordinator.Instance;
                    if (coordinator && (restoredDestination == null
                        ? coordinator.TryLaunchNext(out error)
                        : coordinator.TryLaunch(restoredDestination, out error)))
                    {
                        finished = true;
                        yield break;
                    }
                }
            }
            catch (Exception exception)
            {
                error = exception.ToString();
            }
            Recover(error);
        }

        private void StopCinematic()
        {
            cinematic?.Dispose();
            cinematic = null;
        }

        private void Recover(string reason)
        {
            Release(true);
            Debug.LogWarning("Exit unavailable. Retry after the shutter closes. " + reason, this);
        }

        private void Release(bool retry)
        {
            if (departing == this) departing = null;
            TransitionActive = false;
            if (veil) veil.gameObject.SetActive(false);
            if (openingAudio)
            {
                openingAudio.Stop();
                openingAudio.volume = initialVolume;
            }
            if (!retry) return;
            if (door) door.Close();
            if (input && input.Context == PlayerInputContext.Inactive)
            {
                input.SetContext(PlayerInputContext.Gameplay);
                PlayerCursor.LockState = CursorLockMode.Locked;
                Cursor.visible = previousCursorVisible;
            }
        }

        private void OnDisable()
        {
            if (input) input.InteractPressed -= QueueInteraction;
            pressedFrame = -1;
            StopAllCoroutines();
            StopCinematic();
            if (backing) backing.SetActive(false);
            if (TransitionActive) Release(!finished);
        }

        private void OnDestroy()
        {
            if (backing) Destroy(backing.transform.parent.gameObject);
            if (veil) Destroy(veil.transform.parent.gameObject);
        }

        private void BuildOverlay()
        {
            var canvas = new GameObject("Exit prompt", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
            canvas.transform.SetParent(transform, false);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.pixelPerfect = true;
            canvas.sortingOrder = 600;
            var panel = CreateGraphic<Image>("InteractionPromptBacking", canvas.transform);
            backing = panel.gameObject;
            panel.color = new Color(0.04f, 0.08f, 0.10f, 0.83f);
            panel.rectTransform.sizeDelta = new Vector2(480f, 44f);
            panel.rectTransform.anchoredPosition = new Vector2(0f, -52f);
            prompt = CreateGraphic<Text>("InteractionPrompt", panel.transform);
            prompt.font = PlayerGuiFont.Load();
            prompt.alignment = TextAnchor.MiddleCenter;
            prompt.fontSize = 18;
            Stretch(prompt.rectTransform);
            panel.gameObject.SetActive(false);

            var overlay = new GameObject("Exit fade", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
            overlay.transform.SetParent(transform, false);
            overlay.renderMode = RenderMode.ScreenSpaceOverlay;
            overlay.sortingOrder = short.MaxValue;
            veil = CreateGraphic<Image>("Black", overlay.transform);
            Stretch(veil.rectTransform);
            veil.gameObject.SetActive(false);
        }

        private static T CreateGraphic<T>(string name, Transform parent) where T : Graphic
        {
            var graphic = new GameObject(name, typeof(RectTransform), typeof(T)).GetComponent<T>();
            graphic.transform.SetParent(parent, false);
            graphic.raycastTarget = false;
            return graphic;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
