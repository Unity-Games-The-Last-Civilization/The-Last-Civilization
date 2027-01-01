using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using C3TreasurePuzzle;
using SDGAdventure.SharedPlayer;
using SDGAdventure.CompletePlayer;

// Layered hard-surface first-person rifle, built as one reusable camera-attached
// object. No collider and no second camera; ADS still uses the existing camera.
[DefaultExecutionOrder(400)] // worker 200 -> camera rig 300 -> weapon and final hand solve
public sealed class EcoQuantumWeaponView : MonoBehaviour
{
    internal const float ReloadDuration = 1.35f;
    private const float MagazineRemovalStart = .18f;
    private Transform cameraMount;
    private GameObject rifle;
    private Transform muzzle;
    private Transform magazine;
    private Vector3 magazineHome;
    private bool reloadActive;
    private float reloadProgress;
    private readonly List<Material> ownedMaterials = new List<Material>();
    private bool lightingInThirdPerson;
    private Material holoRearLens;
    private Camera holoCamera;
    private static EcoQuantumWeaponView activeHoloView;
    // R5g measured from the supplied FBX marker-normalized coordinates.
    // Purely the game viewmodel geometry, not a gameplay hit calculation.
    private static readonly Vector3 HoloRearCenter=new Vector3(0f,.12748028f,-.00999931f);
    private const float HoloHalfHeight=.02089221f, HoloHalfWidth=.02797705f;
    internal static bool HolographicAimActive => activeHoloView &&
        activeHoloView.isActiveAndEnabled && activeHoloView.visible && activeHoloView.aiming &&
        !activeHoloView.UsesThirdPersonPresentation;
    private EcoQuantumShotVfx shotVfx;
    private C3M4A1ShotVfx realisticVfx;
    private bool pendingVisualShot, pendingSurface;
    private Vector3 pendingHit, pendingNormal;
    private Collider pendingCollider;
    private C3TreasurePuzzle.C3VisualBuilder visualArt;
    private bool visible, aiming;
    private float recoil, shotFlash, reloadGlow;
    private Light muzzleLight;
    private AudioSource fireAudio;
    private AudioClip fireClip;
    private Transform primaryGrip,supportGrip;
    private bool calibratedImported;
    private const float ImportedFpsScale=.78f, ImportedThirdScale=.52f;
    // R5e approved preview: independent camera-space composition, not player scale.
    private const float R5eFpsScale=.63f;
    internal bool UsesR5ePresentation => calibratedImported && cameraMount &&
        EcoAdventureRuntime.SupportsQuantumRifle(cameraMount.gameObject.scene);
    private float FpsScale => UsesR5ePresentation?R5eFpsScale:calibratedImported?ImportedFpsScale:1f;
    internal Vector3 FirstPersonTarget(bool ads)
    {
        if (!UsesR5ePresentation)
            return ads ? new Vector3(0f, -.20f, .52f) : new Vector3(.32f, -.29f, .55f);
        if (!ads) return new Vector3(.31f, -.24f, .65f);
        if (!holoRearLens || !holoCamera) return new Vector3(0f, -.095f, .58f);

        // Align the rear lens with the eye while keeping its rim beyond the near plane.
        float eyeRelief = Mathf.Max(.1537f, holoCamera.nearClipPlane + .05f);
        return Vector3.forward * eyeRelief - HoloRearCenter * R5eFpsScale;
    }
    private Transform fpsHands;
    private PlayerPerspectiveRig thirdPersonRig;
    private CompletePlayerWorkerAppearance worker;
    private C3FirstPersonController controller;
    private bool ownsPose;
    private bool thirdPerson;
    private float adsBlend;
    private readonly RaycastHit[] aimHits=new RaycastHit[48];
    private readonly RaycastHit[] clearanceHits=new RaycastHit[32];
    private readonly Collider[] firstPersonOverlaps=new Collider[32];
    private float obstructionBlend;
    private float firstPersonClearance; // visual-only; never modifies Shoot()
    public bool UsesThirdPersonPresentation => thirdPerson && visible && isActiveAndEnabled;
    public Vector3 VisualAimPoint { get; private set; }
    public Transform PrimaryGrip => primaryGrip;
    public Transform SupportGrip => supportGrip;

    public void AttachTo(Transform cameraTransform)
    {
        if (!cameraTransform) return;
        cameraMount=cameraTransform;holoCamera=cameraTransform.GetComponent<Camera>();
        transform.SetParent(cameraTransform,false);
        transform.localPosition=Vector3.zero;
        transform.localRotation=Quaternion.identity;
        if (!rifle) BuildRifle();
    }
    public void SetVisible(bool value)
    {
        visible=value;
        if (rifle) rifle.SetActive(value);
        if(!value)
        {
            ClearHoloReticle();
            ReleaseGripPose();
            pendingVisualShot=false;
            if(realisticVfx)realisticVfx.Clear();
        }
    }
    public void SetAiming(bool value) { aiming=value; }

    public void SetThirdPersonPresentation(PlayerPerspectiveRig rig,bool enabledValue,bool isAiming)
    {
        // Runtime calls this for BOTH modes; FPS ADS must update too.
        aiming=isAiming;
        if (viewmodelLight != null && lightingInThirdPerson != enabledValue)
        {
            lightingInThirdPerson = enabledValue;
            UpdateViewmodelLighting(!enabledValue);
        }
        if(enabledValue || !isAiming)ClearHoloReticle();
        if(!enabledValue || !rig || !visible || !rifle)
        {
            ReleaseGripPose();
            if(rifle)rifle.transform.localScale=Vector3.one*FpsScale;
            return;
        }
        thirdPersonRig=rig;thirdPerson=true;aiming=isAiming;
        if (!worker) worker = rig.GetComponent<CompletePlayerWorkerAppearance>();
        if (!controller) controller = rig.GetComponent<C3FirstPersonController>();
        // Parent handoff is immediate; final position/rotation have one writer
        // below, after this frame's camera collision/orbit correction.
        if(transform.parent!=rig.transform)transform.SetParent(rig.transform,true);
        // FPS wall clearance can leave the child rifle retracted/tilted.
        // Restore its neutral pose before applying third-person grip scaling.
        rifle.transform.localPosition=Vector3.zero;
        rifle.transform.localRotation=Quaternion.identity;
        rifle.transform.localScale=Vector3.one*(calibratedImported?ImportedThirdScale:.65f);
        // Level04WeaponPose owns that level's arms. In C3 the view also handles
        // cover clearance, lean and reload before the shared skeleton syncs.
        if (controller && worker && worker.isActiveAndEnabled)
        {
            worker.SetWeaponPoseOwner(this);
            ownsPose = true;
        }
    }

    private void LateUpdate()
    {
        shotFlash=Mathf.MoveTowards(shotFlash,0f,Time.deltaTime*12f);
        if(muzzleLight)muzzleLight.intensity=shotFlash*5f;
        // In the accepted FPS runtime UpdateViewmodel was never invoked.
        // Own the visual offset here after the runtime moves the camera mount;
        // third-person presentation keeps the existing arm/aim solver below.
        if(fpsHands)fpsHands.gameObject.SetActive(visible && !UsesThirdPersonPresentation);
        if(!UsesThirdPersonPresentation)
        {
            UpdateViewmodel();
            UpdateHoloReticle();
            FlushR5eShot();
            return;
        }
        ClearHoloReticle();
        if(!thirdPersonRig || !cameraMount)return;
        // The existing Level04 pose component solves its own grips at order 600.
        if (GetComponent<SDGAdventure.Level04.Level04WeaponPose>()) return;
        adsBlend=Mathf.MoveTowards(adsBlend,aiming?1f:0f,Time.deltaTime*6f);
        Vector3 position = thirdPersonRig.transform.position + Vector3.up * 1.3f +
            thirdPersonRig.CameraFlatRight * .22f + thirdPersonRig.CameraFlatForward * .35f;
        if (ownsPose && worker.HasWorker)
        {
            ShoulderRifle();
            Vector3 shoulders = (worker.LeftShoulder.position + worker.RightShoulder.position) * .5f;
            position = shoulders + thirdPersonRig.CameraFlatRight * Mathf.Lerp(.11f, .09f, adsBlend)
                + thirdPersonRig.CameraFlatForward * Mathf.Lerp(.39f, .37f, adsBlend)
                + Vector3.up * Mathf.Lerp(.045f, .065f, adsBlend);
        }
        Ray ray=new Ray(cameraMount.position,cameraMount.forward);
        float nearest=85f;
        int count=Physics.RaycastNonAlloc(ray,aimHits,nearest,~0,QueryTriggerInteraction.Ignore);
        // NonAlloc does not guarantee the nearest subset when full. Only that
        // exceptional case uses the same complete query as production Shoot.
        RaycastHit[] hits=count==aimHits.Length
            ? Physics.RaycastAll(ray,nearest,~0,QueryTriggerInteraction.Ignore) : aimHits;
        if(hits!=aimHits)count=hits.Length;
        for(int i=0;i<count;i++)
            if(hits[i].collider && !hits[i].transform.IsChildOf(thirdPersonRig.transform))
                nearest=Mathf.Min(nearest,hits[i].distance);
        VisualAimPoint=ray.GetPoint(nearest);
        Vector3 direction=VisualAimPoint-position;
        // A point behind the held model at very close range must not flip it
        // through the torso. This is visual-only; Shoot still uses its own ray.
        if(Vector3.Dot(direction,ray.direction)<.15f)direction=ray.direction;
        float lean = controller ? controller.VisualLeanAmount : 0f;
        Quaternion aimed=Quaternion.LookRotation(direction.normalized,Vector3.up)*
            Quaternion.Euler(0,0,-lean*12f);
        // This third-person rifle extends .66m beyond its grip. Near a wall,
        // camera-correct aim can put the *visual* barrel and hands inside
        // solid geometry. Detect obstruction from the actual weapon pivot,
        // ignoring the player's own controller, and move to a high-ready pose.
        // Shoot(), hit detection and camera aiming remain completely unchanged.
        float reach=rifle.transform.localScale.z*muzzle.localPosition.z;
        int clearanceCount=Physics.SphereCastNonAlloc(
            new Ray(position,aimed*Vector3.forward),.075f,clearanceHits,
            reach+.12f,~0,QueryTriggerInteraction.Ignore);
        float clearance=reach+.12f;
        for(int i=0;i<clearanceCount;i++)
        {
            Collider obstacle=clearanceHits[i].collider;
            if(obstacle && !obstacle.transform.IsChildOf(thirdPersonRig.transform))
                clearance=Mathf.Min(clearance,clearanceHits[i].distance);
        }
        float blocked=Mathf.Clamp01((reach+.12f-clearance)/.35f);
        obstructionBlend=Mathf.MoveTowards(obstructionBlend,blocked,Time.deltaTime*12f);
        Quaternion highReady=Quaternion.LookRotation(thirdPersonRig.CameraFlatForward,Vector3.up)*
            Quaternion.Euler(calibratedImported?25f:-80f,0f,-lean*12f);
        float pose = ReloadPose();
        Vector3 finalPosition=position-thirdPersonRig.CameraFlatForward*(.20f*obstructionBlend) - Vector3.up * (.16f * pose);
        Quaternion finalRotation=Quaternion.Slerp(aimed,highReady,obstructionBlend) * Quaternion.Euler(18f * pose, 0f, 25f * pose);
        if (ownsPose && worker.HasWorker)
        {
            // Keep both grips within the reach of the shared proxy arms.
            for (int i = 0; i < 5; i++)
            {
                finalPosition = FitGrip(finalPosition, finalRotation, worker.RightShoulder, worker.RightElbow, worker.RightHand, primaryGrip);
                finalPosition = FitGrip(finalPosition, finalRotation, worker.LeftShoulder, worker.LeftElbow, worker.LeftHand, supportGrip);
                if (rightArm != null)
                {
                    finalPosition = rightArm.Fit(finalPosition, finalRotation, primaryGrip, rifle.transform.localScale.x);
                    finalPosition = leftArm.Fit(finalPosition, finalRotation, supportGrip, rifle.transform.localScale.x);
                }
            }
        }
        transform.SetPositionAndRotation(finalPosition, finalRotation);
        if (ownsPose && worker.HasWorker)
        {
            SolveArm(worker.RightShoulder, worker.RightElbow, worker.RightHand, primaryGrip, 1);
            SolveArm(worker.LeftShoulder, worker.LeftElbow, worker.LeftHand, supportGrip, -1);
        }
        FlushR5eShot();
    }

    private Vector3 FitGrip(Vector3 position, Quaternion rotation, Transform shoulder, Transform elbow, Transform hand, Transform grip)
    {
        Vector3 offset = rotation * Vector3.Scale(grip.localPosition, rifle.transform.localScale);
        float reach = elbow.localPosition.magnitude + hand.localPosition.magnitude - .025f;
        return shoulder.position + Vector3.ClampMagnitude(position + offset - shoulder.position, reach) - offset;
    }

    private void SolveArm(Transform shoulder, Transform elbow, Transform hand, Transform grip, int side)
    {
        float upper = elbow.localPosition.magnitude;
        float lower = hand.localPosition.magnitude;
        Vector3 delta = grip.position - shoulder.position;
        float distance = Mathf.Clamp(delta.magnitude, .03f, upper + lower - .002f);
        Vector3 direction = delta.sqrMagnitude > .0001f ? delta.normalized : thirdPersonRig.CameraFlatForward;
        Vector3 pole = Vector3.ProjectOnPlane(thirdPersonRig.CameraFlatRight * side - Vector3.up * .35f
            - thirdPersonRig.CameraFlatForward * .15f, direction);
        if (pole.sqrMagnitude < .0001f) pole = Vector3.ProjectOnPlane(Vector3.up, direction);
        float along = (upper * upper - lower * lower + distance * distance) / (2f * distance);
        float height = Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
        Vector3 bend = direction * along + pole.normalized * height;
        shoulder.rotation = Quaternion.FromToRotation(Vector3.down, bend);
        elbow.rotation = Quaternion.FromToRotation(Vector3.down, direction * distance - bend);
        hand.rotation = grip.rotation;
    }

    private void ReleaseGripPose()
    {
        if (ownsPose && worker)
        {
            rightArm?.Release();
            leftArm?.Release();
            worker.SetWeaponPoseOwner(null);
        }
        ownsPose = false;
        thirdPerson=false;thirdPersonRig=null;adsBlend=0f;obstructionBlend=0f;
    }

    private void OnDisable()
    {
        ClearHoloReticle();
        EndReload();
        ReleaseGripPose();
        if(shotVfx)shotVfx.Clear();
        if(realisticVfx)realisticVfx.Clear();
        pendingVisualShot=false;
        pendingCollider=null;
        if(muzzleLight)muzzleLight.intensity=0f;
    }
    private void BuildRifle()
    {
        visualArt=new C3TreasurePuzzle.C3VisualBuilder();

        rifle=new GameObject("Eco Quantum Projector / modular receiver");
        rifle.transform.SetParent(transform,false);
        Transform root=rifle.transform;
        visualArt.QuantumRifle(root,1f,ShadowCastingMode.Off);
        magazine = root.Find("ReclaimedQuantumRifle_Visual/Magazine");
        // FBX import nests mesh transforms under the model root.
        if (!magazine)
            foreach (Transform item in root.GetComponentsInChildren<Transform>(true))
                if (item.name == "Magazine") { magazine = item; break; }
        if (magazine) magazineHome = magazine.localPosition;
        primaryGrip=new GameObject("V11_PrimaryGrip_Visual").transform;
        primaryGrip.SetParent(root,false);primaryGrip.localPosition=new Vector3(.02f,-.18f,-.13f);
        supportGrip=new GameObject("V11_SupportGrip_Visual").transform;
        supportGrip.SetParent(root,false);supportGrip.localPosition=new Vector3(-.13f,-.10f,.18f);
        supportGrip.localRotation=Quaternion.Euler(90,0,0);
        muzzle=new GameObject("Energy muzzle").transform;
        muzzle.SetParent(root,false); muzzle.localPosition=new Vector3(0,.012f,1.02f);
        Transform importedVisual=root.Find("ReclaimedQuantumRifle_Visual");
        Transform markedPrimary=C3VisualBuilder.FindRifleMarker(importedVisual,"R3_PrimaryGrip");
        Transform markedSupport=C3VisualBuilder.FindRifleMarker(importedVisual,"R3_SupportGrip");
        Transform markedMuzzle=C3VisualBuilder.FindRifleMarker(importedVisual,"R3_Muzzle");
        calibratedImported=markedPrimary && markedSupport && markedMuzzle;
        if(calibratedImported)
        {
            primaryGrip.localPosition=root.InverseTransformPoint(markedPrimary.position);
            Vector3 leftGrip=root.InverseTransformPoint(markedSupport.position);
            leftGrip.x=-Mathf.Abs(leftGrip.x);
            supportGrip.localPosition=leftGrip;
            muzzle.localPosition=root.InverseTransformPoint(markedMuzzle.position);
            rifle.transform.localScale=Vector3.one*FpsScale;
            if(UsesR5ePresentation)BuildHeldPalette(importedVisual);
            BuildFirstPersonHands(root);
        }
        if (UsesR5ePresentation && C3M4A1ShotVfx.IsLevel03(cameraMount.gameObject.scene))
            realisticVfx = gameObject.AddComponent<C3M4A1ShotVfx>();
        if(!realisticVfx || !realisticVfx.Ready)
        {
            shotVfx=gameObject.AddComponent<EcoQuantumShotVfx>();
            GameObject light=new GameObject("Muzzle discharge light");
            light.transform.SetParent(muzzle,false);
            muzzleLight=light.AddComponent<Light>();
            muzzleLight.type=LightType.Point; muzzleLight.range=3f;
            muzzleLight.intensity=0f; muzzleLight.color=new Color(.15f,.85f,1f);
            muzzleLight.shadows=LightShadows.None;
        }
        if (!C3LevelAudio.HandlesWeaponAudio(gameObject.scene))
        {
            fireAudio=rifle.AddComponent<AudioSource>();
            fireAudio.playOnAwake=false;
            fireAudio.spatialBlend=0f;
            fireAudio.volume=.21f;
            fireClip = CreateDischargeClip();
        }
    }

    private void BuildHeldPalette(Transform importedVisual)
    {
        // The approved preview used graphite tones. Clone only the held
        // renderer materials for both views; pickup, workshop and FBX stay R3.
        var clones=new Dictionary<Material,Material>();
        Shader holoShader=Resources.Load<Shader>("C3M4A1_R5g_HoloSight");
        if(!holoShader || !holoShader.isSupported)
            Debug.LogError("Level03 R5g holographic sight shader unavailable; retaining previous optic.",this);
        foreach(Renderer renderer in importedVisual.GetComponentsInChildren<Renderer>(true))
        {
            Material[] original=renderer.sharedMaterials;
            Material[] preview=(Material[])original.Clone();
            for(int i=0;i<preview.Length;i++)
            {
                Material source=original[i];
                if(!source || !source.HasProperty("_Color"))continue;
                if(holoShader && holoShader.isSupported &&
                    (source.name=="Glass_Window_Generic_Grey__1" || source.name=="Glass_Window_Generic_Grey__2"))
                {
                    bool rear=source.name=="Glass_Window_Generic_Grey__1";
                    if(!clones.TryGetValue(source,out Material glass))
                    {
                        glass=new Material(holoShader){name=source.name+" (R5g clear optic)"};
                        glass.renderQueue=rear?3001:3000;
                        glass.SetColor("_GlassTint",new Color(.16f,.32f,.29f,rear?.042f:.032f));
                        glass.SetFloat("_ReticleEnabled",0f);
                        glass.SetFloat("_RingRadius",.015f);
                        clones.Add(source,glass);ownedMaterials.Add(glass);
                    }
                    if(rear)holoRearLens=glass;
                    preview[i]=glass;
                    continue;
                }
                if(!clones.TryGetValue(source,out Material clone))
                {
                    clone=new Material(source){name=source.name+" (R5e FPS)"};
                    string name=source.name.ToLowerInvariant();
                    Color color=new Color(.23f,.25f,.26f);
                    float metal=.58f, smooth=.55f;
                    if(name.Contains("glass")){color=new Color(.20f,.25f,.29f);metal=.12f;smooth=.78f;}
                    else if(name.Contains("plastic") || name.Contains("rubber") || name.Contains("tire"))
                    {color=new Color(.14f,.16f,.15f);metal=.04f;smooth=.24f;}
                    else if(name.Contains("scope")){color=new Color(.20f,.21f,.20f);metal=.35f;smooth=.52f;}
                    else if(name.Contains("aluminum")){color=new Color(.38f,.40f,.42f);metal=.70f;smooth=.60f;}
                    else if(name.Contains("emissive")){color=new Color(.30f,.18f,.12f);metal=.20f;smooth=.50f;}
                    clone.color=color;
                    if(clone.HasProperty("_Metallic"))clone.SetFloat("_Metallic",metal);
                    if(clone.HasProperty("_Glossiness"))clone.SetFloat("_Glossiness",smooth);
                    if (clone.HasProperty("_EmissionColor")) clone.SetColor("_EmissionColor", Color.black);
                    clone.DisableKeyword("_EMISSION");
                    clones.Add(source,clone);ownedMaterials.Add(clone);
                }
                preview[i]=clone;
            }
            renderer.sharedMaterials = preview;
        }
    }

    private void ClearHoloReticle()
    {
        if(holoRearLens)holoRearLens.SetFloat("_ReticleEnabled",0f);
        if(activeHoloView==this)activeHoloView=null;
    }

    // In-game ring projection is clipped by the original rear glass mesh.
    // The radius follows the projected aperture; no external HUD overlay.
    internal static float HoloRingRadius(float halfWidth,float halfHeight,float centerOffsetX,float centerOffsetY)
    {
        float aperture=System.Math.Min(halfWidth,halfHeight);
        float radius=aperture*.64f;
        float margin=System.Math.Min(halfWidth-System.Math.Abs(centerOffsetX),
            halfHeight-System.Math.Abs(centerOffsetY));
        return radius>=.003f && margin>=radius*1.15f ? radius : 0f;
    }

    private void UpdateHoloReticle()
    {
        if(!holoRearLens || !holoCamera || !UsesR5ePresentation ||
            !visible || !aiming || reloadActive || UsesThirdPersonPresentation)
        {ClearHoloReticle();return;}
        Transform r=rifle.transform;
        Vector3 c=holoCamera.WorldToViewportPoint(r.TransformPoint(HoloRearCenter));
        Vector3 top=holoCamera.WorldToViewportPoint(r.TransformPoint(HoloRearCenter+Vector3.up*HoloHalfHeight));
        Vector3 bottom=holoCamera.WorldToViewportPoint(r.TransformPoint(HoloRearCenter-Vector3.up*HoloHalfHeight));
        Vector3 right=holoCamera.WorldToViewportPoint(r.TransformPoint(HoloRearCenter+Vector3.right*HoloHalfWidth));
        Vector3 left=holoCamera.WorldToViewportPoint(r.TransformPoint(HoloRearCenter-Vector3.right*HoloHalfWidth));
        if(c.z<=holoCamera.nearClipPlane || top.z<=holoCamera.nearClipPlane || bottom.z<=holoCamera.nearClipPlane ||
            right.z<=holoCamera.nearClipPlane || left.z<=holoCamera.nearClipPlane)
        {ClearHoloReticle();return;}
        float aspect=holoCamera.aspect;
        float radius=HoloRingRadius(Mathf.Abs(right.x-left.x)*.5f*aspect,
            Mathf.Abs(top.y-bottom.y)*.5f,(c.x-.5f)*aspect,c.y-.5f);
        if(radius<=0f){ClearHoloReticle();return;}
        holoRearLens.SetFloat("_RingRadius",radius);
        holoRearLens.SetFloat("_ReticleEnabled",1f);
        activeHoloView=this;
    }

    // The arm-only mesh keeps the FBX bind poses and submesh order. The full
    // body remains under the perspective rig and never enters the viewmodel.
    private Arm rightArm, leftArm, fpsRight, fpsLeft;
    private Transform chest, neck;

    // The shared locomotion pass restores the spine every frame. Offset only
    // the upper torso for a shouldered stance, keeping the head facing aim.
    private void ShoulderRifle()
    {
        if (!chest || !neck) return;
        Quaternion headDirection = neck.rotation;
        chest.rotation = Quaternion.AngleAxis(32f, Vector3.up) * chest.rotation;
        neck.rotation = headDirection;
        worker.RightShoulder.position = rightArm.upper.position;
        worker.LeftShoulder.position = leftArm.upper.position;
    }

    private void BuildFirstPersonHands(Transform root)
    {
        worker = cameraMount.GetComponentInParent<CompletePlayerWorkerAppearance>();
        if (!worker) return;
        var mesh = Resources.Load<Mesh>("C3SharedArms");
        foreach (var skin in worker.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (!skin.sharedMesh || skin.sharedMesh.name != "main body.001") continue;
            var bones = skin.bones;
            if (!mesh || bones.Length != mesh.bindposes.Length) break;
            chest = System.Array.Find(bones, t => t.name == "spine.002");
            neck = System.Array.Find(bones, t => t.name == "spine.004");
            rightArm = new Arm(bones, 1);
            leftArm = new Arm(bones, -1);
            fpsHands = visualArt.Group(root, "C3_SharedArms", Vector3.zero);
            var copies = new Dictionary<string, Transform>();
            foreach (var arm in new[] { rightArm, leftArm })
            {
                Transform copy = Instantiate(arm.upper, fpsHands, false);
                copy.name = arm.upper.name;
                copy.localScale = arm.upper.lossyScale;
                foreach (var bone in copy.GetComponentsInChildren<Transform>(true))
                    copies.Add(bone.name, bone);
            }
            var mapped = System.Array.ConvertAll(bones, bone =>
                copies.TryGetValue(bone.name, out var copy) ? copy : fpsHands);
            fpsRight = new Arm(mapped, 1);
            fpsLeft = new Arm(mapped, -1);
            var sleeves = fpsHands.gameObject.AddComponent<SkinnedMeshRenderer>();
            sleeves.sharedMesh = mesh;
            sleeves.bones = mapped;
            sleeves.rootBone = fpsHands;
            sleeves.sharedMaterials = skin.sharedMaterials;
            sleeves.updateWhenOffscreen = true;
            sleeves.shadowCastingMode = ShadowCastingMode.Off;
            if (C3M4A1ShotVfx.IsLevel03(cameraMount.gameObject.scene))
                gameObject.AddComponent<FinalGrip>().view = this;
            else
                PrepareViewmodelLighting(root);
            return;
        }
        Debug.LogError("M4A1 requires the CompletePlayer arm mesh and matching skeleton.", this);
    }

    // CompletePlayer copies proxy directions at order 700. Its proxies have
    // different lengths and no palm orientation. Finish on the actual bones.
    [DefaultExecutionOrder(750)]
    private sealed class FinalGrip : MonoBehaviour
    {
        internal EcoQuantumWeaponView view;
        private void LateUpdate()
        {
            if (!view || !view.ownsPose || !view.UsesThirdPersonPresentation) return;
            view.rightArm.Pose(view.primaryGrip, false);
            view.leftArm.Pose(view.supportGrip, false);
        }
    }

    private sealed class Arm
    {
        internal readonly Transform upper;
        private readonly Transform elbow, wrist;
        private readonly int side;
        private readonly List<(Transform bone, Quaternion rest, Quaternion curled)> fingers = new();

        internal Arm(Transform[] bones, int side)
        {
            this.side = side;
            string suffix = side > 0 ? ".R" : ".L";
            upper = System.Array.Find(bones, t => t.name == "upper_arm" + suffix);
            elbow = System.Array.Find(bones, t => t.name == "forearm" + suffix);
            wrist = System.Array.Find(bones, t => t.name == "hand" + suffix);
            foreach (var t in wrist.GetComponentsInChildren<Transform>())
            {
                if (!t.name.StartsWith("f_")) continue;
                float curl = t.name.Contains(".01.") ? 53f : 40f;
                fingers.Add((t, t.localRotation, t.localRotation * Quaternion.Euler(curl, 0, 0)));
            }
        }

        internal void Release()
        {
            foreach (var finger in fingers)
                if (finger.bone) finger.bone.localRotation = finger.rest;
        }

        // Offsets from the authored marker to the wrist, in character metres.
        private Vector3 WristOffset => side > 0 ? new Vector3(.038f, -.012f, -.098f)
            : new Vector3(-.024f, -.05f, -.108f);

        internal Vector3 Fit(Vector3 pivot, Quaternion rotation, Transform grip, float scale)
        {
            Vector3 offset = rotation * (grip.localPosition * scale + WristOffset);
            float reach = Vector3.Distance(upper.position, elbow.position)
                + Vector3.Distance(elbow.position, wrist.position) - .012f;
            return upper.position + Vector3.ClampMagnitude(pivot + offset - upper.position, reach) - offset;
        }

        internal void Pose(Transform grip, bool fps)
        {
            Transform gun = grip.parent;
            Vector3 target = grip.position + gun.rotation * WristOffset * (fps ? gun.lossyScale.x : 1f);
            float a = Vector3.Distance(upper.position, elbow.position);
            float b = Vector3.Distance(elbow.position, wrist.position);
            Vector3 pole = gun.right * side * .45f - gun.up - gun.forward * .4f;
            if (fps)
            {
                Vector3 back = (gun.right * side * .7f - gun.up * 1.1f - gun.forward * 1.4f).normalized;
                upper.position = target + back * (a + b) * .94f;
            }
            Vector3 delta = target - upper.position;
            float d = Mathf.Clamp(delta.magnitude, Mathf.Abs(a - b) + .001f, a + b - .001f);
            float along = (a * a - b * b + d * d) / (2 * d);
            Vector3 bend = Vector3.ProjectOnPlane(pole, delta).normalized;
            Vector3 joint = upper.position + delta.normalized * along
                + bend * Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
            upper.rotation = Quaternion.LookRotation(gun.forward, joint - upper.position);
            upper.rotation = Quaternion.FromToRotation(elbow.position - upper.position, joint - upper.position) * upper.rotation;
            elbow.rotation = Quaternion.LookRotation(gun.up, target - elbow.position);
            elbow.rotation = Quaternion.FromToRotation(wrist.position - elbow.position, target - elbow.position) * elbow.rotation;
            wrist.rotation = Quaternion.LookRotation(gun.up, gun.forward);
            foreach (var finger in fingers) finger.bone.localRotation = finger.curled;
        }
    }

    // Supply a local light probe for the dark Level04 entrance. Only the held
    // rifle and its hands use it. No scene lights or shared materials are edited.
    private MaterialPropertyBlock viewmodelLight;
    private Renderer[] viewmodelRenderers;

    private void PrepareViewmodelLighting(Transform root)
    {
        viewmodelLight = new MaterialPropertyBlock();
        viewmodelRenderers = root.GetComponentsInChildren<Renderer>(true);
        UpdateViewmodelLighting(true);
    }

    private void UpdateViewmodelLighting(bool firstPerson)
    {
        if (viewmodelLight == null) return;
        if (firstPerson)
        {
            var probe = new SphericalHarmonicsL2();
            probe.AddAmbientLight(new Color(.35f, .35f, .35f));
            probe.AddDirectionalLight(cameraMount.TransformDirection(new Vector3(-.5f, .8f, -.4f).normalized),
                Color.white, 1.2f);
            viewmodelLight.CopySHCoefficientArraysFrom(new[] { probe });
        }
        foreach (Renderer renderer in viewmodelRenderers)
        {
            if (!renderer) continue;
            renderer.lightProbeUsage = firstPerson ? LightProbeUsage.CustomProvided : LightProbeUsage.BlendProbes;
            renderer.SetPropertyBlock(firstPerson ? viewmodelLight : null);
        }
    }

    private void UpdateFirstPersonSleeves()
    {
        if (!fpsHands || !fpsHands.gameObject.activeInHierarchy) return;
        fpsRight.Pose(primaryGrip, true);
        fpsLeft.Pose(supportGrip, true);
    }
    internal static AudioClip CreateDischargeClip()
    {
        // Original synthesised arcade pulse: no external sample dependency.
        const int samples=6615;
        float[] data=new float[samples];
        for(int i=0;i<samples;i++)
        {
            float t=i/44100f;
            float envelope=Mathf.Exp(-t*31f);
            data[i]=Mathf.Sin(2f*Mathf.PI*(425f*t+1500f*t*t))*.22f*envelope;
        }
        AudioClip clip=AudioClip.Create("EcoQuantumDischarge",samples,1,44100,false);
        clip.SetData(data,0);
        return clip;
    }
    public void UpdateViewmodel()
    {
        if (!rifle || !cameraMount || !visible) return;
        if(UsesR5ePresentation)recoil*=Mathf.Exp(-Time.deltaTime*13f);
        else recoil=Mathf.MoveTowards(recoil,0f,Time.deltaTime*4f);
        // EcoAdventureRuntime already owns the FPS hip/ADS camera offset.
        // An additional +.59m here would push the 1.02m barrel through walls.
        float pose = ReloadPose();
        bool r5e=UsesR5ePresentation;
        Vector3 target=new Vector3(-.08f * pose,-.18f * pose,-recoil*(r5e?.05f:.14f));
        float clear=FirstPersonForwardClearance();
        firstPersonClearance=clear;
        // The muzzle is 1.02m ahead of the rifle pivot. Account for the
        // camera-mounted parent offset, not just the child model position.
        // Retraction is immediate toward an obstruction and smooth on release,
        // so rapid movement into cover never leaves a barrel inside the wall.
        float mountForward=Vector3.Dot(transform.position-cameraMount.position,cameraMount.forward);
        float maximumLocalZ=clear-mountForward-muzzle.localPosition.z*rifle.transform.localScale.z-.10f;
        target.z=Mathf.Min(target.z,maximumLocalZ);
        Vector3 smooth=Vector3.Lerp(rifle.transform.localPosition,target,Time.deltaTime*13f);
        smooth.z=Mathf.Min(smooth.z,target.z);
        rifle.transform.localPosition=smooth;
        Quaternion desired=r5e
            ? Quaternion.Euler(-recoil*2.6f+(aiming?0f:-3.7f)+18f*pose,aiming?0f:-10.3f,28f*pose)
            : Quaternion.Euler(-recoil*7f+18f*pose,aiming?0f:-7f,(aiming?0f:-2.5f)+28f*pose);
        rifle.transform.localRotation=Quaternion.Slerp(rifle.transform.localRotation,desired,Time.deltaTime*13f);
        UpdateFirstPersonSleeves();
    }

    private float FirstPersonForwardClearance()
    {
        const float maxDistance=2.0f;
        const float weaponRadius=.26f;
        float closest=maxDistance;
        CharacterController owner=cameraMount.GetComponentInParent<CharacterController>();
        Transform bodyRoot=owner?owner.transform:cameraMount.root;
        Vector3 origin=cameraMount.position;
        // Sphere casts do not report geometry already overlapping their
        // starting sphere (e.g. the camera extremely close to a wall).
        int overlaps=Physics.OverlapSphereNonAlloc(origin,weaponRadius,
            firstPersonOverlaps,~0,QueryTriggerInteraction.Ignore);
        for(int i=0;i<overlaps;i++)
        {
            Collider collider=firstPersonOverlaps[i];
            if(collider && !collider.transform.IsChildOf(bodyRoot))
                return 0f;
        }
        Ray ray=new Ray(origin,cameraMount.forward);
        int count=Physics.SphereCastNonAlloc(ray,weaponRadius,
            clearanceHits,maxDistance,~0,QueryTriggerInteraction.Ignore);
        // When the fixed buffer is full, use the complete query rather than
        // silently missing a nearer wall (NonAlloc results are not sorted).
        RaycastHit[] hits=count==clearanceHits.Length
            ?Physics.SphereCastAll(ray,weaponRadius,maxDistance,~0,QueryTriggerInteraction.Ignore)
            :clearanceHits;
        if(hits!=clearanceHits)count=hits.Length;
        for(int i=0;i<count;i++)
        {
            Collider collider=hits[i].collider;
            if(collider && !collider.transform.IsChildOf(bodyRoot))
                closest=Mathf.Min(closest,hits[i].distance);
        }
        return closest;
    }
    public void OnShot(Vector3 hitPosition) => OnShot(hitPosition,true);
    public void OnShot(Vector3 hitPosition,bool surfaceHit) => OnShot(hitPosition,surfaceHit,null,Vector3.zero);
    public void OnShot(Vector3 hitPosition,bool surfaceHit,Collider hitCollider,Vector3 hitNormal)
    {
        bool realistic=UsesR5ePresentation && realisticVfx && realisticVfx.Ready;
        if(!visible || !cameraMount || (!shotVfx && !realistic)) return;
        recoil=Mathf.Min(1f,recoil+(realistic?1f:.53f));
        shotFlash=1f;
        if(fireAudio && fireClip)fireAudio.PlayOneShot(fireClip);
        if(realistic)
        {
            // Accepted gameplay shot only. Defer visuals until the final camera,
            // parent, recoil and grip transforms have been solved this frame.
            pendingVisualShot=true;pendingHit=hitPosition;pendingSurface=surfaceHit;
            pendingCollider=hitCollider;pendingNormal=hitNormal;
            return;
        }
        Vector3 origin=muzzle ? muzzle.position : cameraMount.position+cameraMount.forward*.4f;
        CharacterController owner=cameraMount.GetComponentInParent<CharacterController>();
        shotVfx.Fire(cameraMount.position,origin,hitPosition,owner?owner.transform:cameraMount.root,surfaceHit);
    }
    private void FlushR5eShot()
    {
        if(!pendingVisualShot)return;
        pendingVisualShot=false;
        if(visible && UsesR5ePresentation && realisticVfx && realisticVfx.Ready)
        {
            CharacterController owner=cameraMount.GetComponentInParent<CharacterController>();
            realisticVfx.Fire(cameraMount,muzzle,owner?owner.transform:cameraMount.root,
                pendingHit,pendingSurface,pendingCollider,pendingNormal);
        }
        pendingCollider=null;
    }
    private float ReloadPose()
    {
        if (!reloadActive) return 0f;
        return Mathf.SmoothStep(0f, 1f, Mathf.Min(reloadProgress / .18f, (1f - reloadProgress) / .2f));
    }
    public void BeginReload() { reloadActive = true; SetReloadProgress(0f); }
    public void SetReloadProgress(float progress)
    {
        reloadProgress = Mathf.Clamp01(progress);
        if (reloadActive && reloadProgress >= MagazineRemovalStart && reloadProgress < 1f)
            C3LevelAudio.UpdateQuantumReload((reloadProgress - MagazineRemovalStart) * ReloadDuration,
                (1f - MagazineRemovalStart) * ReloadDuration);
        if (!magazine) return;
        // The same model represents the spent cell leaving and a fresh cell entering.
        float displacement = reloadProgress < .48f
            ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(MagazineRemovalStart, .45f, reloadProgress))
            : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.55f, .82f, reloadProgress));
        magazine.gameObject.SetActive(reloadProgress < .45f || reloadProgress >= .55f);
        Vector3 slide=new Vector3(-.10f,-.32f,0f);
        if(calibratedImported)
            slide=magazine.parent.InverseTransformVector(rifle.transform.TransformVector(slide));
        magazine.localPosition=magazineHome+slide*displacement;
    }
    public void EndReload()
    {
        if (reloadActive) C3LevelAudio.StopQuantumReload();
        reloadActive = false; reloadProgress = 0f;
        if (magazine) { magazine.gameObject.SetActive(true); magazine.localPosition = magazineHome; }
    }
    public void OnReload()
    {
        if(fireAudio && fireClip)fireAudio.PlayOneShot(fireClip,.3f);
    }
    private void OnDestroy()
    {
        ClearHoloReticle();
        ReleaseGripPose();
        if(shotVfx)Destroy(shotVfx);
        if(realisticVfx)Destroy(realisticVfx);
        if(rifle)
        {
            rifle.SetActive(false);
            foreach(Renderer renderer in rifle.GetComponentsInChildren<Renderer>(true))
                renderer.sharedMaterials=System.Array.Empty<Material>();
            Destroy(rifle);
        }
        foreach(Material m in ownedMaterials) if(m) Destroy(m);
        if(fireClip) Destroy(fireClip);
        if(visualArt!=null)visualArt.Dispose();
    }
}
