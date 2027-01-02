using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
using SDGAdventure.SharedAudio;
using SDGAdventure.SharedPlayer;

namespace SDGAdventure.FrontEnd
{
    [Serializable]
    public sealed class SDGSettingsDataV1
    {
        public float master = 1f;
        public float music = .8f;
        public float effects = 1f;
        public float ui = 1f;
        public bool useAlternateMenuMusic = true;
        public AudioVolumes Audio => new AudioVolumes(master, music, ui, effects);
        public bool fullscreen = true;
        public int width;
        public int height;
        public int quality;
        public float sensitivity = 2f;
        public bool invertY;
        public bool autoSave = true;
    }

    /// <summary>Shared preferences: audio, screen and shared player input across level transitions.</summary>
    public sealed class SDGGameSettingsRuntimeV1 : MonoBehaviour
    {
        const string P = "SDG_Settings_V1_";
        const string MenuMusicKey = P + "MenuMusic";
        public const string AutoSaveKey = "SDG_SP_AutoEnabled";
        static SDGGameSettingsRuntimeV1 instance;
        static bool inverted;
        static SDGSettingsDataV1 current;
        readonly Dictionary<int, SourceState> sources = new Dictionary<int, SourceState>();
        readonly Dictionary<int, float> legacyMouseBases = new Dictionary<int, float>();
        float nextInputScan, nextOwnerScan;
        string activeOwner;
        sealed class SourceState { public AudioSource source; public float baseline, lastApplied, lastFactor; public AudioChannel channel; }

        public static bool InvertY { get { return inverted; } }
        public static SDGSettingsDataV1 Current { get { return current ?? Load(); } }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { instance = null; current = null; inverted = false; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            if (instance != null) return;
            GameObject host = new GameObject("SDG Game Settings V1 (persistent)");
            DontDestroyOnLoad(host);
            host.AddComponent<SDGGameSettingsRuntimeV1>();
        }

        void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
            DontDestroyOnLoad(gameObject);
            if (!PlayerPrefs.HasKey(P + "Auto_original"))
                PlayerPrefs.SetInt(P + "Auto_original", PlayerPrefs.GetInt(AutoSaveKey, 1));
            activeOwner = GetOwnerId();
            SyncOwnerAutoSave();
            SharedAudioSettings.Changed += OnAudioChanged;
            PlayerPauseMenu.SensitivitySaved += OnPauseSensitivitySaved;
            Apply(Load(), false);
            SceneManager.sceneLoaded += OnSceneLoaded;
        }
        void OnDestroy()
        {
            if (instance != this) return;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SharedAudioSettings.Changed -= OnAudioChanged;
            PlayerPauseMenu.SensitivitySaved -= OnPauseSensitivitySaved;
            instance = null;
        }
        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ApplySourceVolumes();
            nextInputScan = 0f;
        }
        void Update()
        {
            if (Time.unscaledTime >= nextOwnerScan)
            {
                nextOwnerScan = Time.unscaledTime + .75f;
                string owner = GetOwnerId();
                if (owner != activeOwner) { activeOwner = owner; SyncOwnerAutoSave(); }
                else
                {
                    // Keep the existing save-panel AutoSave button and this settings panel in sync.
                    string ownerKey = P + "Auto_" + owner;
                    int observed = PlayerPrefs.GetInt(AutoSaveKey, 1);
                    if (PlayerPrefs.GetInt(ownerKey, observed) != observed)
                    {
                        PlayerPrefs.SetInt(ownerKey, observed);
                        PlayerPrefs.Save();
                    }
                }
            }
            if (Time.unscaledTime >= nextInputScan)
            {
                nextInputScan = Time.unscaledTime + 1.75f;
                ApplyMouseSettings();
            }
        }

        // Includes short-lived AudioSource.PlayClipAtPoint sources, which may finish within one second.
        void LateUpdate() => ApplySourceVolumes();

        public static SDGSettingsDataV1 Load()
        {
            SDGSettingsDataV1 s = new SDGSettingsDataV1();
            var audio = SharedAudioSettings.Load();
            s.master = audio.master;
            s.music = audio.music;
            s.effects = audio.effects;
            s.ui = audio.ui;
            s.useAlternateMenuMusic = LoadMenuMusicSelection();
            s.fullscreen = PlayerPrefs.GetInt(P + "Fullscreen", Screen.fullScreen ? 1 : 0) != 0;
            s.width = PlayerPrefs.GetInt(P + "Width", 0);
            s.height = PlayerPrefs.GetInt(P + "Height", 0);
            s.quality = PlayerPrefs.GetInt(P + "Quality", QualitySettings.GetQualityLevel());
            s.sensitivity = ReadSensitivity();
            s.invertY = PlayerPrefs.GetInt(P + "InvertY", 0) != 0;
            s.autoSave = ReadOwnerAutoSave();
            return s;
        }
        internal static bool LoadMenuMusicSelection() => PlayerPrefs.GetInt(MenuMusicKey, 1) == 1;

        public static void SaveAndApply(SDGSettingsDataV1 s) => SaveAndApply(s, false);

        internal static void SaveAndApply(SDGSettingsDataV1 s, bool saveMenuMusic)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            SharedAudioSettings.Save(s.Audio);
            if (saveMenuMusic)
                PlayerPrefs.SetInt(MenuMusicKey, s.useAlternateMenuMusic ? 1 : 0);
            else
                s.useAlternateMenuMusic = LoadMenuMusicSelection();
            PlayerPrefs.SetInt(P + "Fullscreen", s.fullscreen ? 1 : 0);
            PlayerPrefs.SetInt(P + "Width", Mathf.Max(0, s.width));
            PlayerPrefs.SetInt(P + "Height", Mathf.Max(0, s.height));
            PlayerPrefs.SetInt(P + "Quality", s.quality);
            PlayerPrefs.SetFloat(P + "Sensitivity", Mathf.Clamp(s.sensitivity, .1f, 10f));
            PlayerPrefs.SetInt(P + "InvertY", s.invertY ? 1 : 0);
            PlayerPrefs.SetInt(P + "Auto_" + GetOwnerId(), s.autoSave ? 1 : 0);
            PlayerPrefs.SetInt(AutoSaveKey, s.autoSave ? 1 : 0);
            PlayerPrefs.Save();
            Apply(s, true);
        }
        static float ReadSensitivity()
        {
            // Older installations may only have the shared player settings.
            if (!PlayerPrefs.HasKey(P + "Sensitivity") && PlayerInputService.Instance &&
                PlayerInputService.Instance.Keybindings != null)
                return PlayerInputService.Instance.Keybindings.Settings.mouseSensitivity;
            return Mathf.Clamp(PlayerPrefs.GetFloat(P + "Sensitivity", 2f), .1f, 10f);
        }

        void OnPauseSensitivitySaved(float sensitivity)
        {
            current.sensitivity = sensitivity;
            PlayerPrefs.SetFloat(P + "Sensitivity", sensitivity);
            PlayerPrefs.Save();
        }

        internal static void ApplyControls(float sensitivity, bool invertY)
        {
            if (current == null) current = Load();
            current.sensitivity = Mathf.Clamp(sensitivity, .1f, 10f);
            inverted = current.invertY = invertY;
            PlayerPrefs.SetFloat(P + "Sensitivity", current.sensitivity);
            PlayerPrefs.SetInt(P + "InvertY", invertY ? 1 : 0);
            PlayerPrefs.Save();
            if (instance) instance.ApplyMouseSettings();
        }

        static void Apply(SDGSettingsDataV1 s, bool changeDisplay)
        {
            current = s;
            inverted = s.invertY;
            SharedAudioSettings.Preview(s.Audio);
            if (QualitySettings.names.Length > 0)
                QualitySettings.SetQualityLevel(Mathf.Clamp(s.quality, 0, QualitySettings.names.Length - 1), true);
#if !UNITY_EDITOR
            if (changeDisplay || (s.width > 0 && s.height > 0))
            {
                if (s.width > 0 && s.height > 0) Screen.SetResolution(s.width, s.height, s.fullscreen);
                else Screen.fullScreen = s.fullscreen;
            }
#else
            // Never resize the Unity Editor Game View automatically.
#endif
            if (instance != null)
            {
                instance.ApplySourceVolumes();
                instance.ApplyMouseSettings();
            }
        }
        static string GetOwnerId()
        {
            try
            {
                Type t = typeof(SDGGameSettingsRuntimeV1).Assembly.GetType("SDGAdventure.FrontEnd.SDGSaveProfilesV2");
                PropertyInfo p = t == null ? null : t.GetProperty("ActiveId", BindingFlags.Public | BindingFlags.Static);
                string id = p == null ? null : p.GetValue(null, null) as string;
                return string.IsNullOrEmpty(id) ? "original" : id;
            }
            catch { return "original"; }
        }
        static bool ReadOwnerAutoSave()
        {
            string key = P + "Auto_" + GetOwnerId();
            return PlayerPrefs.GetInt(key, GetOwnerId() == "original" ? PlayerPrefs.GetInt(AutoSaveKey, 1) : 1) != 0;
        }
        void SyncOwnerAutoSave()
        {
            PlayerPrefs.SetInt(AutoSaveKey, ReadOwnerAutoSave() ? 1 : 0);
            PlayerPrefs.Save();
        }

        void OnAudioChanged(AudioVolumes volumes)
        {
            if (current != null)
            {
                current.master = volumes.master;
                current.music = volumes.music;
                current.effects = volumes.effects;
                current.ui = volumes.ui;
            }
            ApplySourceVolumes();
        }

        static AudioChannel GetAudioChannel(AudioSource audio)
        {
            SDGAudioRoleV1 role = audio.GetComponent<SDGAudioRoleV1>();
            if (role != null)
            {
                if (role.category == SDGAudioRoleV1.Category.Music) return AudioChannel.Music;
                if (role.category == SDGAudioRoleV1.Category.Interface) return AudioChannel.Interface;
                return AudioChannel.Effects;
            }
            string group = audio.outputAudioMixerGroup != null ? audio.outputAudioMixerGroup.name : "";
            string name = (audio.gameObject.name + " " + group).ToLowerInvariant();
            return name.Contains("music") || name.Contains("bgm") || name.Contains("soundtrack") ||
                name.Contains("背景音樂") || name.Contains("配樂") ? AudioChannel.Music : AudioChannel.Effects;
        }
        void ApplySourceVolumes()
        {
            var volumes = SharedAudioSettings.Current;
            AudioSource[] found = FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (AudioSource audio in found)
            {
                if (audio == null || SharedAudioManager.Owns(audio)) continue;
                int key = audio.GetInstanceID();
                SourceState track;
                if (SharedAudioManager.HasSharedRoute(audio) || SharedAudioManager.TryRoute(audio, GetAudioChannel(audio)))
                {
                    // Restore the authored gain if the initial fallback had already adjusted this source.
                    if (sources.TryGetValue(key, out track) && track.source == audio)
                    {
                        if (Mathf.Abs(audio.volume - track.lastApplied) <= .003f) audio.volume = track.baseline;
                        sources.Remove(key);
                    }
                    continue;
                }
                if (!sources.TryGetValue(key, out track) || track.source != audio)
                {
                    track = new SourceState { source = audio, baseline = audio.volume, lastApplied = audio.volume,
                        lastFactor = 1f, channel = GetAudioChannel(audio) };
                    sources[key] = track;
                }
                float newFactor = volumes.Get(track.channel);
                // Preserve fades or audio adjustments made by gameplay scripts.
                if (Mathf.Abs(audio.volume - track.lastApplied) > .003f)
                {
                    if (track.lastFactor > .001f) track.baseline = Mathf.Clamp01(audio.volume / track.lastFactor);
                    else if (audio.volume > .003f) track.baseline = Mathf.Clamp01(audio.volume);
                }
                float target = Mathf.Clamp01(track.baseline * newFactor);
                if (Mathf.Abs(audio.volume - target) > .003f) audio.volume = target;
                track.lastApplied = audio.volume;
                track.lastFactor = newFactor;
            }
            List<int> dead = new List<int>();
            foreach (var pair in sources) if (pair.Value.source == null) dead.Add(pair.Key);
            foreach (int id in dead) sources.Remove(id);
        }
        void ApplyMouseSettings()
        {
            if (current == null) return;
            // Existing shared FPS input saves sensitivity in its own settings store.
            var input = SDGAdventure.SharedPlayer.PlayerInputService.Instance;
            // The input service and settings runtime can initialize in either order.
            if (!PlayerPrefs.HasKey(P + "Sensitivity") && input && input.Keybindings != null)
                current.sensitivity = ReadSensitivity();
            if (input != null && input.Keybindings != null &&
                Mathf.Abs(input.Keybindings.Settings.mouseSensitivity - current.sensitivity) > .01f)
            {
                input.SetMouseSensitivity(current.sensitivity);
            }
            // Legacy mouse-look scripts in C3/Level04 are still supported.
            MonoBehaviour[] behaviours = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID);
            foreach (MonoBehaviour mb in behaviours)
            {
                if (mb == null || !mb.gameObject.scene.IsValid()) continue;
                Type t = mb.GetType();
                if (t.Name != "CameraLook" && t.Name != "C3FirstPersonController") continue;
                // C3 already receives the shared sensitivity multiplier when sharedInput exists.
                // Scaling its private field as well would accidentally square the sensitivity.
                if (t.Name == "C3FirstPersonController")
                {
                    FieldInfo shared = t.GetField("sharedInput", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (shared != null && shared.GetValue(mb) != null) continue;
                }
                FieldInfo f = t.GetField("mouseSensitivity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f == null || f.FieldType != typeof(float)) continue;
                int key = mb.GetInstanceID();
                float original;
                if (!legacyMouseBases.TryGetValue(key, out original))
                {
                    original = (float)f.GetValue(mb);
                    legacyMouseBases[key] = original;
                }
                float desired = original * (current.sensitivity / 2f);
                if (Mathf.Abs((float)f.GetValue(mb) - desired) > .01f) f.SetValue(mb, desired);
            }
        }
    }
}
