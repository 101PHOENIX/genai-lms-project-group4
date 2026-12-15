using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace MysteryGame.Audio
{
    /// <summary>
    /// "Animalese"-style voices (the cute gibberish of Animal Crossing): every letter of the line becomes a very short
    /// sung syllable, with a random pitch wobble per syllable and an intonation curve (rising on questions).
    /// It is synthesised on the fly (sawtooth + two vowel formants), so it needs no model, no samples, no network
    /// and no credits, and works for any text the LLM writes. Each speaker id gets its own pitch, speed and timbre.
    /// Our own approximation; no Nintendo audio is used.
    /// </summary>
    public sealed class Animalese : MonoBehaviour
    {
        [Range(0f, 1f)] [SerializeField] private float volume = 0.8f; // above the music loops
        [Tooltip("Only the start of long lines is voiced, like in the original games")]
        [SerializeField] private float maxSeconds = 4f;
        [Tooltip("Random pitch wobble per syllable, in semitones")]
        [SerializeField] private float variation = 1.6f;

        /// <summary>Global switch (e.g. an options menu).</summary>
        public static bool Enabled = true;
        public static Animalese Instance { get; private set; }
        /// <summary>True when lines are voiced, so the old single dialogue blip can stay silent.</summary>
        public static bool Active => Enabled && Instance != null && !GameAudio.Paused;

        private AudioSource _src;
        private AudioClip _clip;
        private readonly System.Random _rng = new System.Random();

        private void Awake()
        {
            Instance = this;
            _src = gameObject.AddComponent<AudioSource>();
            _src.playOnAwake = false;
            _src.loop = false;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_clip != null) Destroy(_clip);
        }

        /// <summary>Voices a dialogue line; a new line cuts the previous one.</summary>
        public static void Speak(string speakerId, string text)
        {
            if (!Active || string.IsNullOrWhiteSpace(text)) return;
            Instance.SpeakLine(speakerId ?? "", text);
        }

        public static void Stop()
        {
            if (Instance != null && Instance._src != null) Instance._src.Stop();
        }

        private void SpeakLine(string speaker, string text)
        {
            int sr = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;
            float[] data = Synthesize(text, Voice.For(speaker), sr);
            if (data.Length == 0) return;
            _src.Stop();
            if (_clip != null) Destroy(_clip);
            _clip = AudioClip.Create("animalese", data.Length, 1, sr, false);
            _clip.SetData(data, 0);
            _src.clip = _clip;
            _src.volume = volume;
            _src.Play();
        }

        // ------------------------------------------------------------------ voices

        private struct Voice
        {
            public float F0;       // base pitch (Hz)
            public float Char;     // seconds per letter
            public float Formant;  // >1 = smaller, brighter creature

            /// <summary>Stable per speaker (FNV hash, not string.GetHashCode) so a character always sounds the same.</summary>
            public static Voice For(string id)
            {
                if (id == "host") return new Voice { F0 = 105f, Char = 0.068f, Formant = 0.88f }; // the Host: low and slow
                uint h = 2166136261;
                foreach (char ch in id) { h ^= ch; h *= 16777619; }
                float semis = (int)(h % 15) - 5;                       // -5..+9 semitones around 175 Hz
                return new Voice
                {
                    F0 = 175f * Mathf.Pow(2f, semis / 12f),
                    Char = 0.048f + (h >> 8) % 5 * 0.005f,             // 48-68 ms per letter
                    Formant = 0.95f + (h >> 16) % 7 * 0.035f,          // 0.95-1.16
                };
            }
        }

        // ------------------------------------------------------------------ synthesis

        private enum Kind { Voiced, Plosive, Fricative }

        private float[] Synthesize(string text, Voice v, int sr)
        {
            string clean = StripAccents(text.Trim());
            int maxLetters = Math.Max(1, (int)(maxSeconds / v.Char));
            int letters = 0;
            foreach (char ch in clean) if (char.IsLetterOrDigit(ch)) letters++;
            letters = Math.Min(letters, maxLetters);
            if (letters == 0) return new float[0];

            bool question = clean.EndsWith("?");
            bool shout = clean.IndexOf('!') >= 0;
            var buf = new List<float>((int)(sr * (maxSeconds + 0.5f)));
            double phase = 0;
            int done = 0;

            foreach (char raw in clean)
            {
                if (done >= letters) break;
                char c = char.ToLowerInvariant(raw);
                if (!char.IsLetterOrDigit(c))
                {
                    Silence(buf, c == ' ' ? 0.02f : c == ',' || c == ';' || c == ':' ? 0.11f
                               : c == '.' || c == '!' || c == '?' || c == '\n' ? 0.17f : 0f, sr);
                    continue;
                }
                float progress = letters > 1 ? done / (float)(letters - 1) : 0f;
                done++;
                float semis = (float)(_rng.NextDouble() * 2 - 1) * variation;
                semis += question ? progress * progress * 5f : -progress * 1.5f; // rise on questions, fall otherwise
                if (shout) semis += 1.5f;
                if (char.IsUpper(raw)) semis += 2f;
                Syllable(buf, c, v.F0 * Mathf.Pow(2f, semis / 12f), v, sr, ref phase, shout ? 1.15f : 1f);
            }

            float peak = 0f;
            foreach (float s in buf) peak = Mathf.Max(peak, Mathf.Abs(s));
            if (peak < 1e-6f) return new float[0];
            float k = 0.9f / peak;
            var data = buf.ToArray();
            for (int i = 0; i < data.Length; i++) data[i] *= k;
            return data;
        }

        private void Syllable(List<float> buf, char c, float f0, Voice v, int sr, ref double phase, float gain)
        {
            Formants(c, out float f1, out float f2);
            var r1 = new Resonator(f1 * v.Formant, 90f, sr);
            var r2 = new Resonator(f2 * v.Formant, 140f, sr);
            Kind kind = KindOf(c);

            // Consonant: a short burst of brightened noise before the vowel.
            int noise = kind == Kind.Plosive ? (int)(0.007f * sr) : kind == Kind.Fricative ? (int)(0.02f * sr) : 0;
            float prev = 0f;
            for (int i = 0; i < noise; i++)
            {
                float white = (float)(_rng.NextDouble() * 2 - 1);
                buf.Add((white - prev * 0.8f) * 0.25f * gain * (1f - i / (float)noise));
                prev = white;
            }

            // Vowel: sawtooth through two formant resonators, quick attack, long release = the "blip".
            int n = (int)(v.Char * sr);
            float attack = Mathf.Max(1f, 0.004f * sr), releaseStart = 0.55f * n;
            for (int i = 0; i < n; i++)
            {
                phase += f0 / sr;
                if (phase >= 1.0) phase -= 1.0;
                float src = (float)(2.0 * phase - 1.0);
                float y = r1.Process(src) + 0.6f * r2.Process(src);
                float env = i < attack ? i / attack : i > releaseStart ? 1f - (i - releaseStart) / (n - releaseStart) : 1f;
                buf.Add(y * env * gain);
            }
        }

        private static void Silence(List<float> buf, float seconds, int sr)
        {
            for (int i = (int)(seconds * sr); i > 0; i--) buf.Add(0f);
        }

        /// <summary>Vowel colour of each letter's name (b = "bee", f = "ef", r = "ar", ...).</summary>
        private static void Formants(char c, out float f1, out float f2)
        {
            switch (c)
            {
                case 'a': case 'r': f1 = 730; f2 = 1090; break;                       // "ah"
                case 'o': case '0': f1 = 570; f2 = 840; break;                        // "oh"
                case 'u': case 'q': case 'w': f1 = 300; f2 = 870; break;              // "oo"
                case 'i': case 'y': case 'b': case 'c': case 'd': case 'e': case 'g':
                case 'p': case 't': case 'v': case 'z': f1 = 270; f2 = 2290; break;   // "ee"
                default: f1 = 530; f2 = 1840; break;                                   // "eh": f h j k l m n s x, digits
            }
        }

        private static Kind KindOf(char c)
        {
            switch (c)
            {
                case 'b': case 'c': case 'd': case 'g': case 'k': case 'p': case 'q': case 't': return Kind.Plosive;
                case 'f': case 'h': case 'j': case 's': case 'v': case 'x': case 'z': return Kind.Fricative;
                default: return Kind.Voiced;
            }
        }

        private static string StripAccents(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s.Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
            return sb.ToString();
        }

        /// <summary>Two-pole resonator (one formant).</summary>
        private struct Resonator
        {
            private readonly float _a0, _b1, _b2;
            private float _y1, _y2;

            public Resonator(float freq, float bandwidth, int sr)
            {
                float r = Mathf.Exp(-Mathf.PI * bandwidth / sr);
                _a0 = 1f - r;
                _b1 = 2f * r * Mathf.Cos(2f * Mathf.PI * freq / sr);
                _b2 = -r * r;
                _y1 = _y2 = 0f;
            }

            public float Process(float x)
            {
                float y = _a0 * x + _b1 * _y1 + _b2 * _y2;
                _y2 = _y1;
                _y1 = y;
                return y;
            }
        }
    }
}
