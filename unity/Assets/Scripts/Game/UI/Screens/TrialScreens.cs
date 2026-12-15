using System.Collections.Generic;
using System.Linq;
using MysteryGame.Core;
using UnityEngine;
using UnityEngine.UI;
using T = MysteryGame.UI.UIKit.Theme;

namespace MysteryGame.UI
{
    /// <summary>
    /// Trial & Voting: suspects' statements (debate placeholder), the Detective's evidence,
    /// and the vote, including the "It was suicide" option.
    /// </summary>
    public sealed class TrialScreen : ScreenView
    {
        /// <summary>Seconds to read the debate before the vote opens (counted from when the statements arrive).</summary>
        public static float ReadSeconds = 45f;

        private Text _title, _countdown;
        private RectTransform _statements, _evidence, _votes;
        private Button _ready;
        private readonly List<Button> _voteButtons = new List<Button>();
        private string _trialKey;
        private float _readFrom = -1;
        private bool _unlocked;

        protected override void Build()
        {
            _title = UIKit.Label(Root, "", T.Title, TextAnchor.MiddleCenter, T.Accent, FontStyle.Bold);
            UIKit.Place(_title.rectTransform, 0, 1, 1, 1, 0, -90, 0, 20);

            _statements = Column("STATEMENTS", 0.02f, 0.47f);
            _evidence = Column("YOUR EVIDENCE", 0.48f, 0.71f);
            _votes = Column("VOTE: WHO IS RESPONSIBLE?", 0.72f, 0.98f);

            Root.gameObject.AddComponent<UiTicker>().Tick = TickReading;
        }

        // The vote stays closed while the player reads the debate; "I'm ready" opens it early.
        private void TickReading()
        {
            if (_countdown == null || _unlocked) return;
            if (_readFrom < 0) { _countdown.text = "The students are still arguing... read their statements."; return; }
            float left = ReadSeconds - (Time.unscaledTime - _readFrom);
            if (left <= 0) { Unlock(); return; }
            _countdown.text = $"Read the statements and your evidence.\nThe vote opens in <b>{Mathf.CeilToInt(left)} s</b>";
        }

        private void Unlock()
        {
            _unlocked = true;
            foreach (var b in _voteButtons) if (b != null) b.interactable = true;
            if (_countdown != null) _countdown.text = "<color=#5CE08A><b>The vote is open.</b></color> A wrong vote ends the game.";
            if (_ready != null) _ready.gameObject.SetActive(false);
        }

        private RectTransform Column(string header, float xMin, float xMax)
        {
            var panel = UIKit.Card(Root, T.Panel, header, new Color(T.Accent2.r, T.Accent2.g, T.Accent2.b, 0.6f), cut: 24);
            UIKit.Place(panel.rectTransform, xMin, 0.03f, xMax, 1, 0, 0, 0, 100);
            var title = UIKit.Label(panel.transform, header, T.Body, color: T.Accent2, style: FontStyle.Bold);
            UIKit.Place(title.rectTransform, 0, 1, 1, 1, 14, -44, 14, 8);
            var list = UIKit.ScrollList(panel.transform, out _, 8, 10);
            UIKit.Place((RectTransform)list.parent.parent, 0, 0, 1, 1, 8, 8, 8, 50);
            return list;
        }

        public override void Refresh()
        {
            var s = G.Session;
            if (s == null) return;
            var c = s.Case;
            _title.text = $"CLASS TRIAL - Case {G.Run.CaseNumber}: who attacked {G.Context.NameOf(c.victim)}?";

            // A new trial: start the reading time again.
            string key = G.Run.GetHashCode() + "|" + G.Run.CaseNumber;
            if (key != _trialKey) { _trialKey = key; _readFrom = -1; _unlocked = false; }
            if (_readFrom < 0 && G.TrialStatements != null) _readFrom = Time.unscaledTime;

            // Debate written by the host agent (one statement per suspect, culprits never confess).
            // While it loads, each suspect's alibi is shown.
            UIKit.Clear(_statements);
            var debate = G.TrialStatements;
            if (debate == null)
                UIKit.Label(_statements, "<i>The students start arguing...</i>", T.Small, color: T.TextDim);
            foreach (var id in G.Run.Suspects)
            {
                var said = debate?.FirstOrDefault(x => x.speaker == id);
                string text = said?.statement ?? c.npc_secrets.FirstOrDefault(x => x.character == id)?.alibi ?? "...";
                string expr = said?.expression ?? "neutral";
                string mood = expr != "neutral" ? $" <color=#9AA0B4>({expr})</color>" : "";
                var row = UIKit.Rect("Statement " + id, _statements);
                UIKit.Size(row, 118);
                var face = Widgets.Portrait(row, G.Context, id, expr);
                UIKit.Place(face.rectTransform, 0, 0, 0, 1, 0, 0, -104, 0);
                var line = UIKit.Label(row, $"<color=#FFD166><b>{G.Context.NameOf(id)}</b></color>{mood}: \"{text}\"", T.Small);
                UIKit.Place(line.rectTransform, 0, 0, 1, 1, 112, 0, 4, 0);
                line.resizeTextForBestFit = true;
                line.resizeTextMinSize = 13;
                line.resizeTextMaxSize = T.Small;
                line.verticalOverflow = VerticalWrapMode.Truncate;
            }

            UIKit.Clear(_evidence);
            UIKit.Label(_evidence, AutopsyView.Body(G, c, includeHeader: true), T.Small);
            if (G.FoundOrder.Count == 0) UIKit.Label(_evidence, "You found no evidence.", T.Small, color: T.TextDim);
            foreach (var id in G.FoundOrder)
            {
                var clue = c.Find(id);
                if (clue == null) continue;
                var b = UIKit.Button(_evidence, (clue.ShowsAsEvidence ? "[EVIDENCE] " : "[NOTE] ") + clue.Title,
                                     () => Widgets.ClueModal(G, Canvas, clue), T.Small, T.PanelLight);
                b.GetComponentInChildren<Text>().alignment = TextAnchor.MiddleLeft;
                UIKit.Size(b, 44);
            }

            UIKit.Clear(_votes);
            _voteButtons.Clear();
            _countdown = UIKit.Label(_votes, "", T.Small, TextAnchor.MiddleCenter, T.Text);
            UIKit.Size(_countdown, 64);
            _ready = UIKit.Button(_votes, "I'm ready to vote", Unlock, T.Small, T.Accent2);
            _ready.GetComponentInChildren<Text>().color = new Color(0.05f, 0.07f, 0.12f);
            UIKit.Size(_ready, 44);
            foreach (var id in G.Run.Suspects)
            {
                string accused = id;
                var b = UIKit.Button(_votes, G.Context.NameOf(id), () => Confirm(accused));
                UIKit.Size(b, 50);
                _voteButtons.Add(b);
            }
            var suicide = UIKit.Button(_votes, $"Nobody: {G.Context.NameOf(c.victim)} took their own life", () => Confirm(CaseFile.SuicideVote), T.Small, T.Danger);
            UIKit.Size(suicide, 50);
            _voteButtons.Add(suicide);
            if (_unlocked) Unlock();
            else
            {
                foreach (var b in _voteButtons) b.interactable = false;
                TickReading();
            }
        }

        private void Confirm(string accused)
        {
            string who = accused == CaseFile.SuicideVote ? "that it was suicide" : G.Context.NameOf(accused);
            // Pointing at someone in front of the group: the accused defends themselves (event reaction).
            var said = accused == CaseFile.SuicideVote ? null : G.AccusedReaction(accused);
            var box = UIKit.Modal(Canvas.transform, new Vector2(760, said != null ? 400 : 260));
            if (said != null)
            {
                var face = Widgets.Portrait(box, G.Context, said.Character, said.Emotion);
                UIKit.Place(face.rectTransform, 0, 1, 0, 1, 20, -150, -140, 20);
                var line = UIKit.Label(box, $"<color=#FFD166><b>{G.Context.NameOf(said.Character)}</b></color>: \"{said.Line}\"", T.Small);
                UIKit.Place(line.rectTransform, 0, 1, 1, 1, 150, -150, 20, 20);
            }
            var q = UIKit.Label(box, $"Vote for {who}?\nA wrong vote ends the game.", T.Body, TextAnchor.MiddleCenter);
            UIKit.Place(q.rectTransform, 0, 0.4f, 1, said != null ? 0.6f : 1, 20, 0, 20, said != null ? 0 : 20);
            var yes = UIKit.Button(box, "Vote", () => { Object.Destroy(box.parent.gameObject); G.Vote(accused); }, T.Body, T.Accent);
            UIKit.Place(yes.GetComponent<RectTransform>(), 0.52f, 0, 0.95f, 0.35f, 0, 20, 0, 0);
            var no = UIKit.Button(box, "Cancel", () => Object.Destroy(box.parent.gameObject));
            UIKit.Place(no.GetComponent<RectTransform>(), 0.05f, 0, 0.48f, 0.35f, 0, 20, 0, 0);
        }
    }

    public sealed class VerdictScreen : ScreenView
    {
        private Text _headline, _host, _body;
        private RectTransform _reactions;
        private Button _next;

        protected override void Build()
        {
            var col = UIKit.Rect("Column", Root);
            UIKit.Place(col, 0.15f, 0.1f, 0.85f, 0.9f);
            UIKit.VStack(col, 24).childAlignment = TextAnchor.MiddleCenter;
            _headline = UIKit.Label(col, "", T.Huge, TextAnchor.MiddleCenter, style: FontStyle.Bold);
            _host = UIKit.Label(col, "", T.Body, TextAnchor.MiddleCenter, T.Accent);
            // What the characters say about the vote: portrait + line, side by side.
            _reactions = UIKit.Rect("Reactions", col);
            UIKit.HStack(_reactions, 16).childAlignment = TextAnchor.MiddleCenter;
            _body = UIKit.Label(col, "", T.Body, TextAnchor.MiddleCenter);
            _next = UIKit.Button(col, "", () => G.ContinueAfterVerdict(), T.Title, T.Accent);
            UIKit.Size(_next, 80);
        }

        public override void Refresh()
        {
            var c = G.LastJudgedCase;
            if (c == null) return;
            bool ok = G.LastVerdictCorrect == true;
            _headline.text = ok ? "CORRECT!" : "WRONG VOTE...";
            _headline.color = ok ? T.Ok : T.Danger;
            _host.text = string.IsNullOrEmpty(G.VerdictHostLine) ? "" : $"<b>HOST:</b> \"{G.VerdictHostLine}\"";

            UIKit.Clear(_reactions);
            UIKit.Size(_reactions, G.VerdictReactions.Count > 0 ? 130 : 0);
            foreach (var r in G.VerdictReactions)
            {
                var card = UIKit.Rect("Reaction " + r.Speaker, _reactions);
                UIKit.Size(card, 130, 420);
                var face = Widgets.Portrait(card, G.Context, r.Speaker, r.Expression);
                UIKit.Place(face.rectTransform, 0, 0, 0, 1, 0, 0, -110, 0);
                var line = UIKit.Label(card, $"<color=#FFD166><b>{G.Context.NameOf(r.Speaker)}</b></color>: \"{r.Text}\"", T.Small);
                UIKit.Place(line.rectTransform, 0, 0, 1, 1, 118, 0, 4, 0);
                line.resizeTextForBestFit = true;
                line.resizeTextMinSize = 12;
                line.resizeTextMaxSize = T.Small;
                line.verticalOverflow = VerticalWrapMode.Truncate;
            }

            string culprit = c.IsSuicide ? $"Nobody. {G.Context.NameOf(c.victim)} took their own life." : $"The killer was {G.Context.NameOf(c.killer)}.";
            string accomplice = string.IsNullOrEmpty(c.accomplice) ? "" : $"\n{G.Context.NameOf(c.accomplice)} was the accomplice (and walks free).";
            _body.text = $"{culprit}{accomplice}\n\n<i>{c.CanonicalTruthSummary(G.Context)}</i>\n\nMotive: {c.motive}\nWeapon: {c.weapon}";

            string next = G.Run.Phase == RunPhase.InCase ? $"Next case ({G.Run.CaseNumber}/{GameRun.TotalCases})"
                        : G.Run.Phase == RunPhase.Victory ? "Final revelation" : "Game over - back to title";
            UIKit.SetButtonText(_next, next);
        }
    }
}
