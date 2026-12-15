using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using MysteryGame.Core;

namespace MysteryGame.Net
{
    /// <summary>
    /// Live images for the crime scene and key clues use Cloudflare FLUX.2 klein 4B only
    /// (see ImageProviders.cs and data/llm/README.md).
    /// We PREFETCH: as soon as the case file arrives, enqueue the crime scene first, then every key clue.
    /// Every request has a timeout; when every provider fails the room art is used instead.
    /// UI asks <see cref="TryGet"/> when a clue is discovered; if not ready yet it shows the fallback and swaps in
    /// the real image via <see cref="Ready"/> when it lands.
    /// </summary>
    public sealed class LiveImageQueue : MonoBehaviour
    {
        [Tooltip("Key clue splash art (square)")]
        [SerializeField] private int size = 768;
        [Tooltip("Crime scene (16:9, matches the room backgrounds)")]
        [SerializeField] private int sceneWidth = 1024, sceneHeight = 576;

        [Header("Style (Team 2 owns these strings)")]
        [TextArea] [SerializeField] private string crimeSceneStyle =
            "2.5D stylized anime visual novel illustration, bold black ink outlines, sharp cel shading with subtle halftone dot texture, vibrant high-contrast colors, mysterious atmosphere, ";
        [TextArea] [SerializeField] private string clueStyle =
            "2D stylized anime visual novel evidence photo, bold black ink outlines, sharp cel shading with subtle halftone dot texture, high-contrast lighting. Close-up top-down view of ";
        [Tooltip("Secondary style reference (data/visuals/STYLE_REFERENCES.md): generic traits only, never another game's name")]
        [SerializeField] private bool useReferenceStyle = true;
        [TextArea] [SerializeField] private string referenceStyle =
            ", hand-drawn 2D illustration feel with slightly retro grainy texture, playful darkly humorous little details in the props";
        [SerializeField] private string suffix = ", no text, no labels, no watermark";

        [Header("Concurrency")]
        [Tooltip("Max parallel requests when the primary provider has no rate-limit interval (e.g. Cloudflare)")]
        [SerializeField] private int maxConcurrent = 4;

        [Header("Offline fallback")]
        [SerializeField] private Texture2D fallbackCrimeScene;
        [SerializeField] private Texture2D fallbackClue;

        public const string CrimeSceneKey = "__crime_scene__";

        /// <summary>Fired when an image (real or fallback) is available for a key.</summary>
        public event Action<string, Texture2D, bool> Ready; // (key, texture, isLive)

        private readonly Queue<(string key, string prompt)> _pending = new Queue<(string, string)>();
        private readonly Dictionary<string, Texture2D> _done = new Dictionary<string, Texture2D>();
        private int _epoch;
        private int _seed;
        private List<ImageProvider> _providers;

        // --- metrics for the KPI log (Team 5) ---
        public int Requested { get; private set; }
        public int Succeeded { get; private set; }
        public List<float> Latencies { get; } = new List<float>();
        /// <summary>Which provider drew each image (key -> provider label).</summary>
        public Dictionary<string, string> MadeBy { get; } = new Dictionary<string, string>();

        /// <summary>The configured providers, in order, for the title screen / logs.</summary>
        public string ProvidersLabel => string.Join(" -> ", Providers.Where(p => p.S.enabled).Select(p => p.Label));

        private List<ImageProvider> Providers
        {
            get
            {
                if (_providers != null) return _providers;
                var settings = ImageConfig.Load(out string source);
                _providers = settings.providers.Where(p => p != null).Select(p => new ImageProvider(p)).ToList();
                Debug.Log($"[Images] {source}: {ProvidersLabel}");
                return _providers;
            }
        }

        /// <summary>
        /// Call right after the case file is parsed, with (key, subject) pairs, crime scene first (it is shown
        /// at discovery). Subjects come from ImagePrompts: Visual DNA + room + filter-safe crime details.
        /// </summary>
        public void PrefetchCase(IEnumerable<(string key, string subject)> jobs, int seed)
        {
            _epoch++;
            _pending.Clear();
            _done.Clear();
            _inFlight.Clear();
            MadeBy.Clear();
            foreach (var (key, subject) in jobs)
                _pending.Enqueue((key, (key == CrimeSceneKey ? crimeSceneStyle : clueStyle) + subject +
                                       (useReferenceStyle ? referenceStyle : "") +
                                       // a clue that must draw an initial keeps it: no "no text" suffix for it
                                       (subject.Contains(CaseValidator.LetterMarker) ? ", no other text, no watermark" : suffix)));
            _seed = seed;
            var first = Providers.FirstOrDefault(p => p.Usable);
            int workers = first != null && first.Interval <= 0f
                ? Mathf.Clamp(maxConcurrent, 1, Mathf.Max(1, _pending.Count))
                : 1;
            for (int i = 0; i < workers; i++) StartCoroutine(Work(_epoch));
        }

        public bool TryGet(string key, out Texture2D tex) => _done.TryGetValue(key, out tex);

        /// <summary>True once the key has an image (live or fallback) or is not queued at all.</summary>
        public bool IsSettled(string key) => _done.ContainsKey(key) || !_pending.Any(p => p.key == key) && !_inFlight.Contains(key);

        private readonly HashSet<string> _inFlight = new HashSet<string>();

        public Texture2D Fallback(string key) => key == CrimeSceneKey ? fallbackCrimeScene : fallbackClue;

        private IEnumerator Work(int epoch)
        {
            while (epoch == _epoch && _pending.Count > 0)
            {
                var (key, prompt) = _pending.Dequeue();
                _inFlight.Add(key);
                bool scene = key == CrimeSceneKey;
                int w = scene ? sceneWidth : size, h = scene ? sceneHeight : size;
                Texture2D result = null;

                foreach (var provider in Providers)
                {
                    if (epoch != _epoch) yield break;
                    if (!provider.Usable) continue;
                    float wait = provider.Interval - (Time.realtimeSinceStartup - provider.LastRequest);
                    if (wait > 0) yield return new WaitForSecondsRealtime(wait);
                    if (epoch != _epoch) yield break;

                    Requested++;
                    float t0 = Time.realtimeSinceStartup;
                    Texture2D tex = null;
                    string error = null;
                    yield return provider.Generate(prompt, w, h, _seed, (t, e) => { tex = t; error = e; });
                    if (epoch != _epoch) yield break;

                    if (tex != null)
                    {
                        float dt = Time.realtimeSinceStartup - t0;
                        tex.wrapMode = TextureWrapMode.Clamp;
                        Latencies.Add(dt);
                        Succeeded++;
                        MadeBy[key] = provider.Label;
                        Debug.Log($"[Images] {key} ready via {provider.Label} ({dt:0.1}s)");
                        result = tex;
                        break;
                    }
                    Debug.LogWarning($"[Images] {provider.Label} failed for {key}: {error}. Trying the next provider.");
                }

                if (epoch != _epoch) yield break;
                bool live = result != null;
                if (!live) Debug.LogWarning($"[Images] every provider failed for {key}. Using the fallback art.");
                var final = live ? result : Fallback(key);
                _done[key] = final;
                _inFlight.Remove(key);
                Ready?.Invoke(key, final, live);
            }
        }
    }
}
