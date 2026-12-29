using System.Collections.Generic;
using SDGAdventure.ExperienceV2;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 沿用先前導航的面板與 ◇ 指標，但只在回收桶收到探測箱後出現。
/// 每個探測箱多標示一個隨機星星箱，可以累積；每個指標鎖定後不更換，直到該箱放上平台。
/// </summary>
public sealed class Level02StarGuide : MonoBehaviour
{
    private sealed class Pointer { public Rigidbody star; public RectTransform view; public Text label; public Transform memory; }

    private static readonly Color Mint = new Color(.47f, 1f, .81f);
    private static readonly Color White = new Color(.94f, 1f, .98f);

    private StarGoalPlate platform;
    private Level02BoxCarryController carry;
    private Camera cam;
    private Canvas canvas;
    private GameObject panel;
    private Text instructions, progress;
    private bool visible = true, details = true;
    private float nextTextAt;

    private readonly List<Pointer> pointers = new List<Pointer>();
    private int requests, answered;
    // 每個探測箱對應一個隱形剛體，用位置記下指向哪個星星箱；現有存檔會保存剛體，所以讀檔後指向不變。
    private readonly List<Transform> memories = new List<Transform>();
    private readonly List<Rigidbody> stars = new List<Rigidbody>();

    public int TargetCount => pointers.Count;
    public bool IsTarget(Rigidbody body) => pointers.Exists(p => p.star == body);

    public void Initialize(StarGoalPlate value)
    {
        platform = value;
        foreach (Rigidbody memory in GetComponentsInChildren<Rigidbody>(true))
            if (memory.name.StartsWith("PointerMemory", System.StringComparison.Ordinal)) memories.Add(memory.transform);
        // 關卡剛載入時的順序固定，編號才能在讀檔後對回同一個箱子。
        foreach (Rigidbody body in FindObjectsByType<Rigidbody>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (IsStar(body)) stars.Add(body);
        stars.Sort((a, b) => string.CompareOrdinal(PathOf(a.transform), PathOf(b.transform)));
    }

    private static string PathOf(Transform node)
    {
        string path = "";
        for (; node != null; node = node.parent) path = "/" + node.name + "#" + node.GetSiblingIndex().ToString("D5") + path;
        return path;
    }

    private static void Remember(Transform memory, int star, bool done)
    {
        if (memory == null) return;
        memory.position = new Vector3(star, 0f, done ? 1f : 0f);
        memory.gameObject.SetActive(true);
    }
    public void AddRequest() => requests++;

    private void Update()
    {
        if (platform == null) return;
        for (int i = pointers.Count - 1; i >= 0; i--)
        {
            if (pointers[i].star != null && !platform.IsStarOnPlatform(pointers[i].star)) continue;
            Remember(pointers[i].memory, stars.IndexOf(pointers[i].star), true);
            Destroy(pointers[i].view.gameObject);
            pointers.RemoveAt(i);
        }
        while (requests > 0)
        {
            Transform memory = answered < memories.Count ? memories[answered] : null;
            bool known = memory != null && memory.gameObject.activeSelf;
            int saved = known ? Mathf.RoundToInt(memory.position.x) : -1;
            known = known && saved >= 0 && saved < stars.Count && stars[saved] != null;
            if (known && memory.position.z > .5f)
            {
                // 存檔前已送達的指向，不再顯示。
                answered++;
                requests--;
                continue;
            }
            Rigidbody star = known ? stars[saved] : RandomStar();
            // 沒有可標示的星星箱時保留次數，之後有箱子離開平台再使用。
            if (star == null) break;
            answered++;
            requests--;
            Remember(memory, stars.IndexOf(star), false);
            if (canvas == null) BuildView();
            AddPointer(star, memory);
        }
        if (canvas == null) return;

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && pointers.Count > 0)
        {
            if (keyboard.f2Key.wasPressedThisFrame) visible = !visible;
            if (keyboard.f3Key.wasPressedThisFrame) details = !details;
        }
        canvas.gameObject.SetActive(pointers.Count > 0 && visible);
        panel.SetActive(details);
    }

    private void LateUpdate()
    {
        if (canvas == null || !canvas.gameObject.activeSelf) return;
        if (cam == null || !cam.isActiveAndEnabled) cam = PlayerCamera();
        if (cam == null) return;
        Vector3 eye = cam.transform.position;
        if (carry == null) carry = FindAnyObjectByType<Level02BoxCarryController>();
        Pointer nearest = null;
        float best = float.PositiveInfinity;
        foreach (Pointer pointer in pointers)
        {
            Vector3 point = PointOf(pointer.star);
            PlaceMarker(pointer, point);
            float distance = Vector3.Distance(eye, point);
            if (distance < best) { best = distance; nearest = pointer; }
        }
        if (nearest == null || Time.unscaledTime < nextTextAt) return;
        nextTextAt = Time.unscaledTime + .2f;
        instructions.text = carry != null && IsTarget(carry.HeldBox)
            ? "你已拿起探測到的星星箱，請放上星星平台。" + Direction(platform.transform.position)
            : "跟隨◇前往探測到的星星箱，共 " + pointers.Count + " 個。\n其中較近的一個" + Direction(PointOf(nearest.star)) +
              "\n每個◇會一直指向同一個箱子，直到放上平台。";
        progress.text = "星星箱已放置：" + platform.PlacedStars + "/" + platform.TotalStars;
    }

    private static Vector3 PointOf(Rigidbody star) => StarGoalPlate.GetBoxCenter(star.transform, star) + Vector3.up * .35f;

    private Rigidbody RandomStar()
    {
        var choices = new List<Rigidbody>();
        foreach (Rigidbody body in FindObjectsByType<Rigidbody>(FindObjectsSortMode.None))
            if (IsStar(body) && !IsTarget(body) && !platform.IsStarOnPlatform(body) &&
                StarDetectorMap.IsInsideRoom(StarGoalPlate.GetBoxCenter(body.transform, body))) choices.Add(body);
        return choices.Count == 0 ? null : choices[Random.Range(0, choices.Count)];
    }

    // 匯入的模型可能把名稱放在剛體的上層或下層，與星星平台的判斷一致。
    private static bool IsStar(Rigidbody body)
    {
        foreach (Transform node in body.GetComponentsInChildren<Transform>())
            if (IsStarName(node.name) && node.GetComponentInParent<Rigidbody>() == body) return true;
        for (Transform node = body.transform.parent; node != null && node.GetComponent<Rigidbody>() == null; node = node.parent)
            if (IsStarName(node.name)) return true;
        return false;
    }

    private static bool IsStarName(string name) =>
        name == "StarBox" || name.StartsWith("StarBox (", System.StringComparison.Ordinal);

    private static Camera PlayerCamera()
    {
        var player = FindAnyObjectByType<SharedFirstPersonController>();
        if (player == null) return null;
        foreach (Camera candidate in player.GetComponentsInChildren<Camera>())
            if (candidate.isActiveAndEnabled) return candidate;
        return null;
    }

    private string Direction(Vector3 point)
    {
        Vector3 delta = point - cam.transform.position;
        string distance = delta.magnitude.ToString("F0");
        delta.y = 0f;
        Vector3 forward = cam.transform.forward;
        forward.y = 0f;
        if (delta.sqrMagnitude < .001f || forward.sqrMagnitude < .001f) return " 距離約 " + distance + "m。";
        float angle = Vector3.SignedAngle(forward, delta, Vector3.up);
        float size = Mathf.Abs(angle);
        string side = angle >= 0f ? "右" : "左";
        string name = size < 26f ? "前方" : size < 75f ? side + "前方" : size < 120f ? side + "方" :
            size < 160f ? side + "後方" : "後方";
        return " 位於" + name + "，約 " + distance + "m。";
    }

    private void PlaceMarker(Pointer pointer, Vector3 point)
    {
        Vector3 screen = cam.WorldToScreenPoint(point);
        if (screen.z <= 0f) { screen.x = Screen.width - screen.x; screen.y = Screen.height - screen.y; }
        var clamped = new Vector2(Mathf.Clamp(screen.x, 150f, Mathf.Max(151f, Screen.width - 150f)),
            Mathf.Clamp(screen.y, 165f, Mathf.Max(166f, Screen.height - 150f)));
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)canvas.transform, clamped, null, out Vector2 local))
            pointer.view.anchoredPosition = AvoidOverlap(pointer, local);
        pointer.label.text = "◇ 星星箱  " + Vector3.Distance(cam.transform.position, point).ToString("F0") + "m";
    }

    // 兩個星星箱方向相近時，把後面的文字往上移，避免疊在一起看不清楚。
    private Vector2 AvoidOverlap(Pointer pointer, Vector2 position)
    {
        int before = pointers.IndexOf(pointer);
        for (int pass = 0; pass < before; pass++)
            for (int i = 0; i < before; i++)
            {
                Vector2 other = pointers[i].view.anchoredPosition;
                if (Mathf.Abs(position.x - other.x) < 210f && Mathf.Abs(position.y - other.y) < 34f) position.y = other.y + 34f;
            }
        return position;
    }

    private void BuildView()
    {
        var center = new Vector2(.5f, .5f);
        canvas = SDGExperienceV2UI.Canvas("Level02StarGuideCanvas", 1380);
        canvas.transform.SetParent(transform, false);
        RectTransform box = SDGExperienceV2UI.Rect("Panel", canvas.transform, Vector2.one, Vector2.one,
            new Vector2(690f, 235f), new Vector2(-28f, -130f));
        panel = box.gameObject;
        Image background = panel.AddComponent<Image>();
        background.color = new Color(.015f, .12f, .14f, .9f);
        background.raycastTarget = false;
        Outline outline = panel.AddComponent<Outline>();
        outline.effectColor = new Color(.15f, .89f, .68f, .95f);
        outline.effectDistance = new Vector2(2f, -2f);
        // 標題避開「尋找」二字，以免共用介面把它當成任務清單而暫時隱藏。
        SDGExperienceV2UI.Text("Title", box, "第二關｜探測箱導航", 29, Mint, TextAnchor.MiddleLeft,
            center, center, new Vector2(640f, 44f), new Vector2(0f, 84f));
        instructions = SDGExperienceV2UI.Text("Instructions", box, "", 19, White, TextAnchor.UpperLeft,
            center, center, new Vector2(638f, 113f), new Vector2(0f, 1f));
        progress = SDGExperienceV2UI.Text("Progress", box, "", 20, Mint, TextAnchor.MiddleLeft,
            center, center, new Vector2(638f, 32f), new Vector2(0f, -69f));
        SDGExperienceV2UI.Text("Shortcuts", box, "F2：開關導航　F3：展開／收合說明", 17, Mint, TextAnchor.MiddleLeft,
            center, center, new Vector2(638f, 26f), new Vector2(0f, -100f));
    }

    private void AddPointer(Rigidbody star, Transform memory)
    {
        var center = new Vector2(.5f, .5f);
        var pointer = new Pointer { star = star, memory = memory };
        pointer.view = SDGExperienceV2UI.Rect("Marker", canvas.transform, center, center, new Vector2(340f, 64f), Vector2.zero);
        pointer.label = SDGExperienceV2UI.Text("Label", pointer.view, "", 24, Mint, TextAnchor.MiddleCenter,
            center, center, new Vector2(340f, 60f), Vector2.zero);
        pointers.Add(pointer);
    }
}
