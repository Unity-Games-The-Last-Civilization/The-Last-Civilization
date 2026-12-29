#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>第二關特殊箱與回收桶的編輯器工具：重複執行會重建同一組物件，不動其他箱子。</summary>
public static class Level02SpecialSetup
{
    // 要改數量時改這兩個數字再執行選單；也可以直接在場景複製箱子。
    private const int LightBoxes = 5;
    private const int DetectorBoxes = 10;
    private const float BrightnessPerBox = 0.11f;

    private const string ScenePath = "Assets/_Modules_/02_Levels/Level02/Imported/Scenes/SampleScene.unity";
    private const string Root = "Assets/_Modules_/02_Levels/Level02/SpecialBoxes/";
    private const string BoxMesh = "Assets/_Modules_/02_Levels/Level02/Imported/StarBoxModels/StarBox.obj";
    private const string GroupName = "Level02_SpecialBoxes";
    // SDG_ExperienceEnhancements_V2 的啟動程式看到場景已有同名物件，就不會建立「最近星星箱」導航。
    private const string NavigatorOffName = "SDG_Experience_V2_DigAndStarNavigator";
    private const float FloorY = 0.27f;
    private static readonly Vector3 BinPosition = new Vector3(3.2f, 0.25f, 5.6f);

    [MenuItem("SDG Adventure/Level02/建立特殊箱與回收桶")]
    public static void Build()
    {
        string result;
        try
        {
            var scene = SceneManager.GetActiveScene();
            if (Application.isPlaying || scene.path != ScenePath) throw new Exception("Level02 scene is not open in edit mode");
            if (scene.isDirty) throw new Exception("scene has unsaved changes; nothing done");
            var log = new StringBuilder();
            if (!scene.GetRootGameObjects().Any(g => g.name == NavigatorOffName))
                SceneManager.MoveGameObjectToScene(new GameObject(NavigatorOffName), scene);
            Create(scene, log);
            EditorSceneManager.MarkSceneDirty(scene);
            log.Append("saved=" + EditorSceneManager.SaveScene(scene));
            result = "OK " + log;
        }
        catch (Exception e) { result = "FAILED " + e; }
        File.WriteAllText("Logs/level02_special.txt", result);
        Debug.Log("[Level02 Special] " + result);
    }

    /// <summary>依上方的數量補足特殊箱；已在場景裡的箱子與回收桶都不移動。</summary>
    [MenuItem("SDG Adventure/Level02/補足特殊箱數量與亮度")]
    public static void TopUp()
    {
        string result;
        try
        {
            var scene = SceneManager.GetActiveScene();
            if (Application.isPlaying || scene.path != ScenePath) throw new Exception("Level02 scene is not open in edit mode");
            if (scene.isDirty) throw new Exception("scene has unsaved changes; nothing done");
            var roots = scene.GetRootGameObjects();
            var group = roots.Single(g => g.name == GroupName);
            var bin = group.GetComponentInChildren<Level02RecycleBin>(true);
            var star = roots.SelectMany(g => g.GetComponentsInChildren<MeshRenderer>())
                .First(r => r.sharedMaterials.Any(m => m && m.mainTexture && m.mainTexture.name == "StarSide"));
            var boxes = group.GetComponentsInChildren<Level02SpecialBox>(true);
            int lights = boxes.Count(b => b.Kind == Level02SpecialKind.Light), detectors = boxes.Length - lights;
            Physics.SyncTransforms();
            var spots = FindSpots(Mathf.Max(0, LightBoxes - lights) + Mathf.Max(0, DetectorBoxes - detectors), boxes.Select(b => b.transform.position));
            var log = new StringBuilder();
            for (int i = 0; i < spots.Count; i++)
            {
                bool light = lights < LightBoxes && (i % 2 == 0 || detectors >= DetectorBoxes);
                var box = Box(group.transform, light, light ? ++lights : ++detectors, star, spots[i], i * 90f);
                log.AppendLine(box.name + " " + spots[i].ToString("F2"));
            }
            var settings = new SerializedObject(bin);
            settings.FindProperty("brightnessPerBox").floatValue = BrightnessPerBox;
            settings.ApplyModifiedPropertiesWithoutUndo();
            int memories = AddMemories(bin.transform);
            EditorSceneManager.MarkSceneDirty(scene);
            result = "OK " + log + "memories=" + memories + " total light=" + lights + " detector=" + detectors + " saved=" + EditorSceneManager.SaveScene(scene);
        }
        catch (Exception e) { result = "FAILED " + e; }
        File.WriteAllText("Logs/level02_special.txt", result);
        Debug.Log("[Level02 Special] " + result);
    }

    // 只補上指向記錄，不動場景內其他物件。
    public static void AddMemoriesToScene()
    {
        string result;
        try
        {
            var scene = SceneManager.GetActiveScene();
            if (Application.isPlaying || scene.path != ScenePath) throw new Exception("Level02 scene is not open in edit mode");
            if (scene.isDirty) throw new Exception("scene has unsaved changes; nothing done");
            var bin = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Level02RecycleBin>(true)).Single();
            int added = AddMemories(bin.transform);
            EditorSceneManager.MarkSceneDirty(scene);
            result = "OK added=" + added + " saved=" + EditorSceneManager.SaveScene(scene);
        }
        catch (Exception e) { result = "FAILED " + e; }
        File.WriteAllText("Logs/level02_special.txt", result);
    }

    // 每個探測箱一個隱形剛體，讓現有存檔記住它指向哪個星星箱。
    private static int AddMemories(Transform bin)
    {
        int added = 0;
        for (int i = 1; i <= DetectorBoxes; i++)
        {
            string name = "PointerMemory (" + i + ")";
            if (bin.Find(name)) continue;
            var memory = new GameObject(name);
            memory.transform.SetParent(bin, false);
            var body = memory.AddComponent<Rigidbody>();
            body.isKinematic = true; body.useGravity = false;
            memory.SetActive(false);
            added++;
        }
        return added;
    }

    public static GameObject Create(Scene scene, StringBuilder log)
    {
        var roots = scene.GetRootGameObjects();
        var plate = roots.SelectMany(g => g.GetComponentsInChildren<StarGoalPlate>()).Single();
        var star = roots.SelectMany(g => g.GetComponentsInChildren<MeshRenderer>())
            .First(r => r.sharedMaterials.Any(m => m && m.mainTexture && m.mainTexture.name == "StarSide"));
        var old = roots.FirstOrDefault(g => g.name == GroupName);
        if (old) UnityEngine.Object.DestroyImmediate(old);
        var group = new GameObject(GroupName);
        SceneManager.MoveGameObjectToScene(group, scene);
        Bin(group.transform, plate);
        Physics.SyncTransforms();

        var spots = FindSpots(LightBoxes + DetectorBoxes);
        int lights = 0, detectors = 0;
        for (int i = 0; i < spots.Count; i++)
        {
            // 兩種箱子交錯分布，避免集中在同一側。
            bool light = detectors >= DetectorBoxes || (i % 2 == 0 && lights < LightBoxes);
            var box = Box(group.transform, light, light ? ++lights : ++detectors, star, spots[i], i * 90f);
            log.AppendLine(box.name + " " + spots[i].ToString("F2"));
        }
        return group;
    }

    // 與星星箱共用網格和紙箱材質，只把星星那一面換成官方標誌。
    public static GameObject Box(Transform parent, bool light, int number, MeshRenderer star, Vector3 position, float yaw)
    {
        var mesh = AssetDatabase.LoadAllAssetsAtPath(BoxMesh).OfType<Mesh>().Single();
        var materials = star.sharedMaterials;
        int face = Array.FindIndex(materials, m => m && m.mainTexture && m.mainTexture.name == "StarSide");
        if (materials.Length != mesh.subMeshCount) throw new Exception("star box material slots changed");
        string markName = light ? "LightMark" : "DetectorMark";
        var source = materials[face];
        var mark = AssetAt(markName, () => new Material(source));
        mark.CopyPropertiesFromMaterial(source);
        mark.mainTexture = Tex(markName);
        EditorUtility.SetDirty(mark);
        materials[face] = mark;

        var box = new GameObject((light ? "LightBox (" : "DetectorBox (") + number + ")");
        box.transform.SetParent(parent, false);
        box.transform.SetPositionAndRotation(position, Quaternion.Euler(0, yaw, 0));
        box.AddComponent<MeshFilter>().sharedMesh = mesh;
        box.AddComponent<MeshRenderer>().sharedMaterials = materials;
        var shape = box.AddComponent<BoxCollider>();
        shape.center = mesh.bounds.center; shape.size = mesh.bounds.size;
        var body = box.AddComponent<Rigidbody>();
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        var so = new SerializedObject(box.AddComponent<Level02SpecialBox>());
        so.FindProperty("kind").enumValueIndex = (int)(light ? Level02SpecialKind.Light : Level02SpecialKind.Detector);
        so.ApplyModifiedPropertiesWithoutUndo();
        return box;
    }

    public static GameObject Bin(Transform parent, StarGoalPlate plate)
    {
        var plastic = Lit("BinPlastic", Color.white, Tex("BinPlastic"), 0.35f);
        plastic.color = new Color(0.75f, 1.35f, 0.8f);
        var dark = Lit("BinDark", new Color(0.03f, 0.035f, 0.035f), null, 0.1f);
        var trim = Lit("BinTrim", new Color(0.05f, 0.22f, 0.1f), null, 0.4f);
        var sign = Lit("BinSign", Color.white, Tex("BinSign"), 0.2f);
        var glow = AssetAt("ZonePip", () => new Material(Shader.Find("Unlit/Color")));

        var bin = new GameObject("RecycleBin");
        bin.transform.SetParent(parent, false);
        bin.transform.position = BinPosition;
        bin.AddComponent<MeshFilter>().sharedMesh = BinMesh();
        bin.AddComponent<MeshRenderer>().sharedMaterials = new[] { plastic, dark, trim };
        var solid = bin.AddComponent<BoxCollider>();
        solid.center = new Vector3(0, 1.55f, 0); solid.size = new Vector3(2.5f, 3.1f, 1.8f);

        foreach (float x in new[] { -0.8f, 0.8f })
            foreach (float z in new[] { -0.55f, 0.55f })
                Part(bin.transform, "Wheel", PrimitiveType.Cylinder, new Vector3(x, 0.13f, z), new Vector3(0.26f, 0.06f, 0.26f), Quaternion.Euler(0, 0, 90), dark);
        Part(bin.transform, "Sign", PrimitiveType.Quad, new Vector3(0, 2.22f, 0.9f), new Vector3(1.9f, 0.76f, 1), Quaternion.Euler(1.9f, 180, 0), sign);
        var strip = Part(bin.transform, "StatusStrip", PrimitiveType.Cube, new Vector3(0, 1.76f, 0.885f), new Vector3(1.7f, 0.05f, 0.05f), Quaternion.identity, glow);
        var pips = new Renderer[5];
        for (int i = 0; i < pips.Length; i++)
            pips[i] = Part(bin.transform, "LightPip" + (i + 1), PrimitiveType.Cube, new Vector3((2 - i) * 0.32f, 0.36f, 0.825f), new Vector3(0.22f, 0.1f, 0.05f), Quaternion.identity, glow);

        AddMemories(bin.transform);

        var so = new SerializedObject(bin.AddComponent<Level02RecycleBin>());
        so.FindProperty("platform").objectReferenceValue = plate;
        so.FindProperty("brightnessPerBox").floatValue = BrightnessPerBox;
        so.FindProperty("statusStrip").objectReferenceValue = strip;
        var list = so.FindProperty("lightPips");
        list.arraySize = pips.Length;
        for (int i = 0; i < pips.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = pips[i];
        so.ApplyModifiedPropertiesWithoutUndo();
        return bin;
    }

    // 上寬下窄的桶身、可看進去的投入口與圓弧桶蓋。
    private static Mesh BinMesh()
    {
        const float low = 0.2f, high = 2.7f, holeLow = 0.5f, holeHigh = 1.72f, holeX = 0.85f;
        float W(float y) => Mathf.Lerp(1.05f, 1.2f, (y - low) / (high - low));
        float D(float y) => Mathf.Lerp(0.8f, 0.9f, (y - low) / (high - low));
        Vector3 P(float x, float y, float z) => new Vector3(x, y, z);
        var shell = new List<Vector3>(); var dark = new List<Vector3>(); var trim = new List<Vector3>();
        void Face(List<Vector3> to, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            bool flip = Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0;
            to.AddRange(flip ? new[] { a, d, c, b } : new[] { a, b, c, d });
        }
        void Front(float x0a, float x1a, float x0b, float x1b, float y0, float y1) =>
            Face(shell, P(x0a, y0, D(y0)), P(x1a, y0, D(y0)), P(x1b, y1, D(y1)), P(x0b, y1, D(y1)), Vector3.forward);
        Front(-W(low), W(low), -W(holeLow), W(holeLow), low, holeLow);
        Front(-W(holeHigh), W(holeHigh), -W(high), W(high), holeHigh, high);
        Front(-W(holeLow), -holeX, -W(holeHigh), -holeX, holeLow, holeHigh);
        Front(holeX, W(holeLow), holeX, W(holeHigh), holeLow, holeHigh);
        Face(shell, P(-W(low), low, -D(low)), P(W(low), low, -D(low)), P(W(high), high, -D(high)), P(-W(high), high, -D(high)), Vector3.back);
        foreach (int s in new[] { -1, 1 })
        {
            Face(shell, P(s * W(low), low, -D(low)), P(s * W(low), low, D(low)), P(s * W(high), high, D(high)), P(s * W(high), high, -D(high)), Vector3.right * s);
            Face(dark, P(s * holeX, holeLow, D(holeLow)), P(s * holeX, holeLow, -0.6f), P(s * holeX, holeHigh, -0.6f), P(s * holeX, holeHigh, D(holeHigh)), Vector3.left * s);
        }
        Face(dark, P(-W(low), low, -D(low)), P(W(low), low, -D(low)), P(W(low), low, D(low)), P(-W(low), low, D(low)), Vector3.down);
        Face(dark, P(-holeX, holeLow, -0.6f), P(holeX, holeLow, -0.6f), P(holeX, holeHigh, -0.6f), P(-holeX, holeHigh, -0.6f), Vector3.forward);
        Face(dark, P(-holeX, holeLow, -0.6f), P(holeX, holeLow, -0.6f), P(holeX, holeLow, D(holeLow)), P(-holeX, holeLow, D(holeLow)), Vector3.up);
        Face(dark, P(-holeX, holeHigh, -0.6f), P(holeX, holeHigh, -0.6f), P(holeX, holeHigh, D(holeHigh)), P(-holeX, holeHigh, D(holeHigh)), Vector3.down);

        const int steps = 12;
        const float lidX = 1.27f, lidZ = 0.97f, lidBase = 2.66f;
        Vector3 Arc(int i, float x) { float a = Mathf.PI * i / steps; return P(x, lidBase + 0.08f + Mathf.Sin(a) * 0.38f, Mathf.Cos(a) * lidZ); }
        for (int i = 0; i < steps; i++)
        {
            var mid = (Arc(i, 0) + Arc(i + 1, 0)) * 0.5f - P(0, lidBase - 0.4f, 0);
            Face(trim, Arc(i, -lidX), Arc(i, lidX), Arc(i + 1, lidX), Arc(i + 1, -lidX), mid);
            foreach (int s in new[] { -1, 1 })
                Face(trim, P(s * lidX, lidBase, 0), Arc(i, s * lidX), Arc(i + 1, s * lidX), P(s * lidX, lidBase, 0), Vector3.right * s);
        }
        foreach (int s in new[] { -1, 1 })
        {
            Face(trim, P(-lidX, lidBase, s * lidZ), P(lidX, lidBase, s * lidZ), P(lidX, lidBase + 0.08f, s * lidZ), P(-lidX, lidBase + 0.08f, s * lidZ), Vector3.forward * s);
            Face(trim, P(s * lidX, lidBase, -lidZ), P(s * lidX, lidBase, lidZ), P(s * lidX, lidBase + 0.08f, lidZ), P(s * lidX, lidBase + 0.08f, -lidZ), Vector3.right * s);
        }
        Face(trim, P(-lidX, lidBase, -lidZ), P(lidX, lidBase, -lidZ), P(lidX, lidBase, lidZ), P(-lidX, lidBase, lidZ), Vector3.down);

        string path = Root + "RecycleBin.asset";
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (!mesh) { mesh = new Mesh(); AssetDatabase.CreateAsset(mesh, path); }
        mesh.Clear();
        var all = shell.Concat(dark).Concat(trim).ToList();
        mesh.SetVertices(all);
        mesh.subMeshCount = 3;
        var uv = new Vector2[all.Count];
        for (int i = 0; i < all.Count; i += 4)
        {
            var n = Vector3.Cross(all[i + 1] - all[i], all[i + 2] - all[i]);
            for (int k = i; k < i + 4; k++)
                uv[k] = Mathf.Abs(n.x) > Mathf.Abs(n.z) && Mathf.Abs(n.x) > Mathf.Abs(n.y) ? new Vector2(all[k].z, all[k].y) / 2.4f : new Vector2(all[k].x, all[k].y) / 2.4f;
        }
        mesh.uv = uv;
        int start = 0;
        for (int sub = 0; sub < 3; sub++)
        {
            int count = new[] { shell, dark, trim }[sub].Count;
            mesh.SetTriangles(Enumerable.Range(0, count / 4).SelectMany(f => new[] { 0, 1, 2, 0, 2, 3 }.Select(o => start + f * 4 + o)).ToArray(), sub);
            start += count;
        }
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    private static List<Vector3> FindSpots(int count, IEnumerable<Vector3> existing = null)
    {
        var random = new System.Random(20261229);
        var spots = new List<Vector3>();
        var taken = existing == null ? new List<Vector3>() : existing.ToList();
        // 依序為：平台、大門與回收桶前方；玩家出生點與偵測器。
        var keepClear = new[] { new Vector4(0f, 7f, 4.5f, 20.5f), new Vector4(5.5f, 14.5f, 4.5f, 8.5f) };
        for (float apart = 5.5f; spots.Count < count && apart > 1.5f; apart -= 0.5f)
            for (int tries = 0; tries < 3000 && spots.Count < count; tries++)
            {
                var p = new Vector3(1.2f + (float)random.NextDouble() * 22.6f, FloorY, 5.8f + (float)random.NextDouble() * 21.8f);
                if (keepClear.Any(k => p.x > k.x && p.x < k.y && p.z > k.z && p.z < k.w)) continue;
                if (spots.Concat(taken).Any(s => Vector3.Distance(s, p) < apart)) continue;
                if (Physics.CheckBox(p + Vector3.up * 0.75f, new Vector3(0.75f, 0.65f, 0.75f))) continue;
                if (!Physics.Raycast(p + Vector3.up, Vector3.down, 1.2f)) continue;
                spots.Add(p);
            }
        if (spots.Count < count) throw new Exception("not enough clear floor for the boxes");
        return spots;
    }

    private static Renderer Part(Transform parent, string name, PrimitiveType type, Vector3 position, Vector3 scale, Quaternion rotation, Material material)
    {
        var go = GameObject.CreatePrimitive(type);
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localRotation = rotation;
        go.transform.localScale = scale;
        var renderer = go.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        return renderer;
    }

    private static Texture2D Tex(string name) =>
        AssetDatabase.LoadAssetAtPath<Texture2D>(new[] { ".png", ".jpg" }.Select(x => Root + "Textures/" + name + x).First(File.Exists));

    private static Material Lit(string name, Color color, Texture2D texture, float smoothness)
    {
        var material = AssetAt(name, () => new Material(Shader.Find("Standard")));
        material.color = color;
        material.mainTexture = texture;
        material.SetFloat("_Glossiness", smoothness);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material AssetAt(string name, Func<Material> create)
    {
        string path = Root + "Materials/" + name + ".mat";
        var asset = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (asset) return asset;
        if (!AssetDatabase.IsValidFolder(Root + "Materials")) AssetDatabase.CreateFolder(Root.TrimEnd('/'), "Materials");
        asset = create();
        AssetDatabase.CreateAsset(asset, path);
        return asset;
    }
}
#endif
