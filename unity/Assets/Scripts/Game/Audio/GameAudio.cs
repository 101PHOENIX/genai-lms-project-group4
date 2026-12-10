using System.Collections;
using System.Collections.Generic;
using MysteryGame.Core;
using UnityEngine;

namespace MysteryGame.Audio
{
    public enum Sfx { Dice, Alarm, Clue, Blip, Footsteps, Door, VerdictCorrect, VerdictWrong, Error }

    /// <summary>
    /// Game music and sound effects. Clips live in Assets/Resources/Audio (copied by tools/import_audio.py):
    ///   Audio/Sfx/{dice_roll|body_alarm|clue_found|dialogue_blip|footsteps|door_open|verdict_correct|verdict_wrong}
    ///   Audio/Music/{exploration|crime_discovery|investigation|investigation_late|trial}  (loops)
    ///   Audio/Music/{victory|game_over}  (stingers, played once)
    /// Missing clips are silently skipped, so the game runs with no audio at all.
    /// </summary>
    public sealed class GameAudio : MonoBehaviour
    {
        // Track ids live in Core (MusicTracks) so the music agent and the rules share them.
        public const string Exploration = MusicTracks.Exploration;
        public const string CrimeDiscovery = MusicTracks.CrimeDiscovery;
        public const string Investigation = MusicTracks.Investigation;
        public const string InvestigationLate = MusicTracks.InvestigationLate;
        public const string Trial = MusicTracks.Trial;
        public const string Victory = MusicTracks.Victory;
        public const string GameOver = MusicTracks.GameOver;

        private const float MusicVolume = 0.6f;
        private const float FadeSeconds = 1f;

        private static readonly Dictionary<Sfx, string> SfxFiles = new Dictionary<Sfx, string>
        {
            { Sfx.Dice, "dice_roll" },
            { Sfx.Alarm, "body_alarm" },
            { Sfx.Clue, "clue_found" },
            { Sfx.Blip, "dialogue_blip" },
            { Sfx.Footsteps, "footsteps" },
            { Sfx.Door, "door_open" },
            { Sfx.VerdictCorrect, "verdict_correct" },
            { Sfx.VerdictWrong, "verdict_wrong" },
            // Sfx.Error: no clip yet, stays silent
        };

        private readonly Dictionary<string, AudioClip> _cache = new Dictionary<string, AudioClip>();
        private AudioSource _sfx;
        private AudioSource[] _music;   // two sources, crossfaded
        private int _active;            // index of the source playing the current track
        private string _currentMusic;
        private Coroutine _fade;
        private bool _paused;

        public static GameAudio Instance { get; private set; }

        /// <summary>The track playing (or fading in) now; null = silence.</summary>
        public static string CurrentTrack => Instance == null ? null : Instance._currentMusic;

        private void Awake()
        {
            Instance = this;
            _sfx = gameObject.AddComponent<AudioSource>();
            _sfx.playOnAwake = false;
            _music = new AudioSource[2];
            for (int i = 0; i < 2; i++)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = true;
                src.volume = 0f;
                _music[i] = src;
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Silence everything (e.g. while the intro video plays) and resume afterwards.</summary>
        public static void Pause(bool paused)
        {
            if (Instance == null) return;
            Instance._paused = paused;
            foreach (var src in Instance._music) { if (paused) src.Pause(); else src.UnPause(); }
            if (paused) Instance._sfx.Stop();
        }

        public static void Play(Sfx sfx)
        {
            if (Instance == null || Instance._paused || !SfxFiles.TryGetValue(sfx, out var file)) return;
            var clip = Instance.Load("Audio/Sfx/" + file);
            if (clip != null) Instance._sfx.PlayOneShot(clip);
        }

        /// <summary>
        /// Crossfade to <paramref name="track"/> (a file name in Audio/Music); null fades to silence.
        /// Asking for the track already playing does nothing. Victory and game over play once.
        /// </summary>
        public static void Music(string track)
        {
            if (Instance == null || track == Instance._currentMusic) return;
            Instance._currentMusic = track;
            var clip = track == null ? null : Instance.Load("Audio/Music/" + track);
            bool loop = track != Victory && track != GameOver;
            Instance.CrossfadeTo(clip, loop);
        }

        private AudioClip Load(string path)
        {
            if (!_cache.TryGetValue(path, out var clip))
            {
                clip = Resources.Load<AudioClip>(path);
                _cache[path] = clip; // caches misses too
            }
            return clip;
        }

        private void CrossfadeTo(AudioClip clip, bool loop)
        {
            var from = _music[_active];
            _active = 1 - _active;
            var to = _music[_active];

            to.Stop();
            to.clip = clip;
            to.loop = loop;
            to.volume = 0f;
            if (clip != null) to.Play();

            if (_fade != null) StopCoroutine(_fade);
            if (!isActiveAndEnabled)
            {
                from.Stop();
                from.volume = 0f;
                to.volume = MusicVolume;
                return;
            }
            _fade = StartCoroutine(Fade(from, to));
        }

        private IEnumerator Fade(AudioSource from, AudioSource to)
        {
            float startFrom = from.volume, t = 0f;
            while (t < FadeSeconds)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / FadeSeconds);
                from.volume = Mathf.Lerp(startFrom, 0f, k);
                to.volume = Mathf.Lerp(0f, MusicVolume, k);
                yield return null;
            }
            from.Stop();
            from.volume = 0f;
            to.volume = MusicVolume;
            _fade = null;
        }
    }
}
