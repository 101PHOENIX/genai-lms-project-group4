using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MysteryGame.Core.Llm
{
    // ---------------------------------------------------------------------------------
    // Provider-agnostic LLM client. Engine-free: Unity plugs in UnityWebRequest (ILlmHttp)
    // and JsonUtility (IJsonCodec); the xUnit tests plug in fakes / HttpClient.
    // NOTE: no ConfigureAwait(false) anywhere: in Unity the HTTP call must stay on the main thread.
    // ---------------------------------------------------------------------------------

    /// <summary>Raw HTTP result. Status 0 = no response at all (offline, DNS, timeout).</summary>
    public sealed class HttpResult
    {
        public long Status;
        public string Body;
        public string Error;
        public bool Ok => Status >= 200 && Status < 300;
    }

    public interface ILlmHttp
    {
        /// <summary>POST a JSON body. Must not throw for HTTP errors; return the status instead.</summary>
        Task<HttpResult> PostJson(string url, IDictionary<string, string> headers, string body, int timeoutSeconds);
    }

    /// <summary>JSON (de)serialisation of [Serializable] classes with public fields. Throws FormatException on bad JSON.</summary>
    public interface IJsonCodec
    {
        T FromJson<T>(string json);
        string ToJson(object value);
    }

    public sealed class LlmException : Exception
    {
        /// <summary>False when retrying is pointless (no network, bad key, blocked prompt).</summary>
        public bool Retryable { get; }
        public long Status { get; }

        public LlmException(string message, long status, bool retryable) : base(message)
        {
            Status = status;
            Retryable = retryable;
        }
    }

    public enum LlmProvider { Offline, Gemini, Groq, Pollinations, OpenAICompatible, HuggingFace }

    /// <summary>
    /// One agent's override in llm_config.json ("agents": {"plot": {...}, ...}). Empty fields inherit the
    /// global settings; model, base_url and api_key are only inherited when the provider is inherited too
    /// (a Groq key or model id means nothing to Hugging Face).
    /// </summary>
    [Serializable]
    public class AgentSettings
    {
        public string provider = "";       // "" = same as the global provider
        public string api_key = "";
        public string model = "";
        public string base_url = "";
        public int timeout_seconds = 0;    // 0 = inherit
        public float temperature = -1f;    // < 0 = inherit
    }

    /// <summary>The four AI agents of the game (see Core/Agents).</summary>
    [Serializable]
    public class AgentSettingsSet
    {
        public AgentSettings plot = new AgentSettings();      // story arc + ending (and case files unless "cases" is set)
        public AgentSettings cases = new AgentSettings();     // case files; empty = same as plot. "offline" = the scripted generator (fast)
        public AgentSettings dialogue = new AgentSettings();  // NPC interrogations ("BuLLe")
        public AgentSettings host = new AgentSettings();      // the Host's live lines + trial debate
        public AgentSettings music = new AgentSettings();     // which music loop fits the moment
    }

    /// <summary>Which provider/model to use. See LlmSettings.Resolve for where the values come from.</summary>
    [Serializable]
    public class LlmSettings
    {
        public string provider = "auto";   // auto | gemini | groq | huggingface | pollinations | openai | offline
        public string api_key = "";
        public string model = "";          // empty = provider default (with fallbacks)
        public string base_url = "";       // only for provider "openai" (any OpenAI-compatible endpoint, e.g. Ollama)
        public int timeout_seconds = 60;
        public float temperature = 0.9f;
        public AgentSettingsSet agents = new AgentSettingsSet();

        public static readonly string[] AgentNames = { "plot", "cases", "dialogue", "host", "music" };

        /// <summary>The effective settings of one agent: its overrides on top of the global ones.</summary>
        public LlmSettings ForAgent(string agent)
        {
            if (agent == "cases" && IsEmpty(agents?.cases)) return ForAgent("plot"); // case files follow the plot agent
            var a = agent == "plot" ? agents?.plot : agent == "cases" ? agents?.cases : agent == "dialogue" ? agents?.dialogue
                  : agent == "host" ? agents?.host : agent == "music" ? agents?.music : null;
            if (a == null) return Copy();
            bool own = !string.IsNullOrWhiteSpace(a.provider) && !SameProvider(a.provider, provider);
            return new LlmSettings
            {
                provider = own ? a.provider.Trim() : provider,
                api_key = !string.IsNullOrWhiteSpace(a.api_key) ? a.api_key : own ? "" : api_key,
                model = !string.IsNullOrWhiteSpace(a.model) ? a.model : own ? "" : model,
                base_url = !string.IsNullOrWhiteSpace(a.base_url) ? a.base_url : own ? "" : base_url,
                timeout_seconds = a.timeout_seconds > 0 ? a.timeout_seconds : timeout_seconds,
                temperature = a.temperature >= 0 ? a.temperature : temperature,
                agents = new AgentSettingsSet(),
            };
        }

        private static bool IsEmpty(AgentSettings a) =>
            a == null || (string.IsNullOrWhiteSpace(a.provider) && string.IsNullOrWhiteSpace(a.model) && string.IsNullOrWhiteSpace(a.api_key) &&
                          string.IsNullOrWhiteSpace(a.base_url) && a.timeout_seconds <= 0 && a.temperature < 0);

        private LlmSettings Copy() => new LlmSettings
        {
            provider = provider, api_key = api_key, model = model, base_url = base_url,
            timeout_seconds = timeout_seconds, temperature = temperature, agents = new AgentSettingsSet(),
        };

        private static bool SameProvider(string a, string b) => Norm(a) == Norm(b);

        private static string Norm(string p)
        {
            p = (p ?? "").Trim().ToLowerInvariant();
            return p == "hf" ? "huggingface" : p == "mock" ? "offline" : p;
        }

        public static readonly string[] GeminiModels = { "gemini-flash-latest", "gemini-2.5-flash" };
        // llama-3.3-70b-versatile was retired by Groq on 2026-08-16.
        public static readonly string[] GroqModels = { "openai/gpt-oss-120b", "openai/gpt-oss-20b" };
        public static readonly string[] PollinationsModels = { "openai" };
        // Hugging Face Inference Providers (router.huggingface.co, OpenAI format). A model no provider serves
        // answers 400 "not supported" and the client falls through to the next one.
        public static readonly string[] HuggingFaceModels = { "meta-llama/Llama-3.1-8B-Instruct", "Qwen/Qwen2.5-7B-Instruct" };

        /// <summary>
        /// Picks the provider. "auto": a Gemini key -> Gemini, a Groq key -> Groq, otherwise the free
        /// keyless Pollinations endpoint. <paramref name="env"/> reads environment variables.
        /// </summary>
        public LlmProvider ResolveProvider(Func<string, string> env, out string key)
        {
            env = env ?? (_ => null);
            string p = (provider ?? "auto").Trim().ToLowerInvariant();
            string gemini = First(api_key, env("GEMINI_API_KEY"), env("GOOGLE_API_KEY"));
            string groq = First(api_key, env("GROQ_API_KEY"));
            string hf = First(api_key, env("HF_TOKEN"), env("HUGGINGFACE_API_KEY"));
            switch (p)
            {
                case "offline": case "mock": key = null; return LlmProvider.Offline;
                case "gemini": key = gemini; return LlmProvider.Gemini;
                case "groq": key = groq; return LlmProvider.Groq;
                case "huggingface": case "hf": key = hf; return LlmProvider.HuggingFace;
                case "pollinations": key = First(api_key, env("POLLINATIONS_API_KEY")); return LlmProvider.Pollinations;
                case "openai": case "local": case "ollama": key = First(api_key, env("OPENAI_API_KEY")); return LlmProvider.OpenAICompatible;
            }
            // auto: a key in the config file decides by its shape, then the environment.
            if (!string.IsNullOrEmpty(api_key))
            {
                key = api_key;
                if (api_key.StartsWith("gsk_", StringComparison.Ordinal)) return LlmProvider.Groq;
                if (api_key.StartsWith("hf_", StringComparison.Ordinal)) return LlmProvider.HuggingFace;
                return LlmProvider.Gemini;
            }
            if (!string.IsNullOrEmpty(env("GEMINI_API_KEY")) || !string.IsNullOrEmpty(env("GOOGLE_API_KEY")))
            { key = First(env("GEMINI_API_KEY"), env("GOOGLE_API_KEY")); return LlmProvider.Gemini; }
            if (!string.IsNullOrEmpty(env("GROQ_API_KEY"))) { key = env("GROQ_API_KEY"); return LlmProvider.Groq; }
            string hfEnv = First(env("HF_TOKEN"), env("HUGGINGFACE_API_KEY"));
            if (!string.IsNullOrEmpty(hfEnv)) { key = hfEnv; return LlmProvider.HuggingFace; }
            key = First(env("POLLINATIONS_API_KEY"));
            if (!string.IsNullOrEmpty(key)) return LlmProvider.Pollinations;
            // No key at all: keyless Pollinations caps replies at 800 tokens and 1 reply / 45 s (measured
            // 2026-11-26), too little for a case file or live dialogue -> the offline Game Master.
            return LlmProvider.Offline;
        }

        private static string First(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
    }

    /// <summary>One chat completion with retries, backoff on rate limits and model fallback.</summary>
    public sealed class LlmClient
    {
        private readonly ILlmHttp _http;
        private readonly IJsonCodec _json;
        private readonly List<string> _models;
        private int _modelIndex;

        public LlmProvider Provider { get; }
        public string ApiKey { get; }
        public string BaseUrl { get; }
        public int TimeoutSeconds { get; set; }
        public float Temperature { get; set; }
        /// <summary>Attempts per call on 429/5xx/timeouts.</summary>
        public int MaxAttempts { get; set; } = 3;
        /// <summary>Most tokens one answer may use (0 = the server's limit). Caps a runaway reply on a slow local model.</summary>
        public int MaxTokens { get; set; }
        /// <summary>Wait before retry n (1-based). Free tiers allow ~1 request / 15 s. Tests set it to zero.</summary>
        public Func<int, TimeSpan> Backoff { get; set; } = n => TimeSpan.FromSeconds(4 * n);

        /// <summary>
        /// Max characters of system + user prompt the provider accepts. Pollinations' keyless tier refuses
        /// more than 16,000 (HTTP 413, measured 2026-11-26); callers shorten retries to fit.
        /// </summary>
        public int MaxPromptChars { get; set; }

        public string Model => _models[Math.Min(_modelIndex, _models.Count - 1)];
        public string Label => $"{Provider} ({Model})" + (CanWriteCaseFiles ? "" : ", dialogue only");

        /// <summary>
        /// False for keyless Pollinations: its 800-token reply cap cuts every case file (~2,500 tokens) short,
        /// so cases come from the offline generator and only the dialogue is live.
        /// </summary>
        public bool CanWriteCaseFiles => !(Provider == LlmProvider.Pollinations && string.IsNullOrEmpty(ApiKey));

        public LlmClient(ILlmHttp http, IJsonCodec json, LlmProvider provider, string apiKey, string model = null,
                         string baseUrl = null, int timeoutSeconds = 60, float temperature = 0.9f)
        {
            if (provider == LlmProvider.Offline) throw new ArgumentException("Offline has no client", nameof(provider));
            if ((provider == LlmProvider.Gemini || provider == LlmProvider.Groq || provider == LlmProvider.HuggingFace) && string.IsNullOrEmpty(apiKey))
                throw new ArgumentException($"{provider} needs an API key");
            if (provider == LlmProvider.OpenAICompatible && string.IsNullOrEmpty(baseUrl))
                throw new ArgumentException("provider 'openai' needs base_url");
            _http = http ?? throw new ArgumentNullException(nameof(http));
            _json = json ?? throw new ArgumentNullException(nameof(json));
            Provider = provider;
            ApiKey = apiKey;
            BaseUrl = baseUrl;
            TimeoutSeconds = timeoutSeconds > 0 ? timeoutSeconds : 60;
            Temperature = temperature;
            MaxPromptChars = provider == LlmProvider.Pollinations && string.IsNullOrEmpty(apiKey) ? 15500 : 200000;

            var defaults = provider == LlmProvider.Gemini ? LlmSettings.GeminiModels
                         : provider == LlmProvider.Groq ? LlmSettings.GroqModels
                         : provider == LlmProvider.Pollinations ? LlmSettings.PollinationsModels
                         : provider == LlmProvider.HuggingFace ? LlmSettings.HuggingFaceModels
                         : new string[0];
            _models = new List<string>();
            if (!string.IsNullOrWhiteSpace(model)) _models.Add(model.Trim());
            _models.AddRange(defaults.Where(m => !_models.Contains(m)));
            if (_models.Count == 0) throw new ArgumentException("provider 'openai' needs a model");
        }

        /// <summary>Returns the model's text. Throws LlmException when every attempt failed.</summary>
        public async Task<string> Complete(string system, string user, bool jsonMode = true, int? seed = null)
        {
            LlmException last = null;
            bool useJsonMode = jsonMode;
            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                if (attempt > 1)
                {
                    var wait = Backoff(attempt - 1);
                    if (wait > TimeSpan.Zero) await Task.Delay(wait);
                }

                BuildRequest(system, user, useJsonMode, seed, out string url, out var headers, out string body);
                var res = await _http.PostJson(url, headers, body, TimeoutSeconds);

                if (res.Ok)
                {
                    try { return ParseReply(res.Body); }
                    catch (LlmException e) { last = e; if (!e.Retryable) throw; continue; }
                }

                string err = Short(res.Body ?? res.Error);
                if (res.Status == 0) last = new LlmException($"{Provider}: no response ({res.Error})", 0, true);
                else if (res.Status == 401 || res.Status == 403)
                    throw new LlmException($"{Provider}: API key rejected ({res.Status}): {err}", res.Status, false);
                else if (IsModelGone(res.Status, res.Body) && _modelIndex < _models.Count - 1)
                {
                    _modelIndex++;  // e.g. a retired model: move to the next one for this and later calls
                    attempt--;      // a model switch is not a failed attempt
                    last = new LlmException($"{Provider}: model unavailable ({res.Status}): {err}", res.Status, true);
                    continue;
                }
                else if (res.Status == 400 && useJsonMode && Regex.IsMatch(res.Body ?? "", "response_format|json", RegexOptions.IgnoreCase))
                {
                    useJsonMode = false; // some models reject JSON mode; we parse leniently anyway
                    attempt--;
                    last = new LlmException($"{Provider}: JSON mode rejected: {err}", res.Status, true);
                    continue;
                }
                else if (res.Status == 402 && Regex.IsMatch(res.Body ?? "", @"credit|subscribe|billing|quota", RegexOptions.IgnoreCase))
                    // e.g. Hugging Face: "Purchase pre-paid credits..." (Pollinations' 402 is a rate limit: retried below)
                    throw new LlmException($"{Provider}: no credits left ({res.Status}): {err}", res.Status, false);
                else if (res.Status == 413)
                    throw new LlmException($"{Provider}: prompt too long ({system.Length + user.Length} chars): {err}", res.Status, false);
                else if (res.Status == 402 || res.Status == 408 || res.Status == 429 || res.Status >= 500)
                    last = new LlmException($"{Provider}: busy or rate-limited ({res.Status}): {err}", res.Status, true);
                else
                    throw new LlmException($"{Provider}: request failed ({res.Status}): {err}", res.Status, false);
            }
            throw last ?? new LlmException($"{Provider}: failed", 0, false);
        }

        // ------------------------------------------------------------------ wire formats

        public void BuildRequest(string system, string user, bool jsonMode, int? seed,
                                 out string url, out Dictionary<string, string> headers, out string body)
        {
            headers = new Dictionary<string, string>();
            string temp = Temperature.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);
            if (Provider == LlmProvider.Gemini)
            {
                url = $"https://generativelanguage.googleapis.com/v1beta/models/{Model}:generateContent";
                headers["x-goog-api-key"] = ApiKey;
                body = "{\"systemInstruction\":{\"parts\":[{\"text\":" + Json.Str(system) + "}]}," +
                       "\"contents\":[{\"role\":\"user\",\"parts\":[{\"text\":" + Json.Str(user) + "}]}]," +
                       "\"generationConfig\":{\"temperature\":" + temp +
                       (jsonMode ? ",\"responseMimeType\":\"application/json\"" : "") + "}}";
                return;
            }

            url = Provider == LlmProvider.Groq ? "https://api.groq.com/openai/v1/chat/completions"
                : Provider == LlmProvider.Pollinations ? "https://text.pollinations.ai/openai"
                : Provider == LlmProvider.HuggingFace ? "https://router.huggingface.co/v1/chat/completions"
                : BaseUrl.TrimEnd('/') + "/chat/completions";
            if (!string.IsNullOrEmpty(ApiKey)) headers["Authorization"] = "Bearer " + ApiKey;
            body = "{\"model\":" + Json.Str(Model) +
                   ",\"messages\":[{\"role\":\"system\",\"content\":" + Json.Str(system) + "},{\"role\":\"user\",\"content\":" + Json.Str(user) + "}]" +
                   ",\"temperature\":" + temp +
                   (MaxTokens > 0 ? ",\"max_tokens\":" + MaxTokens : "") +
                   (seed.HasValue && Provider == LlmProvider.Pollinations ? ",\"seed\":" + seed.Value : "") +
                   (jsonMode ? ",\"response_format\":{\"type\":\"json_object\"}" : "") + "}";
        }

        public string ParseReply(string responseBody)
        {
            if (Provider == LlmProvider.Gemini)
            {
                GeminiResponse r;
                try { r = _json.FromJson<GeminiResponse>(responseBody); }
                catch (FormatException e) { throw new LlmException("Gemini: unreadable response: " + e.Message, 200, true); }
                if (r?.promptFeedback != null && !string.IsNullOrEmpty(r.promptFeedback.blockReason))
                    throw new LlmException("Gemini blocked the prompt: " + r.promptFeedback.blockReason, 200, false);
                var cand = r?.candidates?.FirstOrDefault();
                string text = cand?.content?.parts == null ? null
                    : string.Concat(cand.content.parts.Where(p => p != null && !p.thought).Select(p => p.text));
                if (string.IsNullOrWhiteSpace(text))
                    throw new LlmException($"Gemini: empty answer (finishReason={cand?.finishReason})", 200, true);
                return text;
            }
            OpenAiResponse o;
            try { o = _json.FromJson<OpenAiResponse>(responseBody); }
            catch (FormatException e) { throw new LlmException($"{Provider}: unreadable response: " + e.Message, 200, true); }
            string content = o?.choices?.FirstOrDefault()?.message?.content;
            if (string.IsNullOrWhiteSpace(content))
                throw new LlmException($"{Provider}: empty answer", 200, true);
            return content;
        }

        private static bool IsModelGone(long status, string body) =>
            status == 404 || (status == 400 && Regex.IsMatch(body ?? "", @"model.{0,80}(not.?found|decommission|does not exist|not supported|deprecated|retired)", RegexOptions.IgnoreCase));

        private static string Short(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"\s+", " ");
            return s.Length > 300 ? s.Substring(0, 300) + "..." : s;
        }

        // ------------------------------------------------------------------ response envelopes

        [Serializable] public class GeminiResponse { public List<GeminiCandidate> candidates; public GeminiFeedback promptFeedback; }
        [Serializable] public class GeminiCandidate { public GeminiContent content; public string finishReason; }
        [Serializable] public class GeminiContent { public List<GeminiPart> parts; }
        [Serializable] public class GeminiPart { public string text; public bool thought; }
        [Serializable] public class GeminiFeedback { public string blockReason; }
        [Serializable] public class OpenAiResponse { public List<OpenAiChoice> choices; }
        [Serializable] public class OpenAiChoice { public OpenAiMessage message; public string finish_reason; }
        [Serializable] public class OpenAiMessage { public string content; }
    }

    public static class Json
    {
        /// <summary>JSON string literal, quotes included.</summary>
        public static string Str(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder(s.Length + 16);
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        /// <summary>
        /// The JSON object inside a model answer: tolerates ```json fences and prose around it
        /// (same as parse_llm_json in tools/validate_case.py). Throws FormatException if there is none.
        /// </summary>
        public static string ExtractObject(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new FormatException("empty answer");
            text = text.Trim();
            var fence = Regex.Match(text, @"```(?:json)?\s*(.*?)```", RegexOptions.Singleline);
            if (fence.Success) text = fence.Groups[1].Value.Trim();
            if (!text.StartsWith("{"))
            {
                int start = text.IndexOf('{'), end = text.LastIndexOf('}');
                if (start < 0 || end <= start) throw new FormatException("no JSON object in the answer");
                text = text.Substring(start, end - start + 1);
            }
            if (!text.EndsWith("}")) throw new FormatException("JSON object is cut off");
            return text;
        }
    }
}
