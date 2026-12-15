using Xunit;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MysteryGame.Core;
using MysteryGame.Core.Agents;
using MysteryGame.Core.Llm;

namespace CoreTests
{
    // ------------------------------------------------------------------ config: provider + per-agent settings

    public class AgentSettingsTests
    {
        private static Func<string, string> Env(params (string k, string v)[] vars) =>
            name => vars.FirstOrDefault(x => x.k == name).v;

        [Fact]
        public void Hugging_face_key_and_env_token_are_recognised()
        {
            var s = new LlmSettings { api_key = "hf_abc" };
            Assert.Equal(LlmProvider.HuggingFace, s.ResolveProvider(Env(), out var key));
            Assert.Equal("hf_abc", key);

            Assert.Equal(LlmProvider.HuggingFace, new LlmSettings().ResolveProvider(Env(("HF_TOKEN", "hf_env")), out key));
            Assert.Equal("hf_env", key);
            Assert.Equal(LlmProvider.HuggingFace, new LlmSettings { provider = "hf" }.ResolveProvider(Env(("HF_TOKEN", "hf_env")), out _));
        }

        [Fact]
        public void Agents_inherit_the_global_settings_unless_they_switch_provider()
        {
            var s = new LlmSettings { provider = "groq", api_key = "gsk_1", model = "openai/gpt-oss-20b", temperature = 0.9f };
            s.agents.dialogue = new AgentSettings { provider = "huggingface", model = "org/BuLLe" };
            s.agents.music = new AgentSettings { temperature = 0.2f };

            var music = s.ForAgent("music");
            Assert.Equal("groq", music.provider);
            Assert.Equal("gsk_1", music.api_key);
            Assert.Equal("openai/gpt-oss-20b", music.model);
            Assert.Equal(0.2f, music.temperature);

            var dialogue = s.ForAgent("dialogue");
            Assert.Equal("huggingface", dialogue.provider);
            Assert.Equal("", dialogue.api_key);        // a Groq key is never sent to Hugging Face
            Assert.Equal("org/BuLLe", dialogue.model);
            Assert.Equal(LlmProvider.HuggingFace, dialogue.ResolveProvider(Env(("HF_TOKEN", "hf_x")), out var key));
            Assert.Equal("hf_x", key);

            Assert.Equal("gsk_1", s.ForAgent("plot").api_key);  // empty override = same as global
        }

        [Fact]
        public void Example_config_parses_with_four_agents()
        {
            var s = new StjCodec().FromJson<LlmSettings>(Repo.Read("data/llm/llm_config.example.json"));
            foreach (var name in LlmSettings.AgentNames)
                Assert.Equal("ollama", s.ForAgent(name).provider);
            Assert.False(string.IsNullOrEmpty(s.ForAgent("dialogue").model));
            Assert.Equal(Repo.Read("data/llm/llm_config.example.json"), Repo.Read("unity/Assets/StreamingAssets/llm_config.example.json"));
        }

        [Fact]
        public async Task Hugging_face_uses_the_router_in_openai_format()
        {
            var http = new FakeHttp().Reply(200, Repo.OpenAi("{\"ok\":1}"));
            var c = new LlmClient(http, new StjCodec(), LlmProvider.HuggingFace, "hf_t", "org/BuLLe") { Backoff = _ => TimeSpan.Zero };
            Assert.Equal("{\"ok\":1}", await c.Complete("s", "u"));
            Assert.Equal("https://router.huggingface.co/v1/chat/completions", http.Calls[0].url);
            Assert.Equal("Bearer hf_t", http.Calls[0].headers["Authorization"]);
            Assert.Contains("\"model\":\"org/BuLLe\"", http.Calls[0].body);
        }

        [Fact]
        public async Task Unsupported_hugging_face_model_falls_through_to_a_default()
        {
            var http = new FakeHttp()
                .Reply(400, "{\"error\":\"The requested model 'org/BuLLe' is not supported by any provider you have enabled.\"}")
                .Reply(200, Repo.OpenAi("{}"));
            var c = new LlmClient(http, new StjCodec(), LlmProvider.HuggingFace, "hf_t", "org/BuLLe") { Backoff = _ => TimeSpan.Zero };
            await c.Complete("s", "u");
            Assert.Equal(LlmSettings.HuggingFaceModels[0], c.Model);
        }

        [Fact]
        public async Task Out_of_credits_is_not_retried_but_a_rate_limit_is()
        {
            var http = new FakeHttp().Reply(402, "{\"error\":\"Purchase pre-paid credits to continue using Inference Providers.\"}");
            var c = new LlmClient(http, new StjCodec(), LlmProvider.HuggingFace, "hf_t") { Backoff = _ => TimeSpan.Zero };
            var e = await Assert.ThrowsAsync<LlmException>(() => c.Complete("s", "u"));
            Assert.False(e.Retryable);
            Assert.Single(http.Calls);

            var poll = new FakeHttp().Reply(402, "queue full").Reply(200, Repo.OpenAi("{}"));
            var p = new LlmClient(poll, new StjCodec(), LlmProvider.Pollinations, null) { Backoff = _ => TimeSpan.Zero };
            await p.Complete("s", "u");
            Assert.Equal(2, poll.Calls.Count);
        }

        [Fact]
        public void Local_server_needs_no_key()
        {
            var s = new LlmSettings { provider = "ollama", base_url = "http://localhost:11434/v1", model = "llama3" };
            Assert.Equal(LlmProvider.OpenAICompatible, s.ResolveProvider(Env(), out var key));
            var c = new LlmClient(new FakeHttp(), new StjCodec(), LlmProvider.OpenAICompatible, key, s.model, s.base_url);
            c.BuildRequest("s", "u", true, null, out var url, out var headers, out _);
            Assert.Equal("http://localhost:11434/v1/chat/completions", url);
            Assert.False(headers.ContainsKey("Authorization"));
        }
    }

    // ------------------------------------------------------------------ factory

    public class AgentFactoryTests
    {
        private static AgentPrompts Prompts() => new AgentPrompts
        {
            Case = Repo.Read("narrative/master_system_prompt.md"),
            Action = Repo.Read("narrative/action_system_prompt.md"),
            Plot = Repo.Read("narrative/plot_system_prompt.md"),
            Host = Repo.Read("narrative/host_system_prompt.md"),
            Music = Repo.Read("narrative/music_system_prompt.md"),
        };

        [Fact]
        public void No_key_means_every_agent_offline()
        {
            var set = AgentFactory.Build(new LlmSettings(), new FakeHttp(), new StjCodec(), _ => null, Prompts());
            Assert.IsType<MockGameMaster>(set.Cases);
            Assert.IsType<MockGameMaster>(set.Dialogue);
            Assert.IsType<OfflineStoryTeller>(set.Story);
            Assert.IsType<OfflineHost>(set.Host);
            Assert.IsType<RuleMusicDirector>(set.Music);
            Assert.All(LlmSettings.AgentNames, a => Assert.StartsWith("Offline", set.Labels[a]));
        }

        [Fact]
        public void Cloud_provider_configuration_keeps_all_agents_offline()
        {
            var http = new FakeHttp();
            var s = new LlmSettings { api_key = "gsk_k" };
            s.agents.music = new AgentSettings { provider = "offline" };
            var set = AgentFactory.Build(s, http, new StjCodec(), _ => null, Prompts());
            Assert.IsType<MockGameMaster>(set.Cases);
            Assert.IsType<OfflineStoryTeller>(set.Story);
            Assert.IsType<OfflineHost>(set.Host);
            Assert.IsType<RuleMusicDirector>(set.Music);
            Assert.All(new[] { "plot", "cases", "dialogue", "host" },
                agent => Assert.Contains("only a local LLM is allowed", set.Labels[agent]));
            Assert.Empty(http.Calls);
        }

        [Fact]
        public void Remote_openai_compatible_endpoint_is_rejected()
        {
            var s = new LlmSettings { provider = "openai", base_url = "https://api.example.com/v1", model = "remote-model" };
            var http = new FakeHttp();
            var set = AgentFactory.Build(s, http, new StjCodec(), _ => null, Prompts());
            Assert.IsType<MockGameMaster>(set.Cases);
            Assert.Contains("only a local LLM is allowed", set.Labels["dialogue"]);
            Assert.Empty(http.Calls);
        }

        [Fact]
        public async Task Cases_can_run_offline_while_the_story_and_dialogue_use_the_llm()
        {
            var http = new FakeHttp();
            var s = new LlmSettings { provider = "ollama", base_url = "http://localhost:11434/v1", model = "magerit-chat" };
            s.agents.cases = new AgentSettings { provider = "offline" };
            var set = AgentFactory.Build(s, http, new StjCodec(), _ => null, Prompts(), new MockGameMaster(5), seed: 5);
            Assert.IsType<StoryAgent>(set.Story);
            Assert.StartsWith("Offline", set.Labels["cases"]);
            var c = await set.Cases.GenerateCase(Repo.SampleContext());
            Assert.NotNull(c);
            Assert.Empty(http.Calls);   // the case came from the scripted generator, instantly

            // Without a "cases" entry the case files follow the plot agent.
            Assert.Equal("ollama", new LlmSettings { provider = "groq", agents = { plot = new AgentSettings { provider = "ollama" } } }.ForAgent("cases").provider);
        }

        [Fact]
        public async Task Warm_up_reads_each_local_system_prompt_once()
        {
            var http = new FakeHttp { Default = _ => new HttpResult { Status = 200, Body = Repo.OpenAi("{}") } };
            var s = new LlmSettings { provider = "ollama", base_url = "http://localhost:11434/v1", model = "magerit-chat" };
            s.agents.music = new AgentSettings { provider = "offline" };
            var set = AgentFactory.Build(s, http, new StjCodec(), _ => null, Prompts());
            await set.WarmUp();
            Assert.Equal(2, http.Calls.Count); // dialogue + host
            Assert.Contains("hidden Game Master", http.Calls[0].body);
            Assert.Contains("THE HOST", http.Calls[1].body);

            var cloud = AgentFactory.Build(new LlmSettings { api_key = "gsk_k" }, http, new StjCodec(), _ => null, Prompts());
            await cloud.WarmUp();
            Assert.Equal(2, http.Calls.Count); // remote-only configs are rejected before warm-up
        }

        [Fact]
        public async Task Explicit_timeouts_are_kept_for_slow_local_models()
        {
            var http = new FakeHttp();
            var s = new LlmSettings { provider = "ollama", base_url = "http://localhost:11434/v1", model = "magerit-chat" };
            s.agents.host = new AgentSettings { timeout_seconds = 90 };
            var set = AgentFactory.Build(s, http, new StjCodec(), _ => null, Prompts());
            Assert.IsType<HostAgent>(set.Host);
            Assert.IsType<MusicAgent>(set.Music);
            await set.Host.Line(new HostRequest { Event = HostEvent.DiceRoll, Context = Repo.SampleContext(), DetectiveId = "borja" });
            await set.Music.Choose(new MusicState { screen = "investigation", allowed = MusicTracks.AllowedOn("investigation") });
            Assert.Equal(2, http.Calls.Count); // one attempt each, no auth header needed
            Assert.False(http.Calls[0].headers.ContainsKey("Authorization"));
            Assert.Equal("http://localhost:11434/v1/chat/completions", http.Calls[0].url);
        }

        [Fact]
        public async Task Local_plot_and_dialogue_agents_use_their_own_models()
        {
            var http = new FakeHttp { Default = _ => new HttpResult { Status = 401, Body = "test failure" } };
            var s = new LlmSettings { provider = "ollama", base_url = "http://localhost:11434/v1", model = "magerit-chat" };
            s.agents.plot = new AgentSettings { model = "magerit-plot" };
            s.agents.dialogue = new AgentSettings { model = "magerit-chat" };
            var set = AgentFactory.Build(s, http, new StjCodec(), _ => null, Prompts(), new MockGameMaster(3), seed: 1);
            var c = Repo.Sample();
            await set.Dialogue.ResolveAction(new ActionRequest { Case = c, Context = Repo.SampleContext(), DetectiveId = "borja", Location = c.crime_location, TargetNpc = "alba", Text = "Where were you?", Round = 1, Tier = "Basic" });
            await set.Cases.GenerateCase(Repo.SampleContext());
            Assert.Contains(http.Calls, x => x.body.Contains("\"model\":\"magerit-chat\""));
            Assert.Contains(http.Calls, x => x.body.Contains("\"model\":\"magerit-plot\""));
        }

        [Fact]
        public async Task Dialogue_offline_does_not_touch_the_network()
        {
            var http = new FakeHttp();
            var gm = new LlmGameMaster(new LlmClient(http, new StjCodec(), LlmProvider.Groq, "gsk") { Backoff = _ => TimeSpan.Zero }, null,
                                       new StjCodec(), "case", "action", new MockGameMaster(1));
            var c = Repo.Sample();
            var r = await gm.ResolveAction(new ActionRequest { Case = c, Context = Repo.SampleContext(), DetectiveId = "borja", Location = c.crime_location, TargetNpc = "alba", Text = "Where were you?", Round = 1, Tier = "Basic" });
            Assert.False(string.IsNullOrEmpty(r.reply));
            Assert.Empty(http.Calls);
            Assert.Equal("Offline (scripted)", gm.DialogueLabel);
        }
    }

    // ------------------------------------------------------------------ plot agent

    public class StoryAgentTests
    {
        private static StoryAgent Agent(FakeHttp http) =>
            new StoryAgent(new LlmClient(http, new StjCodec(), LlmProvider.Groq, "gsk") { Backoff = _ => TimeSpan.Zero, MaxAttempts = 1 },
                           new StjCodec(), Repo.Read("narrative/plot_system_prompt.md"), seed: 4);

        [Fact]
        public async Task Arc_is_parsed_and_missing_threads_are_filled()
        {
            var arc = "{\"title\":\"Glass Cage\",\"premise\":\"The school sealed itself.\",\"opening\":\"Welcome!\",\"host_motive\":\"Secret.\"," +
                      "\"case_threads\":[\"A broken greenhouse key.\"],\"final_twist\":\"It was all a simulation.\"}";
            var http = new FakeHttp().Reply(200, Repo.OpenAi(arc));
            var r = await Agent(http).GenerateArc(Repo.SampleContext());
            Assert.Equal("Glass Cage", r.title);
            Assert.Equal(3, r.case_threads.Count);
            Assert.Equal("A broken greenhouse key.", r.ThreadFor(1));
            Assert.False(string.IsNullOrEmpty(r.ThreadFor(3)));
            Assert.Contains("\\\"task\\\":\\\"arc\\\"", http.Calls[0].body);
            Assert.Contains("Magerit", http.Calls[0].body);
        }

        [Fact]
        public async Task Bad_arc_falls_back_to_an_offline_story()
        {
            var agent = Agent(new FakeHttp().Reply(200, Repo.OpenAi("not json")).Reply(200, Repo.OpenAi("{\"title\":\"x\"}")));
            string degraded = null;
            agent.Degraded += m => degraded = m;
            var r = await agent.GenerateArc(Repo.SampleContext());
            Assert.False(string.IsNullOrEmpty(r.premise));
            Assert.Equal(3, r.case_threads.Count);
            Assert.NotNull(degraded);
        }

        [Fact]
        public async Task Ending_uses_the_llm_or_the_arc_twist()
        {
            var ctx = Repo.SampleContext();
            var arc = new OfflineStoryTeller(1).Pick(ctx);
            var solved = new List<CaseFile> { Repo.Sample() };
            var ok = await Agent(new FakeHttp().Reply(200, Repo.OpenAi("{\"ending\":\"The truth is out.\"}"))).WriteEnding(arc, ctx, solved, new[] { "borja" });
            Assert.Equal("The truth is out.", ok);
            var fallback = await Agent(new FakeHttp()).WriteEnding(arc, ctx, solved, new[] { "borja" });
            Assert.Contains(arc.final_twist, fallback);
        }

        [Fact]
        public void Case_prompt_carries_the_story_thread_and_previous_cases()
        {
            var ctx = Repo.Context();
            var run = new GameRun(ctx, "borja") { Arc = new OfflineStoryTeller(2).Pick(ctx) };
            var state = MysteryGame.Core.Llm.Prompts.CaseState(run.ContextForCurrentCase(), new StjCodec());
            Assert.Contains("story_thread", state);
            Assert.Contains(Json.Str(run.Arc.ThreadFor(1)).Trim('"').Substring(0, 20), state);

            run.SolvedCases.Add(Repo.Sample());
            var next = run.ContextForCurrentCase();
            Assert.Single(next.previous_cases);
            Assert.Contains("Mario", next.previous_cases[0]);
            Assert.Contains("previous_cases", MysteryGame.Core.Llm.Prompts.CaseState(next, new StjCodec()));
        }
    }

    // ------------------------------------------------------------------ host agent

    public class HostAgentTests
    {
        private static HostAgent Agent(FakeHttp http) =>
            new HostAgent(new LlmClient(http, new StjCodec(), LlmProvider.Groq, "gsk") { Backoff = _ => TimeSpan.Zero, MaxAttempts = 1 },
                          new StjCodec(), Repo.Read("narrative/host_system_prompt.md"), new OfflineHost(1));

        private static HostRequest Req(HostEvent e) =>
            new HostRequest { Event = e, Case = Repo.Sample(), Context = Repo.SampleContext(), DetectiveId = "borja", Round = 3, Roll = 4 };

        [Fact]
        public async Task Host_line_is_used_and_never_sees_the_culprit()
        {
            var http = new FakeHttp().Reply(200, Repo.OpenAi("{\"line\":\"A four! How mediocre.\"}"));
            Assert.Equal("A four! How mediocre.", await Agent(http).Line(Req(HostEvent.DiceRoll)));
            var c = Repo.Sample();
            string user = http.Calls[0].body.Substring(http.Calls[0].body.IndexOf("\"role\":\"user\"", StringComparison.Ordinal));
            Assert.DoesNotContain("npc_secrets", user);
            Assert.DoesNotContain(Json.Str(c.truth_summary).Trim('"').Substring(0, 25), user);
            Assert.DoesNotContain(Json.Str(c.motive).Trim('"').Substring(0, 20), user);
        }

        [Fact]
        public async Task Host_naming_the_culprit_or_failing_gives_a_canned_line()
        {
            var leak = await Agent(new FakeHttp().Reply(200, Repo.OpenAi("{\"line\":\"Jesús is the killer, obviously!\"}"))).Line(Req(HostEvent.DiceRoll));
            Assert.DoesNotContain("killer", leak);
            Assert.False(string.IsNullOrEmpty(await Agent(new FakeHttp()).Line(Req(HostEvent.TrialStart))));
        }

        [Fact]
        public async Task Trial_statements_cover_every_suspect_and_block_confessions()
        {
            var c = Repo.Sample();
            var ctx = Repo.SampleContext();
            var suspects = new List<string> { "jesus", "angela", "marco" };
            var json = "{\"statements\":[" +
                       "{\"speaker\":\"jesus\",\"statement\":\"Fine, I killed him. I confess.\",\"expression\":\"sad\"}," +
                       "{\"speaker\":\"Ángela\",\"statement\":\"I was cooking, ask anyone!\",\"expression\":\"angry\"}]}";
            var http = new FakeHttp().Reply(200, Repo.OpenAi(json));
            var r = await Agent(http).TrialStatements(new TrialRequest { Case = c, Context = ctx, DetectiveId = "borja", Suspects = suspects });

            Assert.Equal(suspects, r.Select(s => s.speaker).ToList());
            Assert.DoesNotContain("confess", r[0].statement);
            Assert.Equal(c.npc_secrets.First(s => s.character == "jesus").alibi, r[0].statement);   // confession -> alibi
            Assert.Equal("I was cooking, ask anyone!", r[1].statement);                              // name -> id
            Assert.Equal("angry", r[1].expression);
            Assert.Equal(c.npc_secrets.First(s => s.character == "marco").alibi, r[2].statement);   // missing -> alibi
        }
    }

    // ------------------------------------------------------------------ music agent

    public class MusicAgentTests
    {
        private static MusicAgent Agent(FakeHttp http) =>
            new MusicAgent(new LlmClient(http, new StjCodec(), LlmProvider.Groq, "gsk") { Backoff = _ => TimeSpan.Zero, MaxAttempts = 1 },
                           new StjCodec(), Repo.Read("narrative/music_system_prompt.md"));

        private static MusicState State(int round = 6) => new MusicState
        {
            screen = "investigation", round = round, rounds_left = 7 - round, allowed = MusicTracks.AllowedOn("investigation"),
        };

        [Fact]
        public async Task Allowed_track_is_chosen()
        {
            var http = new FakeHttp().Reply(200, Repo.OpenAi("{\"track\":\"investigation_late\",\"reason\":\"time is running out\"}"));
            var r = await Agent(http).Choose(State());
            Assert.Equal("investigation_late", r.track);
            Assert.Contains("rounds_left", http.Calls[0].body);
        }

        [Fact]
        public async Task Stingers_unknown_tracks_and_failures_are_ignored()
        {
            Assert.Null(await Agent(new FakeHttp().Reply(200, Repo.OpenAi("{\"track\":\"victory\",\"reason\":\"yay\"}"))).Choose(State()));
            Assert.Null(await Agent(new FakeHttp().Reply(200, Repo.OpenAi("{\"track\":\"jazz\"}"))).Choose(State()));
            Assert.Null(await Agent(new FakeHttp()).Choose(State()));
        }

        [Fact]
        public void Rules_match_the_old_music_table()
        {
            Assert.Equal("investigation", MusicTracks.ByRules(State(3)));
            Assert.Equal("investigation_late", MusicTracks.ByRules(State(6)));
            Assert.Equal("trial", MusicTracks.ByRules(new MusicState { screen = "trial" }));
            Assert.Equal("crime_discovery", MusicTracks.ByRules(new MusicState { screen = "incident" }));
            Assert.DoesNotContain("victory", MusicTracks.AllowedOn("trial"));
        }
    }
}
