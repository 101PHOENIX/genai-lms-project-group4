using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using MysteryGame.Core.Llm;

namespace MysteryGame.Core.Agents
{
    /// <summary>System prompts of the agents (copies of narrative/*.md in Resources/Data).</summary>
    public sealed class AgentPrompts
    {
        public string Case;     // master_system_prompt.md  (plot agent: case files)
        public string Action;   // action_system_prompt.md  (dialogue agent)
        public string Plot;     // plot_system_prompt.md    (plot agent: arc + ending)
        public string Host;     // host_system_prompt.md    (host agent)
        public string Music;    // music_system_prompt.md   (music agent)
        public string Reactions; // reaction_system_prompt.md (event reactions; uses the host agent's model)
    }

    /// <summary>The four agents the game talks to, each already backed by its offline fallback.</summary>
    public sealed class AgentSet
    {
        public ICaseGenerator Cases;     // plot agent (or its "cases" override): case files
        public IGameMaster Dialogue;     // dialogue agent ("BuLLe"): NPC interrogations
        public IStoryTeller Story;       // plot agent: arc + ending
        public IHostVoice Host;          // host agent: Host lines + trial debate
        public IMusicDirector Music;     // music agent
        public IReactionWriter Reactions = new OfflineReactions(); // event reactions, baked at case start (host agent's model)

        /// <summary>agent name -> "HuggingFace (model)" or "Offline ...", for the title screen and logs.</summary>
        public Dictionary<string, string> Labels { get; } = new Dictionary<string, string>();

        /// <summary>A player-facing note when an agent fell back to offline (case or story; host/music stay quiet).</summary>
        public event Action<string> Degraded;
        internal void RaiseDegraded(string message) => Degraded?.Invoke(message);

        public string Summary() =>
            $"Plot: {Get("plot")} | Cases: {Get("cases")} | Dialogue (BuLLe): {Get("dialogue")} | Host: {Get("host")} | Music: {Get("music")}";

        private string Get(string agent) => Labels.TryGetValue(agent, out var l) ? l : "Offline";

        // (client, system prompt) of the agents on a local server, for WarmUp.
        internal readonly List<(LlmClient client, string system)> LocalAgents = new List<(LlmClient, string)>();

        /// <summary>
        /// Local models only (Ollama / LM Studio): load each model and let it read its system prompt once, so the
        /// server keeps that prompt cached and the first real call only has to read the new part. Call it on the
        /// title screen; failures are ignored. Cloud agents are skipped (it would spend credits).
        /// </summary>
        public async Task WarmUp()
        {
            foreach (var (client, system) in LocalAgents)
            {
                try { await client.Complete(system, "Warm-up call: reply with {} only.", true); }
                catch (LlmException) { /* server down or slow: the agents fall back on their own */ }
            }
        }

        /// <summary>
        /// Unload local Ollama models from VRAM when the game exits (keep_alive: 0).
        /// </summary>
        public void UnloadLocalModels()
        {
            var targets = LocalAgents
                .Select(a => a.client)
                .Where(c => c != null && !string.IsNullOrWhiteSpace(c.BaseUrl) && !string.IsNullOrWhiteSpace(c.Model))
                .GroupBy(c => (c.BaseUrl.TrimEnd('/'), c.Model))
                .Select(g => g.Key)
                .ToList();
            if (targets.Count == 0) return;

            _ = Task.Run(async () =>
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) })
                {
                    foreach (var (baseUrl, model) in targets)
                    {
                        try
                        {
                            string root = baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
                                ? baseUrl.Substring(0, baseUrl.Length - 3)
                                : baseUrl;
                            string body = $"{{\"model\":\"{model}\",\"keep_alive\":0}}";
                            await http.PostAsync(root + "/api/generate", new StringContent(body, Encoding.UTF8, "application/json"));
                        }
                        catch { /* best effort on shutdown */ }
                    }
                }
            });
        }
    }

    public static class AgentFactory
    {
        /// <summary>Default timeouts for the agents the game does not wait on (seconds).</summary>
        public const int HostTimeout = 20, MusicTimeout = 10;

        /// <summary>Token cap of one NPC answer: a 60-word reply in its JSON is about 120 tokens.</summary>
        public const int DialogueMaxTokens = 220;

        /// <summary>
        /// Builds every agent from llm_config.json. Only OpenAI-compatible endpoints on loopback are allowed;
        /// missing prompts, offline settings, remote providers, and remote endpoints use the scripted fallback.
        /// </summary>
        public static AgentSet Build(LlmSettings settings, ILlmHttp http, IJsonCodec json, Func<string, string> env,
                                     AgentPrompts prompts, MockGameMaster offline = null, int? seed = null,
                                     Action<string> log = null)
        {
            settings = settings ?? new LlmSettings();
            prompts = prompts ?? new AgentPrompts();
            offline = offline ?? new MockGameMaster(seed);
            var set = new AgentSet();

            LlmClient Client(string agent, string prompt)
            {
                if (string.IsNullOrWhiteSpace(prompt)) { set.Labels[agent] = "Offline (no prompt)"; return null; }
                var s = settings.ForAgent(agent);
                var provider = s.ResolveProvider(env, out string key);
                if (provider == LlmProvider.Offline) { set.Labels[agent] = "Offline (scripted)"; return null; }
                if (provider != LlmProvider.OpenAICompatible ||
                    !Uri.TryCreate(s.base_url, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
                {
                    const string reason = "only a local LLM is allowed";
                    log?.Invoke($"[LLM] {agent}: {reason}. That agent plays offline.");
                    set.Labels[agent] = "Offline (" + reason + ")";
                    return null;
                }
                try
                {
                    var c = new LlmClient(http, json, provider, key, s.model, s.base_url, s.timeout_seconds, s.temperature);
                    set.Labels[agent] = c.Label;
                    return c;
                }
                catch (ArgumentException e)
                {
                    log?.Invoke($"[LLM] {agent}: {e.Message}. That agent plays offline.");
                    set.Labels[agent] = "Offline (" + e.Message + ")";
                    return null;
                }
            }

            var plot = Client("plot", prompts.Plot);
            var cases = Client("cases", prompts.Case);
            var dialogue = Client("dialogue", prompts.Action);
            var host = Client("host", prompts.Host);
            var music = Client("music", prompts.Music);

            // The Host and the music must never hold the game up: one attempt, short timeout, unless the agent sets its
            // own timeout_seconds (a CPU-only local model needs more than the cloud defaults).
            if (host != null)
            {
                host.MaxAttempts = 1;
                if (!(settings.agents?.host?.timeout_seconds > 0)) host.TimeoutSeconds = Math.Min(host.TimeoutSeconds, HostTimeout);
            }
            if (music != null)
            {
                music.MaxAttempts = 1;
                if (!(settings.agents?.music?.timeout_seconds > 0)) music.TimeoutSeconds = Math.Min(music.TimeoutSeconds, MusicTimeout);
            }
            if (dialogue != null) dialogue.MaxTokens = DialogueMaxTokens;
            // A local server does not rate-limit: a timeout there means "too slow", so don't wait for it three times.
            foreach (var c in new[] { plot, cases, dialogue })
                if (c != null && c.Provider == LlmProvider.OpenAICompatible) c.MaxAttempts = 1;

            // Plot (cases) + dialogue share the LlmGameMaster safety net (validation, clue access, anti-cheat).
            if (cases != null || dialogue != null)
            {
                var gm = new LlmGameMaster(cases, dialogue, json, prompts.Case ?? "-", prompts.Action ?? "-", offline, seed);
                gm.Degraded += set.RaiseDegraded;
                set.Cases = gm;
                set.Dialogue = gm;
            }
            else
            {
                set.Cases = offline;
                set.Dialogue = offline;
            }

            if (plot != null)
            {
                var story = new StoryAgent(plot, json, prompts.Plot, new OfflineStoryTeller(seed), seed);
                story.Degraded += set.RaiseDegraded;
                set.Story = story;
            }
            else set.Story = new OfflineStoryTeller(seed);

            // Dialogue and Host first: they are the calls the player waits on most often.
            if (dialogue != null && dialogue.Provider == LlmProvider.OpenAICompatible) set.LocalAgents.Add((dialogue, prompts.Action));
            if (host != null && host.Provider == LlmProvider.OpenAICompatible) set.LocalAgents.Add((host, prompts.Host));
            if (music != null && music.Provider == LlmProvider.OpenAICompatible) set.LocalAgents.Add((music, prompts.Music));

            set.Host = host != null ? new HostAgent(host, json, prompts.Host, new OfflineHost(seed)) : (IHostVoice)new OfflineHost(seed);
            set.Music = music != null ? new MusicAgent(music, json, prompts.Music) : (IMusicDirector)new RuleMusicDirector();

            // Reactions: same provider/model as the Host (characters' voices), own client and prompt. Baked in the
            // background at case start, so a longer timeout than the Host's live lines is fine.
            if (host != null && !string.IsNullOrWhiteSpace(prompts.Reactions))
            {
                var hs = settings.ForAgent("host");
                var hp = hs.ResolveProvider(env, out string hkey);
                try
                {
                    var rc = new LlmClient(http, json, hp, hkey, hs.model, hs.base_url, hs.timeout_seconds, hs.temperature) { MaxAttempts = 1 };
                    set.Reactions = new ReactionAgent(rc, json, prompts.Reactions);
                    set.Labels["reactions"] = rc.Label;
                }
                catch (ArgumentException e) { log?.Invoke($"[LLM] reactions: {e.Message}. Reactions play offline."); }
            }
            return set;
        }
    }
}
