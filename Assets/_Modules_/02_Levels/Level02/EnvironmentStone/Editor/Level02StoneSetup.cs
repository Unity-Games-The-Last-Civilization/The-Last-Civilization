#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>第二關石面與海報的編輯器工具；放在 Editor 資料夾，不會進入遊戲執行檔。</summary>
public static class Level02StoneSetup
{
    private const string ScenePath = "Assets/_Modules_/02_Levels/Level02/Imported/Scenes/SampleScene.unity";
    private const string Root = "Assets/_Modules_/02_Levels/Level02/EnvironmentStone/";
    private const string Report = "Logs/level02_stone.txt";
    private const string PosterRoot = "Level02_EcoPosters";
    private const int FloorSlot = 2;
    private static readonly int[] WallSlots = { 6, 21, 26, 27 };

    // 海報中心點與牆面朝向室內的法線；高度避開一般箱子。
    private static readonly (string file, Vector3 center, Vector3 normal)[] Spots =
    {
        ("Poster01_Circulation", new Vector3(8.5f, 2.95f, 29f), Vector3.back),
        ("Poster02_Sorting", new Vector3(18f, 2.95f, 29f), Vector3.back),
        ("Poster03_ReuseBox", new Vector3(25f, 2.95f, 20f), Vector3.left),
        ("Poster04_Water", new Vector3(25f, 2.95f, 13.4f), Vector3.left),
        ("Poster05_Energy", new Vector3(0f, 2.95f, 23.5f), Vector3.right),
        ("Poster06_Reusable", new Vector3(17.5f, 2.95f, 4.51f), Vector3.forward),
    };
    private static readonly Vector2 PosterSize = new Vector2(1.3f, 1.838f);

    [MenuItem("SDG Adventure/Level02/掛上環保海報")]
    private static void Posters() => Run("posters", scene =>
    {
        var factory = Factory(scene);
        var log = new StringBuilder();
        foreach (var spot in Spots) CheckSpot(factory, spot.file, spot.center, spot.normal, log);
        var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == PosterRoot);
        if (old) UnityEngine.Object.DestroyImmediate(old);
        var root = new GameObject(PosterRoot);
        SceneManager.MoveGameObjectToScene(root, scene);
        foreach (var spot in Spots)
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "Posters/" + spot.file + ".jpg");
            if (!texture) throw new Exception("missing " + spot.file);
            string path = Root + "Posters/" + spot.file + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material) { material = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(material, path); }
            material.mainTexture = texture;
            material.SetFloat("_Glossiness", 0.08f);
            material.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(material);
            var poster = GameObject.CreatePrimitive(PrimitiveType.Quad);
            UnityEngine.Object.DestroyImmediate(poster.GetComponent<Collider>());
            poster.name = spot.file;
            poster.transform.SetParent(root.transform, false);
            poster.transform.SetPositionAndRotation(spot.center + spot.normal * 0.02f, Quaternion.LookRotation(-spot.normal));
            poster.transform.localScale = new Vector3(PosterSize.x, PosterSize.y, 1);
            poster.GetComponent<MeshRenderer>().sharedMaterial = material;
        }
        AssetDatabase.SaveAssets();
        return log.ToString();
    }, true);

    [MenuItem("SDG Adventure/Level02/套用石面地板與牆面")]
    private static void Stone() => Run("stone", scene =>
    {
        var floor = StoneMaterial("StoneFloor", 5f, 0f, 0.55f, 0.9f);
        var wall = StoneMaterial("StoneWall", 5f, 0.2f, 0.4f, 0.75f);
        if (!floor || !wall) throw new Exception("stone textures not found; scene unchanged");
        var renderer = FactoryRenderer(scene);
        var materials = renderer.sharedMaterials;
        materials[FloorSlot] = floor;
        foreach (int slot in WallSlots) materials[slot] = wall;
        renderer.sharedMaterials = materials;
        PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
        AssetDatabase.SaveAssets();
        return "stone applied";
    }, true);

    // 只供檢查：用暫時材質測試著色器，並輸出畫面，不寫回場景。
    [MenuItem("SDG Adventure/Level02/輸出檢查畫面")]
    private static void Preview() => Run("preview", scene =>
    {
        var renderer = FactoryRenderer(scene);
        Shoot("current");
        if (renderer.sharedMaterials[FloorSlot].shader.name == "Level02/Stone World") return "stone in place";
        var original = renderer.sharedMaterials;
        var trial = new Material(Shader.Find("Level02/Stone World")) { mainTexture = original[FloorSlot].mainTexture, hideFlags = HideFlags.HideAndDontSave };
        try
        {
            var materials = renderer.sharedMaterials;
            materials[FloorSlot] = trial;
            foreach (int slot in WallSlots) materials[slot] = trial;
            renderer.sharedMaterials = materials;
            Shoot("shader_test");
        }
        finally { renderer.sharedMaterials = original; }
        return "shader supported=" + trial.shader.isSupported;
    }, false);

    private static void Run(string name, Func<Scene, string> work, bool save)
    {
        string result;
        try
        {
            var scene = SceneManager.GetActiveScene();
            if (Application.isPlaying || scene.path != ScenePath) throw new Exception("Level02 scene is not open in edit mode");
            if (save && scene.isDirty) throw new Exception("scene has unsaved changes; nothing done");
            result = "OK " + work(scene);
            if (save) { EditorSceneManager.MarkSceneDirty(scene); result += "\nsaved=" + EditorSceneManager.SaveScene(scene); }
            result += "\ndirty=" + scene.isDirty;
        }
        catch (Exception e) { result = "FAILED " + e; }
        File.WriteAllText(Report, name + "\n" + result);
        Debug.Log("[Level02 Stone] " + name + ": " + result);
    }

    private static GameObject Factory(Scene scene) => scene.GetRootGameObjects().First(g => g.name == "ONLYfactory");

    private static MeshRenderer FactoryRenderer(Scene scene)
    {
        var renderer = Factory(scene).GetComponentsInChildren<MeshRenderer>().First(r => r.name == "factory");
        if (renderer.sharedMaterials.Length != 30) throw new Exception("factory material slots changed");
        return renderer;
    }

    private static Material StoneMaterial(string name, float tile, float edge, float smooth, float glow)
    {
        string source = new[] { ".png", ".jpg" }.Select(x => Root + "Textures/" + name + x).FirstOrDefault(File.Exists);
        if (source == null) return null;
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(source);
        string path = Root + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!material)
        {
            material = new Material(Shader.Find("Level02/Stone World"));
            AssetDatabase.CreateAsset(material, path);
        }
        material.mainTexture = texture;
        material.SetFloat("_TileSize", tile);
        material.SetFloat("_EdgeGrime", edge);
        material.SetFloat("_Glossiness", smooth);
        material.SetFloat("_Metallic", 0.25f);
        material.SetFloat("_Glow", glow);
        material.SetFloat("_Bump", 1.2f);
        material.SetFloat("_Grime", 0.2f);
        EditorUtility.SetDirty(material);
        return material;
    }

    // 四角與中心都必須落在同一面平牆上，避免海報懸空或蓋住門。
    private static void CheckSpot(GameObject factory, string name, Vector3 center, Vector3 normal, StringBuilder log)
    {
        var right = Vector3.Cross(Vector3.up, normal);
        foreach (var o in new[] { Vector2.zero, new Vector2(-.5f, -.5f), new Vector2(.5f, -.5f), new Vector2(-.5f, .5f), new Vector2(.5f, .5f) })
        {
            var p = center + right * (o.x * PosterSize.x) + Vector3.up * (o.y * PosterSize.y);
            var hits = Physics.RaycastAll(p + normal * .5f, -normal, .6f).Where(h => h.transform.IsChildOf(factory.transform)).ToArray();
            if (hits.Length == 0 || hits.Any(h => Mathf.Abs(h.distance - .5f) > .015f)) throw new Exception($"{name} not on flat wall at {p}");
        }
        log.AppendLine(name + " on flat wall");
    }

    private static void Shoot(string prefix)
    {
        var views = new[]
        {
            ("north", new Vector3(13f, 2.6f, 20.5f), new Vector3(13f, 2.2f, 29f)),
            ("east", new Vector3(16f, 2.8f, 15.5f), new Vector3(25f, 2.2f, 15.5f)),
            ("south", new Vector3(14f, 2.6f, 11f), new Vector3(17.5f, 2.6f, 4.5f)),
            ("west", new Vector3(7f, 2.6f, 20f), new Vector3(0f, 2.2f, 21f)),
            ("floor", new Vector3(5f, 1.9f, 6f), new Vector3(6f, .3f, 12f)),
        };
        var holder = new GameObject("preview") { hideFlags = HideFlags.HideAndDontSave };
        var target = new RenderTexture(960, 600, 24);
        var picture = new Texture2D(960, 600, TextureFormat.RGB24, false);
        var previous = RenderTexture.active;
        try
        {
            var camera = holder.AddComponent<Camera>();
            camera.enabled = false; camera.fieldOfView = 60; camera.targetTexture = target; camera.nearClipPlane = .05f;
            var lamp = holder.AddComponent<Light>();
            lamp.type = LightType.Spot; lamp.range = 15; lamp.spotAngle = 65; lamp.intensity = 0.8f; lamp.color = new Color(1f, .94f, .82f);
            foreach (var v in views)
            {
                holder.transform.position = v.Item2; holder.transform.LookAt(v.Item3);
                camera.Render();
                RenderTexture.active = target;
                picture.ReadPixels(new Rect(0, 0, 960, 600), 0, 0); picture.Apply();
                File.WriteAllBytes($"Logs/level02_{prefix}_{v.Item1}.jpg", picture.EncodeToJPG(88));
            }
        }
        finally
        {
            RenderTexture.active = previous;
            UnityEngine.Object.DestroyImmediate(holder); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(picture);
        }
    }
}
#endif
