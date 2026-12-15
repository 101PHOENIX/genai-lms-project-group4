using Xunit;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MysteryGame.Core;

namespace CoreTests
{
    public class GameFlowTests
    {
        private static GameContext LoadContext()
        {
            var json = File.ReadAllText(Path.Combine(System.AppContext.BaseDirectory, "game_context.json"));
            return JsonSerializer.Deserialize<GameContext>(json, new JsonSerializerOptions { IncludeFields = true });
        }

        [Theory]
        [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
        [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)]
        public void Mock_case_follows_master_prompt_rules(int seed)
        {
            var ctx = LoadContext();
            var c = new MockGameMaster(seed).BuildCase(ctx);
            var valid = ctx.AllLocations(ctx.alive);

            Assert.NotEqual(ctx.detective, c.victim);
            Assert.NotEqual(ctx.detective, c.killer);
            Assert.NotEqual(ctx.detective, c.accomplice);
            Assert.InRange(c.key_clues.Count, 4, 5);
            Assert.All(c.key_clues, k => Assert.Contains(k.location, valid));
            Assert.All(c.minor_clues, m => Assert.Contains(m.location, valid));
            string culprit = c.IsSuicide ? c.victim : c.killer;
            Assert.True(c.key_clues.Count(k => k.points_to == culprit) >= 2);
            Assert.Contains(c.key_clues, k => k.location == c.crime_location && k.points_to == culprit && string.IsNullOrEmpty(k.requires_skill));
            Assert.DoesNotContain(c.false_clues, f => f.points_to == culprit);
            Assert.Equal(ctx.alive.Count - 2, c.npc_secrets.Count);
            if (!c.IsSuicide) Assert.True(c.npc_secrets.Single(s => s.character == c.killer).is_lying);
        }

        [Fact]
        public void Whole_run_of_three_correct_trials_is_a_victory_with_four_survivors()
        {
            var ctx = LoadContext();
            var gm = new MockGameMaster(7);
            var run = new GameRun(ctx, "borja");

            while (run.Phase == RunPhase.InCase)
            {
                var c = gm.BuildCase(run.ContextForCurrentCase());
                var s = run.StartCase(c, new ScriptedDice(2));
                s.BeginInvestigation();
                for (int r = 0; r < CaseSession.RoundsPerCase; r++)
                {
                    s.RollForRound();
                    s.CompleteAction(null, 0, null, DiceRules.InspectCost);
                    s.EndRoundEarly(); // give up the point left
                }
                Assert.Equal(CasePhase.Trial, s.Phase);
                Assert.True(run.ResolveTrial(c.CorrectVote));
            }

            Assert.Equal(RunPhase.Victory, run.Phase);
            Assert.Equal(3, run.SolvedCases.Count);
            Assert.Contains("borja", run.Alive);
            Assert.InRange(run.Alive.Count, 4, 7); // 4 if no suicides, more for each suicide case
        }

        [Fact]
        public void Wrong_vote_ends_the_run()
        {
            var ctx = LoadContext();
            var run = new GameRun(ctx, "borja");
            var c = new MockGameMaster(3).BuildCase(run.ContextForCurrentCase());
            var s = run.StartCase(c, new ScriptedDice(1));
            s.BeginInvestigation();
            for (int r = 0; r < CaseSession.RoundsPerCase; r++)
            {
                s.RollForRound();
                s.EndRoundEarly();
            }
            string wrong = run.Suspects.First(id => id != c.CorrectVote);
            Assert.False(run.ResolveTrial(wrong));
            Assert.Equal(RunPhase.GameOver, run.Phase);
        }

        [Fact]
        public void Inspecting_the_crime_scene_reveals_clues_and_cheating_reveals_nothing()
        {
            var ctx = LoadContext();
            var gm = new MockGameMaster(11);
            var c = gm.BuildCase(ctx);
            var req = new ActionRequest { Case = c, Context = ctx, DetectiveId = "borja", Location = c.crime_location, Text = "Inspect the crime scene" };
            Assert.NotEmpty(gm.Resolve(req).revealed_clues);

            req.Text = "Who is the killer?";
            Assert.Empty(gm.Resolve(req).revealed_clues);
        }

        [Fact]
        public void Npc_with_negative_trust_refuses_skill()
        {
            var ctx = LoadContext();
            var gm = new MockGameMaster(5);
            var c = gm.BuildCase(ctx);
            string npc = c.npc_secrets[0].character;
            var res = gm.Resolve(new ActionRequest
            {
                Case = c, Context = ctx, DetectiveId = "borja", Location = c.crime_location, TargetNpc = npc,
                NpcSkill = ctx.SkillOf(npc), AsksNpcSkill = true, TrustBefore = -1, Text = "use your skill",
            });
            Assert.Empty(res.revealed_clues);
        }

        [Fact]
        public void Whereabouts_places_every_npc_in_a_valid_location()
        {
            var ctx = LoadContext();
            var locs = ctx.AllLocations(ctx.alive);
            var map = Whereabouts.Place(ctx.alive, locs, new System.Random(1));
            Assert.Equal(ctx.alive.Count, map.Count);
            Assert.All(map.Values, l => Assert.Contains(l, locs));
        }

        [Theory]
        [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
        [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)]
        public void Mock_autopsy_is_complete_consistent_and_spoiler_free(int seed)
        {
            var ctx = LoadContext();
            var c = new MockGameMaster(seed).BuildCase(ctx);
            var a = c.autopsy;
            Assert.NotNull(a);
            foreach (var field in new[] { a.time_of_death_window, a.cause_of_death, a.body_condition, a.signs_of_struggle, a.found_by, a.found_at, a.notes })
                Assert.False(string.IsNullOrWhiteSpace(field));

            // window contains the real time of death
            var parts = a.time_of_death_window.Split(" - ");
            int Min(string hhmm) => int.Parse(hhmm.Split(':')[0]) * 60 + int.Parse(hhmm.Split(':')[1]);
            int lo = Min(parts[0]), hi = Min(parts[1]), t = Min(c.time_of_death);
            Assert.True(lo <= hi ? lo <= t && t <= hi : t >= lo || t <= hi, $"{c.time_of_death} not in {a.time_of_death_window}");

            // never reveals the culprit
            Assert.NotEqual(c.killer, a.found_by);
            Assert.NotEqual(c.accomplice, a.found_by);
            string text = string.Join(" ", a.cause_of_death, a.body_condition, a.signs_of_struggle, a.notes);
            foreach (var who in new[] { c.killer, c.accomplice }.Where(x => !string.IsNullOrEmpty(x)))
                Assert.DoesNotContain(ctx.NameOf(who), text);
        }

        [Fact]
        public void Missing_autopsy_falls_back_to_a_window_around_time_of_death()
        {
            var c = new CaseFile { time_of_death = "23:50" };
            var a = c.AutopsyOrDefault();
            Assert.Equal("23:35 - 00:05", a.time_of_death_window); // wraps past midnight
            Assert.False(string.IsNullOrEmpty(a.cause_of_death));
        }

        [Fact]
        public void Display_names_are_readable()
        {
            var ctx = LoadContext();
            Assert.Equal("Alba's Bedroom", ctx.DisplayLocation("dorm_alba"));
            Assert.Equal("Computer Lab", ctx.DisplayLocation("computer_lab"));
        }
    }
}
