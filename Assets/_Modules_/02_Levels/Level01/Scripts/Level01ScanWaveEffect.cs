using UnityEngine;

/// <summary>
/// Level01-only post-processing component attached to the gameplay camera at runtime.
/// Renders the expanding 3D spherical scan wave across all world surfaces using camera depth,
/// tinting lit surfaces translucent light-blue and shadowed surfaces deep blue.
/// Automatically disables itself when idle so there is zero overhead between scans.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public sealed class Level01ScanWaveEffect : MonoBehaviour
{
    private static readonly int ScanCenterId = Shader.PropertyToID("_ScanCenter");
    private static readonly int ScanRadiusId = Shader.PropertyToID("_ScanRadius");
    private static readonly int ScanMaxRadiusId = Shader.PropertyToID("_ScanMaxRadius");
    private static readonly int ScanAlphaId = Shader.PropertyToID("_ScanAlpha");
    private static readonly int RingWidthId = Shader.PropertyToID("_RingWidth");
    private static readonly int SunDirId = Shader.PropertyToID("_SunDir");
    private static readonly int CornerBLId = Shader.PropertyToID("_FrustumCornerBL");
    private static readonly int CornerBRId = Shader.PropertyToID("_FrustumCornerBR");
    private static readonly int CornerTLId = Shader.PropertyToID("_FrustumCornerTL");
    private static readonly int CornerTRId = Shader.PropertyToID("_FrustumCornerTR");

    private Camera targetCamera;
    private Material waveMaterial;
    private readonly Vector3[] frustumCorners = new Vector3[4];
    private DepthTextureMode prevDepthTextureMode;
    private bool depthModeOverridden;
    private Vector3 scanCenter;
    private float scanRadius;
    private float scanMaxRadius = 34f;
    private float scanAlpha;
    private float ringWidth = 2.4f;
    private Vector3 sunDirection = new Vector3(0.45f, 0.80f, -0.40f).normalized;

    private void Awake()
    {
        targetCamera = GetComponent<Camera>();
        EnsureMaterial();
        ResolveSunDirection();
        enabled = false;
    }

    private void EnsureMaterial()
    {
        if (waveMaterial != null) return;
        Shader shader = Resources.Load<Shader>("Level01ScanWave");
        if (shader == null) shader = Shader.Find("Level01/ScanWavePostEffect");
        if (shader == null || !shader.isSupported) return;

        waveMaterial = new Material(shader)
        {
            hideFlags = HideFlags.HideAndDontSave
        };
    }

    private void ResolveSunDirection()
    {
        Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
        for (int i = 0; i < lights.Length; i++)
        {
            Light light = lights[i];
            if (light != null && light.enabled && light.type == LightType.Directional && light.gameObject.scene == gameObject.scene)
            {
                sunDirection = (-light.transform.forward).normalized;
                return;
            }
        }
    }

    public void UpdateWave(Vector3 center, float radius, float maxRadius, float alpha, float wavefrontWidth = 2.4f)
    {
        scanCenter = center;
        scanRadius = Mathf.Max(0f, radius);
        scanMaxRadius = Mathf.Max(1f, maxRadius);
        scanAlpha = Mathf.Clamp01(alpha);
        ringWidth = Mathf.Max(0.4f, wavefrontWidth);

        bool shouldBeActive = scanAlpha > 0.001f && scanRadius > 0.01f;
        if (shouldBeActive)
        {
            EnsureMaterial();
            if (targetCamera != null && !depthModeOverridden)
            {
                prevDepthTextureMode = targetCamera.depthTextureMode;
                depthModeOverridden = true;
                targetCamera.depthTextureMode = prevDepthTextureMode | DepthTextureMode.Depth;
            }
        }
        else
        {
            RestoreDepthTextureMode();
        }

        enabled = shouldBeActive && waveMaterial != null;
    }

    public void ClearWave()
    {
        scanAlpha = 0f;
        scanRadius = 0f;
        RestoreDepthTextureMode();
        enabled = false;
    }

    private void RestoreDepthTextureMode()
    {
        if (!depthModeOverridden) return;
        if (targetCamera != null)
        {
            targetCamera.depthTextureMode = prevDepthTextureMode;
        }
        depthModeOverridden = false;
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (waveMaterial == null || targetCamera == null || scanAlpha <= 0.001f || scanRadius <= 0.01f)
        {
            Graphics.Blit(source, destination);
            return;
        }

        targetCamera.CalculateFrustumCorners(
            new Rect(0f, 0f, 1f, 1f),
            targetCamera.farClipPlane,
            Camera.MonoOrStereoscopicEye.Mono,
            frustumCorners
        );

        Quaternion camRot = targetCamera.transform.rotation;
        Vector3 bl = camRot * frustumCorners[0];
        Vector3 tl = camRot * frustumCorners[1];
        Vector3 tr = camRot * frustumCorners[2];
        Vector3 br = camRot * frustumCorners[3];

        waveMaterial.SetVector(ScanCenterId, new Vector4(scanCenter.x, scanCenter.y, scanCenter.z, 1f));
        waveMaterial.SetFloat(ScanRadiusId, scanRadius);
        waveMaterial.SetFloat(ScanMaxRadiusId, scanMaxRadius);
        waveMaterial.SetFloat(ScanAlphaId, scanAlpha);
        waveMaterial.SetFloat(RingWidthId, ringWidth);
        waveMaterial.SetVector(SunDirId, new Vector4(sunDirection.x, sunDirection.y, sunDirection.z, 0f));
        waveMaterial.SetVector(CornerBLId, bl);
        waveMaterial.SetVector(CornerBRId, br);
        waveMaterial.SetVector(CornerTLId, tl);
        waveMaterial.SetVector(CornerTRId, tr);

        Graphics.Blit(source, destination, waveMaterial);
    }

    private void OnDestroy()
    {
        RestoreDepthTextureMode();
        if (waveMaterial != null)
        {
            Destroy(waveMaterial);
            waveMaterial = null;
        }
    }
}
