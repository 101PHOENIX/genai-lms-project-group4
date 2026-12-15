using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using MysteryGame.Core;
using MysteryGame.Core.Agents;
using MysteryGame.Art;
using MysteryGame.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace MysteryGame.Tests
{
    /// <summary>Rolling a 1 skips just that round. The next playable roll must re-enable the controls.</summary>
    public class LowRollUiTests
    {
        private GameController _g;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            yield return null;
            _g = GameController.Instance;
            if (_g == null) _g = new GameObject("Game").AddComponent<GameController>();
            var mock = new MockGameMaster(42);
            _g.CaseGenerator = mock;
            _g.GameMaster = mock;
            _g.Story = new OfflineStoryTeller(42);
            _g.HostVoice = new OfflineHost(42);
            _g.MusicDirector = new RuleMusicDirector();
            _g.ReactionWriter = new OfflineReactions();
            _g.Images = new PlaceholderImageSource();
            _g.BackToTitle();
        }

        [UnityTest]
        public IEnumerator Rolling_one_loses_the_round_then_the_player_can_inspect()
        {
            _g.DiceFactory = () => new ScriptedDice(1, 3, 3, 3, 3, 3, 3);
            _g.GoToCharacterSelect();
            _g.ChooseDetective("borja");
            yield return Until(() => !_g.Busy && _g.Session != null);
            _g.BeginInvestigation();
            yield return null;
            var ui = Field<GameUI>(_g, "_ui");
            var screens = Field<System.Collections.IDictionary>(ui, "_screens");
            var screen = (InvestigationScreen)screens[GameScreen.Investigation];
            Assert.IsFalse(Field<IntroVideo>(ui, "_intro").Playing);
            Assert.IsNotNull(screen);
            var roll = Field<Button>(screen, "_roll");
            var send = Field<Button>(screen, "_send");
            var input = Field<InputField>(screen, "_input");

            yield return ClickRoll(roll);
            Assert.AreEqual(0, _g.Session.ActionsLeft);
            Assert.AreEqual(1, _g.Session.Round);
            Assert.IsTrue(roll.interactable);
            input.text = "Inspect the room";
            Assert.IsFalse(send.interactable);
            StringAssert.Contains("Lost turn", Field<Text>(screen, "_status").text);

            yield return ClickRoll(roll);
            Assert.AreEqual(4, _g.Session.ActionsLeft);
            Assert.AreEqual(2, _g.Session.Round);

            yield return null;
            Assert.IsTrue(input.interactable && input.gameObject.activeInHierarchy, "text box usable");
            Assert.IsTrue(send.interactable, "Act is enabled: " + _g.Validate(input.text, null, false, false));
            Assert.AreSame(input.gameObject, TopHit(input.transform as RectTransform), "a click on the text box reaches it");
            Assert.AreSame(send.gameObject, TopHit(send.transform as RectTransform), "a click on Act reaches it");

            int before = _g.Session.ActionsLeft;
            send.onClick.Invoke();
            yield return Until(() => !_g.Busy);
            Assert.Less(_g.Session.ActionsLeft, before, "the action was spent");
            Assert.IsNotEmpty(_g.FoundOrder, "inspection of the crime scene reveals case-file clues");

            // and talking to someone who is here
            var here = _g.NpcsHere();
            if (here.Count > 0 && _g.Session.ActionsLeft > 0)
            {
                typeof(InvestigationScreen).GetMethod("SetTarget", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(screen, new object[] { here[0] });
                input.text = "Where were you?";
                yield return null;
                Assert.IsTrue(send.interactable, "Act enabled for the dialogue: " + _g.Validate(input.text, here[0], false, false));
            }
        }

        [UnityTest]
        public IEnumerator Ending_a_master_round_clears_the_skill_and_a_new_case_clears_the_draft()
        {
            _g.DiceFactory = () => new ScriptedDice(6, 2, 1);
            _g.GoToCharacterSelect();
            _g.ChooseDetective("borja");
            yield return Until(() => !_g.Busy && _g.Session != null);
            _g.BeginInvestigation();
            var ui = Field<GameUI>(_g, "_ui");
            var screens = Field<IDictionary>(ui, "_screens");
            var screen = (InvestigationScreen)screens[GameScreen.Investigation];
            var input = Field<InputField>(screen, "_input");
            var own = Field<Toggle>(screen, "_ownSkill");
            _g.RollDice();
            Assert.IsTrue(own.interactable);
            input.text = "Inspect the room";
            own.isOn = true;
            _g.EndRoundEarly();
            _g.RollDice();
            Assert.IsFalse(own.isOn || own.interactable);
            Assert.IsTrue(Field<Button>(screen, "_send").interactable);
            _g.EndRoundEarly();
            for (int i = 2; i < CaseSession.RoundsPerCase; i++)
                Assert.AreEqual(1, _g.RollDice());
            Assert.IsTrue(_g.TrialPending);
            Assert.IsFalse(_g.CanRoll);
            Assert.IsTrue(Field<Button>(screen, "_toTrial").gameObject.activeInHierarchy);
            StringAssert.DoesNotContain("Roll the dice", Field<Text>(screen, "_status").text);
            _g.EnterTrial();
            _g.Vote(_g.Session.Case.CorrectVote);
            _g.ContinueAfterVerdict();
            yield return Until(() => !_g.Busy && _g.Session?.Phase == CasePhase.Incident);
            _g.BeginInvestigation();
            Assert.IsEmpty(input.text);
        }

        private IEnumerator ClickRoll(Button roll)
        {
            Assert.IsTrue(roll.interactable, "roll button enabled");
            Assert.AreSame(roll.gameObject, TopHit(roll.transform as RectTransform), "a click on Roll reaches it");
            roll.onClick.Invoke();
            yield return Until(() => DiceRoller.Rolling);
            yield return Until(() => GameObject.Find("DiceRoll") == null, 8f);
            yield return null;
        }

        private static GameObject TopHit(RectTransform rt)
        {
            var canvas = rt.GetComponentInParent<Canvas>().rootCanvas;
            Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 p = RectTransformUtility.WorldToScreenPoint(cam, rt.TransformPoint(rt.rect.center));
            var es = EventSystem.current ?? new GameObject("ES").AddComponent<EventSystem>();
            var hits = new List<RaycastResult>();
            es.RaycastAll(new PointerEventData(es) { position = p }, hits);
            if (hits.Count == 0) return null;
            var go = hits[0].gameObject;
            // the hit is the graphic; report the selectable it belongs to
            var sel = go.GetComponentInParent<Selectable>();
            return sel != null ? sel.gameObject : go;
        }

        private static T Field<T>(object o, string name) =>
            (T)o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);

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
