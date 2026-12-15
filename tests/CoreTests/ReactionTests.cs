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
    // Event reactions (Core/Reactions.cs, port of dialogue/reactions.py). Sample case: Mario is the victim,
    // Jesús the killer; Jesús, Marco and Chechu lie; k4 is in Jesús's dorm and points to him; k3 in Mario's dorm.
    public class ReactionTests
    {
        private static GameContext Ctx() => Repo.SampleContext();
        private static List<ReactionRequest> Requests() => Reactions.BuildRequests(Repo.Sample(), Ctx(), Ctx().detective);
        private static ReactionRequest Req(string evt) => Requests().Single(r => r.Event == evt);

        [Fact]
        public void Before_the_verdict_nothing_hidden_is_sent()
        {
            var c = Repo.Sample();
            foreach (var r in Requests().Where(r => r.BeforeVerdict))
            {
                string msg = Reactions.RenderUserMessage(r);
                Assert.DoesNotContain("\"secret\"", msg);
                Assert.DoesNotContain("\"motive\"", msg);
                Assert.DoesNotContain("points_to", msg);
                Assert.DoesNotContain(c.motive.Substring(0, 20), msg);
                foreach (var s in c.npc_secrets) Assert.DoesNotContain(s.secret.Substring(0, Math.Min(25, s.secret.Length)), msg);
            }
        }

        [Fact]
        public void Stances_follow_the_truth_without_singling_out_the_culprit()
        {
            var c = Repo.Sample();
            var body = Req(ReactionEvents.BodyDiscovered);
            foreach (var s in c.npc_secrets)
                Assert.Equal(s.is_lying ? "hiding_something" : "shocked", body.Reactors.Single(r => r.Character == s.character).Stance);
            Assert.True(body.Reactors.Count(r => r.Stance == "hiding_something") > 1); // not only the culprit
            Assert.All(Req(ReactionEvents.Accused).Reactors, r => Assert.Equal("defensive", r.Stance));
            Assert.DoesNotContain(body.Reactors, r => r.Character == c.victim || r.Character == Ctx().detective);
        }

        [Fact]
        public void Evidence_in_a_dorm_makes_its_owner_react()
        {
            var found = Req(ReactionEvents.KeyClueFound).Reactors;
            var k4 = found.Single(r => r.Key == "k4");
            Assert.Equal("jesus", k4.Character);
            Assert.Equal("caught_off_guard", k4.Stance);
            Assert.DoesNotContain(found, r => r.Key == "k3"); // the victim's dorm: nobody reacts
            Assert.DoesNotContain(found, r => r.Key == "k1"); // a common room
        }

        [Fact]
        public void Only_the_culprit_gets_the_secret_after_the_verdict()
        {
            var c = Repo.Sample();
            var ok = Req(ReactionEvents.VerdictCorrect).Reactors;
            var killer = ok.Single(r => r.Character == c.killer);
            Assert.Equal("exposed", killer.Stance);
            Assert.Equal(c.motive, killer.Motive);
            Assert.All(ok.Where(r => r.Character != c.killer), r => { Assert.Null(r.Secret); Assert.Null(r.Motive); });
            var wrong = Req(ReactionEvents.VerdictWrong).Reactors;
            Assert.Equal("triumphant", wrong.Single(r => r.Character == c.killer).Stance);
            Assert.All(wrong.Where(r => r.Character != c.killer), r => Assert.Equal("betrayed", r.Stance));
        }

        [Fact]
        public void Arbiter_cleans_lines_and_blocks_accusations()
        {
            var req = Req(ReactionEvents.BodyDiscovered);
            var order = req.Reactors.OrderBy(r => r.Stance == "shocked" ? 0 : 1).ToList(); // a shocked one first: it may cry
            var refs = order.Select(r => r.Ref).ToList();
            var outp = new ReactionsOutput
            {
                reactions = new List<ReactionOut>
                {
                    new ReactionOut { @ref = refs[0], line = "*gasps* \"Mario? No...\"", emotion = "crying" },
                    new ReactionOut { @ref = refs[1], line = "It was Jesús, I saw him at the door!", emotion = "angry" },
                    new ReactionOut { @ref = refs[2], line = string.Join(" ", Enumerable.Repeat("word", 40)), emotion = "nervous" },
                    new ReactionOut { @ref = refs[3], line = "Everyone to the class trial!", emotion = "neutral" },
                    new ReactionOut { @ref = "body_discovered:nobody", line = "hi", emotion = "neutral" },
                },
            };
            var v = new List<string>();
            var lines = Reactions.Check(outp, req, Ctx(), Repo.Sample(), v);

            Assert.Equal(req.Reactors.Count, lines.Count);
            Assert.Equal("Mario? No...", lines[refs[0]].Line);
            Assert.Equal("sad", lines[refs[0]].Emotion);                           // crying -> the sad sprite
            if (order[1].Character != "jesus") Assert.True(lines[refs[1]].Fallback); // names another student
            Assert.True(WordLimiter.Count(lines[refs[2]].Line) <= Reactions.HardCap);
            Assert.EndsWith("...", lines[refs[2]].Line);
            Assert.True(lines[refs[3]].Fallback);                                  // derivative phrase
            Assert.True(lines[refs[4]].Fallback);                                  // missing line
            Assert.Contains(v, x => x.StartsWith("unknown_ref"));
            Assert.All(lines.Values, l => Assert.Contains(l.Emotion, req.Reactors.First(r => r.Character == l.Character).Emotions));
        }

        [Fact]
        public void Unparseable_answer_gives_every_reactor_a_fallback()
        {
            var req = Req(ReactionEvents.Accused);
            var lines = Reactions.Check(null, req, Ctx(), Repo.Sample());
            Assert.Equal(req.Reactors.Count, lines.Count);
            Assert.All(lines.Values, l => { Assert.True(l.Fallback); Assert.False(string.IsNullOrWhiteSpace(l.Line)); });
        }

        [Fact]
        public void Offline_bank_is_varied_short_and_passes_its_own_arbiter()
        {
            var c = Repo.Sample();
            var bank = Reactions.Offline(Requests(), Ctx(), c);
            foreach (var req in Requests())
            {
                var lines = req.Reactors.Select(r => bank.Get(req.Event, r.Key)).ToList();
                Assert.All(lines, l => Assert.NotNull(l));
                Assert.All(lines, l => Assert.InRange(WordLimiter.Count(l.Line), 1, Reactions.HardCap + 1));
                // Re-checking the offline lines as if a model had written them: no accusation, no derivative phrase.
                var asModel = new ReactionsOutput { reactions = req.Reactors.Select(r => new ReactionOut { @ref = r.Ref, line = bank.Get(req.Event, r.Key).Line, emotion = bank.Get(req.Event, r.Key).Emotion }).ToList() };
                var v = new List<string>();
                Reactions.Check(asModel, req, Ctx(), c, v);
                Assert.DoesNotContain(v, x => x.StartsWith("names_student") || x.StartsWith("derivative") || x.StartsWith("emotion"));
            }
            var body = Req(ReactionEvents.BodyDiscovered).Reactors.Select(r => bank.Get(ReactionEvents.BodyDiscovered, r.Key).Line).ToList();
            Assert.True(body.Distinct().Count() >= 4, "8 students should not all say the same line");
        }

        [Fact]
        public async Task Agent_uses_checked_model_lines_and_keeps_offline_ones_when_a_call_fails()
        {
            var c = Repo.Sample();
            var requests = Requests();
            var body = requests.Single(r => r.Event == ReactionEvents.BodyDiscovered);
            string answer = "{\"reactions\":[" + string.Join(",", body.Reactors.Select((r, i) =>
                $"{{\"ref\":{Json.Str(r.Ref)},\"line\":{Json.Str($"Line number {i} from the model.")},\"emotion\":\"nervous\"}}")) + "]}";
            var http = new FakeHttp().Reply(200, Repo.OpenAi(answer)); // only the first call answers; the rest fail
            var agent = new ReactionAgent(new LlmClient(http, new StjCodec(), LlmProvider.Groq, "gsk") { Backoff = _ => TimeSpan.Zero, MaxAttempts = 1 },
                                          new StjCodec(), Repo.Read("narrative/reaction_system_prompt.md"));
            var seen = new List<string>();
            var bank = await agent.Bake(requests, Ctx(), c, (req, lines) => seen.Add(req.Event));

            Assert.Equal(new[] { ReactionEvents.BodyDiscovered }, seen);
            Assert.Equal("Line number 0 from the model.", bank.Get(ReactionEvents.BodyDiscovered, body.Reactors[0].Key).Line);
            Assert.Equal(requests.Count, http.Calls.Count);
            var accused = requests.Single(r => r.Event == ReactionEvents.Accused);
            Assert.All(accused.Reactors, r => Assert.NotNull(bank.Get(ReactionEvents.Accused, r.Key))); // offline lines kept
            // The first request is before the verdict: the model never saw a secret.
            Assert.DoesNotContain(c.motive.Substring(0, 20), http.Calls[0].body);
        }

        [Fact]
        public void Factory_gives_reactions_the_host_model_or_none()
        {
            var prompts = new AgentPrompts
            {
                Host = Repo.Read("narrative/host_system_prompt.md"),
                Reactions = Repo.Read("narrative/reaction_system_prompt.md"),
            };
            var online = AgentFactory.Build(new LlmSettings { provider = "ollama", base_url = "http://localhost:11434/v1", model = "llama3" }, new FakeHttp(), new StjCodec(), _ => null, prompts);
            Assert.IsType<ReactionAgent>(online.Reactions);
            var offline = AgentFactory.Build(new LlmSettings { provider = "offline" }, new FakeHttp(), new StjCodec(), _ => null, prompts);
            Assert.IsType<OfflineReactions>(offline.Reactions);
        }
    }
}
