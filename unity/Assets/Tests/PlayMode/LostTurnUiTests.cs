using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using MysteryGame.Core;
using MysteryGame.Art;
using MysteryGame.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace MysteryGame.Tests
{
    /// <summary>Bug: after a lost turn (a 1) and a new roll, the player could not act. Drives the real screen.</summary>
    public class LostTurnUiTests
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
            _g.Images = new PlaceholderImageSource();
            _g.BackToTitle();
        }

        [UnityTest]
        public IEnumerator After_a_lost_turn_the_next_roll_lets_you_act([Values(4, 6, 2)] int second)
        {
            _g.DiceFactory = () => new ScriptedDice(1, second, 3, 3, 3, 3, 3);
            _g.GoToCharacterSelect();
            _g.ChooseDetective("borja");
            yield return Until(() => !_g.Busy && _g.Session != null);
            _g.BeginInvestigation();
            yield return null;
            var ui = Field<GameUI>(_g, "_ui");
            var screens = Field<System.Collections.IDictionary>(ui, "_screens");
            var screen = (InvestigationScreen)screens[GameScreen.Investigation];
            Field<IntroVideo>(ui, "_intro").Stop(); // the intro (New Game) cannot play in batch mode: skip it like a player
            Assert.IsNotNull(screen);
            var roll = Field<Button>(screen, "_roll");
            var send = Field<Button>(screen, "_send");
            var input = Field<InputField>(screen, "_input");

            yield return ClickRoll(roll);                       // 1: lost turn
            Assert.AreEqual(0, _g.Session.ActionsLeft);
            Assert.IsTrue(roll.interactable, "after the lost turn the Next round button works");

            yield return ClickRoll(roll);                       // the next round
            Assert.Greater(_g.Session.ActionsLeft, 0, "the new round has points");
            Assert.AreEqual(2, _g.Session.Round);

            input.text = "Inspect the room";
            yield return null;
            Assert.IsTrue(input.interactable && input.gameObject.activeInHierarchy, "text box usable");
            Assert.IsTrue(send.interactable, "Act is enabled: " + _g.Validate(input.text, null, false, false));
            Assert.AreSame(input.gameObject, TopHit(input.transform as RectTransform), "a click on the text box reaches it");
            Assert.AreSame(send.gameObject, TopHit(send.transform as RectTransform), "a click on Act reaches it");

            int before = _g.Session.ActionsLeft;
            send.onClick.Invoke();
            yield return Until(() => !_g.Busy);
            Assert.Less(_g.Session.ActionsLeft, before, "the action was spent");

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
