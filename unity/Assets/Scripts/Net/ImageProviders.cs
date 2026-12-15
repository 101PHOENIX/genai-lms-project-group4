using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace MysteryGame.Net
{
    /// <summary>
    /// Live images are restricted by ImageConfig to Cloudflare Workers AI FLUX.2 klein 4B.
    /// Other models are rejected so a failed/unavailable provider always leads to the game's local fallback art.
    /// </summary>
    [Serializable]
    public class ImageProviderSettings
    {
        public string name = "";
        public string type = "cloudflare";
        public bool enabled = true;
        public string base_url = "";
        public string model = "flux-2-klein-4b";
        public string api_key = "";
        [Tooltip("Environment variable holding the Cloudflare Workers AI token")]
        public string api_key_env = "";
        [Tooltip("Words added before / after the game's prompt, to speak each model's prompt dialect (e.g. Animagine tags)")]
        public string prompt_prefix = "";
        public string prompt_suffix = "";
        public string negative_prompt = "";
        public int steps = 0;              // 0 = provider default (20 for sdapi)
        public float cfg_scale = -1f;      // <0 = provider default (7)
        public string sampler = "";        // sdapi sampler_name, e.g. "Euler a"
        public int max_side = 0;           // >0: shrink the long side to this many pixels (CPU models)
        public int timeout_seconds = 0;    // 0 = default per type
        public float min_interval_seconds = -1f; // <0 = default (46 s for keyless Pollinations, else 0)
    }

    [Serializable]
    public class ImageSettings
    {
        public List<ImageProviderSettings> providers = new List<ImageProviderSettings>();
    }

    public static class ImageConfig
    {
        public const string ConfigFile = "image_config.json";

        /// <summary>
        /// Same lookup as llm_config.json: persistentDataPath, StreamingAssets, then (Editor) data/llm/.
        /// Only Cloudflare FLUX.2 klein 4B is accepted; unsupported providers are ignored.
        /// </summary>
        public static ImageSettings Load(out string source)
        {
            var dirs = new List<string> { Application.persistentDataPath, Application.streamingAssetsPath };
#if UNITY_EDITOR
            dirs.Add(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "data", "llm")));
#endif
            foreach (var dir in dirs)
            {
                string path = Path.Combine(dir, ConfigFile);
                if (!File.Exists(path)) continue;
                try
                {
                    var s = JsonUtility.FromJson<ImageSettings>(File.ReadAllText(path));
                    if (s != null && s.providers != null && s.providers.Count > 0)
                    {
                        s.providers = s.providers.Where(p =>
                        {
                            if (p == null) return false;
                            bool allowed = string.Equals(p.type?.Trim(), "cloudflare", StringComparison.OrdinalIgnoreCase) &&
                                           string.Equals(p.model?.Trim(), "flux-2-klein-4b", StringComparison.OrdinalIgnoreCase);
                            if (p.enabled && !allowed)
                                Debug.LogWarning($"[Images] Ignoring provider '{p.name}': only Cloudflare FLUX.2 klein 4B is allowed.");
                            return allowed;
                        }).ToList();
                        source = path;
                        return s;
                    }
                }
                catch (Exception e) { Debug.LogError($"[Images] {path} is not valid JSON ({e.Message}); ignoring it."); }
            }
            source = "defaults";
            return Default();
        }

        public static ImageSettings Default() => new ImageSettings
        {
            providers = new List<ImageProviderSettings>
            {
                new ImageProviderSettings
                {
                    name = "Cloudflare FLUX.2 klein 4B",
                    type = "cloudflare",
                    model = "flux-2-klein-4b",
                    api_key_env = "CLOUDFLARE_API_TOKEN"
                }
            }
        };
    }

    /// <summary>Runtime state of one provider: rate limit, and "down" after a refused connection.</summary>
    public sealed class ImageProvider
    {
        public readonly ImageProviderSettings S;
        public float LastRequest = -999f;
        public bool Down { get; private set; }
        private bool _warnedNoKey;

        public ImageProvider(ImageProviderSettings s) { S = s; }

        public string Type => (S.type ?? "").Trim().ToLowerInvariant();
        public string Label => !string.IsNullOrWhiteSpace(S.name) ? S.name
                             : Type + (string.IsNullOrWhiteSpace(S.model) ? "" : " (" + S.model + ")");

        public string Key
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(S.api_key)) return S.api_key.Trim();
                string env = !string.IsNullOrWhiteSpace(S.api_key_env) ? S.api_key_env.Trim()
                           : Type == "pollinations" ? "POLLINATIONS_API_KEY" : Type == "cloudflare" ? "CLOUDFLARE_API_TOKEN" : "";
                return env.Length == 0 ? "" : (Environment.GetEnvironmentVariable(env) ?? "").Trim();
            }
        }

        public float Interval => S.min_interval_seconds >= 0 ? S.min_interval_seconds
                               : Type == "pollinations" && string.IsNullOrEmpty(Key) ? 46f : 0f;

        private int Timeout => S.timeout_seconds > 0 ? S.timeout_seconds : Type == "pollinations" ? 40 : 300;

        public bool Usable => S.enabled && !Down && Type != "off" &&
                              (Type == "pollinations" ||
                               (Type == "cloudflare" ? CloudflareAccount.Length > 0 && Key.Length > 0 : !string.IsNullOrWhiteSpace(S.base_url)));

        /// <summary>base_url may hold the account id or a full Workers AI URL; else CLOUDFLARE_ACCOUNT_ID.</summary>
        private string CloudflareAccount => !string.IsNullOrWhiteSpace(S.base_url) ? S.base_url.Trim()
                                          : (Environment.GetEnvironmentVariable("CLOUDFLARE_ACCOUNT_ID") ?? "").Trim();

        /// <summary>Generates one image; calls done(texture, null) or done(null, error).</summary>
        public IEnumerator Generate(string prompt, int width, int height, int seed, Action<Texture2D, string> done)
        {
            if (!string.Equals(Type, "cloudflare", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(S.model?.Trim(), "flux-2-klein-4b", StringComparison.OrdinalIgnoreCase))
                return Fail(done, "only Cloudflare FLUX.2 klein 4B is allowed");
            LastRequest = Time.realtimeSinceStartup;
            string p = Join(S.prompt_prefix, prompt, S.prompt_suffix);
            Fit(ref width, ref height);
            switch (Type)
            {
                case "sdapi": return SdApi(p, width, height, seed, done);
                case "openai": return OpenAi(p, width, height, done);
                case "pollinations": return Pollinations(p, width, height, seed, done);
                case "cloudflare": return Cloudflare(p, width, height, seed, done);
                default: return Fail(done, $"unknown provider type '{S.type}'");
            }
        }

        private static IEnumerator Fail(Action<Texture2D, string> done, string error) { done(null, error); yield break; }

        // ---------------------------------------------------------------- sdapi (A1111 / Forge / sd.cpp / Kaggle)

        private IEnumerator SdApi(string prompt, int w, int h, int seed, Action<Texture2D, string> done)
        {
            var body = new StringBuilder("{");
            body.Append("\"prompt\":").Append(Json(prompt));
            body.Append(",\"negative_prompt\":").Append(Json(S.negative_prompt ?? ""));
            body.Append(",\"width\":").Append(w).Append(",\"height\":").Append(h);
            body.Append(",\"steps\":").Append(S.steps > 0 ? S.steps : 20);
            body.Append(",\"cfg_scale\":").Append((S.cfg_scale >= 0 ? S.cfg_scale : 7f).ToString(CultureInfo.InvariantCulture));
            body.Append(",\"seed\":").Append(seed);
            if (!string.IsNullOrWhiteSpace(S.sampler)) body.Append(",\"sampler_name\":").Append(Json(S.sampler));
            body.Append(",\"batch_size\":1,\"n_iter\":1}");

            string text = null, error = null;
            yield return Post(Url("/sdapi/v1/txt2img"), body.ToString(), (t, e) => { text = t; error = e; });
            if (error != null) { done(null, error); yield break; }

            var m = Regex.Match(text ?? "", "\"images\"\\s*:\\s*\\[\\s*\"([^\"]+)\"");
            done(m.Success ? Decode(m.Groups[1].Value) : null, m.Success ? null : "no image in the answer: " + Short(text));
        }

        // ---------------------------------------------------------------- OpenAI-compatible /images/generations

        private IEnumerator OpenAi(string prompt, int w, int h, Action<Texture2D, string> done)
        {
            string body = "{\"prompt\":" + Json(prompt) +
                          (string.IsNullOrWhiteSpace(S.model) ? "" : ",\"model\":" + Json(S.model)) +
                          $",\"n\":1,\"size\":\"{w}x{h}\",\"response_format\":\"b64_json\"}}";
            string text = null, error = null;
            yield return Post(Url("/images/generations"), body, (t, e) => { text = t; error = e; });
            if (error != null) { done(null, error); yield break; }

            var b64 = Regex.Match(text ?? "", "\"b64_json\"\\s*:\\s*\"([^\"]+)\"");
            if (b64.Success) { done(Decode(b64.Groups[1].Value), null); yield break; }
            var url = Regex.Match(text ?? "", "\"url\"\\s*:\\s*\"([^\"]+)\"");
            if (!url.Success) { done(null, "no image in the answer: " + Short(text)); yield break; }
            yield return Download(url.Groups[1].Value.Replace("\\/", "/"), done);
        }

        // ---------------------------------------------------------------- Pollinations

        private IEnumerator Pollinations(string prompt, int w, int h, int seed, Action<Texture2D, string> done)
        {
            // With a key: the new API (gen.pollinations.ai), which serves FLUX.2 klein 4B. Keyless: the classic endpoint (default model only).
            string endpoint = !string.IsNullOrWhiteSpace(S.base_url) ? S.base_url.Trim()
                            : string.IsNullOrEmpty(Key) ? "https://image.pollinations.ai/prompt/" : "https://gen.pollinations.ai/image/";
            if (!endpoint.EndsWith("/")) endpoint += "/";
            string model = (S.model ?? "").Trim();
            if (model.Length > 0 && string.IsNullOrEmpty(Key))
            {
                // Measured 2026: the keyless tier answers 402 to "flux", so leave the model out instead of losing the image.
                if (!_warnedNoKey) Debug.LogWarning($"[Images] Pollinations model '{model}' needs a key (POLLINATIONS_API_KEY). Using the free default model.");
                _warnedNoKey = true;
                model = "";
            }
            string url = endpoint + UnityWebRequest.EscapeURL(prompt).Replace("+", "%20") +
                         $"?width={w}&height={h}&nologo=true&seed={seed}" +
                         (model.Length == 0 ? "" : "&model=" + UnityWebRequest.EscapeURL(model));
            yield return Download(url, done);
        }

        // ---------------------------------------------------------------- Cloudflare Workers AI

        private IEnumerator Cloudflare(string prompt, int w, int h, int seed, Action<Texture2D, string> done)
        {
            string model = string.IsNullOrWhiteSpace(S.model) ? "flux-2-klein-4b" : S.model.Trim();
            if (!model.StartsWith("@cf/", StringComparison.Ordinal)) model = "@cf/black-forest-labs/" + model;
            string acc = CloudflareAccount;
            string url = acc.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? acc.TrimEnd('/')
                       : $"https://api.cloudflare.com/client/v4/accounts/{acc}/ai/run/{model}";
            // P-006: the content filter sometimes refuses harmless objects; one retry with another seed.
            string lastError = null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var form = new List<IMultipartFormSection>
                {
                    new MultipartFormDataSection("prompt", prompt),
                    new MultipartFormDataSection("width", w.ToString(CultureInfo.InvariantCulture)),
                    new MultipartFormDataSection("height", h.ToString(CultureInfo.InvariantCulture)),
                    new MultipartFormDataSection("seed", (seed + attempt * 7919).ToString(CultureInfo.InvariantCulture)),
                };
                using (var req = UnityWebRequest.Post(url, form))
                {
                    req.SetRequestHeader("Authorization", "Bearer " + Key);
                    req.timeout = Timeout;
                    yield return req.SendWebRequest();
                    byte[] data = req.downloadHandler?.data;
                    string ctype = req.GetResponseHeader("Content-Type") ?? "";
                    if (req.result == UnityWebRequest.Result.Success && data != null)
                    {
                        Texture2D tex = null;
                        if (ctype.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                        {
                            tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                            if (!tex.LoadImage(data)) tex = null;
                        }
                        else
                        {
                            var m = Regex.Match(req.downloadHandler.text ?? "", @"""image""\s*:\s*""([^""]+)""");
                            if (m.Success) tex = Decode(m.Groups[1].Value);
                        }
                        if (tex != null) { done(tex, null); yield break; }
                        lastError = "no image in the answer: " + Short(req.downloadHandler.text);
                    }
                    else
                    {
                        MarkDownIfRefused(req);
                        lastError = $"HTTP {req.responseCode}: {req.error} {Short(req.downloadHandler?.text)}";
                        // Only a filter refusal (400 "flagged"/"NSFW") is worth a second seed.
                        string body = (req.downloadHandler?.text ?? "").ToLowerInvariant();
                        if (!(body.Contains("flagged") || body.Contains("nsfw"))) break;
                    }
                }
            }
            done(null, lastError);
        }

        // ---------------------------------------------------------------- HTTP helpers

        private string Url(string path)
        {
            string b = S.base_url.Trim().TrimEnd('/');
            // Accept both "http://host:7860" and "http://host:7860/v1" for the OpenAI type.
            if (path == "/images/generations" && !b.EndsWith("/v1")) b += "/v1";
            return b + path;
        }

        private IEnumerator Post(string url, string json, Action<string, string> done)
        {
            using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                if (!string.IsNullOrEmpty(Key)) req.SetRequestHeader("Authorization", "Bearer " + Key);
                req.timeout = Timeout;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success) done(req.downloadHandler.text, null);
                else
                {
                    MarkDownIfRefused(req);
                    done(null, $"HTTP {req.responseCode}: {req.error} {Short(req.downloadHandler?.text)}");
                }
            }
        }

        private IEnumerator Download(string url, Action<Texture2D, string> done)
        {
            using (var req = UnityWebRequestTexture.GetTexture(url))
            {
                req.timeout = Timeout;
                if (!string.IsNullOrEmpty(Key)) req.SetRequestHeader("Authorization", "Bearer " + Key);
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    MarkDownIfRefused(req);
                    done(null, $"HTTP {req.responseCode}: {req.error}");
                    yield break;
                }
                var tex = DownloadHandlerTexture.GetContent(req);
                done(tex, tex == null ? "the answer is not a PNG/JPG image" : null);
            }
        }

        /// <summary>
        /// A server that is not running (connection refused on localhost, dead tunnel) would cost a timeout on every
        /// image, so after a connection error with no HTTP status the provider is skipped for the rest of the session.
        /// Pollinations is never marked down: its failures are transient (503/429).
        /// </summary>
        private void MarkDownIfRefused(UnityWebRequest req)
        {
            if (Type == "pollinations") return;
            if (req.result == UnityWebRequest.Result.ConnectionError && req.responseCode == 0 &&
                !(req.error ?? "").ToLowerInvariant().Contains("timeout"))
            {
                Down = true;
                Debug.LogWarning($"[Images] {Label} is not reachable at {S.base_url} ({req.error}). Skipping it until the game restarts.");
            }
        }

        private static Texture2D Decode(string b64)
        {
            try
            {
                b64 = b64.Replace("\\/", "/");
                int comma = b64.IndexOf("base64,", StringComparison.Ordinal);
                if (comma >= 0) b64 = b64.Substring(comma + 7);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                return tex.LoadImage(Convert.FromBase64String(b64)) ? tex : null;
            }
            catch (FormatException) { return null; }
        }

        /// <summary>Shrinks to max_side and rounds to multiples of 64, which Stable Diffusion models need.</summary>
        private void Fit(ref int w, ref int h)
        {
            if (Type == "pollinations") return;
            if (S.max_side > 0 && Math.Max(w, h) > S.max_side)
            {
                float k = S.max_side / (float)Math.Max(w, h);
                w = Mathf.RoundToInt(w * k);
                h = Mathf.RoundToInt(h * k);
            }
            w = Math.Max(256, (w + 32) / 64 * 64);
            h = Math.Max(256, (h + 32) / 64 * 64);
        }

        private static string Join(string a, string b, string c)
        {
            var sb = new StringBuilder();
            foreach (var part in new[] { a, b, c })
            {
                if (string.IsNullOrWhiteSpace(part)) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(part.Trim().Trim(','));
            }
            return sb.ToString();
        }

        private static string Short(string s) => string.IsNullOrEmpty(s) ? "" : s.Length <= 200 ? s : s.Substring(0, 200) + "...";

        public static string Json(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char ch in s ?? "")
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
