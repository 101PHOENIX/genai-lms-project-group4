using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using MysteryGame.Core;
using MysteryGame.Core.Agents;
using MysteryGame.Core.Llm;
using UnityEngine;
using UnityEngine.Networking;

namespace MysteryGame.Net
{
    /// <summary>ILlmHttp over UnityWebRequest. Awaitable from the main thread.</summary>
    public sealed class UnityLlmHttp : ILlmHttp
    {
        public Task<HttpResult> PostJson(string url, IDictionary<string, string> headers, string body, int timeoutSeconds)
        {
            var tcs = new TaskCompletionSource<HttpResult>();
            var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body ?? "")),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = timeoutSeconds,
            };
            req.SetRequestHeader("Content-Type", "application/json");
            if (headers != null)
                foreach (var kv in headers) req.SetRequestHeader(kv.Key, kv.Value);

            var op = req.SendWebRequest();
            op.completed += _ =>
            {
                try
                {
                    tcs.TrySetResult(new HttpResult
                    {
                        // ConnectionError = offline / DNS / timeout -> status 0 (retryable)
                        Status = req.result == UnityWebRequest.Result.ConnectionError ? 0 : req.responseCode,
                        Body = req.downloadHandler?.text,
                        Error = req.error,
                    });
                }
                catch (Exception e) { tcs.TrySetResult(new HttpResult { Status = 0, Error = e.Message }); }
                finally { req.Dispose(); }
            };
            return tcs.Task;
        }
    }

    /// <summary>IJsonCodec over JsonUtility. Note: JsonUtility reads JSON null strings as "".</summary>
    public sealed class UnityJsonCodec : IJsonCodec
    {
        public T FromJson<T>(string json)
        {
            try { return JsonUtility.FromJson<T>(json); }
            catch (ArgumentException e) { throw new FormatException(e.Message, e); }
        }

        public string ToJson(object value) => JsonUtility.ToJson(value);
    }

    /// <summary>
    /// Builds the Game Master from the LLM config. The config is read from the first file that exists:
    ///   1. {Application.persistentDataPath}/llm_config.json   (per machine, survives rebuilds)
    ///   2. Assets/StreamingAssets/llm_config.json              (git-ignored; copy llm_config.example.json)
    ///   3. (Editor only) data/llm/llm_config.json in the repo
    /// Only a local OpenAI-compatible endpoint (such as Ollama) is allowed. No local endpoint or any runtime
    /// failure uses the offline scripted Game Master.
    /// </summary>
    public static class LlmBootstrap
    {
        public const string ConfigFile = "llm_config.json";

        public static LlmSettings LoadSettings(out string source)
        {
            var dirs = new List<string> { Application.persistentDataPath, Application.streamingAssetsPath };
#if UNITY_EDITOR
            // In the Editor also the team's data folder: <repo>/data/llm/llm_config.json
            dirs.Add(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "data", "llm")));
#endif
            foreach (var dir in dirs)
            {
                string path = Path.Combine(dir, ConfigFile);
                if (!File.Exists(path)) continue;
                try
                {
                    var s = JsonUtility.FromJson<LlmSettings>(File.ReadAllText(path));
                    if (s != null) { source = path; return s; }
                }
                catch (Exception e) { Debug.LogError($"[LLM] {path} is not valid JSON ({e.Message}); ignoring it."); }
            }
            source = "defaults";
            return new LlmSettings();
        }

        /// <summary>
        /// The four AI agents (plot, dialogue "BuLLe", host, music), each with its own provider/model from the
        /// "agents" section of llm_config.json and its offline fallback. See Core/Agents/AgentFactory.
        /// </summary>
        public static AgentSet CreateAgents(LlmSettings settings, AgentPrompts prompts, MockGameMaster offline, int? seed) =>
            AgentFactory.Build(settings, new UnityLlmHttp(), new UnityJsonCodec(), Environment.GetEnvironmentVariable,
                               prompts, offline, seed, message => Debug.LogWarning(message));

        /// <summary>Returns null for offline or non-local providers; only a loopback LLM endpoint is allowed.</summary>
        public static LlmGameMaster Create(LlmSettings settings, string casePrompt, string actionPrompt, MockGameMaster offline,
                                           int? seed, out string label)
        {
            var provider = settings.ResolveProvider(Environment.GetEnvironmentVariable, out string key);
            if (provider == LlmProvider.Offline) { label = "Offline (scripted)"; return null; }
            if (provider != LlmProvider.OpenAICompatible ||
                !Uri.TryCreate(settings.base_url, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
            {
                const string reason = "only a local LLM is allowed";
                Debug.LogWarning($"[LLM] {reason}. Playing offline.");
                label = "Offline (" + reason + ")";
                return null;
            }
            try
            {
                var client = new LlmClient(new UnityLlmHttp(), new UnityJsonCodec(), provider, key, settings.model,
                                           settings.base_url, settings.timeout_seconds, settings.temperature);
                label = client.Label;
                return new LlmGameMaster(client, new UnityJsonCodec(), casePrompt, actionPrompt, offline, seed);
            }
            catch (ArgumentException e)
            {
                Debug.LogError($"[LLM] {e.Message}. Playing offline.");
                label = "Offline (" + e.Message + ")";
                return null;
            }
        }
    }
}
