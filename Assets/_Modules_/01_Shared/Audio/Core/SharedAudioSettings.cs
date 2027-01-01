using System;
using UnityEngine;

namespace SDGAdventure.SharedAudio
{
    public enum AudioChannel { Master, Music, Interface, Effects }

    public readonly struct AudioVolumes
    {
        public readonly float master, music, ui, effects;

        public AudioVolumes(float master, float music, float ui, float effects)
        {
            this.master = Clamp(master);
            this.music = Clamp(music);
            this.ui = Clamp(ui);
            this.effects = Clamp(effects);
        }

        static float Clamp(float value) => float.IsNaN(value) ? 1f : Mathf.Clamp01(value);

        public float Get(AudioChannel channel)
        {
            switch (channel)
            {
                case AudioChannel.Master: return master;
                case AudioChannel.Music: return music;
                case AudioChannel.Interface: return ui;
                default: return effects;
            }
        }

        public AudioVolumes With(AudioChannel channel, float value)
        {
            switch (channel)
            {
                case AudioChannel.Master: return new AudioVolumes(value, music, ui, effects);
                case AudioChannel.Music: return new AudioVolumes(master, value, ui, effects);
                case AudioChannel.Interface: return new AudioVolumes(master, music, value, effects);
                default: return new AudioVolumes(master, music, ui, value);
            }
        }
    }

    public static class SharedAudioSettings
    {
        const string Prefix = "SDG_Settings_V1_";
        const string LegacyMaster = "SDG_FE_MasterVolume";
        static AudioVolumes? current;
        public static event Action<AudioVolumes> Changed;
        public static AudioVolumes Defaults => new AudioVolumes(1f, .65f, .8f, 1f);
        public static AudioVolumes Current => current ?? Load();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { current = null; Changed = null; }

        public static AudioVolumes Load()
        {
            return new AudioVolumes(
                PlayerPrefs.GetFloat(Prefix + "Master", PlayerPrefs.GetFloat(LegacyMaster, Defaults.master)),
                PlayerPrefs.GetFloat(Prefix + "Music", Defaults.music),
                PlayerPrefs.GetFloat(Prefix + "UI", Defaults.ui),
                PlayerPrefs.GetFloat(Prefix + "Effects", Defaults.effects));
        }

        public static void Preview(AudioVolumes volumes)
        {
            current = volumes;
            AudioListener.volume = volumes.master;
            Changed?.Invoke(volumes);
        }

        public static void Save(AudioVolumes volumes)
        {
            PlayerPrefs.SetFloat(Prefix + "Master", volumes.master);
            PlayerPrefs.SetFloat(LegacyMaster, volumes.master);
            PlayerPrefs.SetFloat(Prefix + "Music", volumes.music);
            PlayerPrefs.SetFloat(Prefix + "UI", volumes.ui);
            PlayerPrefs.SetFloat(Prefix + "Effects", volumes.effects);
            PlayerPrefs.Save();
            Preview(volumes);
        }
    }
}
