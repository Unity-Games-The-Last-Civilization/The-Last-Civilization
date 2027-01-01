using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 大型回收桶：只收特殊箱，收進去後箱子消失。光明箱讓環境亮一階：開場四周不亮，全部投入後回到完整亮度；探測箱讓導航指向一個隨機星星箱。
/// 桶身是實心碰撞體，普通箱與星星箱進不去。已收的箱子以「停用」記錄，所以現有存檔就能還原進度。
/// </summary>
public sealed class Level02RecycleBin : MonoBehaviour
{
    [Tooltip("投入口前方的感應範圍（本地座標）；在這裡放手就算投入。")]
    [SerializeField] private Bounds mouth = new Bounds(new Vector3(0f, 1.1f, 1.45f), new Vector3(1.9f, 2.2f, 1.5f));
    [SerializeField] private Vector3 inside = new Vector3(0f, 1.1f, 0.2f);
    [SerializeField, Min(1)] private int maxLevel = 5;
    [SerializeField, Range(0f, 0.3f)] private float brightnessPerBox = 0.11f;
    [SerializeField] private StarGoalPlate platform;
    [SerializeField] private Renderer statusStrip;
    [SerializeField] private Renderer[] lightPips = new Renderer[0];
    [SerializeField] private Color idleColor = new Color(0.35f, 0.9f, 0.45f);
    [SerializeField] private Color rejectColor = new Color(1f, 0.15f, 0.1f);
    [SerializeField] private Color pipOn = new Color(1f, 0.9f, 0.4f);

    private readonly HashSet<Level02SpecialBox> collected = new HashSet<Level02SpecialBox>();
    private readonly HashSet<Rigidbody> rejected = new HashSet<Rigidbody>();
    private readonly Collider[] hits = new Collider[64];
    private Level02SpecialBox[] boxes;
    private Level02StarGuide guide;
    private MaterialPropertyBlock block;
    private AudioClip correctSound, wrongSound;
    private readonly List<GlowSlot> glowSlots = new List<GlowSlot>();
    private MaterialPropertyBlock glowBlock;
    private Color fullAmbientBase;
    private float shownLevel = -1f, readyAt, rejectUntil;
    private int lightCount;

    private struct GlowSlot { public Renderer Target; public int Index; public float FullGlow; }
    private static readonly int GlowId = Shader.PropertyToID("_Glow");

    public int Level => Mathf.Min(lightCount, maxLevel);

    private void Start()
    {
        boxes = FindObjectsByType<Level02SpecialBox>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (platform == null) platform = FindAnyObjectByType<StarGoalPlate>();
        guide = gameObject.AddComponent<Level02StarGuide>();
        guide.Initialize(platform);
        block = new MaterialPropertyBlock();
        FindGlowSlots();
        ShowGlow(0f);
        correctSound = Resources.Load<AudioClip>("FactorySounds/PlatformCorrect");
        wrongSound = Resources.Load<AudioClip>("FactorySounds/PlatformWrong");
        // 等關卡的黑暗設定與存檔還原先完成，才能記錄正確的原始亮度。
        readyAt = Time.time + 0.5f;
        ShowLights();
    }

    private void Update()
    {
        if (Time.time < readyAt) return;
        CheckMouth();
        CountCollected();
        UpdateBrightness();
        ShowLights();
    }

    private void CheckMouth()
    {
        int count = Physics.OverlapBoxNonAlloc(transform.TransformPoint(mouth.center), mouth.extents, hits,
            transform.rotation, ~0, QueryTriggerInteraction.Ignore);
        var present = new HashSet<Rigidbody>();
        for (int i = 0; i < count; i++)
        {
            Rigidbody body = hits[i].attachedRigidbody;
            // 拿在手上的箱子是 kinematic，放手才算投入；箱子中心要在投入口前。
            if (body == null || body.isKinematic) continue;
            if (!mouth.Contains(transform.InverseTransformPoint(hits[i].bounds.center))) continue;
            var special = body.GetComponent<Level02SpecialBox>();
            if (special != null) Swallow(special);
            else present.Add(body);
        }
        foreach (Rigidbody body in present)
            if (rejected.Add(body))
            {
                rejectUntil = Time.time + 1f;
                if (wrongSound != null) AudioSource.PlayClipAtPoint(wrongSound, transform.position, 1f);
            }
        rejected.IntersectWith(present);
    }

    private void Swallow(Level02SpecialBox box)
    {
        if (!box.gameObject.activeSelf) return;
        // 動畫用只有外觀的複本；真正的箱子立刻停用，存檔不會存到半途的狀態。
        var copy = new GameObject("SwallowedBox");
        copy.transform.SetPositionAndRotation(box.transform.position, box.transform.rotation);
        copy.AddComponent<MeshFilter>().sharedMesh = box.GetComponent<MeshFilter>().sharedMesh;
        copy.AddComponent<MeshRenderer>().sharedMaterials = box.GetComponent<MeshRenderer>().sharedMaterials;
        box.gameObject.SetActive(false);
        if (correctSound != null) AudioSource.PlayClipAtPoint(correctSound, transform.position, 1f);
        StartCoroutine(MoveIn(copy));
    }

    private IEnumerator MoveIn(GameObject copy)
    {
        Vector3 from = copy.transform.position, to = transform.TransformPoint(inside);
        for (float t = 0f; t < 1f; t += Time.deltaTime / 0.6f)
        {
            float eased = t * t;
            copy.transform.position = Vector3.Lerp(from, to, eased);
            copy.transform.localScale = Vector3.one * Mathf.Lerp(1f, 0.05f, eased);
            yield return null;
        }
        Destroy(copy);
    }

    private void CountCollected()
    {
        // 每次重新計數，讀檔後亮度才會和實際投入的數量一致。
        int lights = 0;
        foreach (Level02SpecialBox box in boxes)
        {
            if (box == null || box.gameObject.activeSelf) continue;
            if (box.Kind == Level02SpecialKind.Light) lights++;
            else if (collected.Add(box)) guide.AddRequest();
        }
        lightCount = lights;
    }

    private void UpdateBrightness()
    {
        if (shownLevel < 0f)
        {
            // 第一次：記下關卡原本的環境光，並直接跳到讀檔後的階數。
            fullAmbientBase = RenderSettings.ambientLight;
            shownLevel = Level;
        }
        else if (Mathf.Approximately(shownLevel, Level)) return;
        else shownLevel = Mathf.MoveTowards(shownLevel, Level, Time.deltaTime * 1.5f);

        // 0 階完全不亮；滿階等於原本的環境光加上全部光明箱。
        float add = brightnessPerBox * shownLevel;
        Color ambient = fullAmbientBase * (shownLevel / maxLevel) + new Color(add, add, add * 0.95f, 0f);
        ambient.a = 1f;
        var probe = new SphericalHarmonicsL2();
        probe.AddAmbientLight(ambient.linear);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = ambient;
        RenderSettings.ambientProbe = probe;
        ShowGlow(shownLevel / maxLevel);
    }

    // 牆面與地板的青藍燈條；滿階亮度就是材質上的 Cyan Line Glow。
    private void FindGlowSlots()
    {
        glowBlock = new MaterialPropertyBlock();
        foreach (MeshRenderer target in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Material[] materials = target.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
                if (materials[i] != null && materials[i].HasProperty(GlowId))
                    glowSlots.Add(new GlowSlot { Target = target, Index = i, FullGlow = materials[i].GetFloat(GlowId) });
        }
    }

    // 用 PropertyBlock 調整，不會改到材質檔。
    private void ShowGlow(float amount)
    {
        foreach (GlowSlot slot in glowSlots)
        {
            if (slot.Target == null) continue;
            slot.Target.GetPropertyBlock(glowBlock, slot.Index);
            glowBlock.SetFloat(GlowId, slot.FullGlow * amount);
            slot.Target.SetPropertyBlock(glowBlock, slot.Index);
        }
    }

    private void ShowLights()
    {
        Tint(statusStrip, Time.time < rejectUntil ? rejectColor : idleColor);
        for (int i = 0; i < lightPips.Length; i++) Tint(lightPips[i], i < Level ? pipOn : pipOn * 0.12f);
    }

    private void Tint(Renderer target, Color color)
    {
        if (target == null) return;
        block.SetColor("_Color", color);
        target.SetPropertyBlock(block);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(mouth.center, mouth.size);
    }
}
