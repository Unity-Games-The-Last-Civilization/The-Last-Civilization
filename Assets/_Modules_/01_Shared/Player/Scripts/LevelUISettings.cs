using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SDGAdventure.SharedPlayer
{
    [DisallowMultipleComponent, AddComponentMenu("SDG/Level UI Settings")]
    public sealed class LevelUISettings : MonoBehaviour
    {
        [InspectorName("Show Player HUD")] public bool showPlayerHUD = true;
        [InspectorName("Show Dynamic Compass")] public bool showDynamicCompass = true;
        [InspectorName("Enable Inventory UI")] public bool enableInventoryUI = true;
        [InspectorName("Enable Task Journal UI")] public bool enableTaskJournalUI = true;

        private static readonly List<LevelUISettings> active = new List<LevelUISettings>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRegistry() => active.Clear();

        private void OnEnable()
        {
            if (!active.Contains(this)) active.Add(this);
        }

        private void OnDisable() => active.Remove(this);

        public static LevelUISettings For(Scene scene)
        {
            foreach (var settings in active)
                if (settings && settings.gameObject.scene == scene) return settings;
            return null;
        }

        public static LevelUISettings Current => For(SceneManager.GetActiveScene());
    }
}
