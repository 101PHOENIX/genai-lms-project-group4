using System;
using System.Collections;
using System.Threading.Tasks;
using MysteryGame.Art;
using MysteryGame.Audio;
using MysteryGame.Core;
using MysteryGame.Core.Agents;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace MysteryGame.Tests
{
    /// <summary>Drives the real GameController + UI through whole cases with the mock Game Master.</summary>
    public class GameLoopTests
    {
        private GameController _g;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            yield return null; // let GameBootstrap run
            _g = GameController.Instance;
            if (_g == null) _g = new GameObject("Game").AddComponent<GameController>();
            var mock = new MockGameMaster(42);
            _g.CaseGenerator = mock;
            _g.GameMaster = mock;
            _g.Story = new OfflineStoryTeller(42);
            _g.HostVoice = new OfflineHost(42);
            _g.MusicDirector = new RuleMusicDirector();
            _g.ReactionWriter = new OfflineReactions();
            _g.DiceFactory = () => new ScriptedDice(6, 5, 2, 1, 6, 4, 3);
            _g.Images = new PlaceholderImageSource(); // no network in tests
            _g.BackToTitle();
        }

        [UnityTest]
        public IEnumerator Intro_suppresses_voices_and_defers_music_changes_until_resume()
        {
            GameAudio.Pause(true);
            try
            {
                Assert.IsFalse(Animalese.Active, "Host voice must be muted during the intro");
                Animalese.Speak("host", "The case is ready.");
                GameAudio.Music(GameAudio.Investigation);
                GameAudio.Music(GameAudio.Trial);
                yield return null;
                foreach (var source in _g.GetComponents<AudioSource>())
                    Assert.IsFalse(source.isPlaying);
            }
            finally { GameAudio.Pause(false); }
            Assert.IsTrue(Animalese.Active);
            Assert.AreEqual(GameAudio.Trial, GameAudio.CurrentTrack);
            yield return new WaitForSecondsRealtime(1.1f);
            var current = Array.Find(_g.GetComponents<AudioSource>(), s => s.clip != null && s.clip.name == GameAudio.Trial);
            Assert.IsNotNull(current);
            Assert.IsTrue(current.loop);
            Assert.Greater(current.volume, 0f);
            GameAudio.Music(GameAudio.Investigation);
            GameAudio.Music(GameAudio.Trial);
            Assert.Greater(current.volume, 0f, "reversing a fade should not restart the music from silence");
        }

        private sealed class RecordingMusicDirector : IMusicDirector
        {
            public MusicState Last;
            public Task<MusicChoice> Choose(MusicState state)
            {
                Last = state;
                return Task.FromResult<MusicChoice>(null);
            }
        }

        [Test]
        public void Imported_art_loads_for_every_character_expression_and_room()
        {
            foreach (var ch in _g.Context.characters)
                foreach (var expr in new[] { "neutral", "angry", "sad", "nervous" })
                {
                    var tex = GameArt.Character(ch.id, expr);
                    Assert.IsNotNull(tex, $"Characters/{ch.id}_{expr}");
                    Assert.Greater(tex.width, 100, $"{ch.id}_{expr} is a real image");
                }
            foreach (var loc in _g.Context.locations)
                Assert.IsNotNull(GameArt.Background(loc, false), $"Backgrounds/{loc}");
            Assert.IsNotNull(Resources.Load<TextAsset>("Data/master_system_prompt"));
            Assert.IsNotNull(Resources.Load<TextAsset>("Data/action_system_prompt"));
        }

        [Test]
        public void Offline_images_use_the_room_art()
        {
            var ctx = _g.Context;
            var c = new MockGameMaster(3).BuildCase(ctx);
            var src = new PlaceholderImageSource();
            src.Prefetch(c, ctx, 1);
            Texture scene = null;
            src.Request(ImageKeys.CrimeScene, (t, live) => scene = t);
            Assert.AreSame(GameArt.Background(c.crime_location, false), scene);
        }

        [UnityTest]
        public IEnumerator Correct_vote_advances_to_the_next_case()
        {
            Assert.AreEqual(GameScreen.Title, _g.Screen);
            _g.GoToCharacterSelect();
            _g.ChooseDetective("borja");
            yield return Until(() => !_g.Busy && _g.Session != null);
            Assert.AreEqual(GameScreen.Incident, _g.Screen);

            _g.BeginInvestigation();
            Assert.AreEqual(GameScreen.Investigation, _g.Screen);
            Assert.AreEqual(_g.Session.Case.crime_location, _g.CurrentLocation);
            Assert.IsTrue(GameObject.Find("Investigation").activeInHierarchy, "Investigation screen visible");

            yield return PlayAllRounds();
            Assert.AreEqual(GameScreen.Trial, _g.Screen);
            Assert.Greater(_g.FoundOrder.Count, 0, "inspecting the crime scene finds clues");

            _g.Vote(_g.Session.Case.CorrectVote);
            Assert.AreEqual(GameScreen.Verdict, _g.Screen);
            Assert.IsTrue(_g.LastVerdictCorrect);

            var music = new RecordingMusicDirector();
            _g.MusicDirector = music;
            _g.ContinueAfterVerdict();
            yield return Until(() => !_g.Busy && _g.Session != null && _g.Session.Phase == CasePhase.Incident);
            Assert.AreEqual(2, _g.Run.CaseNumber);
            Assert.AreEqual(GameScreen.Incident, _g.Screen);
            Assert.AreEqual("incident", music.Last.screen);
            Assert.AreEqual(0, music.Last.round);
            Assert.AreEqual(0, music.Last.clues_found);
            Assert.AreEqual(CaseSession.RoundsPerCase, music.Last.rounds_left);
            Assert.AreEqual(GameAudio.CrimeDiscovery, GameAudio.CurrentTrack);
        }

        [UnityTest]
        public IEnumerator Wrong_vote_is_game_over()
        {
            _g.GoToCharacterSelect();
            _g.ChooseDetective("pablo");
            yield return Until(() => !_g.Busy && _g.Session != null);
            _g.BeginInvestigation();
            yield return PlayAllRounds();

            string wrong = null;
            foreach (var id in _g.Run.Suspects) if (id != _g.Session.Case.CorrectVote) { wrong = id; break; }
            _g.Vote(wrong);
            Assert.IsFalse(_g.LastVerdictCorrect);
            Assert.AreEqual(RunPhase.GameOver, _g.Run.Phase);
            Assert.AreEqual(GameAudio.GameOver, GameAudio.CurrentTrack);
            _g.ContinueAfterVerdict();
            Assert.AreEqual(GameScreen.Title, _g.Screen);
            Assert.AreEqual(GameAudio.Exploration, GameAudio.CurrentTrack);
        }

        [UnityTest]
        public IEnumerator Over_the_word_limit_is_rejected_and_does_not_spend_the_action()
        {
            _g.GoToCharacterSelect();
            _g.ChooseDetective("borja");
            yield return Until(() => !_g.Busy && _g.Session != null);
            _g.BeginInvestigation();
            _g.RollDice(); // 6 -> 40 words, 8 action points
            int before = _g.Session.ActionsLeft;
            string tooLong = string.Join(" ", new string[50]).Replace(" ", "word ");
            Assert.IsNotNull(_g.Validate(tooLong, null, false, false));
            yield return Wait(_g.SubmitAction(tooLong, null, false, false));
            Assert.AreEqual(before, _g.Session.ActionsLeft);
        }

        [UnityTest]
        public IEnumerator Empty_answer_does_not_freeze_or_spend_the_action()
        {
            _g.GoToCharacterSelect();
            _g.ChooseDetective("borja");
            yield return Until(() => !_g.Busy && _g.Session != null);
            _g.BeginInvestigation();
            _g.GameMaster = new NullGameMaster();
            _g.RollDice();
            int before = _g.Session.ActionsLeft;
            yield return Wait(_g.SubmitAction("Inspect the room", null, false, false));
            Assert.IsFalse(_g.Busy);
            Assert.AreEqual(before, _g.Session.ActionsLeft);
        }

        [UnityTest]
        public IEnumerator Unanswered_action_leaves_no_line_in_the_log()
        {
            _g.GoToCharacterSelect();
            _g.ChooseDetective("borja");
            yield return Until(() => !_g.Busy && _g.Session != null);
            _g.BeginInvestigation();
            _g.GameMaster = new NullGameMaster();
            _g.RollDice();
            int lines = _g.Log.Count;
            var t = _g.SubmitAction("Inspect the room", null, false, false);
            yield return Wait(t);
            Assert.IsFalse(t.Result, "not consumed");
            Assert.AreEqual(lines, _g.Log.Count, "the unanswered line is taken back out of the log");
        }

        [UnityTest]
        public IEnumerator Asking_who_the_killer_is_costs_no_points()
        {
            _g.GoToCharacterSelect();
            _g.ChooseDetective("borja");
            yield return Until(() => !_g.Busy && _g.Session != null);
            _g.BeginInvestigation();
            _g.GameMaster = new FixedGameMaster();
            _g.RollDice();
            int before = _g.Session.ActionsLeft;
            yield return Wait(_g.SubmitAction("Who is the killer?", null, false, false));
            Assert.AreEqual(before, _g.Session.ActionsLeft);
            yield return Wait(_g.SubmitAction("Inspect the room", null, false, false));
            Assert.AreEqual(before - DiceRules.InspectCost, _g.Session.ActionsLeft);
        }

        [UnityTest]
        public IEnumerator Failed_case_generation_keeps_the_run_and_can_be_retried()
        {
            _g.GoToCharacterSelect();
            _g.ChooseDetective("borja");
            yield return Until(() => !_g.Busy && _g.Session != null);
            _g.BeginInvestigation();
            yield return PlayAllRounds();
            _g.Vote(_g.Session.Case.CorrectVote);
            var good = _g.CaseGenerator;
            _g.CaseGenerator = new FailingCaseGenerator();
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("offline"));
            _g.ContinueAfterVerdict();
            yield return Until(() => !_g.Busy && _g.CaseFailed);
            Assert.AreEqual(GameScreen.Incident, _g.Screen, "stays on the incident screen, not the title");
            Assert.IsNotNull(_g.Run);
            Assert.AreEqual(2, _g.Run.CaseNumber);

            _g.CaseGenerator = good;
            _g.RetryCase();
            yield return Until(() => !_g.Busy && _g.Session != null && _g.Session.Phase == CasePhase.Incident);
            Assert.IsFalse(_g.CaseFailed);
            Assert.AreEqual(2, _g.Session.Case.case_number);
        }

        private sealed class FixedGameMaster : IGameMaster
        {
            public Task<ActionResult> ResolveAction(ActionRequest request) =>
                Task.FromResult(new ActionResult { speaker = ActionResult.Narrator, reply = "Nobody can tell you that." });
        }

        private sealed class FailingCaseGenerator : ICaseGenerator
        {
            public Task<CaseFile> GenerateCase(GameContext context) => throw new InvalidOperationException("offline");
        }

        [UnityTest]
        public IEnumerator Leaving_mid_action_discards_the_late_answer()
        {
            _g.GoToCharacterSelect();
            _g.ChooseDetective("borja");
            yield return Until(() => !_g.Busy && _g.Session != null);
            _g.BeginInvestigation();
            _g.GameMaster = new MockGameMaster(1, latencyMs: 300);
            _g.RollDice();
            var pending = _g.SubmitAction("Inspect the room", null, false, false);
            _g.BackToTitle();
            yield return Wait(pending);
            Assert.AreEqual(GameScreen.Title, _g.Screen);
            Assert.IsNull(_g.Run);
            Assert.IsFalse(_g.Busy);
        }

        private sealed class NullGameMaster : IGameMaster
        {
            public Task<ActionResult> ResolveAction(ActionRequest request) => Task.FromResult<ActionResult>(null);
        }

        private IEnumerator PlayAllRounds()
        {
            int guard = 0;
            while (_g.Screen == GameScreen.Investigation && guard++ < 100)
            {
                if (_g.TrialPending) { _g.EnterTrial(); continue; } // the bell rang: press "go to the class trial"
                if (_g.CanRoll) { _g.RollDice(); continue; }
                // Alternate: inspect the room / talk to whoever is here.
                var here = _g.NpcsHere();
                string target = guard % 2 == 0 && here.Count > 0 ? here[0] : null;
                int before = _g.Session.ActionsLeft;
                yield return Wait(_g.SubmitAction(target == null ? "Inspect the room" : "Where were you, please?", target, false, false));
                // Not enough points for that action (e.g. 1 point left, nobody here to talk to): give up the rest.
                if (_g.Session.ActionsLeft == before && _g.CanEndRound) _g.EndRoundEarly();
            }
        }

        private static IEnumerator Wait(Task t)
        {
            yield return Until(() => t.IsCompleted);
            if (t.IsFaulted) throw t.Exception;
        }

        private static IEnumerator Until(Func<bool> condition, float timeout = 10f)
        {
            float end = Time.realtimeSinceStartup + timeout;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("Timed out");
                yield return null;
            }
        }
    }
}
