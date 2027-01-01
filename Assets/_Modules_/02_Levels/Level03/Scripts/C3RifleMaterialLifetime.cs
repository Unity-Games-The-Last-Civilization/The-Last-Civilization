using System.Collections.Generic;
using UnityEngine;

namespace C3TreasurePuzzle
{
    // Restore only the emission values actually present in the supplied GLB.
    // The source has no image textures. Never change shared material assets.
    public sealed class C3RifleMaterialLifetime : MonoBehaviour
    {
        private readonly Dictionary<Material,Material> owned = new Dictionary<Material,Material>();
        private static bool TryEmission(string name,out Color color)
        {
            switch(name)
            {
                case "Brushed__Dark_Metal.001":
                case "Brushed__Dark_Metal.002": color=new Color(.0263758f,.0249358f,.0278627f,1);return true;
                case "Material.001": color=new Color(1f,.00810056f,.0268547f,1);return true;
                case "Emissive_White__2": color=new Color(1f,0,0,1);return true;
                case "Material.003": color=new Color(.486904f,0,0,1);return true;
                case "Material.002": color=Color.white;return true;
                default: color=Color.black;return false;
            }
        }
        internal void RestoreGltfEmission(GameObject model)
        {
            foreach(var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] slots=renderer.sharedMaterials;
                bool changed=false;
                for(int i=0;i<slots.Length;i++)
                {
                    Material source=slots[i];
                    if(!source || !source.HasProperty("_EmissionColor") || !TryEmission(source.name,out var emission))continue;
                    if(!owned.TryGetValue(source,out var material))
                    {
                        material=new Material(source);
                        material.name=source.name+" (R3)";
                        material.EnableKeyword("_EMISSION");
                        material.SetColor("_EmissionColor",emission);
                        material.globalIlluminationFlags=MaterialGlobalIlluminationFlags.None;
                        owned.Add(source,material);
                    }
                    slots[i]=material;changed=true;
                }
                if(changed)renderer.sharedMaterials=slots;
            }
        }
        private void OnDestroy()
        {
            foreach(var material in owned.Values) if(material) Destroy(material);
            owned.Clear();
        }
    }
}