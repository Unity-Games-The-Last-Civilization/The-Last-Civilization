using UnityEngine;
using UnityEngine.Rendering;
using TMPro;
using System.Collections;

public class scanball : MonoBehaviour
{
    [Header("大小設定")]
    public Vector3 smallScale = new Vector3(0.01f, 0.01f, 0.01f);
    public Vector3 largeScale = new Vector3(10f, 10f, 10f);
    public float scaleSpeed = 5f;

    [Header("透明度設定")]
    [Range(0f, 255f)]
    public float originalAlpha = 150f;
    public float fadeSpeed = 2f;

    [Header("冷卻時間設定")]
    public float baseCooldownTime = 10f; // 初始基準冷卻時間
    public TextMeshProUGUI cooldownText;

    [Header("挖寶偵測器連結")]
    public TreasureDetector treasureDetector; // 用來取得即時進度與動態冷卻時間

    private static readonly int DomeAlphaId = Shader.PropertyToID("_Alpha");

    private float lastUseTime = -10f;
    private bool isRunning = false;
    public bool IsRunning => isRunning;
    public bool ManagedByVisualHud { get; set; }

    public float CurrentCooldown => GetCurrentCooldown();
    public float CooldownRemaining
    {
        get
        {
            if (isRunning) return 0f;
            float elapsed = Time.time - lastUseTime;
            return Mathf.Max(0f, GetCurrentCooldown() - elapsed);
        }
    }
    public float CooldownProgress01
    {
        get
        {
            if (isRunning) return 0f;
            float cd = Mathf.Max(0.01f, GetCurrentCooldown());
            return Mathf.Clamp01((Time.time - lastUseTime) / cd);
        }
    }
    public bool IsOnCooldown => !isRunning && CooldownRemaining > 0.01f;
    public float ScanProgress01 { get; private set; }
    public Vector3 ActiveScanOrigin { get; private set; }
    public float ActiveScanWorldRadius { get; private set; }
    public float MaxScanWorldRadius { get; private set; } = 34f;
    public event System.Action<Vector3> ScanStarted;

    private Renderer sphereRenderer;
    private Material domeMaterial;
    private Level01ScanWaveEffect waveEffect;
    private Level01AudioController audioController;

    void Start()
    {
        sphereRenderer = GetComponent<Renderer>();
        transform.localPosition = Vector3.zero;
        transform.localScale = smallScale;
        SetupScanDomeVisuals();
        EnsureWaveEffect();
        audioController = Level01AudioController.GetOrCreate(gameObject.scene);

        if (cooldownText != null && !ManagedByVisualHud)
        {
            cooldownText.text = "";
        }
    }

    private void SetupScanDomeVisuals()
    {
        if (sphereRenderer == null) return;

        // 關閉原本遮擋太陽光產生灰黑影子的陰影投射，改由深度表面掃描波呈現淡藍表面＋深藍陰影
        sphereRenderer.shadowCastingMode = ShadowCastingMode.Off;
        sphereRenderer.receiveShadows = false;

        Shader domeShader = Resources.Load<Shader>("Level01ScanDome");
        if (domeShader == null) domeShader = Shader.Find("Level01/ScanDomeShell");
        if (domeShader != null && domeShader.isSupported)
        {
            domeMaterial = new Material(domeShader)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            domeMaterial.SetFloat(DomeAlphaId, 0f);
            sphereRenderer.material = domeMaterial;
        }
        else
        {
            SetAlpha(0f);
        }

        sphereRenderer.enabled = false;
    }

    private Level01ScanWaveEffect EnsureWaveEffect()
    {
        if (waveEffect != null && waveEffect.gameObject.activeInHierarchy)
        {
            return waveEffect;
        }

        Camera cam = Camera.main;
        if (cam == null)
        {
            Camera[] all = FindObjectsByType<Camera>(FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].enabled && all[i].gameObject.scene == gameObject.scene)
                {
                    cam = all[i];
                    break;
                }
            }
        }

        if (cam != null)
        {
            waveEffect = cam.GetComponent<Level01ScanWaveEffect>();
            if (waveEffect == null)
            {
                waveEffect = cam.gameObject.AddComponent<Level01ScanWaveEffect>();
            }
        }

        return waveEffect;
    }

    void Update()
    {
        // 取得隨著進度減少後的動態冷卻時間
        float currentCooldown = GetCurrentCooldown();

        // 若未交給視覺化 HUD 接管，保留原本冷卻文字顯示
        if (!ManagedByVisualHud && cooldownText != null)
        {
            float timeSinceLastUse = Time.time - lastUseTime;
            if (timeSinceLastUse < currentCooldown)
            {
                float remainingTime = currentCooldown - timeSinceLastUse;
                cooldownText.text = $"冷卻中:{remainingTime:F1}秒";
            }
            else if (!isRunning)
            {
                cooldownText.text = "掃描冷卻完畢";
            }
        }

        // 掃描鍵觸發
        if (Level01Input.CanUseTools && Level01Input.SecondaryPressed)
        {
            if (isRunning) return;
            if (Time.time < lastUseTime + currentCooldown) return;

            StartCoroutine(PlayScanEffectSequence());
        }
    }

    // 向 TreasureDetector 詢問當前的動態冷卻時間
    float GetCurrentCooldown()
    {
        if (treasureDetector != null)
        {
            return treasureDetector.GetCurrentCooldown();
        }
        return baseCooldownTime;
    }

    IEnumerator PlayScanEffectSequence()
    {
        isRunning = true;
        ScanProgress01 = 0f;
        if (!ManagedByVisualHud && cooldownText != null)
        {
            cooldownText.text = "掃描中";
        }

        ActiveScanOrigin = transform.position;
        float parentScale = transform.parent != null ? Mathf.Max(0.01f, transform.parent.lossyScale.x) : 1f;
        float configuredWorldRadius = largeScale.x * parentScale * 0.5f;
        MaxScanWorldRadius = Mathf.Max(34f, configuredWorldRadius);

        // 同步通知偵測器記錄當前座標與距離
        if (treasureDetector != null)
        {
            treasureDetector.TriggerScanRecord();
        }
        ScanStarted?.Invoke(ActiveScanOrigin);

        if (audioController == null) audioController = Level01AudioController.GetOrCreate(gameObject.scene);
        if (audioController != null) audioController.PlayScanWave();

        Level01ScanWaveEffect effect = EnsureWaveEffect();
        if (sphereRenderer != null)
        {
            sphereRenderer.enabled = true;
        }

        // 1. 掃描波平滑擴散（覆蓋表面呈現淡藍色，陰影處呈現深藍色，外緣帶青藍色光環）
        const float expandDuration = 1.35f;
        float elapsed = 0f;
        while (elapsed < expandDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / expandDuration);
            float eased = 1f - Mathf.Pow(1f - t, 2.3f);
            float radius = Mathf.Lerp(0.25f, MaxScanWorldRadius, eased);
            float alpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t * 5f));

            ApplyWaveVisuals(effect, ActiveScanOrigin, radius, alpha, parentScale);
            ScanProgress01 = t * 0.65f;
            yield return null;
        }

        // 2. 掃描覆蓋層柔和淡出，同時微幅延展收尾
        const float fadeDuration = 0.75f;
        elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / fadeDuration);
            float radius = MaxScanWorldRadius + t * 2.5f;
            float alpha = 1f - (t * t * (3f - 2f * t));

            ApplyWaveVisuals(effect, ActiveScanOrigin, radius, alpha, parentScale);
            ScanProgress01 = 0.65f + t * 0.35f;
            yield return null;
        }

        // 3. 完整復位
        if (effect != null)
        {
            effect.ClearWave();
        }
        ActiveScanWorldRadius = 0f;
        ScanProgress01 = 0f;
        transform.localPosition = Vector3.zero;
        transform.localScale = smallScale;
        SetDomeAlpha(0f);
        if (sphereRenderer != null)
        {
            sphereRenderer.enabled = false;
        }

        isRunning = false;
        lastUseTime = Time.time;
    }

    private void ApplyWaveVisuals(Level01ScanWaveEffect effect, Vector3 origin, float worldRadius, float alpha, float parentScale)
    {
        ActiveScanWorldRadius = worldRadius;

        if (effect != null)
        {
            effect.UpdateWave(origin, worldRadius, MaxScanWorldRadius, alpha, 2.6f);
        }

        // 同步將柔和全息穹頂球體對齊掃描起點與半徑
        transform.position = origin;
        float localDiameter = (worldRadius * 2f) / Mathf.Max(0.001f, parentScale);
        transform.localScale = Vector3.one * localDiameter;
        SetDomeAlpha(alpha);
    }

    private void SetDomeAlpha(float alpha01)
    {
        if (domeMaterial != null)
        {
            domeMaterial.SetFloat(DomeAlphaId, Mathf.Clamp01(alpha01));
        }
        else
        {
            SetAlpha(alpha01 * (originalAlpha / 255f) * 0.25f);
        }
    }

    void SetAlpha(float alpha01)
    {
        if (sphereRenderer != null)
        {
            Color c = sphereRenderer.material.color;
            c.a = alpha01;
            sphereRenderer.material.color = c;
        }
    }

    private void OnDisable()
    {
        if (waveEffect != null)
        {
            waveEffect.ClearWave();
        }
    }

    private void OnDestroy()
    {
        if (waveEffect != null)
        {
            waveEffect.ClearWave();
        }
        if (domeMaterial != null)
        {
            Destroy(domeMaterial);
            domeMaterial = null;
        }
    }
}
