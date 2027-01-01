using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SDGAdventure.SharedPlayer
{
    [DefaultExecutionOrder(350)]
    public sealed class Level02BoxCarryController : MonoBehaviour, IPlayerInteractionExtension
    {
        [SerializeField] private Camera playerCamera;
        [SerializeField] private float interactionDistance = 4.5f;
        [SerializeField, Min(0.5f)] private float boxPickupDistance = 3.5f;
        [SerializeField] private LayerMask raycastLayers = ~0;
        [SerializeField, Min(0.5f)] private float boxHoldDistance = 1.3f;
        // 箱子拿在手上的外觀高度（公尺，相對畫面中央）：負數較低，正數較高。
        // 碰撞位置維持在畫面中央，才不會卡在下面或地上的箱子。
        [SerializeField, Range(-1f, 1f)] private float boxHoldHeight = -0.4f;
        // 箱子拿在手上的外觀大小：1 是原本大小，0.5 是一半。碰撞範圍不變，放下時才不會卡進牆或其他箱子。
        [SerializeField, Range(0.2f, 1f)] private float boxHoldScale = 0.5f;
        [SerializeField, Min(0f)] private float boxShrinkTime = 0.15f;
        [SerializeField, Min(0.05f)] private float boxRotationDegreesPerPixel = 0.45f;
        [SerializeField, Min(1f)] private float boxCarrySpeed = 12f;
        [SerializeField, Min(90f)] private float boxTurnSpeed = 1200f;
        [SerializeField, Min(0.5f)] private float maxBoxCarryDistance = 2.6f;
        [SerializeField, Min(0f)] private float pickupDistanceGrace = 0.35f;
        [SerializeField, Min(0f)] private float boxObstructionBreakDelay = 0.1f;

        private static readonly Vector2[] AimOffsets =
        {
            Vector2.zero, new Vector2(0f, 0.06f), new Vector2(-0.06f, 0f),
            new Vector2(0.06f, 0f), new Vector2(0f, -0.06f)
        };

        private readonly Collider[] dropHits = new Collider[64];
        private readonly RaycastHit[] carryCastHits = new RaycastHit[64];
        private readonly List<IgnoredBoxPair> ignoredBoxPairs = new List<IgnoredBoxPair>();
        private readonly HashSet<Collider> otherBoxColliders = new HashSet<Collider>();

        private struct IgnoredBoxPair
        {
            public Collider carried;
            public Collider other;
            public bool previouslyIgnored;
        }
        private PlayerInputService input;
        private PlayerHudCanvas hud;
        private IPlayerInteractable target;
        private Rigidbody boxTarget;
        private Rigidbody heldBox;
        private Quaternion heldRotationOffset;
        private Vector3 heldCenterLocal;
        private Vector3 heldDesiredPosition;
        private Quaternion heldDesiredRotation;
        private BoxCollider heldShape;
        private Collider[] heldColliders;
        private bool[] previousPlayerCollisionIgnored;
        private CharacterController playerCollider;
        private bool previousKinematic;
        private bool previousGravity;
        private bool previousDetectCollisions;
        private RigidbodyInterpolation previousInterpolation;
        private CollisionDetectionMode previousCollisionMode;
        private AudioClip boxDropSound;
        private float pickedUpAt;
        private float blockedByBoxFor;
        private bool escapedBoxPile;
        private Vector3 pickupPosition;
        private Quaternion pickupRotation;
        private Transform heldView;
        private float heldViewBlend;
        private InputAction rotateAction;
        private bool lookLocked;
        private int lastRotateFrame = -10;
        private readonly List<Renderer> hiddenRenderers = new List<Renderer>();

        public string Prompt { get; private set; }
        public IPlayerInteractable CurrentTarget => target;
        public Rigidbody HeldBox => heldBox;
        // Explicit values needed to reconstruct held physics on a V5 world restore.
        // Do not expose the live arrays for mutation by other systems.
        public bool SavePreviousKinematic => previousKinematic;
        public bool SavePreviousGravity => previousGravity;
        public bool SavePreviousDetectCollisions => previousDetectCollisions;
        public int SavePreviousInterpolation => (int)previousInterpolation;
        public int SavePreviousCollisionMode => (int)previousCollisionMode;
        public bool[] SavePreviousPlayerIgnores => previousPlayerCollisionIgnored == null
            ? null : (bool[])previousPlayerCollisionIgnored.Clone();
        public bool SuppressLook => IsRotatingHeldBox ||
            (lookLocked && (RotateButtonHeld || Time.frameCount - lastRotateFrame <= 1));
        public bool IsRotatingHeldBox => heldBox != null && input != null &&
            input.Context == PlayerInputContext.Gameplay &&
            PlayerCursor.LockState == CursorLockMode.Locked &&
            Mouse.current != null && RotateButtonHeld;
        // 除了動作狀態，也直接看綁定的按鍵有沒有按著，避免漏判時鏡頭跟著轉。
        private bool RotateButtonHeld
        {
            get
            {
                if (input == null || input.Context != PlayerInputContext.Gameplay) return false;
                if (input.SecondaryHeld) return true;
                if (rotateAction == null && input.Actions != null)
                    rotateAction = input.Actions.FindAction("Gameplay/ScanAim");
                if (rotateAction == null) return false;
                foreach (InputControl control in rotateAction.controls)
                    if (control is UnityEngine.InputSystem.Controls.ButtonControl button && button.isPressed) return true;
                return false;
            }
        }
        public void SetCamera(Camera value) => playerCamera = value;

        private void Awake()
        {
            if (playerCamera == null) playerCamera = GetComponentInChildren<Camera>();
            playerCollider = GetComponent<CharacterController>();
            hud = GetComponent<PlayerHudCanvas>();
            if (hud == null) hud = gameObject.AddComponent<PlayerHudCanvas>();
            hud.Build();
            boxDropSound = Resources.Load<AudioClip>("FactorySounds/BoxDrop");
        }

        private void OnEnable()
        {
            input = PlayerInputService.Instance;
            if (input != null) GetComponent<PlayerInteractor>().Extension = this;
        }

        private void OnDisable()
        {
            var sharedInteractor = GetComponent<PlayerInteractor>();
            if (sharedInteractor != null && ReferenceEquals(sharedInteractor.Extension, this)) sharedInteractor.Extension = null;
            ReleaseHeldBox(false);
            target = null;
            boxTarget = null;
        }

        private void Update()
        {
            UpdateLookLock();
            RefreshTarget();
            string key = input != null && input.Keybindings != null
                ? input.Keybindings.BindingDisplay("Gameplay", "Interact", 0) : "F";
            string rotate = heldBox != null && input != null && input.Keybindings != null
                ? MouseButtonText(input.Keybindings.BindingDisplay("Gameplay", "ScanAim", 0)) : "滑鼠右鍵";
            string prompt = heldBox != null ? "放下箱子  |  按住 " + rotate + " 移動滑鼠旋轉" : boxTarget != null ? "拿起箱子" :
                target != null ? target.Prompt : "";
            Prompt = string.IsNullOrEmpty(prompt) ? "" : prompt + "  [" + key + "]";
        }

        // 轉箱子時鎖住鏡頭，直到放開按鍵的下一個畫面：
        // 放開的瞬間累積的滑鼠移動、或箱子中途掉落，都不會讓鏡頭突然轉走。
        private void UpdateLookLock()
        {
            if (IsRotatingHeldBox) lookLocked = true;
            if (!lookLocked) return;
            if (RotateButtonHeld) lastRotateFrame = Time.frameCount;
            else if (Time.frameCount - lastRotateFrame > 1) lookLocked = false;
        }

        // 按鍵跟著設定走，只把滑鼠按鍵的英文縮寫換成中文。
        private static string MouseButtonText(string display)
        {
            switch (display)
            {
                case "LMB": return "滑鼠左鍵";
                case "RMB": return "滑鼠右鍵";
                case "MMB": return "滑鼠中鍵";
                default: return display;
            }
        }

        private void LateUpdate()
        {
            if (heldBox == null) { HideHeldView(); return; }
            UpdateHeldView();
            if (playerCamera == null) return;
            if (IsRotatingHeldBox)
            {
                Vector2 delta = Mouse.current.delta.ReadValue() * boxRotationDegreesPerPixel;
                heldRotationOffset = Quaternion.AngleAxis(delta.x, Vector3.up) *
                    Quaternion.AngleAxis(-delta.y, Vector3.right) * heldRotationOffset;
            }
            heldDesiredRotation = GetViewRotation() * heldRotationOffset;
            heldDesiredPosition = GetHoldPosition(heldDesiredRotation);
        }

        private void FixedUpdate()
        {
            if (heldBox == null) return;
            Vector3 playerCenter = transform.position + Vector3.up;
            if (Time.time - pickedUpAt >= pickupDistanceGrace)
            {
                if ((ShapeCenter(heldBox.position, heldBox.rotation) - playerCenter).sqrMagnitude >
                    maxBoxCarryDistance * maxBoxCarryDistance)
                {
                    ReleaseHeldBox(true);
                    return;
                }
                blockedByBoxFor = BoxBlocksCarry(playerCenter)
                    ? blockedByBoxFor + Time.fixedDeltaTime : 0f;
                if (blockedByBoxFor >= boxObstructionBreakDelay)
                {
                    ReleaseHeldBox(true);
                    return;
                }
            }
            MoveHeldBox();
        }

        private bool BoxBlocksCarry(Vector3 playerCenter)
        {
            Vector3 towardBox = ShapeCenter(heldBox.position, heldBox.rotation) - playerCenter;
            float distance = towardBox.magnitude;
            if (distance < 0.1f) return false;
            Vector3 half = ShapeHalfExtents();
            float heldBottom = playerCenter.y + towardBox.y - Mathf.Min(half.x, half.y, half.z);
            int count = Physics.RaycastNonAlloc(playerCenter, towardBox / distance,
                carryCastHits, distance - 0.05f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider hit = carryCastHits[i].collider;
                if (hit == null || hit.transform.IsChildOf(transform) ||
                    hit.transform.IsChildOf(heldBox.transform)) continue;
                Rigidbody body = hit.attachedRigidbody;
                if (body == null) body = hit.GetComponentInParent<Rigidbody>();
                // 墊在手上箱子下面的箱子不算擋住，否則疊高的箱子一拿起來就會掉。
                if (IsBoxBody(body) && hit.bounds.max.y > heldBottom + 0.05f) return true;
            }
            return count == carryCastHits.Length;
        }

        private void RefreshTarget()
        {
            target = null;
            boxTarget = null;
            if (heldBox != null || input == null || input.Context != PlayerInputContext.Gameplay || playerCamera == null ||
                PlayerCursor.LockState != CursorLockMode.Locked) return;
            FindAimTargets(out target, out boxTarget);
        }

        public IPlayerInteractable FindTarget()
        {
            FindAimTargets(out IPlayerInteractable found, out _);
            return found;
        }

        private void FindAimTargets(out IPlayerInteractable found, out Rigidbody box)
        {
            found = null;
            box = null;
            if (playerCamera == null) return;
            PlayerPerspectiveRig rig = GetComponent<PlayerPerspectiveRig>();
            bool third = rig != null && rig.IsThirdPerson;
            float maxRayDistance = third ? interactionDistance + 4.5f : interactionDistance;
            for (int aim = 0; aim < AimOffsets.Length; aim++)
            {
                Vector2 offset = AimOffsets[aim];
                Ray ray = playerCamera.ViewportPointToRay(new Vector3(
                    0.5f + offset.x, 0.5f + offset.y, 0f));
                RaycastHit[] hits = Physics.RaycastAll(ray, maxRayDistance, raycastLayers,
                    QueryTriggerInteraction.Ignore);
                Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));
                foreach (RaycastHit hit in hits)
                {
                    if (hit.collider.transform.IsChildOf(transform)) continue;
                    if (third && Vector3.Distance(transform.position + Vector3.up, hit.point) >
                        interactionDistance) break;
                    Rigidbody body = hit.collider.attachedRigidbody;
                    if (body == null) body = hit.collider.GetComponentInParent<Rigidbody>();
                    if (IsPickableBox(body))
                    {
                        float boxReach = third
                            ? Vector3.Distance(transform.position + Vector3.up, hit.point)
                            : hit.distance;
                        if (boxReach <= boxPickupDistance) { box = body; return; }
                        break;
                    }
                    if (aim == 0)
                    {
                        MonoBehaviour[] components = hit.collider.GetComponentsInParent<MonoBehaviour>();
                        foreach (MonoBehaviour component in components)
                            if (component is IPlayerInteractable candidate && component.isActiveAndEnabled &&
                                candidate.CanInteract(gameObject)) { found = candidate; return; }
                    }
                    break; // This ray is blocked by a wall or another object.
                }
            }
        }

        private static bool IsPickableBox(Rigidbody body)
        {
            return body != null && !body.isKinematic && IsBoxBody(body);
        }

        internal static bool IsBoxBody(Rigidbody body)
        {
            if (body == null) return false;
            if (body.GetComponent<Level02SpecialBox>() != null) return true;
            // Unity's imported OBJ can have its named root above the Rigidbody,
            // or a named mesh below it. Check both sides of the physics object.
            for (Transform parent = body.transform; parent != null; parent = parent.parent)
                if (IsBoxName(parent.name)) return true;
            foreach (Transform child in body.GetComponentsInChildren<Transform>(true))
                if (IsBoxName(child.name)) return true;
            foreach (MeshFilter mesh in body.GetComponentsInChildren<MeshFilter>(true))
                if (mesh.sharedMesh != null && IsBoxName(mesh.sharedMesh.name)) return true;
            return false;
        }

        private static bool IsBoxName(string name)
        {
            return name == "StarBox" || name.StartsWith("StarBox (", StringComparison.Ordinal) ||
                   name == "NormalBox" || name.StartsWith("NormalBox (", StringComparison.Ordinal);
        }

        private void OnInteractPressed() => TryInteract();

        public bool TryInteract()
        {
            if (input == null || input.Context != PlayerInputContext.Gameplay ||
                PlayerCursor.LockState != CursorLockMode.Locked) return false;
            if (heldBox != null) { TryDropBox(); return true; }
            RefreshTarget();
            if (boxTarget != null) return TryPickUpBox(boxTarget);
            return false;
        }

        private bool TryPickUpBox(Rigidbody body)
        {
            if (!IsPickableBox(body)) return false;
            Collider[] colliders = body.GetComponentsInChildren<Collider>();
            if (colliders.Length == 0) return false;
            heldBox = body;
            Quaternion initialRotation = body.rotation;
            heldRotationOffset = Quaternion.Inverse(GetViewRotation()) * initialRotation;
            heldCenterLocal = Vector3.up * 0.5f;
            foreach (Collider collider in colliders)
                if (collider.enabled && !collider.isTrigger)
                {
                    heldCenterLocal = body.transform.InverseTransformPoint(collider.bounds.center);
                    if (collider is BoxCollider box) heldShape = box;
                    break;
                }
            if (heldShape == null)
            {
                heldBox = null;
                return false;
            }
            heldColliders = colliders;
            previousPlayerCollisionIgnored = new bool[colliders.Length];
            pickupPosition = body.position;
            pickupRotation = body.rotation;
            previousKinematic = body.isKinematic;
            previousGravity = body.useGravity;
            previousDetectCollisions = body.detectCollisions;
            previousInterpolation = body.interpolation;
            previousCollisionMode = body.collisionDetectionMode;
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            body.useGravity = false;
            body.detectCollisions = true;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            for (int i = 0; i < colliders.Length; i++)
            {
                if (playerCollider == null || colliders[i] == null) continue;
                previousPlayerCollisionIgnored[i] = Physics.GetIgnoreCollision(
                    playerCollider, colliders[i]);
                Physics.IgnoreCollision(playerCollider, colliders[i], true);
            }
            IgnoreOtherBoxContacts();
            escapedBoxPile = IsClearOfOtherBoxes(body.position, body.rotation);
            if (escapedBoxPile) RestoreOtherBoxContacts();
            heldDesiredRotation = initialRotation;
            heldDesiredPosition = GetHoldPosition(initialRotation);
            pickedUpAt = Time.time;
            blockedByBoxFor = 0f;
            target = null;
            boxTarget = null;
            ShowHeldView();
            return true;
        }

        // 手上顯示的是縮小的外觀複本，真正的箱子只是暫時不畫出來，
        // 所以物理、存檔與放下後的大小都維持原樣。
        private void ShowHeldView()
        {
            HideHeldView();
            heldView = new GameObject("HeldBoxView").transform;
            heldViewBlend = 0f;
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(
                heldView.gameObject, heldBox.gameObject.scene);
            PlaceHeldView();
            foreach (MeshRenderer source in heldBox.GetComponentsInChildren<MeshRenderer>())
            {
                MeshFilter filter = source.GetComponent<MeshFilter>();
                if (!source.enabled || source.forceRenderingOff || filter == null) continue;
                var part = new GameObject("Part");
                part.layer = source.gameObject.layer;
                part.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
                part.transform.localScale = source.transform.lossyScale;
                part.transform.SetParent(heldView, true);
                part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                MeshRenderer copy = part.AddComponent<MeshRenderer>();
                copy.sharedMaterials = source.sharedMaterials;
                copy.shadowCastingMode = source.shadowCastingMode;
                copy.receiveShadows = source.receiveShadows;
                copy.lightProbeUsage = source.lightProbeUsage;
                copy.reflectionProbeUsage = source.reflectionProbeUsage;
                copy.renderingLayerMask = source.renderingLayerMask;
                source.forceRenderingOff = true;
                hiddenRenderers.Add(source);
            }
        }

        private void PlaceHeldView()
        {
            Transform box = heldBox.transform;
            Vector3 center = ShapeCenter(box.position, box.rotation);
            if (playerCamera != null)
                center += playerCamera.transform.up * (boxHoldHeight * heldViewBlend);
            heldView.SetPositionAndRotation(center, box.rotation);
        }

        private void UpdateHeldView()
        {
            if (heldView == null) return;
            heldViewBlend = boxShrinkTime <= 0f ? 1f : Mathf.MoveTowards(
                heldViewBlend, 1f, Time.deltaTime / boxShrinkTime);
            heldView.localScale = Vector3.one * Mathf.Lerp(1f, boxHoldScale, heldViewBlend);
            PlaceHeldView();
        }

        private void HideHeldView()
        {
            foreach (Renderer source in hiddenRenderers)
                if (source != null) source.forceRenderingOff = false;
            hiddenRenderers.Clear();
            if (heldView != null) Destroy(heldView.gameObject);
            heldView = null;
        }

        // Called ONLY after the scene's Rigidbody pose has been restored, while
        // Time.timeScale is zero. Re-creates carried-box collision handling.
        public bool RestoreCarryFromWorldSave(Rigidbody body, bool savedKinematic,
            bool savedGravity, bool savedDetectCollisions, int savedInterpolation,
            int savedCollisionMode, bool[] savedPlayerIgnores)
        {
            if (heldBox != null || body == null || !enabled || !gameObject.activeInHierarchy ||
                body.gameObject.scene != gameObject.scene || playerCamera == null ||
                !IsBoxBody(body) || savedPlayerIgnores == null ||
                !Enum.IsDefined(typeof(RigidbodyInterpolation), savedInterpolation) ||
                !Enum.IsDefined(typeof(CollisionDetectionMode), savedCollisionMode)) return false;
            // A held box is kinematic in the world snapshot; TryPickUpBox accepts
            // a free Rigidbody only. Physics is paused during world restore.
            bool snapshotKinematic = body.isKinematic;
            bool snapshotGravity = body.useGravity;
            bool snapshotDetect = body.detectCollisions;
            RigidbodyInterpolation snapshotInterp = body.interpolation;
            CollisionDetectionMode snapshotCollision = body.collisionDetectionMode;
            try
            {
                body.isKinematic = false;
                if (!TryPickUpBox(body)) return false;
                if (previousPlayerCollisionIgnored == null ||
                    previousPlayerCollisionIgnored.Length != savedPlayerIgnores.Length)
                {
                    ReleaseHeldBox(false);
                    return false;
                }
                // Restore the physics settings that must be reinstated on drop,
                // not the temporary kinematic values from the held snapshot.
                previousKinematic = savedKinematic;
                previousGravity = savedGravity;
                previousDetectCollisions = savedDetectCollisions;
                previousInterpolation = (RigidbodyInterpolation)savedInterpolation;
                previousCollisionMode = (CollisionDetectionMode)savedCollisionMode;
                Array.Copy(savedPlayerIgnores, previousPlayerCollisionIgnored, savedPlayerIgnores.Length);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError("[SDG Level02 Carry Save] Failed to restore held box: " + ex.Message);
                if (heldBox != null) ReleaseHeldBox(false);
                return false;
            }
            finally
            {
                if (heldBox == null)
                {
                    body.isKinematic = snapshotKinematic;
                    body.useGravity = snapshotGravity;
                    body.detectCollisions = snapshotDetect;
                    body.interpolation = snapshotInterp;
                    body.collisionDetectionMode = snapshotCollision;
                }
            }
        }

        private Quaternion GetViewRotation()
        {
            return Quaternion.LookRotation(-playerCamera.transform.forward, playerCamera.transform.up);
        }

        private Vector3 GetHoldPosition(Quaternion rotation)
        {
            PlayerPerspectiveRig rig = GetComponent<PlayerPerspectiveRig>();
            bool third = rig != null && rig.IsThirdPerson;
            float distance = third ? Mathf.Max(boxHoldDistance,
                Vector3.Distance(playerCamera.transform.position,
                    transform.position + Vector3.up * 1.25f) + 1.1f) : boxHoldDistance;
            Vector3 center = playerCamera.transform.position +
                playerCamera.transform.forward * distance;
            Vector3 localOffset = Vector3.Scale(heldCenterLocal, heldBox.transform.lossyScale);
            return center - rotation * localOffset;
        }

        private bool TryDropBox()
        {
            ReleaseHeldBox(true);
            return true;
        }

        private void IgnoreOtherBoxContacts()
        {
            ignoredBoxPairs.Clear();
            otherBoxColliders.Clear();
            foreach (Rigidbody otherBody in FindObjectsByType<Rigidbody>(FindObjectsSortMode.None))
            {
                if (otherBody == heldBox || !IsPickableBox(otherBody)) continue;
                foreach (Collider other in otherBody.GetComponentsInChildren<Collider>())
                {
                    if (other == null || !other.enabled || other.isTrigger) continue;
                    otherBoxColliders.Add(other);
                    foreach (Collider carried in heldColliders)
                    {
                        if (carried == null || !carried.enabled || carried.isTrigger) continue;
                        bool wasIgnored = Physics.GetIgnoreCollision(carried, other);
                        ignoredBoxPairs.Add(new IgnoredBoxPair
                        {
                            carried = carried,
                            other = other,
                            previouslyIgnored = wasIgnored
                        });
                        if (!wasIgnored) Physics.IgnoreCollision(carried, other, true);
                    }
                }
            }
        }

        private void RestoreOtherBoxContacts()
        {
            foreach (IgnoredBoxPair pair in ignoredBoxPairs)
                if (pair.carried != null && pair.other != null)
                    Physics.IgnoreCollision(pair.carried, pair.other, pair.previouslyIgnored);
            ignoredBoxPairs.Clear();
            otherBoxColliders.Clear();
        }

        private void MoveHeldBox()
        {
            Rigidbody body = heldBox;
            Quaternion rotation = Quaternion.RotateTowards(body.rotation, heldDesiredRotation,
                boxTurnSpeed * Time.fixedDeltaTime);
            Vector3 fromCenter = ShapeCenter(body.position, body.rotation);
            Vector3 step = Vector3.MoveTowards(fromCenter,
                ShapeCenter(heldDesiredPosition, heldDesiredRotation),
                boxCarrySpeed * Time.fixedDeltaTime) - fromCenter;
            // 直線被擋住時，改成先水平滑開，再上下移動；
            // 疊在上面的箱子才能從下面的箱子上滑出來。
            Vector3 center = fromCenter + SweepHeldBox(fromCenter, step, body.rotation);
            Vector3 rest = fromCenter + step - center;
            // 往上被擋住代表上面還壓著箱子，要先移開上面的，所以不滑出。
            if (step.y <= 0f)
                center += SweepHeldBox(center, new Vector3(rest.x, 0f, rest.z), body.rotation);
            center += SweepHeldBox(center, new Vector3(0f, rest.y, 0f), body.rotation);

            Vector3 position = PivotFor(center, rotation);
            if (!PoseIsClear(position, rotation))
            {
                if (PoseIsClear(PivotFor(center, body.rotation), body.rotation))
                {
                    rotation = body.rotation;
                    position = PivotFor(center, rotation);
                }
                else if (PoseIsClear(PivotFor(fromCenter, rotation), rotation))
                    position = PivotFor(fromCenter, rotation);
                else { position = body.position; rotation = body.rotation; }
            }
            if (!escapedBoxPile && IsClearOfOtherBoxes(position, rotation))
            {
                escapedBoxPile = true;
                RestoreOtherBoxContacts();
            }
            body.MovePosition(position);
            body.MoveRotation(rotation);
        }

        // 回傳箱子沿著 travel 方向實際能走的位移，碰到東西前會停下。
        private Vector3 SweepHeldBox(Vector3 center, Vector3 travel, Quaternion rotation)
        {
            float length = travel.magnitude;
            if (length < 0.001f) return Vector3.zero;
            int count = Physics.BoxCastNonAlloc(center, ShapeHalfExtents(), travel / length,
                carryCastHits, rotation, length, ~0, QueryTriggerInteraction.Ignore);
            float nearest = length;
            for (int i = 0; i < count; i++)
                if (BlocksCarriedBox(carryCastHits[i].collider))
                    nearest = Mathf.Min(nearest, carryCastHits[i].distance);
            return nearest < length
                ? travel * Mathf.Clamp01((nearest - 0.02f) / length) : travel;
        }

        private Vector3 PivotFor(Vector3 center, Quaternion rotation)
        {
            return center - rotation * Vector3.Scale(heldCenterLocal, heldBox.transform.lossyScale);
        }

        private Vector3 ShapeCenter(Vector3 position, Quaternion rotation)
        {
            Vector3 scaled = Vector3.Scale(heldCenterLocal, heldBox.transform.lossyScale);
            return position + rotation * scaled;
        }

        private Vector3 ShapeHalfExtents()
        {
            Vector3 scale = heldShape.transform.lossyScale;
            // An inflated query box overlaps platform rims even when the real
            // collider is clear, blocking both the carry cast and pose check.
            // Keep a small world-space skin so resting contacts can separate.
            Vector3 half = Vector3.Scale(heldShape.size * 0.5f,
                new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            return Vector3.Max(half - Vector3.one * 0.005f, Vector3.one * 0.001f);
        }

        private bool BlocksCarriedBox(Collider collider)
        {
            return collider != null && !collider.transform.IsChildOf(heldBox.transform) &&
                !collider.transform.IsChildOf(transform) &&
                !(otherBoxColliders.Contains(collider) && !escapedBoxPile);
        }

        private bool IsClearOfOtherBoxes(Vector3 position, Quaternion rotation)
        {
            int count = Physics.OverlapBoxNonAlloc(ShapeCenter(position, rotation),
                ShapeHalfExtents(), dropHits, rotation, ~0, QueryTriggerInteraction.Ignore);
            if (count == dropHits.Length) return false;
            for (int i = 0; i < count; i++)
                if (otherBoxColliders.Contains(dropHits[i])) return false;
            return true;
        }

        private bool PoseIsClear(Vector3 position, Quaternion rotation)
        {
            int count = Physics.OverlapBoxNonAlloc(ShapeCenter(position, rotation),
                ShapeHalfExtents(), dropHits, rotation, ~0, QueryTriggerInteraction.Ignore);
            if (count == dropHits.Length) return false;
            for (int i = 0; i < count; i++)
                if (BlocksCarriedBox(dropHits[i])) return false;
            return true;
        }

        private void ReleaseHeldBox(bool playSound)
        {
            HideHeldView();
            if (heldBox == null) return;
            Rigidbody body = heldBox;
            if (!escapedBoxPile && !IsClearOfOtherBoxes(body.position, body.rotation))
            {
                // A cancelled pickup returns to its stable starting pose before
                // box-to-box contacts are restored.
                body.position = pickupPosition;
                body.rotation = pickupRotation;
            }
            Vector3 releasePosition = body.position;
            body.isKinematic = previousKinematic;
            body.useGravity = previousGravity;
            body.detectCollisions = previousDetectCollisions;
            body.collisionDetectionMode = previousCollisionMode;
            body.interpolation = previousInterpolation;
            if (!body.isKinematic)
            {
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.WakeUp();
            }
            for (int i = 0; i < heldColliders.Length; i++)
                if (playerCollider != null && heldColliders[i] != null)
                    Physics.IgnoreCollision(playerCollider, heldColliders[i],
                        previousPlayerCollisionIgnored[i]);
            RestoreOtherBoxContacts();
            escapedBoxPile = false;
            heldBox = null;
            heldShape = null;
            heldColliders = null;
            previousPlayerCollisionIgnored = null;
            if (playSound && boxDropSound != null)
                AudioSource.PlayClipAtPoint(boxDropSound, releasePosition, 1f);
        }
    }
}
