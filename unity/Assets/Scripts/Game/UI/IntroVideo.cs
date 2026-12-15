using System.IO;
using MysteryGame.Art;
using MysteryGame.Audio;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using T = MysteryGame.UI.UIKit.Theme;

namespace MysteryGame.UI
{
    /// <summary>
    /// The intro video, narrated by the Director, played the moment the player presses "New Game" while the AI
    /// writes the story and the case. Built by tools/make_intro_video.py into StreamingAssets/intro.mp4
    /// (720p H.264 Baseline) and played by URL, so Unity never imports or transcodes it.
    ///
    /// Windows Media Foundation can take several seconds to open a video the first time, so the video is
    /// <see cref="Preload">prepared on the title screen</see>, on a player that is always active. If it is still not
    /// ready when the player presses New Game, the Director stands on screen ("Welcome...") until it is, for at most
    /// <see cref="PrepareTimeout"/> seconds. Skippable; a missing or broken file just closes the overlay.
    /// </summary>
    public sealed class IntroVideo
    {
        public const string FileName = "intro.mp4";
        public const float PrepareTimeout = 20f;

        private readonly RectTransform _overlay;
        private readonly RawImage _image, _director;
        private readonly Text _loading;
        private readonly VideoPlayer _player;
        private readonly RenderTexture _rt;
        private float _shownAt;
        private bool _shownOnce, _wantPlay, _failed;

        public bool Playing => _overlay.gameObject.activeSelf;

        public IntroVideo(Transform canvas)
        {
            _overlay = UIKit.Stretch(UIKit.Rect("IntroVideo", canvas));
            var black = UIKit.Panel(_overlay, Color.black, "Black");
            UIKit.Stretch(black.rectTransform);

            // Shown only while the video is still opening: the Director waits on stage.
            _director = UIKit.Picture(_overlay, GameArt.Host(), "Director");
            TextureFit.Add(_director, cover: false);
            UIKit.Place(_director.rectTransform, 0.3f, 0.2f, 0.7f, 0.85f);
            _loading = UIKit.Label(_overlay, "", T.Title, TextAnchor.MiddleCenter, T.Accent, FontStyle.Bold);
            UIKit.Place(_loading.rectTransform, 0, 0.05f, 1, 0.2f);

            _rt = new RenderTexture(1280, 720, 0);
            _image = UIKit.Picture(_overlay, _rt, "Video");
            UIKit.Stretch(_image.rectTransform);
            var fit = _image.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fit.aspectRatio = 16f / 9f;
            _image.enabled = false;

            var skip = UIKit.Button(_overlay, "Skip intro  ▶▶", Stop, T.Body, T.PanelLight);
            UIKit.Place(skip.GetComponent<RectTransform>(), 1, 0, 1, 0, -280, 30, 30, -90);

            // The player lives on its own always-active object, so it can prepare while the overlay is hidden.
            var host = new GameObject("IntroVideoPlayer");
            Object.DontDestroyOnLoad(host);
            host.AddComponent<UiTicker>().Tick = Tick;
            _player = host.AddComponent<VideoPlayer>();
            _player.playOnAwake = false;
            _player.isLooping = false;
            _player.skipOnDrop = true;
            _player.waitForFirstFrame = true;
            _player.source = VideoSource.Url;
            _player.renderMode = VideoRenderMode.RenderTexture;
            _player.targetTexture = _rt;
            _player.audioOutputMode = VideoAudioOutputMode.Direct;
            _player.loopPointReached += _ => Stop();
            _player.errorReceived += (_, msg) => { Debug.LogWarning("[Intro] " + msg); _failed = true; Stop(); };
            _player.prepareCompleted += _ => { if (_wantPlay) StartVideo(); };

            _overlay.gameObject.SetActive(false);
        }

        public static string FullPath => Path.Combine(Application.streamingAssetsPath, FileName);

        private static bool Exists(string path) => path.Contains("://") || File.Exists(path);

        /// <summary>Opens the video in the background (call it on the title screen).</summary>
        public void Preload()
        {
            string path = FullPath;
            if (_failed || !Exists(path) || _player.isPrepared || !string.IsNullOrEmpty(_player.url)) return;
            _player.url = path.Contains("://") ? path : "file://" + path.Replace('\\', '/');
            _player.Prepare();
        }

        /// <summary>Plays the intro once per game session. Returns true if it started.</summary>
        public bool PlayOnce()
        {
            if (_shownOnce) return false;
            _shownOnce = true;
            if (_failed || !Exists(FullPath)) { Debug.Log("[Intro] no " + FullPath + ": skipping the intro."); return false; }
            Preload();

            _wantPlay = true;
            _overlay.gameObject.SetActive(true);
            _overlay.SetAsLastSibling();
            _image.enabled = false;
            _director.enabled = true;
            _loading.text = "Welcome, students...";
            GameAudio.Pause(true); // the video brings its own soundtrack and the Director's voice
            _shownAt = Time.unscaledTime;
            if (_player.isPrepared) StartVideo();
            return true;
        }

        private void StartVideo()
        {
            if (!Playing) return;
            _player.Play();
            _image.enabled = true;
            _director.enabled = false;
            _loading.text = "";
        }

        private void Tick()
        {
            if (!Playing || _player.isPlaying) return;
            if (Time.unscaledTime - _shownAt > PrepareTimeout)
            {
                Debug.LogWarning("[Intro] the video did not open in time: skipping it.");
                Stop();
            }
        }

        public void Stop()
        {
            _wantPlay = false;
            if (!Playing) return;
            _overlay.gameObject.SetActive(false);
            // Play may still be waiting for its first frame when the player skips the intro.
            if (_player != null) _player.Stop();
            GameAudio.Pause(false);
        }
    }
}
