using System;
using System.Collections.Generic;
using UnityEngine;

namespace SDGAdventure.CompletePlayer
{
    // Geometry and Built-in PBR material builder for the shared player character.
    // One builder per owner; release runtime-created materials when that owner is destroyed.
    internal sealed class SharedWorkerVisualBuilder : IDisposable
    {
        private const string ResourceFolder = "SharedWorker/";

        private readonly Dictionary<string, Material> palette = new Dictionary<string, Material>();
        private readonly List<Material> ownedMaterials = new List<Material>();
        private Material clothesMaterial;
        private Material accessoriesMaterial;

        public Material GetApocalypticClothesMaterial()
        {
            if (clothesMaterial != null) return clothesMaterial;
            clothesMaterial = LoadOrCreatePbrMaterial(
                "Apoc_Clothes",
                "Apoc_Clothes_Albedo",
                "Apoc_Clothes_Normal",
                "Apoc_Clothes_MetallicSmoothness",
                1.0f,
                new Color(0.95f, 0.95f, 0.95f, 1f),
                null,
                Color.black);
            return clothesMaterial;
        }

        public Material GetApocalypticAccessoriesMaterial()
        {
            if (accessoriesMaterial != null) return accessoriesMaterial;
            accessoriesMaterial = LoadOrCreatePbrMaterial(
                "Apoc_Accessories",
                "Apoc_Accessories_Albedo",
                "Apoc_Accessories_Normal",
                "Apoc_Accessories_MetallicSmoothness",
                0.85f,
                Color.white,
                "Apoc_Accessories_Emissive",
                new Color(2.8f, 2.8f, 2.8f, 1f));
            return accessoriesMaterial;
        }

        public void ApplyApocalypticMaterials(Transform modelRoot)
        {
            if (!modelRoot) return;
            Material clothes = GetApocalypticClothesMaterial();
            Material accessories = GetApocalypticAccessoriesMaterial();
            if (!clothes && !accessories) return;

            foreach (Renderer renderer in modelRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer || !renderer.gameObject.activeSelf || !renderer.enabled) continue;
                Material[] current = renderer.sharedMaterials;
                if (current == null || current.Length == 0) continue;

                string rendererName = renderer.name;
                Material[] updated = new Material[current.Length];
                for (int i = 0; i < current.Length; i++)
                {
                    Material slot = current[i];
                    string slotName = slot != null ? slot.name : string.Empty;
                    if (ContainsIgnoreCase(slotName, "clothes") ||
                        ContainsIgnoreCase(rendererName, "hood"))
                    {
                        updated[i] = clothes != null ? clothes : slot;
                    }
                    else if (ContainsIgnoreCase(slotName, "accessories") ||
                             ContainsIgnoreCase(rendererName, "helmet") ||
                             ContainsIgnoreCase(rendererName, "mask"))
                    {
                        updated[i] = accessories != null ? accessories : slot;
                    }
                    else
                    {
                        updated[i] = (i == 0 && clothes != null) ? clothes : (accessories != null ? accessories : slot);
                    }
                }
                renderer.sharedMaterials = updated;
            }
        }

        private Material LoadOrCreatePbrMaterial(
            string materialName,
            string albedoName,
            string normalName,
            string metallicSmoothnessName,
            float bumpScale,
            Color tint,
            string emissiveName,
            Color emissiveColor)
        {
            Material asset = Resources.Load<Material>(ResourceFolder + materialName);
            if (asset != null && asset.shader != null &&
                asset.shader.name != "Hidden/InternalErrorShader")
            {
                return asset;
            }

            Shader standard = Shader.Find("Standard");
            if (standard == null) return null;

            Material mat = new Material(standard)
            {
                name = materialName + "_Runtime",
                color = tint
            };
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Glossiness", 0.5f);
            mat.SetFloat("_GlossMapScale", 1f);

            Texture2D albedo = Resources.Load<Texture2D>(ResourceFolder + albedoName);
            if (albedo != null) mat.SetTexture("_MainTex", albedo);

            Texture2D normal = Resources.Load<Texture2D>(ResourceFolder + normalName);
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", bumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }

            Texture2D metallicSmooth = Resources.Load<Texture2D>(ResourceFolder + metallicSmoothnessName);
            if (metallicSmooth != null)
            {
                mat.SetTexture("_MetallicGlossMap", metallicSmooth);
                mat.EnableKeyword("_METALLICGLOSSMAP");
            }

            if (!string.IsNullOrEmpty(emissiveName))
            {
                Texture2D emissive = Resources.Load<Texture2D>(ResourceFolder + emissiveName);
                if (emissive != null)
                {
                    mat.SetTexture("_EmissionMap", emissive);
                    mat.SetColor("_EmissionColor", emissiveColor);
                    mat.EnableKeyword("_EMISSION");
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                }
            }

            ownedMaterials.Add(mat);
            return mat;
        }

        private static bool ContainsIgnoreCase(string source, string token)
        {
            return !string.IsNullOrEmpty(source) &&
                   source.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public Material Paint(string key)
        {
            if (palette.TryGetValue(key, out Material found)) return found;
            Color color;
            switch (key)
            {
                case "orange": color = new Color(.88f, .26f, .035f); break;
                case "yellow": color = new Color(.92f, .67f, .07f); break;
                case "green": color = new Color(.06f, .29f, .16f); break;
                case "glow": color = new Color(.20f, .95f, .25f); break;
                case "screen": color = new Color(.025f, .11f, .08f); break;
                case "silver": color = new Color(.68f, .72f, .68f); break;
                case "rust": color = new Color(.38f, .20f, .09f); break;
                case "skin": color = new Color(.56f, .37f, .23f); break;
                case "oil": color = new Color(.15f, .13f, .10f); break;
                case "paper": color = new Color(.68f, .63f, .47f); break;
                case "blue": color = new Color(.08f, .31f, .49f); break;
                case "red": color = new Color(.58f, .055f, .025f); break;
                case "white": color = new Color(.82f, .84f, .72f); break;
                default: color = new Color(.075f, .10f, .105f); break;
            }
            Material m = new Material(Shader.Find("Standard")) { name = "V11_Visual_" + key, color = color };
            m.SetFloat("_Metallic", key == "silver" || key == "rust" ? .65f : .12f);
            m.SetFloat("_Glossiness", key == "glow" ? .55f : .25f);
            if (key == "glow") { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", color * 1.3f); }
            string texture = key == "oil" ? "Oil" : key == "rust" ? "Rust" : key == "silver" || key == "green" ? "Steel" : null;
            if (texture != null) m.mainTexture = Resources.Load<Texture2D>(ResourceFolder + texture);
            palette.Add(key, m);
            ownedMaterials.Add(m);
            return m;
        }

        public Transform Group(Transform parent, string name, Vector3 position)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = position;
            return t;
        }

        public Transform Part(Transform parent, string name, Vector3 position, Vector3 size, string color,
            PrimitiveType shape = PrimitiveType.Cube, Vector3 euler = default(Vector3))
        {
            GameObject go = GameObject.CreatePrimitive(shape);
            go.name = name;
            Collider c = go.GetComponent<Collider>();
            if (c) { c.enabled = false; UnityEngine.Object.Destroy(c); }
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = shape == PrimitiveType.Capsule
                ? new Vector3(size.x, size.y * .5f, size.z) : size;
            go.GetComponent<Renderer>().sharedMaterial = Paint(color);
            return go.transform;
        }

        public void Dispose()
        {
            for (int i = 0; i < ownedMaterials.Count; i++)
            {
                if (ownedMaterials[i] == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(ownedMaterials[i]);
                else UnityEngine.Object.DestroyImmediate(ownedMaterials[i]);
            }
            ownedMaterials.Clear();
            palette.Clear();
            clothesMaterial = null;
            accessoriesMaterial = null;
        }
    }
}
