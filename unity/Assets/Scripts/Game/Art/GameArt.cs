using System;
using System.Collections.Generic;
using MysteryGame.Core;
using MysteryGame.Core.Llm;
using MysteryGame.Net;
using UnityEngine;

namespace MysteryGame.Art
{
    /// <summary>
    /// Static art lookup (Team 2) with placeholder fallback. Files in Assets/Resources (tools/import_art.py
    /// fills them from data/visuals):
    ///   Characters/{id}_{expression}.png  (neutral | angry | sad | nervous), or Characters/{id}.png
    ///   Backgrounds/{location}.png, Backgrounds/dorm.png (shared dorm template), Backgrounds/map.png
    ///   Host/host.png
    /// Import them as Sprite (2D and UI). Anything missing is drawn as a flat colour block.
    /// </summary>
    public static class GameArt
    {
        private static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>();

        public static Texture Character(string id, string expression = "neutral") =>
            First($"Characters/{id}_{expression}", $"Characters/{id}_{SpriteFallback(expression)}", $"Characters/{id}_neutral", $"Characters/{id}");

        /// <summary>Expressions without their own sprite borrow the closest one ("surprised" has no art: nervous).</summary>
        public static string SpriteFallback(string expression) => expression == "surprised" ? "nervous" : "neutral";

        public static Texture Background(string location, bool isDorm) =>
            isDorm ? First($"Backgrounds/{location}", "Backgrounds/dorm") : First($"Backgrounds/{location}");

        public static Texture Host() => First("Host/host");

        /// <summary>
        /// Offline stand-in for a live image: the crime scene shows the crime room's background, a clue shows
        /// the room it was found in. Only when that art is missing too: a flat colour block.
        /// </summary>
        public static Texture Fallback(string key, CaseFile c, GameContext ctx)
        {
            string location = null;
            if (c != null)
                location = key == ImageKeys.CrimeScene ? c.crime_location : c.Find(key)?.Location;
            if (location != null)
            {
                bool dorm = ctx != null ? ctx.IsDorm(location) : location.StartsWith("dorm_", StringComparison.Ordinal);
                var bg = Background(location, dorm);
                if (bg != null) return bg;
            }
            return Solid(key);
        }

        /// <summary>First existing texture among the Resources paths, or null.</summary>
        private static Texture First(params string[] paths)
        {
            foreach (var path in paths)
            {
                var sprite = Resources.Load<Sprite>(path);
                if (sprite != null) return sprite.texture;
                var tex = Resources.Load<Texture2D>(path);
                if (tex != null) return tex;
            }
            return null;
        }

        /// <summary>Stable colour per key, so each character/room/clue is recognisable without art.</summary>
        public static Color ColorFor(string key)
        {
            int h = 17;
            foreach (char ch in key ?? "") h = h * 31 + ch;
            float hue = (h & 0xFFFF) / 65535f;
            return Color.HSVToRGB(hue, 0.45f, 0.55f);
        }

        public static Texture2D Solid(string key)
        {
            if (Cache.TryGetValue(key, out var t) && t != null) return t;
            t = new Texture2D(2, 2) { name = "placeholder_" + key, filterMode = FilterMode.Point };
            var c = ColorFor(key);
            t.SetPixels(new[] { c, c * 0.9f, c * 0.9f, c });
            t.Apply();
            Cache[key] = t;
            return t;
        }
    }

    /// <summary>Live images for the crime scene and key clues (Pollinations / Gemini later).</summary>
    public interface IImageSource
    {
        void Prefetch(CaseFile c, GameContext ctx, int seed);

        /// <summary>Calls back immediately with whatever exists now, and again if a better image lands later.</summary>
        void Request(string key, Action<Texture, bool> onReady); // (texture, isLive)

        /// <summary>True once the image for this key is final (generated, or every provider gave up).</summary>
        bool IsSettled(string key);
    }

    public static class ImageKeys
    {
        public const string CrimeScene = LiveImageQueue.CrimeSceneKey;
    }

    /// <summary>No network: room art (or a flat colour) for every image.</summary>
    public sealed class PlaceholderImageSource : IImageSource
    {
        private CaseFile _case;
        private GameContext _ctx;

        public void Prefetch(CaseFile c, GameContext ctx, int seed) { _case = c; _ctx = ctx; }
        public void Request(string key, Action<Texture, bool> onReady) => onReady(GameArt.Fallback(key, _case, _ctx), false);
        public bool IsSettled(string key) => true;
    }

    /// <summary>Adapter over the existing LiveImageQueue (rate-limited Pollinations + fallback).</summary>
    public sealed class LiveImageSource : IImageSource
    {
        private readonly LiveImageQueue _queue;
        private readonly Dictionary<string, List<Action<Texture, bool>>> _waiting = new Dictionary<string, List<Action<Texture, bool>>>();

        public LiveImageSource(LiveImageQueue queue)
        {
            _queue = queue;
            _queue.Ready += OnReady;
        }

        private CaseFile _case;
        private GameContext _ctx;

        public void Prefetch(CaseFile c, GameContext ctx, int seed)
        {
            _waiting.Clear();
            _case = c;
            _ctx = ctx;
            var jobs = new List<(string key, string subject)> { (ImageKeys.CrimeScene, ImagePrompts.CrimeScene(c, ctx)) };
            foreach (var k in c.key_clues) jobs.Add((k.id, ImagePrompts.Clue(k)));
            foreach (var f in c.false_clues) jobs.Add((f.id, ImagePrompts.Clue(f.description)));
            foreach (var m in c.minor_clues) jobs.Add((m.id, ImagePrompts.Clue(m.description)));
            _queue.PrefetchCase(jobs, seed);
        }

        public void Request(string key, Action<Texture, bool> onReady)
        {
            if (_queue.TryGet(key, out var tex) && tex != null) { onReady(tex, true); return; }
            onReady(Fallback(key), false);
            if (!_waiting.TryGetValue(key, out var list)) _waiting[key] = list = new List<Action<Texture, bool>>();
            list.Add(onReady);
        }

        public bool IsSettled(string key) => _queue.IsSettled(key);

        private Texture Fallback(string key)
        {
            var fb = _queue.Fallback(key);
            return fb != null ? (Texture)fb : GameArt.Fallback(key, _case, _ctx);
        }

        private void OnReady(string key, Texture2D tex, bool isLive)
        {
            if (!_waiting.TryGetValue(key, out var list)) return;
            _waiting.Remove(key);
            foreach (var cb in list) cb(tex != null ? (Texture)tex : Fallback(key), isLive && tex != null);
        }
    }
}
