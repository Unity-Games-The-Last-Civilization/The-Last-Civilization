using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using C3TreasurePuzzle;
using SDGAdventure.SharedPlayer;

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
    private sealed class FpsPaletteSlot
    {
        public Renderer Renderer;
        public Material[] Original, Preview;
    }
    private readonly List<FpsPaletteSlot> fpsPalette = new List<FpsPaletteSlot>();
    private bool fpsPaletteApplied;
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
        C3M4A1ShotVfx.IsLevel03(cameraMount.gameObject.scene);
    private float FpsScale => UsesR5ePresentation?R5eFpsScale:calibratedImported?ImportedFpsScale:1f;
    internal Vector3 FirstPersonTarget(bool ads) => UsesR5ePresentation
        ? (ads?new Vector3(0f,holoRearLens?-HoloRearCenter.y*R5eFpsScale:-.095f,.58f):new Vector3(.31f,-.24f,.65f))
        : (ads?new Vector3(0f,-.20f,.52f):new Vector3(.32f,-.29f,.55f));
    private Transform fpsHands, fpsRightSleeve, fpsLeftSleeve;
    private PlayerPerspectiveRig thirdPersonRig;
    private C3TreasurePuzzle.C3WorkerAppearance worker;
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
        ApplyFpsPalette(UsesR5ePresentation && !enabledValue);
        if(enabledValue || !isAiming)ClearHoloReticle();
        if(!enabledValue || !rig || !visible || !rifle)
        {
            ReleaseGripPose();
            if(rifle)rifle.transform.localScale=Vector3.one*FpsScale;
            return;
        }
        thirdPersonRig=rig;thirdPerson=true;aiming=isAiming;
        if(!worker)worker=rig.GetComponent<C3TreasurePuzzle.C3WorkerAppearance>();
        // Parent handoff is immediate; final position/rotation have one writer
        // below, after this frame's camera collision/orbit correction.
        if(transform.parent!=rig.transform)transform.SetParent(rig.transform,true);
        // FPS wall clearance can leave the child rifle retracted/tilted.
        // Restore its neutral pose before applying third-person grip scaling.
        rifle.transform.localPosition=Vector3.zero;
        rifle.transform.localRotation=Quaternion.identity;
        rifle.transform.localScale=Vector3.one*(calibratedImported?ImportedThirdScale:.65f);
        if(worker && worker.isActiveAndEnabled)worker.SetWeaponPresentation(this,true);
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
        adsBlend=Mathf.MoveTowards(adsBlend,aiming?1f:0f,Time.deltaTime*6f);
        Transform anchor=worker?worker.PrepareWeaponAnchor(thirdPersonRig.CameraFlatForward,adsBlend,calibratedImported):null;
        Vector3 position=anchor?anchor.position:thirdPersonRig.transform.position+Vector3.up*1.3f+
            thirdPersonRig.CameraFlatRight*.22f+thirdPersonRig.CameraFlatForward*.35f;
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
        float lean=worker?worker.WeaponLeanAmount:0f;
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
        if(calibratedImported && worker)
            finalPosition=worker.FitWeaponAnchor(finalPosition, finalRotation, ImportedThirdScale,
                primaryGrip.localPosition, supportGrip.localPosition);
        transform.SetPositionAndRotation(finalPosition, finalRotation);
        if(worker)worker.ApplyWeaponHands(this,primaryGrip,supportGrip);
        FlushR5eShot();
    }

    private void ReleaseGripPose()
    {
        if(worker)worker.SetWeaponPresentation(this,false);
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
            if(UsesR5ePresentation)BuildFpsPalette(importedVisual);
            BuildFirstPersonHands(root);
        }
        if(UsesR5ePresentation)realisticVfx=gameObject.AddComponent<C3M4A1ShotVfx>();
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

    private void BuildFpsPalette(Transform importedVisual)
    {
        // The approved preview used graphite tones. Clone only the held FPS
        // renderer materials; third person, pickup, workshop and FBX stay R3.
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
                    if(clone.HasProperty("_EmissionColor"))clone.SetColor("_EmissionColor",Color.black);
                    clone.DisableKeyword("_EMISSION");
                    clones.Add(source,clone);ownedMaterials.Add(clone);
                }
                preview[i]=clone;
            }
            fpsPalette.Add(new FpsPaletteSlot{Renderer=renderer,Original=original,Preview=preview});
        }
        ApplyFpsPalette(true);
    }

    private void ApplyFpsPalette(bool value)
    {
        if(fpsPaletteApplied==value || fpsPalette.Count==0)return;
        foreach(FpsPaletteSlot slot in fpsPalette)
            if(slot.Renderer)slot.Renderer.sharedMaterials=value?slot.Preview:slot.Original;
        fpsPaletteApplied=value;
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
        if(!holoRearLens || !holoCamera || !UsesR5ePresentation || !fpsPaletteApplied ||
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

    private void BuildFirstPersonHands(Transform root)
    {
        fpsHands=visualArt.Group(root,"R3_FirstPersonHands",Vector3.zero);
        if(UsesR5ePresentation)
        {
            // Small graphite work gloves and amber sleeves; visual-only held model.
            // Palms follow the existing calibrated grip markers, not camera space.
            Vector3 right=primaryGrip.localPosition+new Vector3(.018f,-.016f,-.03f);
            Vector3 left=supportGrip.localPosition+new Vector3(-.018f,-.035f,.035f);
            visualArt.Part(fpsHands,"R5e_RightPalm",right,new Vector3(.135f,.185f,.145f),"dark",PrimitiveType.Sphere);
            visualArt.Part(fpsHands,"R5e_LeftPalm",left,new Vector3(.125f,.13f,.225f),"dark",PrimitiveType.Sphere);
            for(int i=0;i<4;i++)
            {
                visualArt.Part(fpsHands,"R5e_RightFinger_"+i,right+new Vector3(-.042f,.049f-i*.032f,.043f),
                    new Vector3(.058f,.037f,.098f),"dark",PrimitiveType.Sphere,new Vector3(0,-20,0));
                visualArt.Part(fpsHands,"R5e_LeftFinger_"+i,left+new Vector3(.048f,.060f,-.077f+i*.048f),
                    new Vector3(.067f,.092f,.041f),"dark",PrimitiveType.Sphere,new Vector3(0,0,-24));
            }
            var sleeveMaterial=new Material(visualArt.Paint("yellow")){name="R5e amber work sleeve",color=new Color(.48f,.31f,.08f)};
            ownedMaterials.Add(sleeveMaterial);
            fpsRightSleeve=visualArt.Part(fpsHands,"RightSleeve",Vector3.zero,Vector3.one,"yellow",PrimitiveType.Capsule);
            fpsLeftSleeve=visualArt.Part(fpsHands,"LeftSleeve",Vector3.zero,Vector3.one,"yellow",PrimitiveType.Capsule);
            fpsRightSleeve.GetComponent<Renderer>().sharedMaterial=sleeveMaterial;
            fpsLeftSleeve.GetComponent<Renderer>().sharedMaterial=sleeveMaterial;
        }
        else
        {
            visualArt.Part(fpsHands,"RightGlove",primaryGrip.localPosition,new Vector3(.13f,.14f,.12f),"yellow",PrimitiveType.Capsule);
            visualArt.Part(fpsHands,"LeftGlove",supportGrip.localPosition,new Vector3(.13f,.14f,.12f),"yellow",PrimitiveType.Capsule,new Vector3(90,0,0));
            fpsRightSleeve=visualArt.Part(fpsHands,"RightSleeve",Vector3.zero,Vector3.one,"dark",PrimitiveType.Capsule);
            fpsLeftSleeve=visualArt.Part(fpsHands,"LeftSleeve",Vector3.zero,Vector3.one,"dark",PrimitiveType.Capsule);
        }
        foreach(Renderer renderer in fpsHands.GetComponentsInChildren<Renderer>(true))
            renderer.shadowCastingMode=ShadowCastingMode.Off;
    }

    private void UpdateFirstPersonSleeves()
    {
        if(!fpsHands || !fpsHands.gameObject.activeInHierarchy)return;
        if(UsesR5ePresentation)
        {
            FitSleeve(fpsRightSleeve,rifle.transform.InverseTransformPoint(cameraMount.TransformPoint(new Vector3(.44f,-.54f,.24f))),
                primaryGrip.localPosition+new Vector3(.024f,-.08f,-.03f),.175f);
            FitSleeve(fpsLeftSleeve,rifle.transform.InverseTransformPoint(cameraMount.TransformPoint(new Vector3(-.12f,-.54f,.26f))),
                supportGrip.localPosition+new Vector3(-.018f,-.07f,-.04f),.175f);
        }
        else
        {
            FitSleeve(fpsRightSleeve,rifle.transform.InverseTransformPoint(cameraMount.TransformPoint(new Vector3(.34f,-.52f,.15f))),primaryGrip.localPosition);
            FitSleeve(fpsLeftSleeve,rifle.transform.InverseTransformPoint(cameraMount.TransformPoint(new Vector3(-.27f,-.52f,.15f))),supportGrip.localPosition);
        }
    }

    private static void FitSleeve(Transform sleeve,Vector3 start,Vector3 end,float width=.12f)
    {
        Vector3 delta=end-start;
        sleeve.localPosition=(start+end)*.5f;
        sleeve.localRotation=delta.sqrMagnitude>.0001f?Quaternion.FromToRotation(Vector3.up,delta):Quaternion.identity;
        sleeve.localScale=new Vector3(width,Mathf.Max(.04f,delta.magnitude*.5f),width);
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
