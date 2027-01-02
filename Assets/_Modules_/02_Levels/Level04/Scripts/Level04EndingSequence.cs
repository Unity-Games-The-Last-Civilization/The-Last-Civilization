using System;
using System.Collections;
using System.Linq;
using SDGAdventure.FrontEnd;
using SDGAdventure.SharedAudio;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.Video;

namespace SDGAdventure.Level04
{
    [DisallowMultipleComponent]
    internal sealed class Level04EndingSequence : MonoBehaviour
    {
        internal const string VideoResource = "Ending/The_Last_Civilization_Ending";
        private const float FadeSeconds = 1.5f;
        private const float VideoPrepareTimeout = 12f;
        private const float CreditsSpeed = 112f;
        private static readonly Color Gold = new Color32(255, 191, 13, 255);

        private RectTransform overlay;
        private Image veil;
        private VideoPlayer video;
        private RawImage picture;
        private AudioSource soundtrack;
        private PlayerInputService endingInput;
        private bool videoEnded;
        private bool videoErrored;

        internal void Begin(SharedFirstPersonController player, PlayerInputService input, Func<bool> returnToMenu)
        {
            StartCoroutine(Run(player, input, returnToMenu));
        }

        private IEnumerator Run(SharedFirstPersonController player, PlayerInputService input, Func<bool> returnToMenu)
        {
            var roots = gameObject.scene.GetRootGameObjects();
            var canvases = roots.SelectMany(root => root.GetComponentsInChildren<Canvas>())
                .Where(canvas => canvas.enabled).ToArray();
            var sceneAudio = roots.SelectMany(root => root.GetComponentsInChildren<AudioSource>())
                .Where(source => !source.mute).ToArray();
            var rig = player.GetComponent<PlayerPerspectiveRig>();
            bool restoreRig = rig && rig.enabled;
            bool restoreMotor = player.enabled;
            var previousCursorLock = PlayerCursor.LockState;
            bool previousCursorVisible = Cursor.visible;
            float previousTimeScale = Time.timeScale;

            // Freeze both the motor and the third-person follow step at the current pose.
            if (restoreRig) rig.enabled = false;
            player.enabled = false;
            Time.timeScale = 0f;
            endingInput = input;
            SuppressControls();
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
            foreach (var canvas in canvases) canvas.enabled = false;

            BuildOverlay();
            float elapsed = 0f;
            while (elapsed < FadeSeconds)
            {
                yield return null;
                elapsed += Time.unscaledDeltaTime;
                veil.color = new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, elapsed / FadeSeconds));
            }
            yield return null; // Render a fully black frame before presenting a decoded image.

            foreach (var source in sceneAudio)
                if (source) source.mute = true;
            var clip = Resources.Load<VideoClip>(VideoResource);
            if (clip) yield return PlayVideo(clip);
            yield return RollCredits();
            yield return new WaitForSecondsRealtime(.25f);

            // Keep the black overlay in the old scene until the official menu replaces it.
            endingInput = null;
            bool leaving = false;
            try
            {
                leaving = returnToMenu();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
            if (leaving) yield break;

            // The player can still use the regular pause or return passage if loading is unavailable.
            SharedAudioGameIntegration.CancelCreditsMusic();
            foreach (var source in sceneAudio)
                if (source) source.mute = false;
            foreach (var canvas in canvases)
                if (canvas) canvas.enabled = true;
            if (restoreRig && rig) rig.enabled = true;
            if (player) player.enabled = restoreMotor;
            Time.timeScale = previousTimeScale;
            if (input) input.SetContext(PlayerInputContext.Gameplay);
            PlayerCursor.LockState = previousCursorLock;
            Cursor.visible = previousCursorVisible;
            overlay.gameObject.SetActive(false);
            Destroy(overlay.gameObject);
            Destroy(this);
        }

        private void LateUpdate()
        {
            // The Editor or window focus can release the cursor while the ending is still running.
            if (endingInput) SuppressControls();
        }

        private void SuppressControls()
        {
            if (endingInput.Context != PlayerInputContext.Inactive)
                endingInput.SetContext(PlayerInputContext.Inactive);
            if (PlayerCursor.LockState != CursorLockMode.Locked)
                PlayerCursor.LockState = CursorLockMode.Locked;
            if (Cursor.visible) Cursor.visible = false;
        }

        private void BuildOverlay()
        {
            var host = new GameObject("Level04 Ending", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            overlay = host.GetComponent<RectTransform>();
            overlay.SetParent(transform, false);
            var canvas = host.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
            var scaler = host.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            veil = new GameObject("Black Veil", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            Stretch(veil.rectTransform, overlay);
            veil.raycastTarget = false;
            veil.color = Color.clear;
        }

        private IEnumerator PlayVideo(VideoClip clip)
        {
            var host = new GameObject("Ending Video", typeof(RectTransform), typeof(RawImage),
                typeof(AspectRatioFitter), typeof(AudioSource), typeof(VideoPlayer));
            try { PrepareVideo(host, clip); }
            catch (Exception exception) { OnVideoError(video, exception.Message); }

            float prepareDeadline = Time.realtimeSinceStartup + VideoPrepareTimeout;
            while (!videoErrored && !video.isPrepared && Time.realtimeSinceStartup < prepareDeadline)
                yield return null;

            if (!videoErrored && video.isPrepared)
            {
                try { video.Play(); }
                catch (Exception exception) { OnVideoError(video, exception.Message); }
                long lastFrame = -1;
                float progressWindow = Mathf.Max(5f, 4f / Mathf.Max(.1f, (float)clip.frameRate));
                float progressDeadline = Time.realtimeSinceStartup + progressWindow;
                while (!videoEnded && !videoErrored && Time.realtimeSinceStartup < progressDeadline)
                {
                    if (video.frame >= 0 && video.frame != lastFrame && video.texture)
                    {
                        lastFrame = video.frame;
                        progressDeadline = Time.realtimeSinceStartup + progressWindow;
                        picture.texture = video.texture;
                        picture.enabled = true;
                    }
                    yield return null;
                }
            }
            if (!videoEnded && !videoErrored)
                Debug.LogWarning("Level04 ending video timed out. Continuing to credits.", this);
            StopVideo();
            // Destroy is deferred. Silence the video host before starting the credits track.
            host.SetActive(false);
            Destroy(host);
        }

        private void PrepareVideo(GameObject host, VideoClip clip)
        {
            Stretch(host.GetComponent<RectTransform>(), overlay);
            picture = host.GetComponent<RawImage>();
            picture.enabled = false;
            picture.raycastTarget = false;
            var fitter = host.GetComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = (float)clip.width / Mathf.Max(1f, clip.height) *
                Mathf.Max(1f, clip.pixelAspectRatioNumerator) / Mathf.Max(1f, clip.pixelAspectRatioDenominator);

            soundtrack = host.GetComponent<AudioSource>();
            soundtrack.playOnAwake = false;
            soundtrack.spatialBlend = 0f;
            soundtrack.ignoreListenerPause = true;
            SharedAudioManager.TryRoute(soundtrack, AudioChannel.Music);
            SharedAudioSettings.Changed += ApplyAudioVolume;
            ApplyAudioVolume(SharedAudioSettings.Current);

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
            video.loopPointReached += OnVideoEnded;
            video.errorReceived += OnVideoError;
            video.Prepare();
        }

        private void ApplyAudioVolume(AudioVolumes volumes)
        {
            if (!soundtrack) return;
            soundtrack.volume = SharedAudioManager.HasSharedRoute(soundtrack) ? 1f : volumes.music;
            soundtrack.mute = volumes.music <= 0f;
        }

        private void OnVideoEnded(VideoPlayer _) => videoEnded = true;

        private void OnVideoError(VideoPlayer _, string message)
        {
            videoErrored = true;
            Debug.LogWarning("Level04 ending video error. Continuing to credits. " + message, this);
        }

        private void StopVideo()
        {
            SharedAudioSettings.Changed -= ApplyAudioVolume;
            if (picture)
            {
                picture.enabled = false;
                picture.texture = null;
            }
            if (!video) return;
            video.loopPointReached -= OnVideoEnded;
            video.errorReceived -= OnVideoError;
            video.Stop();
            video = null;
        }

        private IEnumerator RollCredits()
        {
            var template = Resources.Load<SDGCreditsR1>("SDGCreditsR1");
            if (!template)
            {
                Debug.LogError("Level04 credits source SDGCreditsR1 is missing.", this);
                yield break;
            }

            // Read the approved credits and font from the prefab asset without activating the menu UI.
            var layout = template.transform.Find("Layout");
            var names = new[] { "PROJECT LEAD", "TEAM MEMBERS", "ADVISOR", "SPECIAL THANKS" };
            var roll = new GameObject("Ending Credits", typeof(RectTransform)).GetComponent<RectTransform>();
            roll.SetParent(overlay, false);
            roll.anchorMin = Vector2.zero;
            roll.anchorMax = Vector2.right;
            roll.pivot = new Vector2(.5f, 0f);
            float height = 0f;
            AddCredit(roll, layout.Find("Header/Subtitle").GetComponent<Text>(), 58, 84f, Gold, ref height);
            height += 62f;
            foreach (string group in names)
            {
                var section = layout.Find(group);
                AddCredit(roll, section.Find("Role").GetComponent<Text>(), 36, 54f, Gold, ref height);
                foreach (var credit in section.GetComponentsInChildren<Text>(true)
                    .Where(label => label.name.StartsWith("Credit ", StringComparison.Ordinal))
                    .OrderBy(label => label.name, StringComparer.Ordinal))
                    AddCredit(roll, credit, 43, 62f, Color.white, ref height);
                height += 52f;
            }
            roll.sizeDelta = new Vector2(0f, height);
            SharedAudioGameIntegration.StartCreditsMusic();
            float position = -height;
            do
            {
                roll.anchoredPosition = new Vector2(0f, position);
                yield return null;
                position += Mathf.Min(Time.unscaledDeltaTime, .1f) * CreditsSpeed;
            } while (position < overlay.rect.height);
            roll.anchoredPosition = new Vector2(0f, position);
            yield return null;
            roll.gameObject.SetActive(false);
            Destroy(roll.gameObject);
        }

        private static void AddCredit(RectTransform roll, Text source, int fontSize, float rowHeight, Color color,
            ref float height)
        {
            var label = new GameObject(source.text, typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            var rect = label.rectTransform;
            rect.SetParent(roll, false);
            rect.anchorMin = Vector2.up;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -height);
            rect.sizeDelta = new Vector2(-120f, rowHeight);
            label.font = source.font;
            label.text = source.text;
            label.alignment = TextAnchor.MiddleCenter;
            label.fontSize = fontSize;
            label.color = color;
            label.raycastTarget = false;
            var tracking = source.GetComponent<SDGCreditsTrackingR1>();
            if (tracking) label.gameObject.AddComponent<SDGCreditsTrackingR1>().spacing = tracking.spacing;
            height += rowHeight;
        }

        private static void Stretch(RectTransform rect, RectTransform parent)
        {
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private void OnDestroy() => StopVideo();
    }
}
