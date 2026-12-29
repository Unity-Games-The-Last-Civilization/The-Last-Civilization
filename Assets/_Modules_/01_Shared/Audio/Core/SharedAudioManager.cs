using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;

namespace SDGAdventure.SharedAudio
{
    public static class SharedAudioCue
    {
        public const string Button = "按鈕_簡約電子";
        public const string TaskPublished = "全新任務發布提示音";
        public const string TaskUpdated = "任務目標更新提示音";
        public const string Theme = "遊戲主題BGM_loop";
    }

    [DisallowMultipleComponent]
    public sealed class SharedAudioManager : MonoBehaviour
    {
        const string ResourceRoot = "SharedAudio/";
        const float MenuMusicFadeSeconds = .18f;
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        AudioMixer mixer;
        AudioMixerGroup musicGroup, uiGroup, effectsGroup;
        AudioSource music, ui, effects;
        Coroutine musicFade;
        AudioClip musicFadeTarget;
        float musicGain = 1f;
        float musicChannelVolume = 1f;
        bool mixerReady;
        static int lastButtonFrame = -1;
        public static SharedAudioManager Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Instance = null; lastButtonFrame = -1; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            if (!Instance) new GameObject("SDG Shared Audio").AddComponent<SharedAudioManager>();
        }

        void Awake()
        {
            if (Instance && Instance != this) { Destroy(this); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            mixer = Resources.Load<AudioMixer>(ResourceRoot + "SharedAudio");
            music = CreateSource("Music", true, true);
            ui = CreateSource("Interface", false, true);
            effects = CreateSource("Effects", false, false);
            musicGroup = music.outputAudioMixerGroup;
            uiGroup = ui.outputAudioMixerGroup;
            effectsGroup = effects.outputAudioMixerGroup;
            SharedAudioSettings.Changed += ApplyVolumes;
            // AudioMixer.SetFloat must run after Awake; initial source mutes also prevent a loud first frame.
            ApplyVolumes(SharedAudioSettings.Current);
        }

        void Start()
        {
            mixerReady = mixer && music.outputAudioMixerGroup && ui.outputAudioMixerGroup && effects.outputAudioMixerGroup;
            if (!mixerReady) Debug.LogError("SharedAudio mixer or mixer groups are missing.");
            ApplyVolumes(SharedAudioSettings.Current);
        }

        void OnDestroy()
        {
            if (Instance != this) return;
            SharedAudioSettings.Changed -= ApplyVolumes;
            Instance = null;
        }

        AudioSource CreateSource(string group, bool loop, bool ignorePause)
        {
            var host = new GameObject(group);
            host.transform.SetParent(transform, false);
            var source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = loop;
            source.spatialBlend = 0f;
            source.ignoreListenerPause = ignorePause;
            if (mixer)
            {
                var groups = mixer.FindMatchingGroups(group);
                if (groups.Length == 1) source.outputAudioMixerGroup = groups[0];
            }
            return source;
        }

        public static bool Owns(AudioSource source) => Instance && source &&
            (source == Instance.music || source == Instance.ui || source == Instance.effects);

        public static bool HasSharedRoute(AudioSource source) => Instance && source &&
            source.outputAudioMixerGroup && source.outputAudioMixerGroup.audioMixer == Instance.mixer;

        // Adopt unassigned legacy sources without changing their authored volume, fade or spatial settings.
        public static bool TryRoute(AudioSource source, AudioChannel channel)
        {
            if (!Instance || !source || !Instance.mixerReady) return false;
            if (source.outputAudioMixerGroup) return HasSharedRoute(source);
            switch (channel)
            {
                case AudioChannel.Music: source.outputAudioMixerGroup = Instance.musicGroup; break;
                case AudioChannel.Interface: source.outputAudioMixerGroup = Instance.uiGroup; break;
                default: source.outputAudioMixerGroup = Instance.effectsGroup; break;
            }
            return source.outputAudioMixerGroup != null;
        }

        public AudioClip LoadCue(string resourceName)
        {
            if (string.IsNullOrEmpty(resourceName)) return null;
            if (!clips.TryGetValue(resourceName, out var clip))
            {
                clip = Resources.Load<AudioClip>(ResourceRoot + resourceName);
                if (clip) clips.Add(resourceName, clip);
                else Debug.LogError("SharedAudio cue not found: " + resourceName);
            }
            return clip;
        }

        public void PlayTheme() => PlayMusic(LoadCue(SharedAudioCue.Theme));

        // A level may supply its own imported AudioClip. Null ends the current BGM.
        public void PlayMusic(AudioClip clip)
        {
            CancelMusicFade();
            SetMusicGain(1f);
            PlayMusicClip(clip);
        }

        public void FadeToMenuMusic(AudioClip clip)
        {
            if (!clip || (musicFade != null && musicFadeTarget == clip) ||
                (musicFade == null && music.clip == clip && music.isPlaying)) return;
            CancelMusicFade();
            musicFadeTarget = clip;
            musicFade = StartCoroutine(FadeMusic(clip));
        }

        void CancelMusicFade()
        {
            if (musicFade == null) return;
            StopCoroutine(musicFade);
            musicFade = null;
            musicFadeTarget = null;
        }

        IEnumerator FadeMusic(AudioClip clip)
        {
            if (music.clip != clip || !music.isPlaying)
            {
                if (music.isPlaying) yield return FadeMusicGain(0f);
                SetMusicGain(0f);
                PlayMusicClip(clip);
            }
            yield return FadeMusicGain(1f);
            musicFade = null;
            musicFadeTarget = null;
        }

        IEnumerator FadeMusicGain(float target)
        {
            while (musicGain != target)
            {
                yield return null;
                SetMusicGain(Mathf.MoveTowards(musicGain, target, Time.unscaledDeltaTime / MenuMusicFadeSeconds));
            }
        }

        void SetMusicGain(float gain)
        {
            musicGain = gain;
            music.volume = musicChannelVolume * gain;
        }

        void PlayMusicClip(AudioClip clip)
        {
            if (music.clip == clip && music.isPlaying) return;
            music.Stop();
            music.clip = clip;
            if (clip) music.Play();
        }

        public void PlayUI(string cue) => PlayUI(LoadCue(cue));
        public void PlayUI(AudioClip clip) { if (clip) ui.PlayOneShot(clip); }
        public void PlayEffect(AudioClip clip) { if (clip) effects.PlayOneShot(clip); }

        // Unity Button invokes onClick only for an accepted pointer/submit action.
        // Remove our own listener before rebinding so rebuilt/reused buttons never duplicate it.
        public static void BindButton(Button button)
        {
            if (!button) return;
            button.onClick.RemoveListener(PlayButton);
            button.onClick.AddListener(PlayButton);
        }

        public static void PlayButton()
        {
            // A shared action can forward to another legacy button during the same UI operation.
            if (!Instance || lastButtonFrame == Time.frameCount) return;
            lastButtonFrame = Time.frameCount;
            Instance.PlayUI(SharedAudioCue.Button);
        }

        void ApplyVolumes(AudioVolumes volumes)
        {
            musicChannelVolume = ApplyChannel(music, "MusicVolume", volumes.music, musicGain);
            ApplyChannel(ui, "InterfaceVolume", volumes.ui);
            ApplyChannel(effects, "EffectsVolume", volumes.effects);
        }

        float ApplyChannel(AudioSource source, string parameter, float value, float gain = 1f)
        {
            source.mute = value <= 0f;
            bool routed = mixerReady && mixer.SetFloat(parameter, Mathf.Max(-80f, 20f * Mathf.Log10(Mathf.Max(.0001f, value))));
            float channelVolume = routed ? 1f : value;
            source.volume = channelVolume * gain;
            return channelVolume;
        }
    }
}
