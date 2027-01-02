using System.Collections.Generic;
using SDGAdventure.FrontEnd;
using SDGAdventure.ModuleSystem;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SDGAdventure.SharedAudio
{
    // Bridges the shared audio service to the shipped front-end and module registry.
    [DisallowMultipleComponent]
    public sealed class SharedAudioGameIntegration : MonoBehaviour
    {
        const string AlternateMenuCue = "The_Last_Civilization_MainMenu_BGM_02_Loop";
        static readonly Dictionary<string, AudioClip> levelMusic = new Dictionary<string, AudioClip>();
        readonly HashSet<Button> boundButtons = new HashSet<Button>();
        readonly HashSet<PlayerTaskJournal> observedJournals = new HashSet<PlayerTaskJournal>();
        readonly Dictionary<PlayerTaskJournal, int> initialPublications = new Dictionary<PlayerTaskJournal, int>();
        Selectable[] selectables = new Selectable[128];
        int physicsStep;
        static SharedAudioGameIntegration instance;
        static bool creditsMusic;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { levelMusic.Clear(); instance = null; creditsMusic = false; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            if (!instance) new GameObject("SDG Shared Audio Integration").AddComponent<SharedAudioGameIntegration>();
        }

        void Awake()
        {
            if (instance && instance != this) { Destroy(this); return; }
            instance = this;
            DontDestroyOnLoad(gameObject);
            SceneManager.activeSceneChanged += SceneChanged;
            PlayerTaskJournal.ProgressChanged += PlayTaskChange;
        }

        void Start() => ApplySceneMusic(SceneManager.GetActiveScene());

        void OnDestroy()
        {
            if (instance != this) return;
            SceneManager.activeSceneChanged -= SceneChanged;
            PlayerTaskJournal.ProgressChanged -= PlayTaskChange;
            instance = null;
        }

        // Register a project-internal clip by the existing module ID. Passing null clears it.
        public static bool RegisterLevelMusic(string moduleId, AudioClip clip)
        {
            if (!ModuleRegistry.TryGet(moduleId, out var definition)) return false;
            if (clip) levelMusic[definition.ScenePath] = clip;
            else levelMusic.Remove(definition.ScenePath);
            var scene = SceneManager.GetActiveScene();
            if (scene.path == definition.ScenePath) ApplySceneMusic(scene);
            return true;
        }

        static void ApplySceneMusic(Scene scene)
        {
            var manager = SharedAudioManager.Instance;
            if (!manager) return;
            if (scene.path == OfficialFrontEndSession.ScenePath)
            {
                // The persistent source already owns the credits track. Leave its playhead alone.
                if (!creditsMusic) manager.PlayMusic(MenuMusicClip(manager, MenuSelection));
                return;
            }
            creditsMusic = false;
            if (scene.path == ModuleCoordinator.SelectionScenePath)
                manager.PlayTheme();
            else
            {
                levelMusic.TryGetValue(scene.path, out var clip);
                manager.PlayMusic(clip);
            }
        }

        internal static bool MenuSelection => creditsMusic || SDGGameSettingsRuntimeV1.LoadMenuMusicSelection();

        internal static void StartCreditsMusic()
        {
            var manager = SharedAudioManager.Instance;
            if (!manager) return;
            var clip = manager.LoadCue(AlternateMenuCue);
            if (!clip) return;
            creditsMusic = true;
            manager.PlayMusic(clip);
        }

        internal static void CancelCreditsMusic()
        {
            if (!creditsMusic) return;
            creditsMusic = false;
            if (SharedAudioManager.Instance) SharedAudioManager.Instance.PlayMusic(null);
        }

        internal static void ConfirmMenuSelection() => creditsMusic = false;

        internal static void PreviewMenuMusic(bool alternate)
        {
            var manager = SharedAudioManager.Instance;
            if (manager && SceneManager.GetActiveScene().path == OfficialFrontEndSession.ScenePath)
                manager.FadeToMenuMusic(MenuMusicClip(manager, alternate));
        }

        static AudioClip MenuMusicClip(SharedAudioManager manager, bool alternate)
        {
            var clip = alternate ? manager.LoadCue(AlternateMenuCue) : null;
            return clip ? clip : manager.LoadCue(SharedAudioCue.Theme);
        }

        void SceneChanged(Scene oldScene, Scene newScene) => ApplySceneMusic(newScene);

        void PlayTaskChange(PlayerTaskJournal journal, bool published, bool updated)
        {
            bool initial = observedJournals.Add(journal);
            var manager = SharedAudioManager.Instance;
            if (!manager || SDGSaveProgressRuntimeV1.IsRestoringWorld ||
                journal.gameObject.scene != SceneManager.GetActiveScene())
            {
                initialPublications.Remove(journal);
                return;
            }
            if (initial && published)
            {
                // Physics initializes counters (e.g. the star platform total) at level entry.
                // Publish the initial task once after that first physics step has settled.
                initialPublications[journal] = physicsStep + 1;
                return;
            }
            if (initialPublications.ContainsKey(journal)) return;
            if (published) manager.PlayUI(SharedAudioCue.TaskPublished);
            if (updated) manager.PlayUI(SharedAudioCue.TaskUpdated);
        }

        void FixedUpdate() => physicsStep++;

        void LateUpdate()
        {
            if (initialPublications.Count > 0)
            {
                var ready = new List<PlayerTaskJournal>();
                foreach (var pair in initialPublications)
                {
                    if (!pair.Key || pair.Key.gameObject.scene != SceneManager.GetActiveScene() ||
                        SDGSaveProgressRuntimeV1.IsRestoringWorld) ready.Add(pair.Key);
                    else if (physicsStep >= pair.Value)
                    {
                        if (SharedAudioManager.Instance) SharedAudioManager.Instance.PlayUI(SharedAudioCue.TaskPublished);
                        ready.Add(pair.Key);
                    }
                }
                foreach (var journal in ready) initialPublications.Remove(journal);
            }
            observedJournals.RemoveWhere(journal => !journal);
            // Runtime-created menus use uGUI Button as well as the serialized front-end.
            // Bind each instance once. Rebuilding listeners explicitly rebinds the two reused button lists.
            if (selectables.Length < Selectable.allSelectableCount)
                selectables = new Selectable[Selectable.allSelectableCount * 2];
            int count = Selectable.AllSelectablesNoAlloc(selectables);
            for (int i = 0; i < count; i++)
            {
                if (selectables[i] is Button button && IsSharedButton(button) && boundButtons.Add(button))
                    SharedAudioManager.BindButton(button);
                selectables[i] = null;
            }
            boundButtons.RemoveWhere(button => !button);
        }

        static bool IsSharedButton(Button button)
        {
            return button.gameObject.scene.path == OfficialFrontEndSession.ScenePath ||
                button.GetComponentInParent<PlayerMenuCanvas>() ||
                button.GetComponentInParent<SDGPauseMenuR1>() ||
                button.GetComponentInParent<SDGSaveSlotsOverlayV5>() ||
                button.GetComponentInParent<SDGSaveProgressMenuV2>() ||
                button is SDGPauseButtonR1;
        }
    }
}
