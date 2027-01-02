using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Self-contained runtime performance optimizer strictly scoped to Level01.
/// Eliminates the primary GPU & CPU frame-time spikes in WTF.unity without altering
/// visual identity or leaking settings into other scenes:
/// - Disables shadow casting on ultra-dense ONLYfactory wire-fence meshes (~328k tris)
///   and wind-animated foliage/ground renderers so they are not re-rasterized in every shadow cascade.
/// - Tunes Built-in RP shadow cascades/distance/resolution, disables softParticles (avoiding
///   a permanent full-scene depth pre-pass), disables MSAA/HDR overhead on the Level01 camera,
///   and sets vSyncCount=0 + targetFrameRate=60 so frame pacing stays smooth in the 30-60 FPS range
///   without VSync halving cliffs (60 -> 30 -> 20 FPS).
/// Cleanly restores every modified QualitySettings, Camera, and Renderer property in OnDestroy.
/// </summary>
public sealed class Level01PerformanceOptimizer : MonoBehaviour
{
    private const int TargetFrameRate = 60;
    private const float MaxShadowDistance = 55f;
    private const int MaxShadowCascades = 2;
    private const int MaxPixelLightCount = 2;
    private const int DenseFenceVertexThreshold = 4000;

    private struct RendererShadowBackup
    {
        public Renderer Renderer;
        public ShadowCastingMode ShadowCasting;
        public bool ReceiveShadows;
    }

    private struct CameraBackup
    {
        public Camera Camera;
        public bool AllowHDR;
        public bool AllowMSAA;
        public float FarClipPlane;
    }

    private readonly List<RendererShadowBackup> modifiedRenderers = new List<RendererShadowBackup>(48);
    private readonly List<CameraBackup> modifiedCameras = new List<CameraBackup>(2);

    private bool qualitySaved;
    private int prevVSyncCount;
    private int prevTargetFrameRate;
    private bool prevSoftParticles;
    private int prevShadowCascades;
    private float prevShadowDistance;
    private ShadowResolution prevShadowResolution;
    private int prevAntiAliasing;
    private int prevPixelLightCount;
    private bool prevRealtimeReflectionProbes;

    public static Level01PerformanceOptimizer EnsureInstalled(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded) return null;

        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            Level01PerformanceOptimizer existing = roots[i].GetComponentInChildren<Level01PerformanceOptimizer>(true);
            if (existing != null) return existing;
        }

        GameObject host = new GameObject("Level01_PerformanceOptimizer");
        SceneManager.MoveGameObjectToScene(host, scene);
        Level01PerformanceOptimizer optimizer = host.AddComponent<Level01PerformanceOptimizer>();
        optimizer.ApplyOptimizations();
        return optimizer;
    }

    private void ApplyOptimizations()
    {
        ApplyQualityProfile();
        OptimizeSceneCameras();
        OptimizeSceneRenderers();
    }

    private void ApplyQualityProfile()
    {
        if (qualitySaved) return;

        prevVSyncCount = QualitySettings.vSyncCount;
        prevTargetFrameRate = Application.targetFrameRate;
        prevSoftParticles = QualitySettings.softParticles;
        prevShadowCascades = QualitySettings.shadowCascades;
        prevShadowDistance = QualitySettings.shadowDistance;
        prevShadowResolution = QualitySettings.shadowResolution;
        prevAntiAliasing = QualitySettings.antiAliasing;
        prevPixelLightCount = QualitySettings.pixelLightCount;
        prevRealtimeReflectionProbes = QualitySettings.realtimeReflectionProbes;
        qualitySaved = true;

        // Disable VSync halving cliffs and let Application.targetFrameRate pace frames smoothly up to 60 FPS.
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = TargetFrameRate;

        // Prevent Built-in RP from forcing a permanent full-scene _CameraDepthTexture pass for particles.
        QualitySettings.softParticles = false;

        // Trim Ultra-level shadow & MSAA costs while preserving clear local courtyard & building shadows.
        if (QualitySettings.shadowCascades > MaxShadowCascades)
        {
            QualitySettings.shadowCascades = MaxShadowCascades;
        }
        if (QualitySettings.shadowDistance > MaxShadowDistance)
        {
            QualitySettings.shadowDistance = MaxShadowDistance;
        }
        if (QualitySettings.shadowResolution > ShadowResolution.Medium)
        {
            QualitySettings.shadowResolution = ShadowResolution.Medium;
        }
        if (QualitySettings.antiAliasing > 0)
        {
            QualitySettings.antiAliasing = 0;
        }
        if (QualitySettings.pixelLightCount > MaxPixelLightCount)
        {
            QualitySettings.pixelLightCount = MaxPixelLightCount;
        }
        QualitySettings.realtimeReflectionProbes = false;
    }

    private void OptimizeSceneCameras()
    {
        GameObject[] roots = gameObject.scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            Camera[] cams = roots[i].GetComponentsInChildren<Camera>(true);
            for (int c = 0; c < cams.Length; c++)
            {
                Camera cam = cams[c];
                if (cam == null) continue;

                modifiedCameras.Add(new CameraBackup
                {
                    Camera = cam,
                    AllowHDR = cam.allowHDR,
                    AllowMSAA = cam.allowMSAA,
                    FarClipPlane = cam.farClipPlane
                });

                // Level01 uses LDR Built-in Forward rendering; disabling HDR/MSAA cuts fillrate & blit overhead.
                cam.allowHDR = false;
                cam.allowMSAA = false;
            }
        }
    }

    private void OptimizeSceneRenderers()
    {
        GameObject[] roots = gameObject.scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            GameObject root = roots[i];
            if (root == null) continue;

            string rootName = root.name;
            bool isFactoryRoot = rootName.IndexOf("ONLYfactory", System.StringComparison.OrdinalIgnoreCase) >= 0;
            bool isFoliageOrGroundRoot = IsFoliageOrGroundName(rootName);

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null) continue;

                bool disableShadowCast = false;
                bool disableShadowReceive = false;

                if (isFactoryRoot)
                {
                    string objName = rend.gameObject.name;
                    bool isFence = objName.IndexOf("fence", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isFence)
                    {
                        MeshFilter mf = rend.GetComponent<MeshFilter>();
                        int vertCount = (mf != null && mf.sharedMesh != null) ? mf.sharedMesh.vertexCount : 0;
                        if (vertCount >= DenseFenceVertexThreshold || vertCount == 0)
                        {
                            // ONLYfactory fence.003..fence.008 total ~166k verts (~328k tris); skipping their
                            // shadow passes saves ~650k-1.3M shadow triangles/frame with negligible visual impact.
                            disableShadowCast = true;
                            disableShadowReceive = true;
                        }
                    }
                    else if (objName.IndexOf("road", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        disableShadowCast = true;
                    }
                }
                else if (isFoliageOrGroundRoot || IsFoliageOrGroundName(rend.gameObject.name))
                {
                    // Nicrom LPW vegetation uses an addshadow vertex-wind shader; turning off shadow casting on
                    // small grass/flowers and ground meshes removes expensive wind-shader shadow passes.
                    disableShadowCast = true;
                }

                if (!disableShadowCast && !disableShadowReceive) continue;

                ShadowCastingMode targetCast = disableShadowCast ? ShadowCastingMode.Off : rend.shadowCastingMode;
                bool targetReceive = disableShadowReceive ? false : rend.receiveShadows;
                if (rend.shadowCastingMode == targetCast && rend.receiveShadows == targetReceive) continue;

                modifiedRenderers.Add(new RendererShadowBackup
                {
                    Renderer = rend,
                    ShadowCasting = rend.shadowCastingMode,
                    ReceiveShadows = rend.receiveShadows
                });

                rend.shadowCastingMode = targetCast;
                rend.receiveShadows = targetReceive;
            }
        }
    }

    private static bool IsFoliageOrGroundName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        return name.IndexOf("LPW_Grass", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("LPW_Flower", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("LPW_Ground", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("AliveGrass", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("trash", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void OnDestroy()
    {
        if (qualitySaved)
        {
            QualitySettings.vSyncCount = prevVSyncCount;
            Application.targetFrameRate = prevTargetFrameRate;
            QualitySettings.softParticles = prevSoftParticles;
            QualitySettings.shadowCascades = prevShadowCascades;
            QualitySettings.shadowDistance = prevShadowDistance;
            QualitySettings.shadowResolution = prevShadowResolution;
            QualitySettings.antiAliasing = prevAntiAliasing;
            QualitySettings.pixelLightCount = prevPixelLightCount;
            QualitySettings.realtimeReflectionProbes = prevRealtimeReflectionProbes;
            qualitySaved = false;
        }

        for (int i = 0; i < modifiedCameras.Count; i++)
        {
            CameraBackup b = modifiedCameras[i];
            if (b.Camera != null)
            {
                b.Camera.allowHDR = b.AllowHDR;
                b.Camera.allowMSAA = b.AllowMSAA;
                b.Camera.farClipPlane = b.FarClipPlane;
            }
        }
        modifiedCameras.Clear();

        for (int i = 0; i < modifiedRenderers.Count; i++)
        {
            RendererShadowBackup b = modifiedRenderers[i];
            if (b.Renderer != null)
            {
                b.Renderer.shadowCastingMode = b.ShadowCasting;
                b.Renderer.receiveShadows = b.ReceiveShadows;
            }
        }
        modifiedRenderers.Clear();
    }
}
