using UnityEngine;
using UnityEngine.Rendering;
using System.Collections;
using System.Collections.Generic;

public class DoorInteraction : MonoBehaviour
{
    [Header("物件參照設定")]
    public TreasureDetector treasureDetector; // 拖曳掛載 TreasureDetector 的物件
    public Transform doorObject;              // 拖曳你的大門本體 (ABDoor)
    public Transform finalItem;               // 拖曳投入動畫用的電池物件 (Enrge)
    public Transform insertSlotTarget;        // 投遞進去時的起始位置（可選）

    [Header("面板切換設定")]
    public Transform powerLowPlane;           // 拖曳低電量平面 (powerlow)
    public Transform powerHighPlane;          // 拖曳高電量平面 (powerhigh)

    [Header("互動與開門設定")]
    public float interactDistance = 3.0f;     // 玩家與控制器的互動距離
    public float openDelay = 2.0f;            // 投入後的延遲開門時間 (2秒)
    public float openMoveDistance = 5.0f;     // 門向下移動的距離
    public float openSpeed = 2.0f;            // 門移動的速度

    [Header("電池投入動畫設定")]
    public float itemMoveDistance = 5.0f;     // 電池向下移動的距離
    public float itemMoveSpeed = 3.0f;        // 電池移動的速度

    private static readonly int DomeAlphaId = Shader.PropertyToID("_Alpha");

    private bool isOpenTriggered = false;     // 是否已經觸發過塞入並開門
    public bool IsBusy { get; private set; }
    public bool IsSynthesizing { get; private set; }
    public bool IsBatteryCrafted { get; private set; }
    public bool IsOpen { get; private set; }
    public bool IsBatteryInserted { get; private set; }
    public bool IsOpenTriggered => isOpenTriggered;

    public event System.Action BatteryCrafted;
    public event System.Action BatteryInserted;

    private Vector3 cachedSlotWorldPos;
    private Quaternion cachedSlotWorldRot = Quaternion.identity;
    private Vector3 originalBatteryLocalScale = Vector3.one;
    private Vector3 hoverBaseWorldPos;
    private bool batteryTransformCached;

    private readonly List<GameObject> activeVfxObjects = new List<GameObject>();
    private readonly List<Material> activeVfxMaterials = new List<Material>();
    private Light hoverGlowLight;
    private Level01AudioController audioController;

    public bool IsPlayerInInteractRange
    {
        get
        {
            if (treasureDetector == null) return false;
            return Vector3.Distance(treasureDetector.transform.position, transform.position) <= interactDistance;
        }
    }

    void Awake()
    {
        CacheBatterySlotTransform();
    }

    private Level01AudioController GetAudio()
    {
        if (audioController == null)
        {
            audioController = Level01AudioController.GetOrCreate(gameObject.scene);
        }
        return audioController;
    }

    private void CacheBatterySlotTransform()
    {
        if (batteryTransformCached || finalItem == null) return;
        cachedSlotWorldPos = insertSlotTarget != null ? insertSlotTarget.position : finalItem.position;
        cachedSlotWorldRot = finalItem.rotation;
        originalBatteryLocalScale = finalItem.localScale;
        hoverBaseWorldPos = cachedSlotWorldPos + Vector3.up * 0.18f;
        batteryTransformCached = true;
    }

    private void RestoreBatteryState()
    {
        // 共用讀檔在場景啟動後還原收集進度與門禁欄位。第十項代表合成完成。
        if (IsBusy || IsBatteryCrafted || treasureDetector == null ||
            !treasureDetector.IsAllTreasuresFound()) return;

        IsBatteryCrafted = true;
        IsBatteryInserted = IsOpen && isOpenTriggered;
        // 實體門與電力面板已由共用讀檔還原。
        if (IsBatteryInserted || finalItem == null) return;

        finalItem.position = hoverBaseWorldPos;
        finalItem.rotation = cachedSlotWorldRot;
        finalItem.localScale = originalBatteryLocalScale;
        finalItem.gameObject.SetActive(true);
        hoverGlowLight = CreateBatteryLight(hoverBaseWorldPos);
        ConfigureHoverLight();
        GetAudio()?.StartBatteryHoverLoop(finalItem);
    }

    private Light CreateBatteryLight(Vector3 position)
    {
        GameObject lightGo = new GameObject("SynthesisPointLight");
        activeVfxObjects.Add(lightGo);
        lightGo.transform.position = position;
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.range = 8.5f;
        return light;
    }

    private void ConfigureHoverLight()
    {
        hoverGlowLight.color = new Color(0.55f, 0.95f, 1f);
        hoverGlowLight.intensity = 1.6f;
    }

    void Update()
    {
        RestoreBatteryState();

        // 電池合成完畢後在插入口上方輕柔懸浮待命，等待玩家按下 F 塞入
        if (IsBatteryCrafted && !isOpenTriggered && !IsBusy && finalItem != null && finalItem.gameObject.activeSelf)
        {
            float bob = Mathf.Sin(Time.time * 2.8f) * 0.045f;
            finalItem.position = hoverBaseWorldPos + Vector3.up * bob;
            finalItem.rotation = cachedSlotWorldRot * Quaternion.Euler(0f, Time.time * 42f, 0f);
            if (hoverGlowLight != null)
            {
                hoverGlowLight.transform.position = finalItem.position;
                hoverGlowLight.intensity = 1.4f + 0.5f * Mathf.Sin(Time.time * 4f);
            }
        }

        // 當玩家按下互動鍵 (預設 F) 時，嘗試與門禁控制器互動
        if (Level01Input.InteractPressed && !Level01Input.IsLookingAtGate())
        {
            TryInteractWithDoor();
        }
    }

    void TryInteractWithDoor()
    {
        if (isOpenTriggered || IsBusy) return;

        if (treasureDetector == null)
        {
            Debug.Log("【門禁系統】未連結 TreasureDetector！");
            return;
        }

        CacheBatterySlotTransform();

        Transform player = treasureDetector.transform;
        float dist = Vector3.Distance(player.position, transform.position);
        if (dist > interactDistance)
        {
            return;
        }

        // 階段 2：電池已合成，按下 F 塞入電池並開啟大門
        if (IsBatteryCrafted)
        {
            StartCoroutine(InsertItemAndOpenDoorSequence());
            return;
        }

        // 若外部測試透過反射直接設為 10/10，相容原本單步開門流程
        if (treasureDetector.IsAllTreasuresFound())
        {
            StartCoroutine(InsertItemAndOpenDoorSequence());
            return;
        }

        // 階段 1：前 9 個材料（3液體、3金屬、3電路板）皆已找完 -> 啟動電池合成動畫
        if (treasureDetector.IsAllSearchablesFound())
        {
            StartCoroutine(SynthesizeBatterySequence());
            return;
        }

        Debug.Log($"【門禁系統】合成材料不足（{treasureDetector.CollectedSearchableCount}/{treasureDetector.SearchableCount}），無法合成電池！");
    }

    IEnumerator SynthesizeBatterySequence()
    {
        IsBusy = true;
        IsSynthesizing = true;
        Debug.Log("【門禁系統】啟動 9 合 1 電池合成程序...");

        Vector3 forwardOut = transform.forward;
        forwardOut.y = 0f;
        if (forwardOut.sqrMagnitude < 0.001f) forwardOut = Vector3.back;
        forwardOut.Normalize();

        if (treasureDetector != null)
        {
            Vector3 toPlayer = treasureDetector.transform.position - cachedSlotWorldPos;
            toPlayer.y = 0f;
            if (toPlayer.sqrMagnitude > 0.01f && Vector3.Dot(forwardOut, toPlayer) < 0f)
            {
                forwardOut = -forwardOut;
            }
        }

        Vector3 rightAxis = Vector3.Cross(Vector3.up, forwardOut).normalized;
        if (rightAxis.sqrMagnitude < 0.001f) rightAxis = Vector3.right;

        // 合成圓心位在電池插入口前方且略高於面板，讓玩家正面清楚觀看整個合成過程
        Vector3 synthesisCenter = cachedSlotWorldPos + forwardOut * 0.58f + Vector3.up * 0.42f;

        // 建立 9 個蒐集材料的視覺替身（依 液體 / 金屬 / 電路板 交錯排列成圓）
        int[] order = { 0, 3, 6, 1, 4, 7, 2, 5, 8 };
        List<Transform> orbitingPivots = new List<Transform>(9);
        List<Vector3> pivotTargetScales = new List<Vector3>(9);

        for (int i = 0; i < order.Length; i++)
        {
            int idx = order[i];
            Transform src = (idx < treasureDetector.targetBottles.Count) ? treasureDetector.targetBottles[idx] : null;
            Transform pivot = CreateVisualMaterialClone(src, i, 0.32f);
            pivot.position = synthesisCenter;
            pivotTargetScales.Add(pivot.localScale);
            pivot.localScale = Vector3.zero;
            orbitingPivots.Add(pivot);
        }

        // 建立中心亮光球體、外層光暈、點光源與粒子特效
        GameObject coreOrb = CreateGlowSphere("SynthesisCoreOrb", synthesisCenter, new Color(0.75f, 0.97f, 1.0f, 1f), false, out Material coreMat);
        coreOrb.transform.localScale = Vector3.zero;

        GameObject haloOrb = CreateGlowSphere("SynthesisHaloOrb", synthesisCenter, new Color(0.32f, 0.88f, 1.0f, 0.8f), true, out Material haloMat);
        haloOrb.transform.localScale = Vector3.zero;

        Light synthLight = CreateBatteryLight(synthesisCenter);
        synthLight.color = new Color(0.50f, 0.90f, 1.0f);
        synthLight.intensity = 0f;

        ParticleSystem burstPs = CreateSynthesisParticles(synthesisCenter);

        const float circleRadius = 0.92f;
        const float appearDuration = 0.65f;
        const float convergeDuration = 1.65f;
        const float materializeDuration = 1.00f;
        const float glideDuration = 0.45f;

        // 1. 9 個物件排成圓形浮現 + 蓄能旋轉合成音效
        Level01AudioController audio = GetAudio();
        if (audio != null) audio.PlaySynthesisCharge(synthesisCenter);

        float elapsed = 0f;
        while (elapsed < appearDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / appearDuration);
            float pop = 1f - Mathf.Pow(1f - t, 3f);

            for (int i = 0; i < orbitingPivots.Count; i++)
            {
                float angle = (i / (float)orbitingPivots.Count) * Mathf.PI * 2f + t * 0.45f;
                Vector3 offset = (rightAxis * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle)) * (circleRadius * Mathf.Lerp(0.82f, 1f, pop));
                orbitingPivots[i].position = synthesisCenter + offset;
                orbitingPivots[i].localScale = pivotTargetScales[i] * pop;
                orbitingPivots[i].Rotate(Vector3.up * (90f * Time.deltaTime), Space.World);
            }

            coreOrb.transform.localScale = Vector3.one * (0.10f * pop);
            haloOrb.transform.localScale = Vector3.one * (0.35f * pop);
            SetHaloAlpha(haloMat, 0.35f * pop);
            synthLight.intensity = 1.4f * pop;
            yield return null;
        }

        // 2. 9 個物件旋轉並向圓心靠攏，中心亮光逐漸增強
        elapsed = 0f;
        float baseSpin = 0.45f;
        while (elapsed < convergeDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / convergeDuration);
            float inward = t * t * (3f - 2f * t);
            float r = Mathf.Lerp(circleRadius, 0f, inward);
            float spinAngle = baseSpin + (t * t * 7.2f + t * 2.2f);
            float itemScaleMul = Mathf.Lerp(1f, 0.16f, inward * inward);

            for (int i = 0; i < orbitingPivots.Count; i++)
            {
                float angle = (i / (float)orbitingPivots.Count) * Mathf.PI * 2f + spinAngle;
                Vector3 offset = (rightAxis * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle)) * r;
                orbitingPivots[i].position = synthesisCenter + offset;
                orbitingPivots[i].localScale = pivotTargetScales[i] * itemScaleMul;
                orbitingPivots[i].Rotate(new Vector3(70f, 180f, 45f) * Time.deltaTime, Space.Self);
            }

            // 亮光由冷青漸變為熾熱金白
            Color glowCol = Color.Lerp(new Color(0.45f, 0.92f, 1f), new Color(1f, 0.96f, 0.78f), inward);
            if (coreMat != null) coreMat.color = glowCol;
            synthLight.color = glowCol;
            synthLight.intensity = Mathf.Lerp(1.4f, 6.0f, inward * inward);
            coreOrb.transform.localScale = Vector3.one * Mathf.Lerp(0.10f, 0.42f, inward);
            haloOrb.transform.localScale = Vector3.one * Mathf.Lerp(0.35f, 1.05f, inward);
            SetHaloAlpha(haloMat, Mathf.Lerp(0.35f, 0.85f, inward));
            yield return null;
        }

        // 清除已融合進圓心的 9 個材料替身
        for (int i = 0; i < orbitingPivots.Count; i++)
        {
            if (orbitingPivots[i] != null) Destroy(orbitingPivots[i].gameObject);
        }
        orbitingPivots.Clear();

        // 3. 中心發出亮光閃耀，同時電池從光點由小變至一般大小
        if (burstPs != null) burstPs.Emit(42);
        if (audio != null) audio.PlaySynthesisBurst(synthesisCenter);

        if (finalItem != null)
        {
            finalItem.position = synthesisCenter;
            finalItem.rotation = cachedSlotWorldRot;
            finalItem.localScale = originalBatteryLocalScale * 0.001f;
            finalItem.gameObject.SetActive(true);
        }

        elapsed = 0f;
        while (elapsed < materializeDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / materializeDuration);

            // 彈性放大曲線（由光點平滑成長到一般大小，帶微幅彈性停穩）
            float grow = EaseOutBack(t);
            if (finalItem != null)
            {
                finalItem.position = synthesisCenter;
                finalItem.localScale = originalBatteryLocalScale * Mathf.Max(0.001f, grow);
                finalItem.rotation = cachedSlotWorldRot * Quaternion.Euler(0f, Mathf.Lerp(-360f, 0f, 1f - Mathf.Pow(1f - t, 2.5f)), 0f);
            }

            // 亮光先綻放再柔和收束
            float flash = t < 0.25f ? Mathf.Lerp(1f, 1.35f, t / 0.25f) : Mathf.Lerp(1.35f, 0f, (t - 0.25f) / 0.75f);
            coreOrb.transform.localScale = Vector3.one * (0.48f * Mathf.Clamp01(flash));
            haloOrb.transform.localScale = Vector3.one * Mathf.Lerp(1.05f, 2.1f, t);
            SetHaloAlpha(haloMat, Mathf.Clamp01(flash * 0.75f));
            synthLight.intensity = Mathf.Lerp(7.8f, 1.6f, t);
            yield return null;
        }

        if (finalItem != null)
        {
            finalItem.localScale = originalBatteryLocalScale;
            finalItem.rotation = cachedSlotWorldRot;
        }

        // 移除已結束的光球，保留柔和待命點光源跟隨懸浮電池
        if (coreOrb != null) Destroy(coreOrb);
        if (haloOrb != null) Destroy(haloOrb);
        hoverGlowLight = synthLight;
        ConfigureHoverLight();

        // 4. 電池平穩移至插入口上方懸浮，等待玩家按下 F 塞入
        if (finalItem != null)
        {
            Vector3 startPos = finalItem.position;
            elapsed = 0f;
            while (elapsed < glideDuration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / glideDuration);
                float smooth = t * t * (3f - 2f * t);
                finalItem.position = Vector3.Lerp(startPos, hoverBaseWorldPos, smooth);
                if (hoverGlowLight != null) hoverGlowLight.transform.position = finalItem.position;
                yield return null;
            }
            finalItem.position = hoverBaseWorldPos;
        }

        IsSynthesizing = false;
        IsBatteryCrafted = true;
        IsBusy = false;

        if (audio != null && finalItem != null)
        {
            audio.StartBatteryHoverLoop(finalItem);
        }

        if (treasureDetector != null)
        {
            // Battery_10 是收集目標，與門口的 Enrge 為不同物件。
            Transform target = treasureDetector.targetBottles[treasureDetector.TotalCount - 1];
            if (target != null && target != finalItem) target.gameObject.SetActive(false);
            treasureDetector.MarkCraftedBatteryComplete();
        }
        BatteryCrafted?.Invoke();
        Debug.Log("【門禁系統】電池合成完成！請按下互動鍵 (F) 塞入電池。");
    }

    IEnumerator InsertItemAndOpenDoorSequence()
    {
        isOpenTriggered = true;
        IsBusy = true;
        Debug.Log("【門禁系統】塞入電池，電力系統上線！");

        CleanupSynthesisVfx();

        Level01AudioController audio = GetAudio();
        if (audio != null)
        {
            audio.StopBatteryHoverLoop();
            audio.PlayBatteryInsert(cachedSlotWorldPos);
        }

        // 1. 互換 powerlow 與 powerhigh 的位置
        if (powerLowPlane != null && powerHighPlane != null)
        {
            Vector3 tempPos = powerLowPlane.position;
            powerLowPlane.position = powerHighPlane.position;
            powerHighPlane.position = tempPos;
            Debug.Log("【門禁系統】電力顯示已切換為高電量！");
        }

        // 2. 處理電池投入動畫：對齊插入口並向下滑入隱藏
        if (finalItem != null)
        {
            finalItem.position = cachedSlotWorldPos;
            finalItem.rotation = cachedSlotWorldRot;
            finalItem.localScale = originalBatteryLocalScale;
            finalItem.gameObject.SetActive(true);

            yield return StartCoroutine(MoveItemDownRoutine(finalItem));

            finalItem.gameObject.SetActive(false);
        }

        if (!IsBatteryInserted)
        {
            IsBatteryInserted = true;
            BatteryInserted?.Invoke();
        }

        Debug.Log($"【門禁系統】電池已投入，將在 {openDelay} 秒後開啟大門...");
        yield return new WaitForSeconds(openDelay);

        // 3. 開啟大門
        if (doorObject != null)
        {
            if (audio != null) audio.PlayDoorOpen(doorObject.position);
            yield return StartCoroutine(MoveDoorDownRoutine());
            IsOpen = true;
        }
        else
        {
            Debug.LogWarning("【門禁系統】未指定大門物件 (ABDoor)！");
        }
        IsBusy = false;
    }

    private Transform CreateVisualMaterialClone(Transform source, int index, float targetWorldSize)
    {
        GameObject pivot = new GameObject("SynthesisMaterialPivot_" + index);
        activeVfxObjects.Add(pivot);

        if (source == null)
        {
            GameObject fallback = GameObject.CreatePrimitive(PrimitiveType.Cube);
            fallback.transform.SetParent(pivot.transform, false);
            fallback.transform.localScale = Vector3.one * (targetWorldSize * 0.65f);
            StripGameplayComponents(fallback);
            return pivot.transform;
        }

        GameObject clone = Instantiate(source.gameObject);
        clone.name = "SynthesisVisual_" + source.name;
        StripGameplayComponents(clone);
        clone.SetActive(true);
        clone.transform.SetPositionAndRotation(Vector3.zero, source.rotation);
        clone.transform.localScale = source.lossyScale;

        Renderer[] renderers = clone.GetComponentsInChildren<Renderer>(true);
        Bounds bounds = new Bounds(Vector3.zero, Vector3.zero);
        bool hasBounds = false;
        for (int i = 0; i < renderers.Length; i++)
        {
            renderers[i].enabled = true;
            renderers[i].shadowCastingMode = ShadowCastingMode.Off;
            if (!hasBounds)
            {
                bounds = renderers[i].bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderers[i].bounds);
            }
        }

        clone.transform.SetParent(pivot.transform, true);
        if (hasBounds)
        {
            clone.transform.position -= bounds.center;
            float maxExtent = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            if (maxExtent > 0.0001f)
            {
                float normalizeScale = targetWorldSize / maxExtent;
                pivot.transform.localScale = Vector3.one * normalizeScale;
            }
        }

        return pivot.transform;
    }

    private static void StripGameplayComponents(GameObject root)
    {
        Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++) Destroy(colliders[i]);

        Rigidbody[] bodies = root.GetComponentsInChildren<Rigidbody>(true);
        for (int i = 0; i < bodies.Length; i++) Destroy(bodies[i]);

        MonoBehaviour[] scripts = root.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < scripts.Length; i++) Destroy(scripts[i]);
    }

    private GameObject CreateGlowSphere(string name, Vector3 pos, Color color, bool useHaloShader, out Material createdMat)
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = name;
        sphere.transform.position = pos;
        activeVfxObjects.Add(sphere);

        Collider col = sphere.GetComponent<Collider>();
        if (col != null) Destroy(col);

        Renderer rend = sphere.GetComponent<Renderer>();
        rend.shadowCastingMode = ShadowCastingMode.Off;
        rend.receiveShadows = false;

        Shader shader = null;
        if (useHaloShader)
        {
            shader = Resources.Load<Shader>("Level01ScanDome");
            if (shader == null) shader = Shader.Find("Level01/ScanDomeShell");
        }
        if (shader == null) shader = Shader.Find("Unlit/Color");
        if (shader == null) shader = Shader.Find("Sprites/Default");

        createdMat = shader != null ? new Material(shader) { hideFlags = HideFlags.HideAndDontSave } : null;
        if (createdMat != null)
        {
            createdMat.color = color;
            if (createdMat.HasProperty("_RimColor")) createdMat.SetColor("_RimColor", new Color(1f, 0.96f, 0.78f, 0.85f));
            if (createdMat.HasProperty(DomeAlphaId)) createdMat.SetFloat(DomeAlphaId, 0f);
            rend.material = createdMat;
            activeVfxMaterials.Add(createdMat);
        }

        return sphere;
    }

    private static void SetHaloAlpha(Material haloMat, float alpha)
    {
        if (haloMat != null && haloMat.HasProperty(DomeAlphaId))
        {
            haloMat.SetFloat(DomeAlphaId, Mathf.Clamp01(alpha));
        }
    }

    private ParticleSystem CreateSynthesisParticles(Vector3 center)
    {
        GameObject go = new GameObject("SynthesisBurstParticles");
        go.transform.position = center;
        activeVfxObjects.Add(go);

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 3.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.11f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.35f, 0.92f, 1f, 1f),
            new Color(1f, 0.90f, 0.45f, 1f)
        );
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 64;

        var emission = ps.emission;
        emission.enabled = false;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.12f;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));

        ParticleSystemRenderer pr = ps.GetComponent<ParticleSystemRenderer>();
        if (pr != null)
        {
            Shader s = Shader.Find("Particles/Standard Unlit");
            if (s == null) s = Shader.Find("Sprites/Default");
            if (s != null)
            {
                Material pMat = new Material(s) { hideFlags = HideFlags.HideAndDontSave, color = Color.white };
                pr.material = pMat;
                activeVfxMaterials.Add(pMat);
            }
        }

        return ps;
    }

    private static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    private void CleanupSynthesisVfx()
    {
        hoverGlowLight = null;
        for (int i = 0; i < activeVfxObjects.Count; i++)
        {
            if (activeVfxObjects[i] != null) Destroy(activeVfxObjects[i]);
        }
        activeVfxObjects.Clear();

        for (int i = 0; i < activeVfxMaterials.Count; i++)
        {
            if (activeVfxMaterials[i] != null) Destroy(activeVfxMaterials[i]);
        }
        activeVfxMaterials.Clear();
    }

    // 讓電池平滑向下移動指定距離的協程
    IEnumerator MoveItemDownRoutine(Transform itemTransform)
    {
        Vector3 startPos = itemTransform.position;
        Vector3 endPos = startPos - new Vector3(0, itemMoveDistance, 0);

        float journey = 0f;
        while (journey < 1f)
        {
            journey += Time.deltaTime * itemMoveSpeed;
            itemTransform.position = Vector3.Lerp(startPos, endPos, journey);
            yield return null;
        }
        itemTransform.position = endPos;
    }

    IEnumerator MoveDoorDownRoutine()
    {
        Vector3 startPos = doorObject.position;
        Vector3 endPos = startPos - new Vector3(0, openMoveDistance, 0);

        float journey = 0f;
        while (journey < 1f)
        {
            journey += Time.deltaTime * openSpeed;
            doorObject.position = Vector3.Lerp(startPos, endPos, journey);
            yield return null;
        }
        doorObject.position = endPos;
        Debug.Log("【門禁系統】大門已完全開啟！");
    }

    private void OnDestroy()
    {
        if (audioController != null)
        {
            audioController.StopBatteryHoverLoop();
        }
        CleanupSynthesisVfx();
    }
}
