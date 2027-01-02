using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Self-contained post-apocalyptic environment controller strictly for Level01.
/// - Converts the black perimeter 'wall' planes into invisible air walls (colliders preserved).
/// - Extends the wasteland ground 2,400m x 2,400m into seamless horizon fog so no edge is visible.
/// - Installs a custom procedural apocalyptic dusk/ash-storm skybox, volumetric horizon fog,
///   360-degree ruined city skyline, broken overpass, distant smoke plumes, and gentle drifting ash.
/// Cleanly restores all RenderSettings and Light settings in OnDestroy when unloading Level01.
/// </summary>
public sealed class Level01EnvironmentController : MonoBehaviour
{
    private const float OptimizedFarClipPlane = 520f;
    private static readonly Vector3 AreaCenter = new Vector3(12.5f, 0f, -12.5f);
    private static readonly Color HorizonFogColor = new Color(0.50f, 0.36f, 0.27f, 1f);

    private readonly List<Material> createdMaterials = new List<Material>();
    private readonly List<Texture2D> createdTextures = new List<Texture2D>();
    private readonly List<Mesh> createdMeshes = new List<Mesh>();
    private readonly List<Renderer> disabledWallRenderers = new List<Renderer>();

    private Texture2D sharedSoftCircleTexture;
    private Transform playerFollowTarget;
    private Transform ashEmitterTransform;
    private float nextCameraLookupTime;

    // Saved RenderSettings & sun state for clean restoration when leaving Level01
    private bool renderSettingsSaved;
    private Material prevSkybox;
    private bool prevFog;
    private FogMode prevFogMode;
    private Color prevFogColor;
    private float prevFogDensity;
    private AmbientMode prevAmbientMode;
    private Color prevAmbientSky;
    private Color prevAmbientEquator;
    private Color prevAmbientGround;

    private Light sunLight;
    private Color prevSunColor;
    private float prevSunIntensity;

    public static Level01EnvironmentController EnsureInstalled(Scene scene, Transform player = null)
    {
        if (!scene.IsValid() || !scene.isLoaded) return null;

        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            Level01EnvironmentController existing = roots[i].GetComponentInChildren<Level01EnvironmentController>(true);
            if (existing != null)
            {
                if (player != null) existing.playerFollowTarget = player;
                return existing;
            }
        }

        GameObject host = new GameObject("Level01_ApocalypseEnvironment");
        SceneManager.MoveGameObjectToScene(host, scene);
        Level01EnvironmentController ctrl = host.AddComponent<Level01EnvironmentController>();
        ctrl.Initialize(player);
        return ctrl;
    }

    private void Initialize(Transform player)
    {
        playerFollowTarget = player;

        // Install Level01-scoped rendering & shadow optimizer before adjusting camera far clip
        // so original camera/quality state is captured cleanly for OnDestroy restoration.
        Level01PerformanceOptimizer.EnsureInstalled(gameObject.scene);

        ConvertBlackWallsToAirWalls();
        EnsureCameraFarClip();
        ApplyApocalypseAtmosphere();

        float groundY = SampleGroundHeight();
        BuildEndlessWastelandGround(groundY);
        BuildApocalypseSkyline(groundY);
        BuildFloatingAshParticles();
    }

    private void Update()
    {
        if (ashEmitterTransform != null)
        {
            if (playerFollowTarget == null && Time.unscaledTime >= nextCameraLookupTime)
            {
                nextCameraLookupTime = Time.unscaledTime + 0.5f;
                Camera mainCam = Camera.main;
                if (mainCam != null)
                {
                    playerFollowTarget = mainCam.transform;
                }
            }
            if (playerFollowTarget != null)
            {
                ashEmitterTransform.position = playerFollowTarget.position + new Vector3(0f, 3.5f, 0f);
            }
        }
    }

    /// <summary>
    /// Disables MeshRenderers on the black perimeter 'wall' and its child planes while keeping
    /// their MeshColliders active so they act as transparent air walls.
    /// </summary>
    private void ConvertBlackWallsToAirWalls()
    {
        GameObject[] roots = gameObject.scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            GameObject root = roots[i];
            if (root == null || !string.Equals(root.name, "wall", System.StringComparison.OrdinalIgnoreCase)) continue;

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                if (renderers[r] != null && renderers[r].enabled)
                {
                    renderers[r].enabled = false;
                    disabledWallRenderers.Add(renderers[r]);
                }
            }

            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int c = 0; c < colliders.Length; c++)
            {
                if (colliders[c] != null)
                {
                    colliders[c].enabled = true;
                    colliders[c].isTrigger = false;
                }
            }
        }
    }

    private void EnsureCameraFarClip()
    {
        Camera[] cams = FindObjectsByType<Camera>(FindObjectsSortMode.None);
        for (int i = 0; i < cams.Length; i++)
        {
            if (cams[i] != null && cams[i].gameObject.scene == gameObject.scene)
            {
                // FogDensity 0.0044 (Exp2) reaches >99.5% opacity by ~500m; clamping farClip to 520m
                // keeps the entire skyline (<=370m) visible while tightening depth precision & culling.
                cams[i].farClipPlane = OptimizedFarClipPlane;
            }
        }
    }

    private void ApplyApocalypseAtmosphere()
    {
        prevSkybox = RenderSettings.skybox;
        prevFog = RenderSettings.fog;
        prevFogMode = RenderSettings.fogMode;
        prevFogColor = RenderSettings.fogColor;
        prevFogDensity = RenderSettings.fogDensity;
        prevAmbientMode = RenderSettings.ambientMode;
        prevAmbientSky = RenderSettings.ambientSkyColor;
        prevAmbientEquator = RenderSettings.ambientEquatorColor;
        prevAmbientGround = RenderSettings.ambientGroundColor;
        renderSettingsSaved = true;

        // Locate directional sunlight in Level01 and give it a moody dusty late-afternoon tint
        Vector3 sunDir = new Vector3(0.45f, 0.34f, -0.82f).normalized;
        Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
        for (int i = 0; i < lights.Length; i++)
        {
            Light l = lights[i];
            if (l != null && l.enabled && l.type == LightType.Directional && l.gameObject.scene == gameObject.scene)
            {
                sunLight = l;
                prevSunColor = l.color;
                prevSunIntensity = l.intensity;
                l.color = new Color(1.0f, 0.80f, 0.60f);
                l.intensity = Mathf.Clamp(prevSunIntensity * 0.92f, 0.85f, 1.35f);
                sunDir = (-l.transform.forward).normalized;
                break;
            }
        }

        // Apply custom procedural post-apocalyptic skybox shader
        Shader skyShader = Resources.Load<Shader>("Level01ApocalypseSky");
        if (skyShader == null) skyShader = Shader.Find("Level01/ApocalypseSky");
        if (skyShader != null && skyShader.isSupported)
        {
            Material skyMat = new Material(skyShader) { hideFlags = HideFlags.HideAndDontSave };
            skyMat.SetVector("_SunDir", new Vector4(sunDir.x, Mathf.Clamp(sunDir.y, 0.14f, 0.55f), sunDir.z, 0f));
            skyMat.SetColor("_HorizonColor", HorizonFogColor);
            createdMaterials.Add(skyMat);
            RenderSettings.skybox = skyMat;
        }

        // Exponential squared smog/dust fog blends endless ground seamlessly into the skybox horizon
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = HorizonFogColor;
        RenderSettings.fogDensity = 0.0044f;

        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.28f, 0.27f, 0.30f);
        RenderSettings.ambientEquatorColor = new Color(0.42f, 0.32f, 0.25f);
        RenderSettings.ambientGroundColor = new Color(0.16f, 0.14f, 0.13f);
    }

    private float SampleGroundHeight()
    {
        // Probe near Area 1 courtyard floor outside the trash mound so extended ground sits cleanly underneath
        Vector3[] probes =
        {
            new Vector3(12.5f, 4f, -26.5f),
            new Vector3(2.0f, 4f, -28.0f),
            new Vector3(23.0f, 4f, -28.0f)
        };

        for (int i = 0; i < probes.Length; i++)
        {
            if (Physics.Raycast(probes[i], Vector3.down, out RaycastHit hit, 10f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.point.y > -2f && hit.point.y < 1.5f)
                {
                    return hit.point.y;
                }
            }
        }
        return -0.05f;
    }

    /// <summary>
    /// Creates a 2,400m x 2,400m textured cracked-ash wasteland plane sitting seamlessly beneath
    /// the original courtyard floor so the horizon stretches endlessly into the apocalyptic fog.
    /// </summary>
    private void BuildEndlessWastelandGround(float groundY)
    {
        GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Level01_EndlessWastelandGround";
        ground.transform.SetParent(transform, false);
        // Slightly below original courtyard floor to prevent any z-fighting
        ground.transform.position = new Vector3(AreaCenter.x, groundY - 0.09f, AreaCenter.z);
        ground.transform.localScale = new Vector3(240f, 1f, 240f); // 2400m x 2400m

        Texture2D groundTex = BuildWastelandGroundTexture(256);
        Material groundMat = CreateStandardMaterial(new Color(0.46f, 0.43f, 0.42f, 1f), 0.0f, 0.08f, matteBackdrop: true);
        if (groundMat != null)
        {
            groundMat.mainTexture = groundTex;
            groundMat.mainTextureScale = new Vector2(150f, 150f);
            Renderer rend = ground.GetComponent<Renderer>();
            if (rend != null)
            {
                rend.sharedMaterial = groundMat;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = true;
            }
        }
    }

    /// <summary>
    /// Builds a 360-degree post-apocalyptic ruined skyline, broken concrete overpass,
    /// weathered wasteland dunes, industrial smokestacks, distant smoke plumes, and faint ember glows
    /// strictly outside the [-50, 50] air-wall perimeter.
    /// All static backdrop primitives (~200 pieces) are combined by material into ~5 single meshes
    /// to slash draw calls and scene hierarchy size while keeping identical visuals.
    /// </summary>
    private void BuildApocalypseSkyline(float groundY)
    {
        GameObject backdropRoot = new GameObject("Level01_ApocalypseBackdrop");
        backdropRoot.transform.SetParent(transform, false);

        Texture2D facadeTex = BuildRuinedFacadeTexture(128);
        Material ruinDarkMat = CreateStandardMaterial(new Color(0.24f, 0.22f, 0.22f, 1f), 0.0f, 0.08f, matteBackdrop: true);
        if (ruinDarkMat != null) { ruinDarkMat.mainTexture = facadeTex; ruinDarkMat.mainTextureScale = new Vector2(1f, 2f); }

        Material ruinMidMat = CreateStandardMaterial(new Color(0.32f, 0.28f, 0.26f, 1f), 0.0f, 0.08f, matteBackdrop: true);
        if (ruinMidMat != null) { ruinMidMat.mainTexture = facadeTex; ruinMidMat.mainTextureScale = new Vector2(1.5f, 2.5f); }

        Material rustMetalMat = CreateStandardMaterial(new Color(0.28f, 0.19f, 0.15f, 1f), 0.20f, 0.14f, matteBackdrop: true);
        Material rubbleMat = CreateStandardMaterial(new Color(0.30f, 0.26f, 0.23f, 1f), 0.0f, 0.05f, matteBackdrop: true);
        Material emberMat = CreateUnlitMaterial(new Color(1.0f, 0.44f, 0.12f, 1f));

        // Grab shared built-in primitive meshes once so we can batch ~200 instances into 5 meshes.
        Mesh cubeMesh = GetPrimitiveSharedMesh(PrimitiveType.Cube);
        Mesh sphereMesh = GetPrimitiveSharedMesh(PrimitiveType.Sphere);
        Mesh cylinderMesh = GetPrimitiveSharedMesh(PrimitiveType.Cylinder);

        Dictionary<Material, List<CombineInstance>> buckets = new Dictionary<Material, List<CombineInstance>>(5);
        Dictionary<Material, string> bucketNames = new Dictionary<Material, string>(5);
        if (rubbleMat != null) bucketNames[rubbleMat] = "Combined_WastelandRidges";
        if (ruinDarkMat != null) bucketNames[ruinDarkMat] = "Combined_RuinedTowersDark";
        if (ruinMidMat != null) bucketNames[ruinMidMat] = "Combined_RuinedTowersMid";
        if (rustMetalMat != null) bucketNames[rustMetalMat] = "Combined_IndustrialMetal";
        if (emberMat != null) bucketNames[emberMat] = "Combined_DistantEmbers";

        uint rng = 0x51A90CA1u;

        // 1. Mid-ground & distant wasteland rubble hills encircling the flat ground (radius 80..240m)
        for (int i = 0; i < 42; i++)
        {
            float angle = (i / 42f) * Mathf.PI * 2f + NextRange(ref rng, -0.08f, 0.08f);
            float dist = NextRange(ref rng, 82f, 235f);
            float width = NextRange(ref rng, 28f, 75f);
            float height = NextRange(ref rng, 6f, 22f);
            float depth = NextRange(ref rng, 24f, 65f);

            Vector3 pos = AreaCenter + new Vector3(Mathf.Cos(angle) * dist, groundY - height * 0.28f, Mathf.Sin(angle) * dist);
            Quaternion rot = Quaternion.Euler(0f, NextRange(ref rng, 0f, 360f), 0f) *
                             Quaternion.Euler(NextRange(ref rng, -5f, 5f), 0f, NextRange(ref rng, -5f, 5f));
            AddCombineInstance(buckets, rubbleMat, sphereMesh, pos, rot, new Vector3(width, height, depth));
        }

        // 2. Two concentric rings of ruined skyscrapers & broken concrete towers (radius 95..330m)
        for (int i = 0; i < 66; i++)
        {
            bool outerRing = i >= 30;
            float baseAngle = ((outerRing ? (i - 30) : i) / (outerRing ? 36f : 30f)) * Mathf.PI * 2f;
            float angle = baseAngle + NextRange(ref rng, -0.07f, 0.07f);
            float dist = outerRing ? NextRange(ref rng, 195f, 335f) : NextRange(ref rng, 96f, 172f);

            float w = outerRing ? NextRange(ref rng, 14f, 32f) : NextRange(ref rng, 10f, 22f);
            float d = outerRing ? NextRange(ref rng, 14f, 30f) : NextRange(ref rng, 10f, 20f);
            float h = outerRing ? NextRange(ref rng, 42f, 118f) : NextRange(ref rng, 22f, 68f);

            // Some towers lean slightly as if damaged/collapsing
            float tiltX = Next01(ref rng) < 0.28f ? NextRange(ref rng, -14f, 14f) : NextRange(ref rng, -2.5f, 2.5f);
            float tiltZ = Next01(ref rng) < 0.28f ? NextRange(ref rng, -14f, 14f) : NextRange(ref rng, -2.5f, 2.5f);
            Quaternion rot = Quaternion.Euler(tiltX, NextRange(ref rng, 0f, 360f), tiltZ);

            Vector3 pos = AreaCenter + new Vector3(Mathf.Cos(angle) * dist, groundY + h * 0.45f - 2f, Mathf.Sin(angle) * dist);
            Material mat = (i % 3 == 0) ? ruinMidMat : ruinDarkMat;

            AddCombineInstance(buckets, mat, cubeMesh, pos, rot, new Vector3(w, h, d));

            // Add shattered upper tier or jagged broken roofline block on half of the towers
            if (Next01(ref rng) < 0.58f)
            {
                Vector3 capScale = new Vector3(w * NextRange(ref rng, 0.42f, 0.72f), h * NextRange(ref rng, 0.16f, 0.32f), d * NextRange(ref rng, 0.42f, 0.72f));
                Vector3 capOffset = new Vector3(NextRange(ref rng, -w * 0.18f, w * 0.18f), h * 0.5f, NextRange(ref rng, -d * 0.18f, d * 0.18f));
                Quaternion capRot = rot * Quaternion.Euler(NextRange(ref rng, -18f, 18f), NextRange(ref rng, -25f, 25f), NextRange(ref rng, -18f, 18f));
                AddCombineInstance(buckets, mat, cubeMesh, pos + rot * capOffset, capRot, capScale);
            }

            // Add exposed rusted roof spires / bent antennas on select skyscrapers
            if (Next01(ref rng) < 0.35f)
            {
                float spireH = NextRange(ref rng, 10f, 28f);
                Vector3 spirePos = pos + rot * new Vector3(0f, h * 0.5f + spireH * 0.45f, 0f);
                Quaternion spireRot = rot * Quaternion.Euler(NextRange(ref rng, -16f, 16f), 0f, NextRange(ref rng, -16f, 16f));
                AddCombineInstance(buckets, rustMetalMat, cylinderMesh, spirePos, spireRot, new Vector3(0.75f, spireH * 0.5f, 0.75f));
            }

            // Add a few faint distant glowing horizon embers at the base of ruined clusters
            if (!outerRing && (i == 4 || i == 13 || i == 21 || i == 27))
            {
                Vector3 emberPos = AreaCenter + new Vector3(Mathf.Cos(angle) * (dist - w * 0.65f), groundY + 1.8f, Mathf.Sin(angle) * (dist - w * 0.65f));
                AddCombineInstance(buckets, emberMat, sphereMesh, emberPos, Quaternion.identity, new Vector3(2.8f, 1.4f, 2.8f));
            }
        }

        // 3. Collapsed elevated highway viaduct along the West/South-West mid-horizon (~115m out)
        BuildBrokenHighwayViaduct(buckets, cubeMesh, groundY, ruinMidMat, rustMetalMat);

        // 4. Distant rusted industrial smokestacks with slow billowing dark smoke plumes (sharing 1 material)
        Material sharedSmokeMat = CreateSoftParticleMaterial(new Color(0.24f, 0.20f, 0.18f, 0.42f));
        float[] stackAngles = { 0.42f, 1.55f, 2.75f, 4.15f, 5.45f };
        for (int i = 0; i < stackAngles.Length; i++)
        {
            float dist = 128f + (i % 2) * 34f;
            float stackH = 38f + (i % 3) * 11f;
            Vector3 stackBase = AreaCenter + new Vector3(Mathf.Cos(stackAngles[i]) * dist, groundY, Mathf.Sin(stackAngles[i]) * dist);

            AddCombineInstance(buckets, rustMetalMat, cylinderMesh,
                stackBase + Vector3.up * (stackH * 0.5f),
                Quaternion.Euler(NextRange(ref rng, -3f, 3f), 0f, NextRange(ref rng, -3f, 3f)),
                new Vector3(4.2f, stackH * 0.5f, 4.2f));

            BuildDistantSmokePlume(backdropRoot.transform, stackBase + Vector3.up * (stackH - 1f), i, sharedSmokeMat);
        }

        // Bake each material bucket into a single combined static mesh (5 draw calls total instead of ~200).
        foreach (KeyValuePair<Material, List<CombineInstance>> pair in buckets)
        {
            Material mat = pair.Key;
            List<CombineInstance> instances = pair.Value;
            if (mat == null || instances == null || instances.Count == 0) continue;

            string batchName = bucketNames.TryGetValue(mat, out string n) ? n : "Combined_BackdropBatch";
            CreateCombinedBackdropBatch(backdropRoot.transform, batchName, mat, instances);
        }
    }

    private void BuildBrokenHighwayViaduct(
        Dictionary<Material, List<CombineInstance>> buckets,
        Mesh cubeMesh,
        float groundY,
        Material concreteMat,
        Material rebarMat)
    {
        Vector3 start = AreaCenter + new Vector3(-118f, groundY, -95f);
        Vector3 dir = new Vector3(0.32f, 0f, 0.947f).normalized;
        Quaternion alignRot = Quaternion.LookRotation(dir, Vector3.up);

        for (int i = 0; i < 8; i++)
        {
            Vector3 pillarPos = start + dir * (i * 28f);
            float pillarH = 15f;

            // Concrete support pier
            AddCombineInstance(buckets, concreteMat, cubeMesh,
                pillarPos + Vector3.up * (pillarH * 0.5f), alignRot, new Vector3(3.4f, pillarH, 2.6f));

            // Leave dramatic snapped gaps at span 3 and 5
            if (i == 3 || i == 5)
            {
                // Collapsed deck slab leaning into the dirt
                Vector3 fallenPos = pillarPos + dir * 10f + Vector3.up * 5.2f;
                AddCombineInstance(buckets, concreteMat, cubeMesh,
                    fallenPos, alignRot * Quaternion.Euler(34f, 0f, i == 3 ? 6f : -5f), new Vector3(11f, 1.4f, 18f));
                continue;
            }

            if (i < 7)
            {
                Vector3 deckPos = pillarPos + dir * 14f + Vector3.up * (pillarH + 0.6f);
                AddCombineInstance(buckets, concreteMat, cubeMesh,
                    deckPos, alignRot * Quaternion.Euler(i == 4 ? -4f : 0f, 0f, 0f), new Vector3(11.5f, 1.5f, 26.5f));

                // Side concrete guard rail
                AddCombineInstance(buckets, rebarMat, cubeMesh,
                    deckPos + (alignRot * Vector3.right) * 5.3f + Vector3.up * 1.1f, alignRot, new Vector3(0.6f, 1.1f, 26.5f));
            }
        }
    }

    private void BuildDistantSmokePlume(Transform parent, Vector3 origin, int index, Material sharedSmokeMat)
    {
        GameObject go = new GameObject("DistantSmokePlume_" + index);
        go.transform.SetParent(parent, false);
        go.transform.position = origin;

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = true;
        main.prewarm = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(14f, 18f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 4.0f);
        main.startSize = new ParticleSystem.MinMaxCurve(7.5f, 12.5f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.16f, 0.14f, 0.13f, 0.34f),
            new Color(0.28f, 0.22f, 0.18f, 0.24f)
        );
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 14;

        var emission = ps.emission;
        emission.rateOverTime = 0.85f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 16f;
        shape.radius = 2.2f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.x = new ParticleSystem.MinMaxCurve(3.2f);
        vel.y = new ParticleSystem.MinMaxCurve(1.4f);
        vel.z = new ParticleSystem.MinMaxCurve(1.2f);

        var sizeOverLife = ps.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.7f, 1f, 2.1f));

        var colorOverLife = ps.colorOverLifetime;
        colorOverLife.enabled = true;
        Gradient g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.75f, 0.18f), new GradientAlphaKey(0f, 1f) }
        );
        colorOverLife.color = g;

        ParticleSystemRenderer pr = ps.GetComponent<ParticleSystemRenderer>();
        if (pr != null)
        {
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            if (sharedSmokeMat != null) pr.sharedMaterial = sharedSmokeMat;
        }
    }

    private void BuildFloatingAshParticles()
    {
        GameObject go = new GameObject("Level01_FloatingAsh");
        go.transform.SetParent(transform, false);
        go.transform.position = AreaCenter + new Vector3(0f, 4f, 0f);
        ashEmitterTransform = go.transform;

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = true;
        main.prewarm = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(5.5f, 9.0f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.028f, 0.068f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.82f, 0.74f, 0.66f, 0.42f),
            new Color(0.95f, 0.65f, 0.38f, 0.28f)
        );
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 45;

        var emission = ps.emission;
        emission.rateOverTime = 7f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(26f, 9f, 26f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.x = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
        vel.y = new ParticleSystem.MinMaxCurve(-0.35f, -0.08f);
        vel.z = new ParticleSystem.MinMaxCurve(-0.15f, 0.25f);

        var colorOverLife = ps.colorOverLifetime;
        colorOverLife.enabled = true;
        Gradient g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.2f), new GradientAlphaKey(0.85f, 0.8f), new GradientAlphaKey(0f, 1f) }
        );
        colorOverLife.color = g;

        ParticleSystemRenderer pr = ps.GetComponent<ParticleSystemRenderer>();
        if (pr != null)
        {
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            Material ashMat = CreateSoftParticleMaterial(new Color(0.88f, 0.80f, 0.70f, 0.55f));
            if (ashMat != null) pr.sharedMaterial = ashMat;
        }
    }

    private static Mesh GetPrimitiveSharedMesh(PrimitiveType type)
    {
        GameObject temp = GameObject.CreatePrimitive(type);
        MeshFilter mf = temp.GetComponent<MeshFilter>();
        Mesh mesh = mf != null ? mf.sharedMesh : null;
        DestroyImmediate(temp);
        return mesh;
    }

    private static void AddCombineInstance(
        Dictionary<Material, List<CombineInstance>> buckets,
        Material material,
        Mesh mesh,
        Vector3 position,
        Quaternion rotation,
        Vector3 scale)
    {
        if (material == null || mesh == null) return;
        if (!buckets.TryGetValue(material, out List<CombineInstance> list))
        {
            list = new List<CombineInstance>(32);
            buckets[material] = list;
        }
        list.Add(new CombineInstance
        {
            mesh = mesh,
            transform = Matrix4x4.TRS(position, rotation, scale)
        });
    }

    private void CreateCombinedBackdropBatch(
        Transform parent,
        string batchName,
        Material material,
        List<CombineInstance> instances)
    {
        int totalVerts = 0;
        for (int i = 0; i < instances.Count; i++)
        {
            if (instances[i].mesh != null) totalVerts += instances[i].mesh.vertexCount;
        }

        Mesh combined = new Mesh
        {
            name = batchName,
            indexFormat = totalVerts > 60000 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        combined.CombineMeshes(instances.ToArray(), mergeSubMeshes: true, useMatrices: true, hasLightmapData: false);
        combined.RecalculateBounds();
        combined.UploadMeshData(markNoLongerReadable: true);
        createdMeshes.Add(combined);

        GameObject go = new GameObject(batchName);
        go.transform.SetParent(parent, false);
        go.isStatic = true;

        MeshFilter mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = combined;

        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    private Material CreateStandardMaterial(Color color, float metallic, float glossiness, bool matteBackdrop = false)
    {
        Shader shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Diffuse");
        if (shader == null) return null;

        Material mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, color = color };
        mat.enableInstancing = true;
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", glossiness);
        if (matteBackdrop)
        {
            if (mat.HasProperty("_SpecularHighlights")) mat.SetFloat("_SpecularHighlights", 0f);
            if (mat.HasProperty("_GlossyReflections")) mat.SetFloat("_GlossyReflections", 0f);
            mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
        }
        createdMaterials.Add(mat);
        return mat;
    }

    private Material CreateUnlitMaterial(Color color)
    {
        Shader shader = Shader.Find("Unlit/Color");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null) return null;

        Material mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, color = color };
        createdMaterials.Add(mat);
        return mat;
    }

    private Material CreateSoftParticleMaterial(Color tint)
    {
        Shader shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null) return null;

        if (sharedSoftCircleTexture == null)
        {
            sharedSoftCircleTexture = BuildSoftCircleTexture(64);
        }

        Material mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        mat.mainTexture = sharedSoftCircleTexture;
        mat.color = tint;

        // Configure transparent fade blend on Particles/Standard Unlit (no soft-particle depth lookup)
        if (mat.HasProperty("_Mode")) mat.SetFloat("_Mode", 2f);
        if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
        if (mat.HasProperty("_SoftParticlesEnabled")) mat.SetFloat("_SoftParticlesEnabled", 0f);
        mat.DisableKeyword("_FADING_ON");
        mat.EnableKeyword("_ALPHABLEND_ON");
        mat.renderQueue = 3000;

        createdMaterials.Add(mat);
        return mat;
    }

    private Texture2D BuildWastelandGroundTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4
        };
        Color32[] pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            float v = y / (float)size;
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size;
                // Tileable multi-frequency scorched dirt & weathered concrete noise
                float n1 = TileableNoise(u, v, 4);
                float n2 = TileableNoise(u, v, 10) * 0.55f;
                float n3 = TileableNoise(u, v, 24) * 0.25f;
                float grain = (n1 + n2 + n3) / 1.80f;

                // Subtle cracked earth veins
                float ridge = Mathf.Abs(TileableNoise(u + 0.13f, v + 0.27f, 7) - 0.5f);
                float crack = 1f - Mathf.SmoothStep(0.0f, 0.045f, ridge);

                // Dusty slate-ash color blending harmoniously with Area 1 concrete
                float r = Mathf.Lerp(0.32f, 0.49f, grain) - crack * 0.11f;
                float g = Mathf.Lerp(0.30f, 0.44f, grain) - crack * 0.10f;
                float b = Mathf.Lerp(0.31f, 0.41f, grain) - crack * 0.09f;

                pixels[y * size + x] = new Color32(
                    (byte)Mathf.Clamp(Mathf.RoundToInt(r * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(b * 255f), 0, 255),
                    255
                );
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(true, true);
        createdTextures.Add(tex);
        return tex;
    }

    private Texture2D BuildRuinedFacadeTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear
        };
        Color32[] pixels = new Color32[size * size];

        const int cols = 8;
        const int rows = 16;

        for (int y = 0; y < size; y++)
        {
            float v = y / (float)size;
            int row = Mathf.FloorToInt(v * rows);
            float rowFrac = (v * rows) - row;

            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size;
                int col = Mathf.FloorToInt(u * cols);
                float colFrac = (u * cols) - col;

                float concrete = 0.64f + (TileableNoise(u, v, 8) - 0.5f) * 0.22f;
                bool inWindow = colFrac > 0.18f && colFrac < 0.82f && rowFrac > 0.22f && rowFrac < 0.78f;

                float shade = concrete;
                if (inWindow)
                {
                    float cellHash = Hash21(col + 17, row + 31);
                    // Hollowed-out darkened ruined windows with occasional collapsed frame
                    shade = cellHash < 0.78f ? 0.18f : 0.42f;
                }

                // Vertical soot / weather streak
                float streak = TileableNoise(u, v * 0.25f, 12);
                shade *= Mathf.Lerp(0.82f, 1.05f, streak);

                byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 255f), 0, 255);
                pixels[y * size + x] = new Color32(c, (byte)(c * 0.96f), (byte)(c * 0.93f), 255);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(true, true);
        createdTextures.Add(tex);
        return tex;
    }

    private Texture2D BuildSoftCircleTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        Color32[] pixels = new Color32[size * size];
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f - half) / half;
                float dy = (y + 0.5f - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - r);
                a = a * a;
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        createdTextures.Add(tex);
        return tex;
    }

    private static float TileableNoise(float u, float v, int period)
    {
        float x = u * period;
        float y = v * period;
        int ix = Mathf.FloorToInt(x);
        int iy = Mathf.FloorToInt(y);
        float fx = x - ix;
        float fy = y - iy;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);

        int x0 = ((ix % period) + period) % period;
        int y0 = ((iy % period) + period) % period;
        int x1 = (x0 + 1) % period;
        int y1 = (y0 + 1) % period;

        float a = Hash21(x0, y0);
        float b = Hash21(x1, y0);
        float c = Hash21(x0, y1);
        float d = Hash21(x1, y1);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }

    private static float Hash21(int x, int y)
    {
        uint h = (uint)(x * 374761393 + y * 668265263);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0x00FFFFFFu) / 16777216f;
    }

    private static float Next01(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0x00FFFFFFu) / 16777216f;
    }

    private static float NextRange(ref uint state, float min, float max)
    {
        return Mathf.Lerp(min, max, Next01(ref state));
    }

    private void OnDestroy()
    {
        if (renderSettingsSaved)
        {
            RenderSettings.skybox = prevSkybox;
            RenderSettings.fog = prevFog;
            RenderSettings.fogMode = prevFogMode;
            RenderSettings.fogColor = prevFogColor;
            RenderSettings.fogDensity = prevFogDensity;
            RenderSettings.ambientMode = prevAmbientMode;
            RenderSettings.ambientSkyColor = prevAmbientSky;
            RenderSettings.ambientEquatorColor = prevAmbientEquator;
            RenderSettings.ambientGroundColor = prevAmbientGround;
            renderSettingsSaved = false;
        }

        if (sunLight != null)
        {
            sunLight.color = prevSunColor;
            sunLight.intensity = prevSunIntensity;
        }

        for (int i = 0; i < disabledWallRenderers.Count; i++)
        {
            if (disabledWallRenderers[i] != null) disabledWallRenderers[i].enabled = true;
        }
        disabledWallRenderers.Clear();

        for (int i = 0; i < createdMaterials.Count; i++)
        {
            if (createdMaterials[i] != null) Destroy(createdMaterials[i]);
        }
        createdMaterials.Clear();

        for (int i = 0; i < createdMeshes.Count; i++)
        {
            if (createdMeshes[i] != null) Destroy(createdMeshes[i]);
        }
        createdMeshes.Clear();

        for (int i = 0; i < createdTextures.Count; i++)
        {
            if (createdTextures[i] != null) Destroy(createdTextures[i]);
        }
        createdTextures.Clear();
        sharedSoftCircleTexture = null;
    }
}
