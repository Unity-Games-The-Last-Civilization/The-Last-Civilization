using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using SDGAdventure.SharedPlayer;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace SDGAdventure.CompletePlayer
{
    // Drives the rigged Apocalyptic Assassin (Helmet + Hood) character visual while preserving
    // the shared anchor hierarchy and weapon pose integration used across all CompletePlayer levels.
    [ExecuteAlways]
    [DefaultExecutionOrder(200)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterController))]
    public sealed class CompletePlayerWorkerAppearance : MonoBehaviour
    {
        private const string DefaultModelAssetPath =
            "Assets/_Modules_/01_Shared/CompletePlayer/Models/ApocalypticCharacter.fbx";
        private const float UpperArmLength = 0.34f;
        private const float ForearmLength = 0.33f;

        [Header("Character Model (Helmet + Hood)")]
        [SerializeField] private GameObject characterModelPrefab = null;
        [SerializeField, Range(0.5f, 1.5f)] private float modelScale = 0.90f;

        private struct RigBone
        {
            public Transform transform;
            public Quaternion restLocalRotation;
            public Quaternion restModelRotation;
            public Quaternion invRestModelRotation;
        }

        private SharedWorkerVisualBuilder art;
        private CharacterController motor;
        private PlayerPerspectiveRig perspective;
        private UnityEngine.Object weaponOwner;

        // Shared anchor hierarchy (preserved for Level02 headlamp, Level04 weapon pose, and smoke checks)
        private Transform body, head, hips, chest, leftArm, rightArm, leftLeg, rightLeg, leftKnee, rightKnee;
        private Transform leftElbow, rightElbow, leftHand, rightHand, weaponAnchor;

        // Rigged model root and bones
        private Transform modelRoot;
        private bool usesRiggedModel;
        private bool isEditorPreview;
        private float leftArmSideSign = -1f;
        private float rightArmSideSign = 1f;
        private readonly List<Renderer> activeRenderers = new List<Renderer>();
        private RigBone bSpine, bSpine1, bSpine2, bSpine3, bNeck, bHead;
        private RigBone bUpperArmL, bForearmL, bHandL;
        private RigBone bUpperArmR, bForearmR, bHandR;
        private RigBone bThighL, bShinL, bFootL;
        private RigBone bThighR, bShinR, bFootR;

        // Procedural animation state
        private float phase, visualLean, moveBlend, airBlend, proneBlend;

#if UNITY_EDITOR
        private readonly List<Renderer> sceneViewOverriddenRenderers = new List<Renderer>();
#endif

        private bool HoldingWeapon => weaponOwner != null;
        public bool HasWorker => body && hips && chest && head && leftArm && rightArm && leftLeg && rightLeg;
        public Transform WeaponAnchor => weaponAnchor;
        public Transform LeftShoulder => leftArm;
        public Transform RightShoulder => rightArm;
        public Transform LeftElbow => leftElbow;
        public Transform RightElbow => rightElbow;
        public Transform LeftHand => leftHand;
        public Transform RightHand => rightHand;
        public void SetWeaponPoseOwner(UnityEngine.Object owner) => weaponOwner = owner;

        private void Awake()
        {
            motor = GetComponent<CharacterController>();
            if (!motor) { enabled = false; return; }
            perspective = GetComponent<PlayerPerspectiveRig>();

            if (Application.isPlaying)
            {
                if (body != null && isEditorPreview) CleanupVisual();
                EnsureVisualBuilt(editorPreview: false);
            }
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            Camera.onPreCull -= HandleCameraPreCull;
            Camera.onPostRender -= HandleCameraPostRender;
            Camera.onPreCull += HandleCameraPreCull;
            Camera.onPostRender += HandleCameraPostRender;

            if (!Application.isPlaying)
            {
                if (!EditorUtility.IsPersistent(gameObject))
                    EnsureVisualBuilt(editorPreview: true);
                return;
            }
#endif
            if (!body) EnsureVisualBuilt(editorPreview: false);
            if (!body) return;
            body.gameObject.SetActive(true);
            for (int i = 0; i < activeRenderers.Count; i++)
            {
                Renderer r = activeRenderers[i];
                if (r && perspective)
                    perspective.SetBodyRendererBaseline(r, true, ShadowCastingMode.On);
            }
        }

        private void OnDisable()
        {
#if UNITY_EDITOR
            Camera.onPreCull -= HandleCameraPreCull;
            Camera.onPostRender -= HandleCameraPostRender;
            RestoreSceneViewOverrides();

            if (!Application.isPlaying)
            {
                CleanupVisual();
                return;
            }
#endif
            if (body) body.gameObject.SetActive(false);
        }

        private void EnsureVisualBuilt(bool editorPreview)
        {
            if (body != null) return;
            if (!motor) motor = GetComponent<CharacterController>();
            if (!perspective) perspective = GetComponent<PlayerPerspectiveRig>();
            isEditorPreview = editorPreview;
            art = new SharedWorkerVisualBuilder();

            BuildAnchorHierarchy();

            GameObject modelPrefab = ResolveCharacterModelPrefab();
            if (modelPrefab != null)
            {
                BuildRiggedCharacter(modelPrefab, editorPreview);
            }
            else if (!editorPreview)
            {
                BuildFallbackPrimitives();
            }

            if (editorPreview && body != null)
            {
                MarkHierarchyDontSave(body.gameObject);
            }

            // Apply initial relaxed standing pose immediately so frame 0 is never in T-pose.
            ApplyCharacterPose(0f, 0f, false, true, 0f);
        }

        private static void MarkHierarchyDontSave(GameObject root)
        {
            const HideFlags flags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
            root.hideFlags = flags;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.hideFlags = flags;
            }
        }

        private void BuildAnchorHierarchy()
        {
            body = art.Group(transform, "V11_RecyclingEngineer_Visual", Vector3.zero);
            hips = art.Group(body, "WorkerPelvis", new Vector3(0f, 0.88f, 0f));
            chest = art.Group(hips, "WorkerChest", new Vector3(0f, 0.28f, 0f));
            head = art.Group(hips, "WorkerHead", new Vector3(0f, 0.62f, 0f));

            leftArm = art.Group(chest, "LeftShoulder", new Vector3(-0.23f, 0.10f, 0f));
            leftElbow = art.Group(leftArm, "LeftElbow", Vector3.down * UpperArmLength);
            leftHand = art.Group(leftElbow, "LeftHand", Vector3.down * ForearmLength);

            rightArm = art.Group(chest, "RightShoulder", new Vector3(0.23f, 0.10f, 0f));
            rightElbow = art.Group(rightArm, "RightElbow", Vector3.down * UpperArmLength);
            rightHand = art.Group(rightElbow, "RightHand", Vector3.down * ForearmLength);

            leftLeg = art.Group(hips, "LeftHip", new Vector3(-0.095f, -0.08f, 0f));
            leftKnee = art.Group(leftLeg, "Knee", new Vector3(0f, -0.32f, 0f));
            rightLeg = art.Group(hips, "RightHip", new Vector3(0.095f, -0.08f, 0f));
            rightKnee = art.Group(rightLeg, "Knee", new Vector3(0f, -0.32f, 0f));

            weaponAnchor = art.Group(body, "V11_ThirdPersonWeaponAnchor", Vector3.zero);
        }

        private GameObject ResolveCharacterModelPrefab()
        {
            if (characterModelPrefab != null) return characterModelPrefab;
            GameObject fromResources = Resources.Load<GameObject>("SharedWorker/ApocalypticCharacter");
            if (fromResources != null) return fromResources;
#if UNITY_EDITOR
            GameObject fromAssetDb = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultModelAssetPath);
            if (fromAssetDb != null) return fromAssetDb;
#endif
            return null;
        }

        private void BuildRiggedCharacter(GameObject modelPrefab, bool editorPreview)
        {
            GameObject instance = Instantiate(modelPrefab, body, false);
            instance.name = "ApocalypticAssassin_Visual";
            modelRoot = instance.transform;
            modelRoot.localPosition = Vector3.zero;
            modelRoot.localRotation = Quaternion.identity;
            modelRoot.localScale = Vector3.one * modelScale;

            // Disable any auto-generated Animator so procedural bone animation owns the rig.
            Animator animator = instance.GetComponent<Animator>();
            if (animator != null) animator.enabled = false;

            // Configure Image 3 variant: Helmet + Hood (keep main body, MAIN HOOD, HELMET; remove GAS MASK).
            ConfigureHelmetHoodVariant(modelRoot, editorPreview);

            // Apply Built-in Standard PBR materials from CompletePlayer/Resources/SharedWorker/.
            art.ApplyApocalypticMaterials(modelRoot);

            // Register only active renderers and prevent frustum culling during crouch/prone offsets.
            activeRenderers.Clear();
            foreach (Renderer renderer in modelRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer || !renderer.gameObject.activeSelf || !renderer.enabled) continue;
                if (renderer is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
                activeRenderers.Add(renderer);
            }

            // Collect all bones by name.
            Dictionary<string, Transform> bonesByName = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            foreach (Transform t in modelRoot.GetComponentsInChildren<Transform>(true))
            {
                if (!bonesByName.ContainsKey(t.name)) bonesByName.Add(t.name, t);
            }

            // Auto-verify model facing direction (+Z forward) using foot -> toe before capturing rest pose.
            if (bonesByName.TryGetValue("foot.L", out Transform footL) &&
                bonesByName.TryGetValue("toe.L", out Transform toeL))
            {
                Vector3 footToToe = modelRoot.InverseTransformDirection(toeL.position - footL.position);
                if (footToToe.z < -0.001f)
                {
                    modelRoot.localRotation = Quaternion.Euler(0f, 180f, 0f);
                }
            }

            bSpine = CaptureBone(bonesByName, "spine");
            bSpine1 = CaptureBone(bonesByName, "spine.001");
            bSpine2 = CaptureBone(bonesByName, "spine.002");
            bSpine3 = CaptureBone(bonesByName, "spine.003");
            bNeck = CaptureBone(bonesByName, "spine.004");
            bHead = CaptureBone(bonesByName, "spine.005");

            bUpperArmL = CaptureBone(bonesByName, "upper_arm.L");
            bForearmL = CaptureBone(bonesByName, "forearm.L");
            bHandL = CaptureBone(bonesByName, "hand.L");

            bUpperArmR = CaptureBone(bonesByName, "upper_arm.R");
            bForearmR = CaptureBone(bonesByName, "forearm.R");
            bHandR = CaptureBone(bonesByName, "hand.R");

            bThighL = CaptureBone(bonesByName, "thigh.L");
            bShinL = CaptureBone(bonesByName, "shin.L");
            bFootL = CaptureBone(bonesByName, "foot.L");

            bThighR = CaptureBone(bonesByName, "thigh.R");
            bShinR = CaptureBone(bonesByName, "shin.R");
            bFootR = CaptureBone(bonesByName, "foot.R");

            // Measure each arm's actual horizontal outward side directly from live rest bone positions.
            if (bUpperArmL.transform != null && bForearmL.transform != null)
            {
                Vector3 dirL = body.InverseTransformDirection(bForearmL.transform.position - bUpperArmL.transform.position);
                leftArmSideSign = dirL.x >= 0f ? 1f : -1f;
            }
            if (bUpperArmR.transform != null && bForearmR.transform != null)
            {
                Vector3 dirR = body.InverseTransformDirection(bForearmR.transform.position - bUpperArmR.transform.position);
                rightArmSideSign = dirR.x >= 0f ? 1f : -1f;
            }

            usesRiggedModel = bSpine.transform != null && bUpperArmL.transform != null && bUpperArmR.transform != null;

            // Attach late-running weapon arm pose sync (runs after Level04WeaponPose at order 600).
            if (!editorPreview)
            {
                WeaponArmPoseSync armSync = body.gameObject.AddComponent<WeaponArmPoseSync>();
                armSync.Bind(this);
            }
        }

        private static void ConfigureHelmetHoodVariant(Transform root, bool immediateDestroy)
        {
            List<GameObject> toRemove = new List<GameObject>();
            foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                string n = smr.gameObject.name;
                if (n.IndexOf("gas mask", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    smr.enabled = false;
                    smr.gameObject.SetActive(false);
                    toRemove.Add(smr.gameObject);
                }
                else if (n.IndexOf("helmet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("hood", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("main body", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    smr.gameObject.SetActive(true);
                    smr.enabled = true;
                }
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                if (immediateDestroy || !Application.isPlaying) DestroyImmediate(toRemove[i]);
                else Destroy(toRemove[i]);
            }
        }

        private RigBone CaptureBone(Dictionary<string, Transform> map, string boneName)
        {
            if (!map.TryGetValue(boneName, out Transform t) || t == null) return default;
            Quaternion restInBody = Quaternion.Inverse(body.rotation) * t.rotation;
            return new RigBone
            {
                transform = t,
                restLocalRotation = t.localRotation,
                restModelRotation = restInBody,
                invRestModelRotation = Quaternion.Inverse(restInBody)
            };
        }

        private void BuildFallbackPrimitives()
        {
            art.Part(hips, "FallbackPelvis", Vector3.zero, new Vector3(0.32f, 0.24f, 0.22f), "dark");
            art.Part(chest, "FallbackChest", Vector3.zero, new Vector3(0.40f, 0.40f, 0.24f), "dark", PrimitiveType.Capsule);
            art.Part(head, "FallbackHead", Vector3.zero, new Vector3(0.22f, 0.26f, 0.22f), "dark", PrimitiveType.Sphere);
            art.Part(leftArm, "FallbackUpperL", Vector3.down * (UpperArmLength * 0.5f), new Vector3(0.12f, UpperArmLength, 0.12f), "dark", PrimitiveType.Capsule);
            art.Part(leftElbow, "FallbackLowerL", Vector3.down * (ForearmLength * 0.5f), new Vector3(0.10f, ForearmLength, 0.10f), "dark", PrimitiveType.Capsule);
            art.Part(rightArm, "FallbackUpperR", Vector3.down * (UpperArmLength * 0.5f), new Vector3(0.12f, UpperArmLength, 0.12f), "dark", PrimitiveType.Capsule);
            art.Part(rightElbow, "FallbackLowerR", Vector3.down * (ForearmLength * 0.5f), new Vector3(0.10f, ForearmLength, 0.10f), "dark", PrimitiveType.Capsule);
            art.Part(leftLeg, "FallbackThighL", new Vector3(0f, -0.17f, 0f), new Vector3(0.14f, 0.34f, 0.16f), "dark", PrimitiveType.Capsule);
            art.Part(leftKnee, "FallbackShinL", new Vector3(0f, -0.16f, 0f), new Vector3(0.12f, 0.32f, 0.14f), "dark", PrimitiveType.Capsule);
            art.Part(rightLeg, "FallbackThighR", new Vector3(0f, -0.17f, 0f), new Vector3(0.14f, 0.34f, 0.16f), "dark", PrimitiveType.Capsule);
            art.Part(rightKnee, "FallbackShinR", new Vector3(0f, -0.16f, 0f), new Vector3(0.12f, 0.32f, 0.14f), "dark", PrimitiveType.Capsule);
            activeRenderers.Clear();
            activeRenderers.AddRange(body.GetComponentsInChildren<Renderer>(true));
        }

        private void Update()
        {
            if (!Application.isPlaying) return;

            var input = PlayerInputService.Instance;
            float target = 0f;
            if (perspective && perspective.IsThirdPerson && input != null &&
                input.Context == PlayerInputContext.Gameplay && PlayerCursor.LockState == CursorLockMode.Locked)
            {
                if (input.LeanLeftActive) target = -1f;
                if (input.LeanRightActive) target = 1f;
                if (target != 0f)
                {
                    Vector3 origin = transform.position + transform.up * Mathf.Min(motor.height * 0.8f, 1.4f);
                    Vector3 candidate = origin + transform.right * (target * 0.21f);
                    foreach (Collider hit in Physics.OverlapSphere(candidate, 0.10f, ~0, QueryTriggerInteraction.Ignore))
                        if (!hit.transform.IsChildOf(transform)) { target = 0f; break; }
                }
            }
            visualLean = Mathf.MoveTowards(visualLean, target, Time.deltaTime * 5.5f);
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || !motor || !body) return;

            Vector3 travel = Vector3.ProjectOnPlane(motor.velocity, Vector3.up);
            float speed = travel.magnitude;
            if (HoldingWeapon && perspective && perspective.IsThirdPerson)
            {
                body.localRotation = Quaternion.LookRotation(transform.InverseTransformDirection(perspective.CameraFlatForward));
            }
            if (speed > 0.15f)
            {
                Vector3 local = transform.InverseTransformDirection(travel.normalized);
                if (!HoldingWeapon)
                    body.localRotation = Quaternion.RotateTowards(body.localRotation, Quaternion.LookRotation(local), Time.deltaTime * 600f);
                phase += Time.deltaTime * Mathf.Lerp(5.5f, 11.5f, Mathf.Clamp01(speed / 7f));
            }

            float crouch = Mathf.Clamp01((1.8f - motor.height) / 0.7f);
            bool prone = motor.height < 0.85f;
            float lean = perspective && perspective.IsThirdPerson ? visualLean : 0f;

            ApplyCharacterPose(speed, crouch, prone, motor.isGrounded, lean);
        }

        private void ApplyCharacterPose(float speed, float crouch, bool prone, bool grounded, float lean)
        {
            float dt = Application.isPlaying ? Time.deltaTime : 0f;
            float targetMove = (speed > 0.15f && grounded) ? Mathf.Clamp01(speed / 4.5f) : 0f;
            moveBlend = dt > 0f ? Mathf.MoveTowards(moveBlend, targetMove, dt * 10f) : targetMove;
            airBlend = dt > 0f ? Mathf.MoveTowards(airBlend, grounded ? 0f : 1f, dt * 10f) : (grounded ? 0f : 1f);
            proneBlend = dt > 0f ? Mathf.MoveTowards(proneBlend, prone ? 1f : 0f, dt * 8f) : (prone ? 1f : 0f);

            if (usesRiggedModel)
            {
                ApplyRiggedPose(speed, crouch, lean);
                SyncAnchorsFromRig(crouch, prone, lean);
            }
            else if (!isEditorPreview)
            {
                ApplyFallbackPose(speed, crouch, prone, grounded, lean);
            }
        }

        private void ApplyRiggedPose(float speed, float crouch, float lean)
        {
            float standCrouch = crouch * (1f - proneBlend);
            float runBlend = Mathf.Clamp01((speed - 4.2f) / 2.8f) * moveBlend;
            float sinP = Mathf.Sin(phase);
            float cosP = Mathf.Cos(phase);

            // Root vertical/horizontal compensation so feet stay planted while crouching/prone.
            float strideBob = Mathf.Abs(sinP) * Mathf.Lerp(0.02f, 0.045f, runBlend) * moveBlend
                              * (1f - standCrouch * 0.5f) * (1f - proneBlend);
            float yOffset = Mathf.Lerp(-0.30f * standCrouch + strideBob, -0.56f, proneBlend);
            float zOffset = Mathf.Lerp(0f, -0.14f, proneBlend);
            modelRoot.localPosition = new Vector3(lean * 0.06f * (1f - proneBlend), yOffset, zOffset);

            // Torso, spine, neck, head (small anatomical rotations around body axes).
            float breathe = Application.isPlaying ? Mathf.Sin(Time.time * 2.1f) * 1.1f * (1f - moveBlend) : 0f;
            float torsoYaw = sinP * Mathf.Lerp(4f, 8f, runBlend) * moveBlend * (1f - proneBlend);

            float hipsPitch = Mathf.Lerp(standCrouch * 12f + runBlend * 6f, 80f, proneBlend);
            ApplyBodyDelta(bSpine, Quaternion.Euler(hipsPitch, torsoYaw * 0.35f, 0f));
            ApplyBodyDelta(bSpine1, Quaternion.Euler(Mathf.Lerp(standCrouch * 6f + runBlend * 4f, 2f, proneBlend), 0f, -lean * 5f));
            ApplyBodyDelta(bSpine2, Quaternion.Euler(Mathf.Lerp(breathe + runBlend * 3f, 0f, proneBlend), -torsoYaw * 0.65f, -lean * 7f));
            ApplyBodyDelta(bSpine3, Quaternion.Euler(breathe * 0.5f, -torsoYaw * 0.35f, -lean * 4f));
            ApplyBodyDelta(bNeck, Quaternion.Euler(Mathf.Lerp(-standCrouch * 8f, -35f, proneBlend), 0f, -lean * 3f));

            float aimHeadPitch = (HoldingWeapon && perspective)
                ? Mathf.Clamp(perspective.OrbitPitch * 0.25f, -15f, 15f)
                : 0f;
            float headPitch = Mathf.Lerp(-standCrouch * 6f + aimHeadPitch, -32f, proneBlend);
            ApplyBodyDelta(bHead, Quaternion.Euler(headPitch, torsoYaw * 0.65f, -lean * 4f));

            // Reset limb bones to rest before applying exact world-space directional aim.
            // This eliminates any coordinate-handedness or FBX bone-roll sign ambiguity.
            ResetBone(bThighL); ResetBone(bShinL); ResetBone(bFootL);
            ResetBone(bThighR); ResetBone(bShinR); ResetBone(bFootR);
            ResetBone(bUpperArmL); ResetBone(bForearmL); ResetBone(bHandL);
            ResetBone(bUpperArmR); ResetBone(bForearmR); ResetBone(bHandR);

            // Legs: compute desired directions directly in body space (+Z forward, -Y down).
            float legAmp = Mathf.Lerp(26f, 40f, runBlend) * moveBlend * (1f - proneBlend * 0.8f);
            float leftSwingKnee = Mathf.Clamp01(cosP) * Mathf.Lerp(28f, 48f, runBlend) * moveBlend;
            float rightSwingKnee = Mathf.Clamp01(-cosP) * Mathf.Lerp(28f, 48f, runBlend) * moveBlend;
            float crouchThigh = -standCrouch * 46f;
            float crouchKnee = standCrouch * 82f;
            float airThigh = -airBlend * 16f;
            float airKnee = airBlend * 28f;

            // Negative pitch swings leg forward (-Y -> +Z); positive pitch extends leg backward (-Y -> -Z).
            float leftThighPitch = Mathf.Lerp(crouchThigh + airThigh - sinP * legAmp, 72f + sinP * 8f * moveBlend, proneBlend);
            float rightThighPitch = Mathf.Lerp(crouchThigh + airThigh + sinP * legAmp, 72f - sinP * 8f * moveBlend, proneBlend);
            float leftKneeBend = Mathf.Lerp(Mathf.Clamp(crouchKnee + airKnee + leftSwingKnee, 0f, 115f), 18f, proneBlend);
            float rightKneeBend = Mathf.Lerp(Mathf.Clamp(crouchKnee + airKnee + rightSwingKnee, 0f, 115f), 18f, proneBlend);

            AimLeg(bThighL.transform, bShinL.transform, bFootL.transform, leftThighPitch, leftKneeBend);
            AimLeg(bThighR.transform, bShinR.transform, bFootR.transform, rightThighPitch, rightKneeBend);

            // Arms: always hang downward (-Y) and slightly outward (16-22 deg from vertical so sleeves clear the vest),
            // with forearm bent forward (+Z). Never raises arms overhead.
            float armOutDeg = Mathf.Lerp(17f, 24f, airBlend);
            armOutDeg = Mathf.Lerp(armOutDeg, 26f, proneBlend);
            float armAmp = Mathf.Lerp(20f, 34f, runBlend) * moveBlend * (1f - proneBlend * 0.8f);

            // Negative pitch swings lowered arm forward (-Y -> +Z); positive pitch swings arm backward (-Y -> -Z).
            float leftArmPitch = Mathf.Lerp(sinP * armAmp - standCrouch * 16f - airBlend * 14f, -72f, proneBlend);
            float rightArmPitch = Mathf.Lerp(-sinP * armAmp - standCrouch * 16f - airBlend * 14f, -72f, proneBlend);
            float leftElbowBend = Mathf.Lerp(16f + Mathf.Clamp01(-sinP) * 18f * moveBlend + runBlend * 16f + standCrouch * 12f, 42f, proneBlend);
            float rightElbowBend = Mathf.Lerp(16f + Mathf.Clamp01(sinP) * 18f * moveBlend + runBlend * 16f + standCrouch * 12f, 42f, proneBlend);

            AimArm(bUpperArmL.transform, bForearmL.transform, bHandL.transform, leftArmSideSign, armOutDeg, leftArmPitch, leftElbowBend);
            AimArm(bUpperArmR.transform, bForearmR.transform, bHandR.transform, rightArmSideSign, armOutDeg, rightArmPitch, rightElbowBend);
        }

        private void AimArm(Transform upper, Transform forearm, Transform hand,
            float outwardSign, float outwardDeg, float pitchDeg, float elbowBendDeg)
        {
            if (!upper || !forearm) return;
            float rad = outwardDeg * Mathf.Deg2Rad;
            Vector3 downOut = new Vector3(outwardSign * Mathf.Sin(rad), -Mathf.Cos(rad), 0f);
            Vector3 upperBodyDir = Quaternion.Euler(pitchDeg, 0f, 0f) * downOut;
            AlignBoneAim(upper, forearm, body.TransformDirection(upperBodyDir));

            if (hand != null)
            {
                Vector3 forearmBodyDir = Quaternion.Euler(pitchDeg - elbowBendDeg, 0f, 0f) * downOut;
                AlignBoneAim(forearm, hand, body.TransformDirection(forearmBodyDir));
            }
        }

        private void AimLeg(Transform thigh, Transform shin, Transform foot, float thighPitchDeg, float kneeBendDeg)
        {
            if (!thigh || !shin) return;
            Vector3 thighBodyDir = Quaternion.Euler(thighPitchDeg, 0f, 0f) * Vector3.down;
            AlignBoneAim(thigh, shin, body.TransformDirection(thighBodyDir));

            if (foot != null)
            {
                Vector3 shinBodyDir = Quaternion.Euler(thighPitchDeg + kneeBendDeg, 0f, 0f) * Vector3.down;
                AlignBoneAim(shin, foot, body.TransformDirection(shinBodyDir));
            }
        }

        private static void AlignBoneAim(Transform bone, Transform child, Vector3 desiredWorldDir)
        {
            if (!bone || !child) return;
            Vector3 currentDir = child.position - bone.position;
            if (currentDir.sqrMagnitude < 0.000001f || desiredWorldDir.sqrMagnitude < 0.000001f) return;
            bone.rotation = Quaternion.FromToRotation(currentDir.normalized, desiredWorldDir.normalized) * bone.rotation;
        }

        private static void ResetBone(in RigBone bone)
        {
            if (bone.transform) bone.transform.localRotation = bone.restLocalRotation;
        }

        private void SyncAnchorsFromRig(float crouch, bool prone, float lean)
        {
            if (bSpine.transform)
                hips.SetPositionAndRotation(bSpine.transform.position, body.rotation * Quaternion.Euler(prone ? 80f : crouch * 16f, 0f, 0f));
            if (bSpine3.transform)
                chest.SetPositionAndRotation(bSpine3.transform.position, body.rotation * Quaternion.Euler(0f, 0f, -lean * 12f));
            if (bHead.transform)
            {
                float aimPitch = (HoldingWeapon && perspective) ? Mathf.Clamp(perspective.OrbitPitch * 0.25f, -15f, 15f) : 0f;
                head.SetPositionAndRotation(bHead.transform.position,
                    body.rotation * Quaternion.Euler((prone ? -10f : -crouch * 8f) + aimPitch, 0f, -lean * 6f));
            }
            if (bUpperArmL.transform) leftArm.position = bUpperArmL.transform.position;
            if (bUpperArmR.transform) rightArm.position = bUpperArmR.transform.position;

            if (!HoldingWeapon)
            {
                SyncProxyArmFromRig(leftArm, leftElbow, leftHand, bUpperArmL.transform, bForearmL.transform, bHandL.transform);
                SyncProxyArmFromRig(rightArm, rightElbow, rightHand, bUpperArmR.transform, bForearmR.transform, bHandR.transform);
            }
        }

        private static void SyncProxyArmFromRig(
            Transform proxyShoulder, Transform proxyElbow, Transform proxyHand,
            Transform rigUpperArm, Transform rigForearm, Transform rigHand)
        {
            if (!proxyShoulder || !proxyElbow || !proxyHand || !rigUpperArm || !rigForearm || !rigHand) return;
            proxyShoulder.position = rigUpperArm.position;
            Vector3 upperDir = rigForearm.position - rigUpperArm.position;
            if (upperDir.sqrMagnitude > 0.0001f)
                proxyShoulder.rotation = Quaternion.FromToRotation(Vector3.down, upperDir.normalized);
            Vector3 lowerDir = rigHand.position - rigForearm.position;
            if (lowerDir.sqrMagnitude > 0.0001f)
                proxyElbow.rotation = Quaternion.FromToRotation(Vector3.down, lowerDir.normalized);
            proxyHand.localRotation = Quaternion.identity;
        }

        // Called by WeaponArmPoseSync (order 700) after Level04WeaponPose (order 600) solves proxy arm IK.
        internal void ApplyWeaponArmPoseToRig()
        {
            if (!usesRiggedModel || !HoldingWeapon) return;
            AlignRigArmToProxy(bUpperArmL.transform, bForearmL.transform, bHandL.transform, leftArm, leftElbow, leftHand);
            AlignRigArmToProxy(bUpperArmR.transform, bForearmR.transform, bHandR.transform, rightArm, rightElbow, rightHand);
        }

        private static void AlignRigArmToProxy(
            Transform rigUpperArm, Transform rigForearm, Transform rigHand,
            Transform proxyShoulder, Transform proxyElbow, Transform proxyHand)
        {
            if (!rigUpperArm || !rigForearm || !proxyShoulder || !proxyElbow || !proxyHand) return;
            AlignBoneAim(rigUpperArm, rigForearm, proxyElbow.position - proxyShoulder.position);
            if (rigHand != null)
                AlignBoneAim(rigForearm, rigHand, proxyHand.position - proxyElbow.position);
        }

        private static void ApplyBodyDelta(in RigBone bone, Quaternion bodySpaceDelta)
        {
            if (!bone.transform) return;
            bone.transform.localRotation = bone.restLocalRotation *
                                           (bone.invRestModelRotation * bodySpaceDelta * bone.restModelRotation);
        }

        private void ApplyFallbackPose(float speed, float crouch, bool prone, bool grounded, float lean)
        {
            float stride = Mathf.Sin(phase) * Mathf.Clamp01(speed / 4f) * (grounded ? 1f : 0f);
            hips.localPosition = new Vector3(0f, prone ? 0.36f : Mathf.Lerp(0.88f, 0.55f, crouch), 0f);
            hips.localRotation = Quaternion.Euler(prone ? 82f : crouch * 18f, 0f, 0f);
            chest.localPosition = new Vector3(lean * 0.075f, 0.28f, 0f);
            chest.localRotation = Quaternion.Euler(0f, 0f, -lean * 12f);
            head.localPosition = new Vector3(lean * 0.09f, 0.62f, 0f);
            head.localRotation = Quaternion.Euler(prone ? -65f : -crouch * 12f, 0f, -lean * 7f);
            if (HoldingWeapon && perspective)
                head.localRotation *= Quaternion.Euler(Mathf.Clamp(perspective.OrbitPitch * 0.25f, -15f, 15f), 0f, 0f);
            leftLeg.localRotation = Quaternion.Euler(prone ? -15f : crouch * -55f + stride * 28f, 0f, 0f);
            rightLeg.localRotation = Quaternion.Euler(prone ? 15f : crouch * -55f - stride * 28f, 0f, 0f);
            leftKnee.localRotation = rightKnee.localRotation = Quaternion.Euler(prone ? 20f : crouch * 95f, 0f, 0f);
            if (!HoldingWeapon)
            {
                leftArm.localRotation = Quaternion.Euler(prone ? -135f : -stride * 24f - crouch * 25f, 0f, prone ? -10f : -5f);
                rightArm.localRotation = Quaternion.Euler(prone ? -135f : stride * 24f - crouch * 25f, 0f, prone ? 10f : 5f);
                leftElbow.localRotation = rightElbow.localRotation = Quaternion.identity;
                leftHand.localRotation = rightHand.localRotation = Quaternion.identity;
            }
        }

#if UNITY_EDITOR
        // In First-Person Play Mode, PlayerPerspectiveRig sets ShadowCastingMode.ShadowsOnly so the body
        // never blocks the Game camera. Temporarily render the mesh for the Editor Scene View camera only,
        // then restore ShadowsOnly immediately after Scene View finishes rendering.
        private void HandleCameraPreCull(Camera cam)
        {
            if (!Application.isPlaying || cam == null || cam.cameraType != CameraType.SceneView) return;
            if (!body || !body.gameObject.activeInHierarchy || activeRenderers.Count == 0) return;

            sceneViewOverriddenRenderers.Clear();
            for (int i = 0; i < activeRenderers.Count; i++)
            {
                Renderer r = activeRenderers[i];
                if (r != null && r.enabled && r.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
                {
                    r.shadowCastingMode = ShadowCastingMode.On;
                    sceneViewOverriddenRenderers.Add(r);
                }
            }
        }

        private void HandleCameraPostRender(Camera cam)
        {
            if (cam == null || cam.cameraType != CameraType.SceneView) return;
            RestoreSceneViewOverrides();
        }

        private void RestoreSceneViewOverrides()
        {
            for (int i = 0; i < sceneViewOverriddenRenderers.Count; i++)
            {
                Renderer r = sceneViewOverriddenRenderers[i];
                if (r != null) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
            sceneViewOverriddenRenderers.Clear();
        }
#endif

        private void CleanupVisual()
        {
            if (body)
            {
                if (Application.isPlaying && perspective) perspective.RemoveBodyRenderers(body);
                body.gameObject.SetActive(false);
                foreach (Renderer renderer in body.GetComponentsInChildren<Renderer>(true))
                    renderer.sharedMaterials = Array.Empty<Material>();
                if (Application.isPlaying) Destroy(body.gameObject);
                else DestroyImmediate(body.gameObject);
                body = null;
            }
            modelRoot = null;
            usesRiggedModel = false;
            hips = chest = head = leftArm = rightArm = leftElbow = rightElbow = leftHand = rightHand = null;
            leftLeg = rightLeg = leftKnee = rightKnee = weaponAnchor = null;
            activeRenderers.Clear();
            if (art != null)
            {
                art.Dispose();
                art = null;
            }
        }

        private void OnDestroy()
        {
#if UNITY_EDITOR
            Camera.onPreCull -= HandleCameraPreCull;
            Camera.onPostRender -= HandleCameraPostRender;
            RestoreSceneViewOverrides();
#endif
            CleanupVisual();
        }

        [DefaultExecutionOrder(700)]
        private sealed class WeaponArmPoseSync : MonoBehaviour
        {
            private CompletePlayerWorkerAppearance owner;
            public void Bind(CompletePlayerWorkerAppearance appearance) => owner = appearance;
            private void LateUpdate()
            {
                if (owner != null) owner.ApplyWeaponArmPoseToRig();
            }
        }
    }
}
