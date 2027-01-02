using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace SDGAdventure.FrontEnd
{
    [DisallowMultipleComponent]
    public sealed class SDGMainMenuVideoBackground : MonoBehaviour
    {
        [SerializeField] private VideoClip clip;
        [SerializeField] private RectTransform staticBackground;

        private VideoPlayer player;
        private RawImage image;
        private RenderTexture target;
        private int firstFrame = -1;

        private void OnEnable()
        {
            if (!clip || !staticBackground) return;

            if (!player)
            {
                player = gameObject.AddComponent<VideoPlayer>();
                player.playOnAwake = false;
                player.isLooping = true;
                player.playbackSpeed = 1f;
                player.audioOutputMode = VideoAudioOutputMode.None;
                player.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
                player.renderMode = VideoRenderMode.RenderTexture;
                player.waitForFirstFrame = true;
                player.skipOnDrop = true;

                var layer = new GameObject("Dynamic Background", typeof(RectTransform),
                    typeof(RawImage), typeof(AspectRatioFitter));
                layer.layer = staticBackground.gameObject.layer;
                layer.transform.SetParent(staticBackground.parent, false);
                layer.transform.SetSiblingIndex(staticBackground.GetSiblingIndex() + 1);
                image = layer.GetComponent<RawImage>();
                image.enabled = false;
                image.raycastTarget = false;
                var fitter = layer.GetComponent<AspectRatioFitter>();
                fitter.aspectRatio = (float)clip.width / clip.height;
                fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            }

            target = new RenderTexture((int)clip.width, (int)clip.height, 0, RenderTextureFormat.ARGB32)
            {
                name = "Main Menu Video Frame"
            };
            if (!target.Create())
            {
                StopPlayback();
                return;
            }

            player.source = VideoSource.VideoClip;
            player.clip = clip;
            player.targetTexture = target;
            player.prepareCompleted += PlayPrepared;
            player.frameReady += RevealOnNextFrame;
            player.errorReceived += OnPlaybackError;
            player.sendFrameReadyEvents = true;
            player.Prepare();
        }

        private void PlayPrepared(VideoPlayer source) => source.Play();

        private void RevealOnNextFrame(VideoPlayer source, long frame)
        {
            // Let the queued video render reach the target before the UI samples it.
            firstFrame = Time.frameCount;
            source.sendFrameReadyEvents = false;
        }

        private void LateUpdate()
        {
            if (firstFrame < 0 || Time.frameCount == firstFrame) return;

            firstFrame = -1;
            image.texture = target;
            image.enabled = true;
        }

        private void OnPlaybackError(VideoPlayer source, string message)
        {
            StopPlayback();
            Debug.LogWarning($"[SDG Main Menu] Background video unavailable: {message}", this);
        }

        private void OnDisable() => StopPlayback();

        private void StopPlayback()
        {
            firstFrame = -1;
            if (image)
            {
                image.enabled = false;
                image.texture = null;
            }

            if (player)
            {
                player.prepareCompleted -= PlayPrepared;
                player.frameReady -= RevealOnNextFrame;
                player.errorReceived -= OnPlaybackError;
                player.sendFrameReadyEvents = false;
                player.Stop();
                player.targetTexture = null;
            }

            if (!target) return;

            target.Release();
            Destroy(target);
            target = null;
        }

        private void OnDestroy()
        {
            if (image) Destroy(image.gameObject);
        }
    }
}

