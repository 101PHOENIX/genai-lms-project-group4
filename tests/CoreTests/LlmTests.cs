using Xunit;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using MysteryGame.Core;
using MysteryGame.Core.Agents;
using MysteryGame.Core.Llm;

namespace CoreTests
{
    // ------------------------------------------------------------------ test doubles

    /// <summary>System.Text.Json stand-in for Unity's JsonUtility (public fields, FormatException on bad JSON).</summary>
    public sealed class StjCodec : IJsonCodec
    {
        private static readonly JsonSerializerOptions Opt = new JsonSerializerOptions { IncludeFields = true };
        public T FromJson<T>(string json)
        {
            try { return JsonSerializer.Deserialize<T>(json, Opt); }
            catch (JsonException e) { throw new FormatException(e.Message, e); }
        }
        public string ToJson(object value) => JsonSerializer.Serialize(value, value.GetType(), Opt);
    }

    public sealed class FakeHttp : ILlmHttp
    {
        public readonly List<(string url, IDictionary<string, string> headers, string body)> Calls = new List<(string, IDictionary<string, string>, string)>();
        public readonly Queue<HttpResult> Replies = new Queue<HttpResult>();
        public Func<string, HttpResult> Default;

        public FakeHttp Reply(long status, string body) { Replies.Enqueue(new HttpResult { Status = status, Body = body }); return this; }

        public Task<HttpResult> PostJson(string url, IDictionary<string, string> headers, string body, int timeoutSeconds)
        {
            Calls.Add((url, headers, body));
            if (Replies.Count > 0) return Task.FromResult(Replies.Dequeue());
            return Task.FromResult(Default != null ? Default(body) : new HttpResult { Status = 0, Error = "offline" });
        }
    }

    /// <summary>Real HTTP for the opt-in live test.</summary>
    public sealed class RealHttp : ILlmHttp
    {
        private static readonly HttpClient Client = new HttpClient();
        public async Task<HttpResult> PostJson(string url, IDictionary<string, string> headers, string body, int timeoutSeconds)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") })
            {
                foreach (var kv in headers) req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                try
                {
                    using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)))
                    {
                        var res = await Client.SendAsync(req, cts.Token);
                        return new HttpResult { Status = (long)res.StatusCode, Body = await res.Content.ReadAsStringAsync() };
                    }
                }
                catch (Exception e) { return new HttpResult { Status = 0, Error = e.Message }; }
            }
        }
    }

    public static class Repo
    {
        public static readonly string Root = Find();
        private static string Find()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !Directory.Exists(Path.Combine(d.FullName, "narrative"))) d = d.Parent;
            return d?.FullName ?? throw new InvalidOperationException("repo root not found");
        }
        public static string Read(string rel) => File.ReadAllText(Path.Combine(Root, rel));
        public static GameContext Context() => new StjCodec().FromJson<GameContext>(Read("narrative/game_context.json"));
        public static string SampleJson() => Read("narrative/sample_case.json");
        public static CaseFile Sample() => new StjCodec().FromJson<CaseFile>(SampleJson());

        /// <summary>The context sample_case.json was written for: Borja detective, everyone alive, case 1.</summary>
        public static GameContext SampleContext() => Context();

        public static string Gemini(string text) =>
            "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":" + Json.Str(text) + "}]},\"finishReason\":\"STOP\"}]}";
        public static string OpenAi(string text) =>
            "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":" + Json.Str(text) + "},\"finish_reason\":\"stop\"}]}";
    }

    // ------------------------------------------------------------------ data in sync, art present

    public class ProjectDataTests
    {
        [Theory]
        [InlineData("narrative/game_context.json", "unity/Assets/Resources/Data/game_context.json")]
        [InlineData("narrative/master_system_prompt.md", "unity/Assets/Resources/Data/master_system_prompt.txt")]
        [InlineData("narrative/action_system_prompt.md", "unity/Assets/Resources/Data/action_system_prompt.txt")]
        [InlineData("narrative/plot_system_prompt.md", "unity/Assets/Resources/Data/plot_system_prompt.txt")]
        [InlineData("narrative/host_system_prompt.md", "unity/Assets/Resources/Data/host_system_prompt.txt")]
        [InlineData("narrative/music_system_prompt.md", "unity/Assets/Resources/Data/music_system_prompt.txt")]
        [InlineData("narrative/reaction_system_prompt.md", "unity/Assets/Resources/Data/reaction_system_prompt.txt")]
        public void Unity_copy_matches_narrative_source(string source, string copy) =>
            Assert.True(Repo.Read(source) == Repo.Read(copy), $"{copy} is out of date: run python tools/sync_unity_data.py");

        [Fact]
        public void Every_character_has_four_expressions_and_every_room_has_art()
        {
            var ctx = Repo.Context();
            foreach (var ch in ctx.characters)
                foreach (var e in new[] { "neutral", "angry", "sad", "nervous" })
                    Assert.True(File.Exists(Path.Combine(Repo.Root, "unity/Assets/Resources/Characters", $"{ch.id}_{e}.png")), $"{ch.id}_{e}.png");
            foreach (var l in ctx.locations)
                Assert.True(File.Exists(Path.Combine(Repo.Root, "unity/Assets/Resources/Backgrounds", l + ".jpg")), l + ".jpg");
        }

        [Fact]
        public void Context_is_complete()
        {
            var ctx = Repo.Context();
            Assert.Equal(10, ctx.characters.Count);
            Assert.All(ctx.characters, c => { Assert.True(c.HasSkill, c.id); Assert.False(string.IsNullOrEmpty(c.visual_dna), c.id); });
            Assert.Equal(ctx.characters.Count, ctx.characters.Select(c => c.skill).Distinct().Count());
            Assert.Equal(ctx.locations.OrderBy(x => x), ctx.location_info.Select(l => l.id).OrderBy(x => x));
            Assert.Equal("Swimming Pool", ctx.DisplayLocation("swimming_pool"));
            Assert.Equal("Ángela's Bedroom", ctx.DisplayLocation("dorm_angela"));
        }
    }

    // ------------------------------------------------------------------ validator / repair

    public class CaseValidatorTests
    {
        [Fact]
        public void Sample_case_is_valid()
        {
            var c = Repo.Sample();
            var ctx = Repo.SampleContext();
            Assert.Empty(CaseValidator.Repair(c, ctx));
            Assert.Empty(CaseValidator.Validate(c, ctx));
        }

        [Fact]
        public void Repair_rebuilds_truth_summary_from_canonical_case_facts()
        {
            var ctx = Repo.Context();
            var c = Repo.Sample();
            c.truth_summary = "Mario was jealous of someone and used a different weapon.";

            var repairs = CaseValidator.Repair(c, ctx);

            Assert.Equal(c.CanonicalTruthSummary(ctx), c.truth_summary);
            Assert.Contains(repairs, repair => repair.Contains("truth_summary rebuilt from canonical case facts"));
            Assert.Contains("Jesús killed Mario at Library at 23:40 using a heavy brass library bookend.", c.truth_summary);
            Assert.Contains(c.motive, c.truth_summary);
            Assert.Equal(c.CanonicalKillerSecret(ctx), c.npc_secrets.Single(s => s.character == c.killer).secret);
        }

        [Theory]
        [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
        public void Mock_cases_have_no_fatal_issue(int seed)
        {
            var ctx = Repo.Context();
            var c = new MockGameMaster(seed).BuildCase(ctx);
            Assert.False(CaseValidator.HasFatal(CaseValidator.Validate(c, ctx)));
            Assert.Equal(c.CanonicalTruthSummary(ctx), c.truth_summary);
            if (!c.IsSuicide)
                Assert.Equal(c.CanonicalKillerSecret(ctx), c.npc_secrets.Single(s => s.character == c.killer).secret);
        }

        [Fact]
        public void Repair_maps_names_dorms_and_null_strings_to_ids()
        {
            var ctx = Repo.Context();
            var c = Repo.Sample();
            c.killer = "Jesús";
            c.accomplice = "null";
            c.crime_location = "Library";
            c.key_clues[2].location = "Mario's dorm";
            c.key_clues[3].location = "dorm_Jesús";
            c.key_clues[3].requires_skill = "engineer";
            c.key_clues[0].points_to = "JESUS";
            c.minor_clues[1].location = "the rooftop";             // invented room
            c.npc_secrets.RemoveAll(s => s.character == "alba");   // missing NPC
            c.key_clues[1].image_prompt = "a bloody knife in a basket";
            c.autopsy.time_of_death_window = "22:00 - 22:20";      // does not contain 23:40
            c.autopsy.found_by = "Jesús";                          // the killer can't be the finder
            c.autopsy.notes = "Jesús was seen nearby.";            // spoiler

            CaseValidator.Repair(c, ctx);

            Assert.Equal("jesus", c.killer);
            Assert.Null(c.accomplice);
            Assert.Equal("library", c.crime_location);
            Assert.Equal("dorm_mario", c.key_clues[2].location);
            Assert.Equal("dorm_jesus", c.key_clues[3].location);
            Assert.Equal("Engineer", c.key_clues[3].requires_skill);
            Assert.Equal("jesus", c.key_clues[0].points_to);
            Assert.Equal("library", c.minor_clues[1].location);
            Assert.Contains(c.npc_secrets, s => s.character == "alba");
            Assert.Empty(CaseValidator.BannedWordsIn(c.key_clues[1].image_prompt));
            Assert.True(CaseValidator.WindowContains(c.autopsy.time_of_death_window, c.time_of_death));
            Assert.Equal("scene", c.autopsy.found_by);
            Assert.DoesNotContain("Jesús", c.autopsy.notes);
            Assert.Empty(CaseValidator.Validate(c, ctx));
        }

        [Fact]
        public void Detective_as_killer_and_unsolvable_cases_are_fatal()
        {
            var ctx = Repo.Context();
            var c = Repo.Sample();
            c.killer = ctx.detective;
            Assert.Contains(CaseValidator.Validate(c, ctx), i => i.Severity == IssueSeverity.Fatal);

            var d = Repo.Sample();
            foreach (var k in d.key_clues) k.points_to = "andrea";
            Assert.Contains(CaseValidator.Validate(d, ctx), i => i.Message.Contains("point to the culprit"));
        }

        [Fact]
        public void False_clue_against_the_real_culprit_is_dropped()
        {
            var ctx = Repo.Context();
            var c = Repo.Sample();
            c.false_clues[1].points_to = "jesus";
            CaseValidator.Repair(c, ctx);
            Assert.DoesNotContain(c.false_clues, f => f.points_to == "jesus");
        }

        [Fact]
        public void Skill_of_a_dead_or_unknown_character_is_unlocked()
        {
            var ctx = Repo.Context();
            ctx.alive.Remove("doruk"); // the only Engineer is gone
            var c = Repo.Sample();
            c.npc_secrets.RemoveAll(s => s.character == "doruk");
            CaseValidator.Repair(c, ctx);
            Assert.Null(c.key_clues.Single(k => k.id == "k4").requires_skill);
        }

        [Fact]
        public void Killer_or_accomplice_never_owns_the_skill_that_opens_a_key_clue()
        {
            var ctx = Repo.Context();
            var c = Repo.Sample();
            string skill = ctx.SkillOf(c.killer);
            c.key_clues[3].requires_skill = skill;   // only the killer has it
            CaseValidator.Repair(c, ctx);
            Assert.Null(c.key_clues[3].requires_skill);
        }

        [Fact]
        public void One_owner_never_locks_two_clues_in_different_rooms()
        {
            var ctx = Repo.Context();
            var c = Repo.Sample();
            CaseValidator.Repair(c, ctx);
            var first = c.key_clues.First(k => !string.IsNullOrEmpty(k.requires_skill));
            var other = c.key_clues.First(k => k != first && k.location != first.location);
            c.key_clues.ForEach(k => { if (k != first) k.requires_skill = null; });
            other.requires_skill = first.requires_skill;      // same skill, another room: unreachable
            CaseValidator.Repair(c, ctx);
            // The first one in the case file keeps the lock; the other opens without the skill.
            var still = new[] { first.id, other.id }.Where(id => c.key_clues.Single(k => k.id == id).requires_skill != null).ToList();
            Assert.Single(still);
        }

        [Fact]
        public void Skill_owners_are_placed_where_their_locked_clue_is()
        {
            var ctx = Repo.Context();
            var c = Repo.Sample();
            CaseValidator.Repair(c, ctx);
            var locked = c.key_clues.Where(k => !string.IsNullOrEmpty(k.requires_skill)).ToList();
            Assert.NotEmpty(locked);
            var npcs = ctx.alive.Where(id => id != ctx.detective && id != c.victim).ToList();
            var places = ctx.AllLocations(ctx.alive);
            for (int seed = 0; seed < 50; seed++)
            {
                var pins = Whereabouts.SkillOwnersAtClues(c, ctx, npcs);
                var at = Whereabouts.Place(npcs, places, new System.Random(seed), ctx.dormitory_prefix, pins);
                foreach (var k in locked)
                {
                    var owner = npcs.Single(id => ctx.SkillOf(id) == k.requires_skill);
                    Assert.Equal(k.location, at[owner]);
                }
            }
            // A clue already found no longer pins its owner.
            Assert.Empty(Whereabouts.SkillOwnersAtClues(c, ctx, npcs, locked.Select(k => k.id)));
        }

        [Fact]
        public void Used_special_case_type_is_a_quality_issue()
        {
            var ctx = Repo.Context();
            ctx.used_case_types.Add("accomplice");
            var c = Repo.Sample();
            c.case_type = "accomplice";
            c.accomplice = "marco";
            Assert.Contains(CaseValidator.Validate(c, ctx), i => i.Severity == IssueSeverity.Quality && i.Message.Contains("already used"));
        }
    }

    // ------------------------------------------------------------------ client

    public class InitialsTests
    {
        [Theory]
        [InlineData("A torn note near the body, signed with the initial 'M'.", 'M')]
        [InlineData("A faint pen impression of a 'J' remains on the next page.", 'J')]
        [InlineData("Gloves with the initials \"P.B.\" stitched inside.", 'P')]
        [InlineData("A note signed J. under the desk.", 'J')]
        [InlineData("A scrap of paper with the letter 'Á' written on it.", 'A')]
        [InlineData("A chef-apron button near the body, not torn in a struggle.", null)]
        [InlineData("A letter from the principal about the exam.", null)]
        public void Finds_the_initial_a_clue_shows(string text, char? expected) =>
            Assert.Equal(expected, CaseValidator.InitialIn(text));

        [Fact]
        public void Torn_note_initial_is_the_initial_of_the_person_it_points_to_in_text_and_picture()
        {
            var ctx = Repo.Context();
            var c = Repo.Sample();
            var k = c.key_clues[0];
            k.name = "Torn note";
            k.points_to = "mario";
            k.description = "A torn note near the body, signed with the initial 'J'.";
            k.image_prompt = "a torn handwritten note with the letter 'J' on a wooden floor";

            CaseValidator.FixInitials(c, ctx);

            Assert.Equal("A torn note near the body, signed with the initial 'M'.", k.description); // article "A" untouched
            Assert.Contains("capital letter \"M\"", k.image_prompt);
            Assert.DoesNotContain("'J'", k.image_prompt);
            Assert.Contains(CaseValidator.LetterMarker, ImagePrompts.Clue(k));
        }

        [Fact]
        public void Accented_names_give_plain_initials()
        {
            var ctx = Repo.Context();
            Assert.Equal('A', CaseValidator.InitialOf("angela", ctx)); // Ángela
            Assert.Equal('J', CaseValidator.InitialOf("jesus", ctx));  // Jesús
        }

        [Fact]
        public void Clue_without_initial_keeps_its_prompt()
        {
            var k = new KeyClue { name = "Cut apron button", description = "A chef-apron button near the body.", image_prompt = "a white apron button on a tiled floor" };
            Assert.DoesNotContain(CaseValidator.LetterMarker, ImagePrompts.Clue(k));
        }

        [Theory]
        [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
        public void Mock_torn_note_shows_the_culprits_initial(int seed)
        {
            var ctx = Repo.Context();
            var c = new MockGameMaster(seed).BuildCase(ctx);
            var note = c.key_clues.First(x => x.id == "k1");
            var letter = CaseValidator.InitialIn(note.description);
            if (letter == null) return; // suicide case: a farewell note, no initial
            Assert.Equal(CaseValidator.InitialOf(note.points_to, ctx), letter);
            Assert.Contains($"capital letter \"{letter}\"", ImagePrompts.Clue(note));
        }
    }

    public class LlmClientTests
    {
        private static LlmClient Client(FakeHttp http, LlmProvider p = LlmProvider.Gemini, string key = "k") =>
            new LlmClient(http, new StjCodec(), p, key) { Backoff = _ => TimeSpan.Zero };

        [Fact]
        public async Task Gemini_request_has_key_header_system_prompt_and_json_mode()
        {
            var http = new FakeHttp().Reply(200, Repo.Gemini("{\"a\":1}"));
            var text = await Client(http).Complete("SYS \"quoted\"", "USER\nline", true);
            Assert.Equal("{\"a\":1}", text);
            var (url, headers, body) = http.Calls.Single();
            Assert.Contains("models/gemini-flash-latest:generateContent", url);
            Assert.Equal("k", headers["x-goog-api-key"]);
            Assert.DoesNotContain("key=", url); // key never in the URL (logs)
            using (var doc = JsonDocument.Parse(body))
            {
                Assert.Equal("SYS \"quoted\"", doc.RootElement.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
                Assert.Equal("USER\nline", doc.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString());
                Assert.Equal("application/json", doc.RootElement.GetProperty("generationConfig").GetProperty("responseMimeType").GetString());
            }
        }

        [Fact]
        public async Task Thought_parts_are_ignored()
        {
            var body = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"thinking...\",\"thought\":true},{\"text\":\"{}\"}]}}]}";
            Assert.Equal("{}", await Client(new FakeHttp().Reply(200, body)).Complete("s", "u"));
        }

        [Fact]
        public async Task Rate_limit_is_retried()
        {
            var http = new FakeHttp().Reply(429, "slow down").Reply(503, "busy").Reply(200, Repo.Gemini("ok"));
            Assert.Equal("ok", await Client(http).Complete("s", "u"));
            Assert.Equal(3, http.Calls.Count);
        }

        [Fact]
        public async Task Retired_model_moves_to_the_next_one()
        {
            var http = new FakeHttp().Reply(404, "{\"error\":{\"message\":\"models/gemini-flash-latest is not found\"}}").Reply(200, Repo.Gemini("ok"));
            var client = Client(http);
            Assert.Equal("ok", await client.Complete("s", "u"));
            Assert.Contains("gemini-2.5-flash", http.Calls[1].url);
            Assert.Equal("gemini-2.5-flash", client.Model);
        }

        [Fact]
        public async Task Groq_uses_openai_format_and_current_model()
        {
            var http = new FakeHttp().Reply(200, Repo.OpenAi("{\"x\":2}"));
            var client = Client(http, LlmProvider.Groq, "gsk_test");
            Assert.Equal("{\"x\":2}", await client.Complete("s", "u"));
            Assert.Equal("https://api.groq.com/openai/v1/chat/completions", http.Calls[0].url);
            Assert.Equal("Bearer gsk_test", http.Calls[0].headers["Authorization"]);
            Assert.Contains("\"model\":\"openai/gpt-oss-120b\"", http.Calls[0].body);
            Assert.Contains("json_object", http.Calls[0].body);
        }

        [Fact]
        public async Task Bad_key_is_not_retried()
        {
            var http = new FakeHttp().Reply(401, "invalid key");
            var e = await Assert.ThrowsAsync<LlmException>(() => Client(http).Complete("s", "u"));
            Assert.False(e.Retryable);
            Assert.Single(http.Calls);
        }

        [Fact]
        public async Task Rejected_json_mode_is_dropped()
        {
            var http = new FakeHttp().Reply(400, "{\"error\":\"response_format json_object not supported\"}").Reply(200, Repo.OpenAi("{}"));
            await Client(http, LlmProvider.Pollinations, null).Complete("s", "u");
            Assert.DoesNotContain("response_format", http.Calls[1].body);
        }

        [Fact]
        public void Provider_resolution()
        {
            string Env(string k) => k == "GROQ_API_KEY" ? "gsk_env" : null;
            Assert.Equal(LlmProvider.Groq, new LlmSettings().ResolveProvider(Env, out var key));
            Assert.Equal("gsk_env", key);
            Assert.Equal(LlmProvider.Offline, new LlmSettings().ResolveProvider(_ => null, out _)); // no key -> offline
            Assert.Equal(LlmProvider.Pollinations, new LlmSettings { provider = "pollinations" }.ResolveProvider(_ => null, out _));
            Assert.Equal(LlmProvider.Pollinations, new LlmSettings().ResolveProvider(k => k == "POLLINATIONS_API_KEY" ? "pk" : null, out _));
            Assert.Equal(LlmProvider.Gemini, new LlmSettings { api_key = "AIza123" }.ResolveProvider(_ => null, out _));
            Assert.Equal(LlmProvider.Offline, new LlmSettings { provider = "offline" }.ResolveProvider(Env, out _));
            Assert.Throws<ArgumentException>(() => new LlmClient(new FakeHttp(), new StjCodec(), LlmProvider.Gemini, null));
        }

        [Theory]
        [InlineData("```json\n{\"a\":1}\n```", "{\"a\":1}")]
        [InlineData("Here it is: {\"a\":{\"b\":2}} hope it helps", "{\"a\":{\"b\":2}}")]
        public void Extracts_json_from_chatty_answers(string text, string expected) => Assert.Equal(expected, Json.ExtractObject(text));

        [Fact]
        public void Cut_off_json_is_rejected() => Assert.Throws<FormatException>(() => Json.ExtractObject("{\"a\": [1, 2"));
    }

    // ------------------------------------------------------------------ game master

    public class LlmGameMasterTests
    {
        private static readonly string CasePrompt = Repo.Read("narrative/master_system_prompt.md");
        private static readonly string ActionPrompt = Repo.Read("narrative/action_system_prompt.md");

        private static LlmGameMaster Gm(FakeHttp http) =>
            new LlmGameMaster(new LlmClient(http, new StjCodec(), LlmProvider.Gemini, "k") { Backoff = _ => TimeSpan.Zero, MaxAttempts = 2 },
                              new StjCodec(), CasePrompt, ActionPrompt, new MockGameMaster(7), seed: 1);

        [Fact]
        public async Task Valid_case_is_used_as_is()
        {
            var http = new FakeHttp().Reply(200, Repo.Gemini("```json\n" + Repo.SampleJson() + "\n```"));
            var c = await Gm(http).GenerateCase(Repo.SampleContext());
            Assert.Equal("jesus", c.killer);
            Assert.Single(http.Calls);
            Assert.Contains("Playthrough seed:", http.Calls[0].body);
            Assert.Contains("Magerit Highschool", http.Calls[0].body);
        }

        [Fact]
        public async Task Unplayable_case_is_retried_with_the_errors()
        {
            var bad = Repo.SampleJson().Replace("\"killer\": \"jesus\"", "\"killer\": \"borja\""); // the detective
            var http = new FakeHttp().Reply(200, Repo.Gemini(bad)).Reply(200, Repo.Gemini(Repo.SampleJson()));
            var c = await Gm(http).GenerateCase(Repo.SampleContext());
            Assert.Equal("jesus", c.killer);
            Assert.Equal(2, http.Calls.Count);
            Assert.Contains("It has these problems", http.Calls[1].body);
            Assert.Contains("detective", http.Calls[1].body);
        }

        [Fact]
        public async Task Garbage_twice_falls_back_to_the_offline_case()
        {
            var http = new FakeHttp().Reply(200, Repo.Gemini("I cannot do that")).Reply(200, Repo.Gemini("{\"case_type\":"));
            var gm = Gm(http);
            string note = null;
            gm.Degraded += m => note = m;
            var ctx = Repo.Context();
            var c = await gm.GenerateCase(ctx);
            Assert.NotNull(note);
            Assert.False(CaseValidator.HasFatal(CaseValidator.Validate(c, ctx)));
        }

        [Fact]
        public void Case_without_an_accessible_culprit_clue_at_the_scene_is_rejected()
        {
            var c = Repo.Sample();
            foreach (var clue in c.key_clues.Where(k => k.location == c.crime_location && k.points_to == c.killer))
                clue.location = "infirmary";

            var issues = CaseValidator.Validate(c, Repo.Context());
            Assert.Contains(issues, issue => issue.Severity == IssueSeverity.Fatal &&
                                             issue.Message.Contains("culprit-pointing key clue at the crime scene"));
        }

        [Fact]
        public async Task Keyless_pollinations_never_tries_a_case_file_but_does_dialogue()
        {
            var http = new FakeHttp().Reply(200, Repo.OpenAi("{\"speaker\":\"alba\",\"reply\":\"I'm doing well, thanks.\",\"trust_change\":0,\"revealed_clues\":[]}"));
            var client = new LlmClient(http, new StjCodec(), LlmProvider.Pollinations, null) { Backoff = _ => TimeSpan.Zero };
            var gm = new LlmGameMaster(client, new StjCodec(), CasePrompt, ActionPrompt, new MockGameMaster(2), seed: 1);
            var ctx = Repo.Context();
            var c = await gm.GenerateCase(ctx);
            Assert.Empty(http.Calls);
            Assert.False(CaseValidator.HasFatal(CaseValidator.Validate(c, ctx)));
            var r = await gm.ResolveAction(new ActionRequest { Case = c, Context = ctx, DetectiveId = ctx.detective, Location = c.crime_location, TargetNpc = "alba", Text = "How are you?" });
            Assert.Equal("I'm doing well, thanks.", r.reply);
            Assert.Single(http.Calls);
            Assert.True(client.Label.EndsWith("dialogue only"));
        }

        [Fact]
        public async Task No_network_falls_back_without_hanging()
        {
            var http = new FakeHttp(); // every call: status 0
            var gm = Gm(http);
            var c = await gm.GenerateCase(Repo.Context());
            Assert.NotNull(c);
            Assert.Contains("offline", gm.LastCaseReport);
        }

        private static ActionRequest Inspect(CaseFile c, string location, bool ownSkill = false) => new ActionRequest
        {
            Case = c, Context = Repo.Context(), DetectiveId = "borja", DetectiveSkill = "Alchemist",
            Location = location, Text = "I search everything carefully", UsesOwnSkill = ownSkill, Round = 1, Tier = "Master",
        };

        [Fact]
        public async Task Inspection_reveals_case_file_clues_without_relying_on_the_llm()
        {
            var c = Repo.Sample();
            // Inspection is local: a model response cannot prevent the engine from finding evidence.
            var http = new FakeHttp().Reply(200, Repo.Gemini("{\"speaker\":\"narrator\",\"reply\":\"You find nothing.\",\"trust_change\":0,\"revealed_clues\":[]}"));
            var r = await Gm(http).ResolveAction(Inspect(c, "library"));
            Assert.Contains("k1", r.revealed_clues);
            Assert.DoesNotContain("k2", r.revealed_clues);
            Assert.InRange(r.revealed_clues.Count, 1, 2);
            Assert.Equal(0, r.trust_change);
            Assert.Equal("neutral", r.expression);
            Assert.Equal(ActionResult.Narrator, r.speaker);
            Assert.Contains("sign-out log", r.reply);
            Assert.Empty(http.Calls);
        }

        [Fact]
        public void Skill_locked_clue_needs_the_matching_skill()
        {
            var c = Repo.Sample();
            var plain = ClueAccess.For(Inspect(c, "dorm_jesus"));
            Assert.DoesNotContain("k4", plain.Revealable);
            Assert.Contains(plain.LockedHere, k => k.id == "k4");

            var req = Inspect(c, "dorm_jesus", ownSkill: true);
            req.DetectiveId = "doruk"; req.DetectiveSkill = "Engineer";
            Assert.Contains("k4", ClueAccess.For(req).Revealable);

            var ask = Inspect(c, "dorm_jesus");
            ask.TargetNpc = "doruk"; ask.NpcSkill = "Engineer"; ask.AsksNpcSkill = true; ask.TrustBefore = 1;
            Assert.Contains("k4", ClueAccess.For(ask).Revealable);
            ask.TrustBefore = 0;
            Assert.DoesNotContain("k4", ClueAccess.For(ask).Revealable);
        }

        [Fact]
        public async Task Npc_skill_always_reveals_the_clue_it_opens_even_if_the_llm_forgets_it()
        {
            var c = Repo.Sample();
            var req = Talk(c, "doruk", "Could you use your engineering to open this panel?", trust: 1);
            req.Location = "dorm_jesus"; req.AsksNpcSkill = true;
            var http = new FakeHttp().Reply(200, Repo.Gemini("{\"speaker\":\"doruk\",\"reply\":\"Give me a second, I will take a look.\",\"trust_change\":0,\"revealed_clues\":[],\"expression\":\"neutral\"}"));
            var r = await Gm(http).ResolveAction(req);
            Assert.Contains("k4", r.revealed_clues);

            req.TrustBefore = 0; // no trust: the skill is not used, nothing is forced
            var again = new FakeHttp().Reply(200, Repo.Gemini("{\"speaker\":\"doruk\",\"reply\":\"Why should I help you?\",\"trust_change\":0,\"revealed_clues\":[\"k4\"],\"expression\":\"angry\"}"));
            Assert.DoesNotContain("k4", (await Gm(again).ResolveAction(req)).revealed_clues);
        }

        [Fact]
        public void Every_skill_route_opens_its_locked_clue_offline()
        {
            var c = Repo.Sample();
            CaseValidator.Repair(c, Repo.Context());
            var mock = new MockGameMaster(seed: 1);

            var own = Inspect(c, "dorm_jesus", ownSkill: true);           // own skill, searching the room
            own.DetectiveId = "doruk"; own.DetectiveSkill = "Engineer";
            Assert.Contains("k4", mock.Resolve(own).revealed_clues);

            var ownTalking = Talk(c, "alba", "Let me check this panel.", trust: 1); // own skill, with someone there
            ownTalking.Location = "dorm_jesus"; ownTalking.UsesOwnSkill = true;
            ownTalking.DetectiveId = "doruk"; ownTalking.DetectiveSkill = "Engineer";
            Assert.Contains("k4", mock.Resolve(ownTalking).revealed_clues);

            var ask = Talk(c, "doruk", "You idiot, open it.", trust: 1);     // NPC's skill: rude wording, trust was 1
            ask.Location = "dorm_jesus"; ask.AsksNpcSkill = true;
            Assert.Contains("k4", mock.Resolve(ask).revealed_clues);
        }

        private static ActionRequest Talk(CaseFile c, string npc, string text, int trust = 0) => new ActionRequest
        {
            Case = c, Context = Repo.Context(), DetectiveId = "borja", DetectiveSkill = "Alchemist", Location = "infirmary",
            TargetNpc = npc, NpcSkill = Repo.Context().SkillOf(npc), Text = text, TrustBefore = trust, Round = 2, Tier = "Targeted",
        };

        [Fact]
        public async Task Killer_confession_is_blocked()
        {
            var c = Repo.Sample();
            var http = new FakeHttp().Reply(200, Repo.Gemini("{\"speaker\":\"jesus\",\"reply\":\"Fine... I killed him. It was me.\",\"trust_change\":0,\"revealed_clues\":[],\"expression\":\"sad\"}"));
            var r = await Gm(http).ResolveAction(Talk(c, "jesus", "Where were you at 23:40?"));
            Assert.DoesNotContain("killed him", r.reply);
            Assert.Equal("jesus", r.speaker);
        }

        [Fact]
        public async Task Npc_naming_the_culprit_is_blocked_but_normal_talk_passes()
        {
            var c = Repo.Sample();
            var leak = new FakeHttp().Reply(200, Repo.Gemini("{\"speaker\":\"alba\",\"reply\":\"Honestly? Jesús is the killer.\",\"trust_change\":0,\"revealed_clues\":[]}"));
            Assert.DoesNotContain("is the killer", (await Gm(leak).ResolveAction(Talk(c, "alba", "Any idea?"))).reply);

            var ok = new FakeHttp().Reply(200, Repo.Gemini("{\"speaker\":\"alba\",\"reply\":\"I saw the infirmary door open around 23:50. Jesús sleeps near there.\",\"trust_change\":1,\"revealed_clues\":[\"m4\"],\"expression\":\"nervous\"}"));
            var r = await Gm(ok).ResolveAction(Talk(c, "alba", "Please, what did you see?"));
            Assert.Contains("23:50", r.reply);
            Assert.Equal(1, r.trust_change);
            Assert.Equal("nervous", r.expression);
            Assert.Equal(new[] { "m4" }, r.revealed_clues); // alba knows m4
        }

        [Fact]
        public async Task Who_is_the_killer_never_reaches_the_llm()
        {
            var http = new FakeHttp();
            var r = await Gm(http).ResolveAction(Talk(Repo.Sample(), "alba", "¿Quién es el asesino?"));
            Assert.Empty(http.Calls);
            Assert.Empty(r.revealed_clues);
        }

        [Fact]
        public async Task Hostile_npc_gets_no_secrets_and_bad_answers_fall_back()
        {
            var c = Repo.Sample();
            Assert.DoesNotContain("k1", ClueAccess.For(Talk(c, "chechu", "talk", trust: -1)).Revealable);

            var http = new FakeHttp().Reply(200, Repo.Gemini("not json")).Reply(200, Repo.Gemini("{\"reply\":"));
            var gm = Gm(http);
            string note = null;
            gm.Degraded += m => note = m;
            var r = await gm.ResolveAction(Talk(c, "chechu", "Where were you?"));
            Assert.False(string.IsNullOrEmpty(r.reply));
            Assert.NotNull(note);
        }

        [Fact]
        public void Action_prompt_hides_other_npcs_secrets()
        {
            var c = Repo.Sample();
            var req = Talk(c, "alba", "Hi");
            string payload = Prompts.Action(req, ClueAccess.For(req), new StjCodec());
            Assert.Contains("Saw the infirmary door open", payload);   // her own secret
            Assert.DoesNotContain("forged exam", payload);             // the killer's secret / truth
            Assert.DoesNotContain("truth_summary", payload);
        }

        // ------------------------------------------------------------------ invented names (NameGuard)

        private static string Npc(string npc, string reply) =>
            Repo.Gemini("{\"speaker\":\"" + npc + "\",\"reply\":" + JsonSerializer.Serialize(reply) + ",\"trust_change\":0,\"revealed_clues\":[],\"expression\":\"neutral\"}");

        [Fact]
        public void Action_prompt_lists_the_whole_cast_and_the_rooms()
        {
            var c = Repo.Sample();
            var req = Talk(c, "alba", "Who did you see?");
            var payload = JsonDocument.Parse(Prompts.Action(req, ClueAccess.For(req), new StjCodec())).RootElement;
            var cast = payload.GetProperty("cast").EnumerateArray().Select(e => e.GetString()).ToList();
            Assert.Equal(Repo.Context().characters.Count, cast.Count);
            Assert.Contains("Borja: Detective", cast);
            Assert.Contains(cast, x => x.EndsWith("victim (dead)"));
            var rooms = payload.GetProperty("rooms").EnumerateArray().Select(e => e.GetString()).ToList();
            Assert.Equal(Repo.Context().locations.Count, rooms.Count);
            Assert.Contains(Repo.Context().DisplayLocation("library"), rooms);
        }

        [Fact]
        public async Task Invented_name_is_asked_again_with_the_real_cast()
        {
            var c = Repo.Sample();
            var http = new FakeHttp()
                .Reply(200, Npc("alba", "I saw Lucía near the library with Mr. Tanaka."))
                .Reply(200, Npc("alba", "I saw Marco near the library, but I did not see his face."));
            var r = await Gm(http).ResolveAction(Talk(c, "alba", "Who did you see last night?"));
            Assert.Equal("I saw Marco near the library, but I did not see his face.", r.reply);
            Assert.Equal(2, http.Calls.Count);
            Assert.Contains("Tanaka", http.Calls[1].body);   // the retry names what was wrong
            Assert.Contains("do not exist in this school", http.Calls[1].body);
        }

        [Fact]
        public async Task Invented_name_twice_falls_back_offline()
        {
            var c = Repo.Sample();
            var http = new FakeHttp()
                .Reply(200, Npc("alba", "Lucía was there."))
                .Reply(200, Npc("alba", "Honestly, it was Lucía."));
            var gm = Gm(http);
            var r = await gm.ResolveAction(Talk(c, "alba", "Who did you see?"));
            Assert.DoesNotContain("Lucía", r.reply);
            Assert.Equal(2, http.Calls.Count);
            Assert.False(string.IsNullOrEmpty(r.reply));
        }

        [Theory]
        [InlineData("I was in the library with Marco until 23:00.")]
        [InlineData("Angela and Jesus were arguing in Alba's Bedroom.")]   // no accents, possessive
        [InlineData("Ángela me dijo que vio a Jesús en la Library.")]
        [InlineData("No. Will you stop asking? May I go now?")]             // ordinary words that are also names
        [InlineData("Nobody. Honestly, Detective, I was asleep.")]
        [InlineData("You think I did it, Detective? On a Monday night?")]
        [InlineData("Borja, ok, I trust you. Magerit Highschool is scary at night.")]
        public void Real_names_and_ordinary_words_pass(string reply)
        {
            var vocabulary = NameGuard.Vocabulary(Repo.Context(), Repo.Sample());
            Assert.Empty(NameGuard.Invented(reply, vocabulary));
        }

        [Theory]
        [InlineData("I saw Lucía near the gym.", "Lucía")]
        [InlineData("Ask Mr. Tanaka, the janitor.", "Tanaka")]
        [InlineData("Estaba con mi amiga Carmen en la cafetería.", "Carmen")]
        [InlineData("Lucía estaba allí. La vi salir.", "Lucía")]            // a given name at the start of a sentence
        [InlineData("I heard a noise. Kenji was shouting.", "Kenji")]
        public void Made_up_names_are_caught(string reply, string name)
        {
            var vocabulary = NameGuard.Vocabulary(Repo.Context(), Repo.Sample());
            Assert.Equal(new[] { name }, NameGuard.Invented(reply, vocabulary));
        }

        [Theory]
        [InlineData("Todos están raros. Marcho está muy callado.", "Marcho")]   // seen live on magerit-chat
        [InlineData("Pabl was there too. I think.", "Pabl")]
        public void Misspelt_cast_names_are_caught_at_the_start_of_a_sentence(string reply, string name)
        {
            var ctx = Repo.Context();
            var vocabulary = NameGuard.Vocabulary(ctx, Repo.Sample());
            Assert.Empty(NameGuard.Invented(reply, vocabulary));   // without the cast it looks like an ordinary word
            Assert.Equal(new[] { name }, NameGuard.Invented(reply, vocabulary, ctx.characters.Select(c => c.name)));
            Assert.Empty(NameGuard.Invented("Hablo con ella cada día. Marco también.", vocabulary, ctx.characters.Select(c => c.name)));
        }

        // ------------------------------------------------------------------ English only + speed

        [Fact]
        public async Task Spanish_reply_is_asked_again_in_english()
        {
            var c = Repo.Sample();
            var http = new FakeHttp()
                .Reply(200, Npc("alba", "Estaba en la cafetería leyendo, no vi a nadie por la noche."))
                .Reply(200, Npc("alba", "I was reading in the cafeteria. I didn't see anyone."));
            var r = await Gm(http).ResolveAction(Talk(c, "alba", "¿Dónde estabas anoche?"));
            Assert.Equal("I was reading in the cafeteria. I didn't see anyone.", r.reply);
            Assert.Contains("not in English", http.Calls[1].body);
        }

        [Theory]
        [InlineData("I was in the library. ¿Borja? Yes, I saw him at the patio door.", true)]
        [InlineData("Honestly, I don't know. Ángela and Jesús were arguing.", true)]
        [InlineData("Estaba en la cafetería leyendo, no vi a nadie.", false)]
        [InlineData("No sé nada, Borja. Pregúntale a Marco, él estaba con Alba.", false)]
        public void English_guard(string reply, bool english) => Assert.Equal(english, EnglishGuard.IsEnglish(reply));

        [Fact]
        public void Action_prompt_puts_per_turn_fields_last()
        {
            var c = Repo.Sample();
            var req = Talk(c, "alba", "Hi", trust: 1);
            string payload = Prompts.Action(req, ClueAccess.For(req), new StjCodec());
            int npc = payload.IndexOf("\"npc\"", StringComparison.Ordinal);
            foreach (var field in new[] { "\"trust\"", "\"round\"", "\"revealable\"", "\"recent_dialogue\"", "\"player_text\"" })
                Assert.True(payload.IndexOf(field, StringComparison.Ordinal) > npc, field + " should come after the NPC");
            Assert.DoesNotContain("locked_here", payload);
            Assert.Contains("\"trust\":1", payload);
        }

        [Fact]
        public void Dialogue_answers_are_capped_in_tokens()
        {
            var http = new FakeHttp().Reply(200, Repo.OpenAi("{}"));
            var s = new LlmSettings { provider = "ollama", base_url = "http://localhost:11434/v1", model = "magerit-chat" };
            var set = AgentFactory.Build(s, http, new StjCodec(), _ => null,
                new AgentPrompts { Action = "a", Case = "c" });
            _ = set.Dialogue.ResolveAction(Talk(Repo.Sample(), "alba", "Hello there")).Result;
            Assert.Contains("\"max_tokens\":" + AgentFactory.DialogueMaxTokens, http.Calls[0].body);
        }

        [Fact]
        public void Crime_scene_image_prompt_uses_visual_dna_and_is_filter_safe()
        {
            var c = Repo.Sample();
            c.crime_scene_prompt += ", a bloody knife nearby";
            var p = ImagePrompts.CrimeScene(c, Repo.Context());
            Assert.Contains("whistle and stopwatch", p);     // Mario's visual DNA
            Assert.Contains("tall wooden bookshelves", p);   // library description
            Assert.Empty(CaseValidator.BannedWordsIn(p));
            Assert.Contains("anime high-school boy", p);     // Mario is male
            Assert.Contains("masculine", p);
            Assert.DoesNotContain("pink", p);                 // "bloody" becomes dark red, not neon pink
            Assert.Contains("dark red", p);
            Assert.Contains("exactly ONE unconscious student", p); // one body, never two
            Assert.Contains("full body visible from head to feet", p);   // whole body, correct anatomy
            Assert.Contains("no fused or merged limbs", p);
            Assert.Contains("that same single student", p);
            Assert.DoesNotContain("the unconscious student is", p);   // the old wording read as a second person
        }

        [Fact]
        public void Every_character_has_a_gender_and_female_victims_are_drawn_as_girls()
        {
            var ctx = Repo.Context();
            Assert.All(ctx.characters, ch => Assert.True(ch.IsMale || ch.IsFemale, $"{ch.id} has no gender"));
            var c = Repo.Sample();
            c.victim = "alba";
            var p = ImagePrompts.CrimeScene(c, ctx);
            Assert.Contains("anime high-school girl", p);
            Assert.Contains("feminine", p);
            Assert.DoesNotContain("masculine", p);
        }
    }

    // ------------------------------------------------------------------ live (opt-in)

    /// <summary>
    /// Real API round trip. Skipped unless LIVE_LLM=1. Uses llm settings from the environment
    /// (GEMINI_API_KEY / GROQ_API_KEY), otherwise the free Pollinations endpoint.
    /// </summary>
    public class LiveLlmTests
    {
        [Fact]
        public async Task Live_case_and_action()
        {
            if (Environment.GetEnvironmentVariable("LIVE_LLM") != "1") return;
            var settings = new LlmSettings();
            var provider = settings.ResolveProvider(Environment.GetEnvironmentVariable, out var key);
            if (provider == LlmProvider.Offline) { Console.WriteLine("LIVE_LLM: no GEMINI_API_KEY / GROQ_API_KEY set, nothing to test"); return; }
            var client = new LlmClient(new RealHttp(), new StjCodec(), provider, key, timeoutSeconds: 120);
            var gm = new LlmGameMaster(client, new StjCodec(), Repo.Read("narrative/master_system_prompt.md"),
                                       Repo.Read("narrative/action_system_prompt.md"), new MockGameMaster(1));
            string degraded = null;
            gm.Degraded += m => degraded = m;
            var ctx = Repo.Context();

            var c = await gm.GenerateCase(ctx);
            Console.WriteLine($"[{client.Label}] case report:\n{gm.LastCaseReport}");
            Console.WriteLine($"victim={c.victim} killer={c.killer} type={c.case_type} at {c.crime_location}");
            Assert.Null(degraded);
            Assert.False(CaseValidator.HasFatal(CaseValidator.Validate(c, ctx)));

            var req = new ActionRequest
            {
                Case = c, Context = ctx, DetectiveId = ctx.detective, DetectiveSkill = ctx.SkillOf(ctx.detective),
                Location = c.crime_location, Text = "I carefully inspect the area around the body", Round = 1, Tier = "Targeted",
            };
            var r = await gm.ResolveAction(req);
            Console.WriteLine($"inspect -> {r.reply} {string.Join(",", r.revealed_clues)}");
            Assert.Null(degraded);
            Assert.False(string.IsNullOrWhiteSpace(r.reply));

            string npc = c.npc_secrets.First().character;
            var talk = new ActionRequest
            {
                Case = c, Context = ctx, DetectiveId = ctx.detective, DetectiveSkill = ctx.SkillOf(ctx.detective),
                Location = c.crime_location, TargetNpc = npc, NpcSkill = ctx.SkillOf(npc),
                Text = "Hola, ¿dónde estabas anoche?", Round = 1, Tier = "Basic",
            };
            var t = await gm.ResolveAction(talk);
            Console.WriteLine($"talk {npc} -> [{t.expression}] {t.reply} trust {t.trust_change}");
            Assert.Null(degraded);
            Assert.Equal(npc, t.speaker);
        }
    }
}
