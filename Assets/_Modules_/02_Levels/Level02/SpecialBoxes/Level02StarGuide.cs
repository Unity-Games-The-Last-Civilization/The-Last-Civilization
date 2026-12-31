using System.Collections.Generic;
using SDGAdventure.ExperienceV2;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 只用 ◇ 指標標示星星箱（不顯示右上角面板），在回收桶收到探測箱後出現。
/// 每個探測箱多標示一個隨機星星箱，可以累積；每個指標鎖定後不更換，直到該箱放上平台。
/// </summary>
public sealed class Level02StarGuide : MonoBehaviour
{
    private sealed class Pointer { public Rigidbody star; public RectTransform view; public Text label; public Transform memory; }

    private static readonly Color Mint = new Color(.47f, 1f, .81f);

    private StarGoalPlate platform;
    private Camera cam;
    private Canvas canvas;
    private bool visible = true;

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
        if (keyboard != null && pointers.Count > 0 && keyboard.f2Key.wasPressedThisFrame) visible = !visible;
        canvas.gameObject.SetActive(pointers.Count > 0 && visible);
    }

    private void LateUpdate()
    {
        if (canvas == null || !canvas.gameObject.activeSelf) return;
        if (cam == null || !cam.isActiveAndEnabled) cam = PlayerCamera();
        if (cam == null) return;
        foreach (Pointer pointer in pointers) PlaceMarker(pointer, PointOf(pointer.star));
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
        canvas = SDGExperienceV2UI.Canvas("Level02StarGuideCanvas", 1380);
        canvas.transform.SetParent(transform, false);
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
