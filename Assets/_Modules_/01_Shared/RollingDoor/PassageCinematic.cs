using System;
using System.Collections.Generic;
using SDGAdventure.SharedAudio;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.Video;

namespace SDGAdventure.Shared
{
    // The caller owns the black veil and the scene handoff.
    internal sealed class PassageCinematic : IDisposable
    {
        private const float PrepareTimeout = 12f;
        private readonly List<AudioSource> muted = new List<AudioSource>();
        private GameObject host;
        private VideoPlayer video;
        private AudioSource soundtrack;
        private RawImage picture;
        private Text hint;
        private bool ended;
        private bool started;
        internal bool Skipped { get; private set; }
        private double deadline;
        private double progressWindow;
        private long lastFrame = -1;

        internal bool Begin(int chapter, Transform veil)
            => Begin($"Ending/The_Last_Civilization_Level{chapter:00}_Ending", veil);

        internal bool Begin(string resource, Transform veil)
        {
            try
            {
                var clip = Resources.Load<VideoClip>(resource);
                if (!clip) return false;

                host = new GameObject("Passage cinematic", typeof(RectTransform),
                    typeof(AudioSource), typeof(VideoPlayer));
                host.transform.SetParent(veil, false);
                var rect = (RectTransform)host.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                BuildPicture(clip);

                soundtrack = host.GetComponent<AudioSource>();
                soundtrack.playOnAwake = false;
                soundtrack.spatialBlend = 0f;
                soundtrack.ignoreListenerPause = true;
                SharedAudioManager.TryRoute(soundtrack, AudioChannel.Music);
                SharedAudioSettings.Changed += ApplyVolume;
                ApplyVolume(SharedAudioSettings.Current);

                video = host.GetComponent<VideoPlayer>();
                video.playOnAwake = false;
                video.isLooping = false;
                video.renderMode = VideoRenderMode.APIOnly;
                video.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
                video.waitForFirstFrame = true;
                if (video.canSetSkipOnDrop) video.skipOnDrop = true;
                video.clip = clip;
                video.audioOutputMode = clip.audioTrackCount > 0 ? VideoAudioOutputMode.AudioSource : VideoAudioOutputMode.None;
                if (clip.audioTrackCount > 0)
                {
                    video.controlledAudioTrackCount = 1;
                    video.EnableAudioTrack(0, true);
                    video.SetTargetAudioSource(0, soundtrack);
                }
                video.loopPointReached += OnEnd;
                video.errorReceived += OnError;
                progressWindow = Mathf.Max(5f, 4f / Mathf.Max(.1f, (float)clip.frameRate));
                deadline = Time.realtimeSinceStartupAsDouble + PrepareTimeout;
                video.Prepare();
                return true;
            }
            catch (Exception error)
            {
                Debug.LogWarning("Passage video unavailable: " + error.Message);
                return false;
            }
        }

        private void BuildPicture(VideoClip clip)
        {
            picture = new GameObject("Picture", typeof(RectTransform), typeof(RawImage),
                typeof(AspectRatioFitter)).GetComponent<RawImage>();
            picture.transform.SetParent(host.transform, false);
            picture.enabled = false;
            picture.raycastTarget = false;
            var fitter = picture.GetComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = (float)clip.width / Mathf.Max(1f, clip.height) *
                Mathf.Max(1f, clip.pixelAspectRatioNumerator) / Mathf.Max(1f, clip.pixelAspectRatioDenominator);

            hint = new GameObject("Skip hint", typeof(RectTransform), typeof(Text), typeof(Outline)).GetComponent<Text>();
            hint.transform.SetParent(host.transform, false);
            hint.enabled = false;
            hint.raycastTarget = false;
            hint.font = PlayerGuiFont.Load();
            hint.fontSize = Mathf.Max(18, Mathf.RoundToInt(28f * Mathf.Min(Screen.width / 1920f, Screen.height / 1080f)));
            hint.alignment = TextAnchor.MiddleRight;
            hint.text = "按任意鍵跳過";
            hint.color = Color.white;
            hint.GetComponent<Outline>().effectDistance = new Vector2(2f, -2f);
            var rect = hint.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.right;
            rect.sizeDelta = new Vector2(hint.fontSize * 10f, hint.fontSize * 2f);
            rect.anchoredPosition = new Vector2(-hint.fontSize * 1.5f, hint.fontSize);
        }

        internal bool ContinuePlayback()
        {
            if (ended || !video) return false;
            try
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now >= deadline)
                {
                    Debug.LogWarning("Passage video timed out. Continuing travel.");
                    return false;
                }
                if (!started)
                {
                    if (!video.isPrepared) return true;
                    MuteScene();
                    started = true;
                    deadline = now + progressWindow;
                    video.Play();
                }
                if (video.frame >= 0 && video.frame != lastFrame && video.texture)
                {
                    lastFrame = video.frame;
                    deadline = now + progressWindow;
                    picture.texture = video.texture;
                    picture.enabled = true;
                }
                if (!picture.enabled) return !ended;
                if (!hint.enabled)
                {
                    hint.enabled = true;
                    // Only a new press after the first visible frame can skip.
                    return !ended;
                }
                if (ended) return false;
                foreach (var device in InputSystem.devices)
                {
                    if (!(device is Keyboard keyboard)) continue;
                    // anyKey stays pressed while another key is held.
                    foreach (var key in keyboard.allKeys)
                    {
                        if (!key.wasPressedThisFrame) continue;
                        Skipped = ended = true;
                        return false;
                    }
                }
                return true;
            }
            catch (Exception error)
            {
                Debug.LogWarning("Passage video interrupted: " + error.Message);
                return false;
            }
        }

        private void MuteScene()
        {
            foreach (var source in UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
            {
                if (source == soundtrack || source.mute) continue;
                if (!muted.Contains(source)) muted.Add(source);
                source.mute = true;
            }
        }

        private void ApplyVolume(AudioVolumes volumes)
        {
            if (!soundtrack) return;
            soundtrack.volume = SharedAudioManager.HasSharedRoute(soundtrack) ? 1f : volumes.music;
            soundtrack.mute = volumes.music <= 0f;
            if (!started) return;

            // The shared manager has reapplied its channel mutes. Restore those new
            // settings on exit, including channels the user has since silenced.
            muted.RemoveAll(SharedAudioManager.Owns);
            MuteScene();
        }

        private void OnEnd(VideoPlayer _) => ended = true;

        private void OnError(VideoPlayer _, string message)
        {
            ended = true;
            Debug.LogWarning("Passage video error: " + message);
        }

        public void Dispose()
        {
            SharedAudioSettings.Changed -= ApplyVolume;
            if (host) host.SetActive(false);
            if (picture) picture.texture = null;
            if (video)
            {
                video.loopPointReached -= OnEnd;
                video.errorReceived -= OnError;
                video.Stop();
                video = null;
            }
            foreach (var source in muted)
                if (source) source.mute = false;
            muted.Clear();
            if (host) UnityEngine.Object.Destroy(host);
            host = null;
        }
    }
}
