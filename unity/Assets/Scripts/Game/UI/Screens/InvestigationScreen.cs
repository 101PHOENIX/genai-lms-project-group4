using System.Collections.Generic;
using System.Linq;
using MysteryGame.Art;
using MysteryGame.Core;
using UnityEngine;
using UnityEngine.UI;
using T = MysteryGame.UI.UIKit.Theme;

namespace MysteryGame.UI
{
    /// <summary>
    /// The 2.5D investigation scene:
    ///   top bar - case / round / actions, MAP, INSPECT and CLUES drop-down menus, the animated Dice Roller
    ///   stage   - the room with the NPCs standing in it (large sprites whose expression and pose react to
    ///             the conversation, a speech bubble for the last reply) and a clickable minimap
    ///   bottom  - the menu, apart from the characters: dialogue log + action input with live word counter
    /// </summary>
    public sealed class InvestigationScreen : ScreenView
    {
        private const float BottomH = 300, TopH = 80;

        // top
        private Text _status;
        private Button _roll, _inspectBtn, _cluesBtn;
        private DropMenu _inspectMenu, _cluesMenu;
        private int _cluesSeen;
        // stage
        private RawImage _background;
        private Text _roomName;
        private RectTransform _people, _minimap;
        // bottom
        private RectTransform _log;
        private ScrollRect _logScroll;
        private RectTransform _actionPanel;
        private Text _targetLabel, _counter;
        private InputField _input;
        private Toggle _ownSkill, _askSkill;
        private Button _send, _toTrial;

        private string _target; // null = inspect the room
        private CaseSession _session;
        private readonly Dictionary<string, string> _shownMood = new Dictionary<string, string>();
        private string _minimapKey;

        protected override void Build()
        {
            BuildStage();
            BuildTopBar();
            BuildBottom();
        }

        // ------------------------------------------------------------------ build

        private void BuildTopBar()
        {
            var bar = UIKit.Panel(Root, T.Panel, "TopBar");
            UIKit.Place(bar.rectTransform, 0, 1, 1, 1, 0, -TopH, 0, 0);
            UIKit.Edge(bar.transform, T.Accent, top: false);
            _status = UIKit.Label(bar.transform, "", T.Body);
            UIKit.Place(_status.rectTransform, 0, 0, 1, 1, 20, 0, 900, 0);

            _roll = UIKit.Button(bar.transform, "Roll the dice", RollDice, T.Body, T.Accent);
            _roll.gameObject.AddComponent<UiTicker>().Tick = () =>
            {
                if (_endArmedAt < 0 || EndArmed) return;
                _endArmedAt = -100f;
                RefreshTopBar(G.Session);
            };
            UIKit.Place(_roll.GetComponent<RectTransform>(), 1, 0, 1, 1, -290, 10, 20, 10);
            _cluesBtn = UIKit.Button(bar.transform, "CLUES", () => { _cluesMenu.Toggle(); _cluesSeen = G.FoundOrder.Count; RefreshTopBar(G.Session); }, T.Body);
            UIKit.Place(_cluesBtn.GetComponent<RectTransform>(), 1, 0, 1, 1, -520, 10, 300, 10);
            _inspectBtn = UIKit.Button(bar.transform, "INSPECT  ▾", () => _inspectMenu.Toggle(), T.Body);
            UIKit.Place(_inspectBtn.GetComponent<RectTransform>(), 1, 0, 1, 1, -720, 10, 530, 10);
            var map = UIKit.Button(bar.transform, "MAP", () => SchoolMap.Modal(G, Canvas), T.Body);
            UIKit.Place(map.GetComponent<RectTransform>(), 1, 0, 1, 1, -860, 10, 730, 10);

            _inspectMenu = new DropMenu(Canvas, () => _inspectBtn.GetComponent<RectTransform>(), new Vector2(520, 560), FillInspect);
            _cluesMenu = new DropMenu(Canvas, () => _cluesBtn.GetComponent<RectTransform>(), new Vector2(600, 760), FillClues);
        }

        private void BuildStage()
        {
            var stage = UIKit.Rect("Stage", Root);
            UIKit.Place(stage, 0, 0, 1, 1, 0, BottomH, 0, TopH);
            _background = UIKit.Picture(stage, null, "Room");
            TextureFit.Add(_background, cover: true);
            UIKit.Stretch(_background.rectTransform);
            // darken the floor a little so the characters and tags read well
            var shade = UIKit.Panel(stage, new Color(0, 0, 0, 0.25f), "Shade");
            UIKit.Stretch(shade.rectTransform);
            shade.raycastTarget = false;

            _roomName = UIKit.Label(stage, "", T.Title, TextAnchor.UpperLeft, T.Text, FontStyle.Bold);
            UIKit.Place(_roomName.rectTransform, 0, 1, 1, 1, 24, -64, 480, 14);
            _roomName.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.9f);

            _people = UIKit.Rect("People", stage);
            UIKit.Place(_people, 0, 0, 1, 1, 30, 0, 30, 70);
            var row = UIKit.HStack(_people, 18);
            row.childAlignment = TextAnchor.LowerCenter;
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = true;
            row.childControlWidth = true;

            var frame = UIKit.Card(stage, new Color(0.05f, 0.07f, 0.12f, 0.85f), "Minimap", T.Accent2, cut: 16);
            UIKit.Place(frame.rectTransform, 1, 1, 1, 1, -446, -262, 16, 16);
            _minimap = UIKit.Rect("Plan", frame.transform);
            UIKit.Stretch(_minimap, 8);
        }

        private void BuildBottom()
        {
            var bottom = UIKit.Panel(Root, T.Panel, "Menu");
            UIKit.Place(bottom.rectTransform, 0, 0, 1, 0, 0, 0, 0, -BottomH);
            UIKit.Edge(bottom.transform, T.Accent2, top: true);

            _log = UIKit.ScrollList(bottom.transform, out _logScroll, 6, 10);
            UIKit.Place((RectTransform)_log.parent.parent, 0, 0, 0.56f, 1, 10, 10, 5, 10);

            _actionPanel = UIKit.Rect("Action", bottom.transform);
            UIKit.Place(_actionPanel, 0.56f, 0, 1, 1, 5, 10, 10, 10);

            _targetLabel = UIKit.Label(_actionPanel, "", T.Body, color: T.Accent2, style: FontStyle.Bold);
            UIKit.Place(_targetLabel.rectTransform, 0, 1, 0.68f, 1, 6, -40, 0, 4);
            _counter = UIKit.Label(_actionPanel, "", T.Small, TextAnchor.MiddleRight);
            UIKit.Place(_counter.rectTransform, 0.68f, 1, 1, 1, 0, -40, 6, 4);

            _input = UIKit.Input(_actionPanel, "Type your action... e.g. \"Where were you last night?\"");
            _input.lineType = InputField.LineType.MultiLineSubmit;
            _input.textComponent.horizontalOverflow = HorizontalWrapMode.Wrap;
            UIKit.Place(_input.GetComponent<RectTransform>(), 0, 0, 1, 1, 0, 92, 170, 48);
            _input.onValueChanged.AddListener(_ => UpdateCounter());
            _input.onSubmit.AddListener(_ => { if (_send.interactable) Submit(); });

            _send = UIKit.Button(_actionPanel, "Act", Submit, T.Title, T.Accent);
            UIKit.Place(_send.GetComponent<RectTransform>(), 1, 0, 1, 1, -158, 92, 0, 48);

            var toggles = UIKit.Rect("Toggles", _actionPanel);
            UIKit.Place(toggles, 0, 0, 1, 0, 0, 6, 0, -84);
            UIKit.VStack(toggles, 6);
            _ownSkill = UIKit.Toggle(toggles, "Use my Special Skill (needs 6, 3 AP)", _ => UpdateCounter());
            _askSkill = UIKit.Toggle(toggles, "Ask their Special Skill (needs 4+, trust > 0, 3 AP)", _ => UpdateCounter());

            _toTrial = UIKit.Button(bottom.transform, "The bell rang.  GO TO THE CLASS TRIAL  ▶", () => G.EnterTrial(), T.Title, T.Danger);
            UIKit.Place(_toTrial.GetComponent<RectTransform>(), 0.56f, 0, 1, 1, 5, 10, 10, 10);
            _toTrial.gameObject.AddComponent<UiTicker>().Tick = () =>
            {
                var img = _toTrial.targetGraphic;
                img.color = Color.Lerp(T.Danger, T.Accent, (Mathf.Sin(Time.unscaledTime * 3) + 1) / 2);
            };
        }

        // ------------------------------------------------------------------ refresh

        public override void Refresh()
        {
            var s = G.Session;
            if (s == null) return;
            if (_session != s)
            {
                _session = s;
                _target = _minimapKey = null;
                _cluesSeen = 0;
                _shownMood.Clear();
                _endArmedAt = _rolledAt = -100f;
                _input.SetTextWithoutNotify("");
                _ownSkill.SetIsOnWithoutNotify(false);
                _askSkill.SetIsOnWithoutNotify(false);
            }
            var here = G.NpcsHere();
            if (_target != null && !here.Contains(_target)) _target = null;

            RefreshTopBar(s);
            RefreshStage(s, here);
            RefreshLog();
            _inspectMenu.Rebuild();
            _cluesMenu.Rebuild();

            bool trial = G.TrialPending;
            _toTrial.gameObject.SetActive(trial);
            _actionPanel.gameObject.SetActive(!trial);
            if (trial) { _inspectMenu.Close(); }
            UpdateCounter();
        }

        private void RefreshTopBar(CaseSession s)
        {
            if (s == null) return;
            string roll = G.TrialPending ? "Investigation complete" :
                G.LastRoll?.Tier == ActionTier.LostTurn ? "Lost turn. Roll for the next round." :
                s.Current.HasValue ? GameController.Describe(s.Current.Value) : "Roll the dice to start the round";
            _inspectBtn.interactable = !G.TrialPending;
            _status.text = $"<b>CASE {G.Run.CaseNumber}/{GameRun.TotalCases}</b>   Round {Mathf.Max(1, s.Round)}/{CaseSession.RoundsPerCase}" +
                           $"   Action points: <b>{s.ActionsLeft}</b>   <color=#9AA0B8>|</color>   <size=18>{roll}</size>";
            bool canRoll = G.CanRoll && !DiceRoller.Rolling;
            bool canEnd = G.CanEndRound && !DiceRoller.Rolling;
            _roll.interactable = canRoll || canEnd;
            UIKit.SetButtonText(_roll, G.TrialPending ? "Trial time" : canRoll ? (s.Round == 0 ? "⚄  Roll the dice" : "⚄  Next round") :
                                       canEnd ? (EndArmed ? "Confirm end round" : "End round  ⏭") :
                                       G.LastRoll.HasValue ? $"Rolled {G.LastRoll.Value.Roll}" : "...");

            int found = G.FoundOrder.Count, fresh = found - _cluesSeen;
            UIKit.SetButtonText(_cluesBtn, fresh > 0 && !_cluesMenu.IsOpen ? $"CLUES ({found})  <color=#FFD166>+{fresh} NEW</color> ▾" : $"CLUES ({found})  ▾");
            _cluesBtn.targetGraphic.color = fresh > 0 && !_cluesMenu.IsOpen ? new Color(0.15f, 0.45f, 0.55f) : T.Button;
        }

        private void RefreshStage(CaseSession s, List<string> here)
        {
            bool dorm = G.Context.IsDorm(G.CurrentLocation);
            var bg = GameArt.Background(G.CurrentLocation, dorm);
            _background.texture = bg != null ? bg : GameArt.Solid(G.CurrentLocation);
            _roomName.text = G.Context.DisplayLocation(G.CurrentLocation) +
                             (G.CurrentLocation == s.Case.crime_location ? $"\n<size=22><color=#FF4D4D>CRIME SCENE  -  {G.Context.NameOf(s.Case.victim)}</color></size>" : "");

            // The minimap only changes when somebody moves.
            string key = G.CurrentLocation + "|" + string.Join(",", G.NpcLocations.Select(kv => kv.Key + kv.Value)) + "|" + s.Case.case_number;
            if (key != _minimapKey)
            {
                _minimapKey = key;
                UIKit.Clear(_minimap);
                SchoolMap.Build(_minimap, G, loc => G.MoveTo(loc), compact: true);
            }

            UIKit.Clear(_people);
            string lastSpeaker = G.Log.LastOrDefault(e => e.Speaker != ActionResult.Narrator && e.Speaker != GameController.Host).Speaker;
            float slotW = here.Count <= 3 ? 330 : Mathf.Max(170, 1500f / here.Count);
            foreach (var id in here) Character(s, id, slotW, id == lastSpeaker);
            if (here.Count == 0)
            {
                var empty = UIKit.Label(_people, "<i>Nobody is here right now. Inspect the room, or check the map to find people.</i>", T.Body, TextAnchor.MiddleCenter, T.TextDim);
                UIKit.Size(empty, -1, 900);
            }
        }

        private void Character(CaseSession s, string npc, float width, bool justSpoke)
        {
            bool selected = _target == npc;
            string mood = LastExpressionOf(npc);

            var slot = UIKit.Rect("NPC " + npc, _people);
            UIKit.Size(slot, -1, width);

            // floor glow under the selected character
            var glow = UIKit.Panel(slot, selected ? new Color(T.Accent.r, T.Accent.g, T.Accent.b, 0.55f) : new Color(0, 0, 0, 0.35f), "Floor");
            glow.sprite = Shapes.Circle;
            UIKit.Place(glow.rectTransform, 0.08f, 0, 0.92f, 0, 0, 30, 0, -10);

            var pic = Widgets.Portrait(slot, G.Context, npc, mood);
            UIKit.Place(pic.rectTransform, 0, 0, 1, 1, 0, 40, 0, justSpoke ? 110 : 30);
            pic.color = selected || justSpoke ? Color.white : new Color(0.82f, 0.82f, 0.88f);
            var click = pic.gameObject.AddComponent<Button>();
            click.transition = Selectable.Transition.None;
            click.onClick.AddListener(() => SetTarget(_target == npc ? null : npc));
            pic.raycastTarget = true;

            // React when the mood changes (or the first time we see a non-neutral face).
            _shownMood.TryGetValue(npc, out var before);
            if ((before ?? "neutral") != mood) pic.gameObject.AddComponent<MoodFx>().Mood = mood;
            _shownMood[npc] = mood;

            // name tag: name, trust, mood
            var tag = UIKit.Card(slot, selected ? T.Accent : new Color(0.07f, 0.09f, 0.15f, 0.9f), "Tag",
                                 selected ? Color.white : new Color(T.Accent2.r, T.Accent2.g, T.Accent2.b, 0.6f), cut: 10);
            UIKit.Place(tag.rectTransform, 0.04f, 0, 0.96f, 0, 0, 0, 0, -42);
            string moodChip = MoodChip(mood);
            var label = UIKit.Label(tag.transform, $"<b>{G.Context.NameOf(npc)}</b>  {TrustText(s.Trust.Get(npc))}{moodChip}", T.Small, TextAnchor.MiddleCenter);
            UIKit.Stretch(label.rectTransform, 2);

            // speech bubble with the last thing they said
            if (justSpoke)
            {
                var last = G.Log.LastOrDefault(e => e.Speaker == npc);
                if (!string.IsNullOrEmpty(last.Text))
                {
                    var bubble = UIKit.Panel(slot, new Color(0.97f, 0.97f, 1f, 0.96f), "Bubble");
                    bubble.sprite = Shapes.Rounded;
                    bubble.type = Image.Type.Sliced;
                    UIKit.Place(bubble.rectTransform, -0.15f, 1, 1.15f, 1, 0, -104, 0, -4);
                    string text = last.Text.Length > 150 ? last.Text.Substring(0, 147) + "..." : last.Text;
                    var t = UIKit.Label(bubble.transform, text, 16, TextAnchor.MiddleCenter, new Color(0.08f, 0.09f, 0.14f));
                    UIKit.Stretch(t.rectTransform, 10);
                    t.resizeTextForBestFit = true;
                    t.resizeTextMinSize = 12;
                    t.resizeTextMaxSize = 17;
                    t.verticalOverflow = VerticalWrapMode.Truncate;
                }
            }
        }

        private static string MoodChip(string mood)
        {
            switch (mood)
            {
                case "angry": return "  <color=#FF4D4D>ANGRY</color>";
                case "nervous": return "  <color=#FFD166>NERVOUS</color>";
                case "sad": return "  <color=#7FB2FF>SAD</color>";
                case "surprised": return "  <color=#2EE6FF>SURPRISED</color>";
                default: return "";
            }
        }

        private void RefreshLog()
        {
            UIKit.Clear(_log);
            foreach (var e in G.Log.Skip(Mathf.Max(0, G.Log.Count - 40)))
            {
                string who = G.SpeakerName(e.Speaker);
                string color = e.Speaker == GameController.Host ? "#FF2E88" : e.Speaker == G.Run.DetectiveId ? "#2EE6FF" : "#FFD166";
                string mood = !string.IsNullOrEmpty(e.Expression) && e.Expression != "neutral" && !string.IsNullOrEmpty(who) && e.Speaker != GameController.Host
                    ? $" <color=#9AA0B8>({e.Expression})</color>" : "";
                UIKit.Label(_log, string.IsNullOrEmpty(who) ? $"<i><color=#C8CCDA>{e.Text}</color></i>" : $"<color={color}><b>{who}</b></color>{mood}: {e.Text}", T.Small);
            }
            if (G.Busy) UIKit.Label(_log, "<i>...</i>", T.Small, color: T.TextDim);
            Canvas.ForceUpdateCanvases();
            _logScroll.verticalNormalizedPosition = 0;
        }

        // ------------------------------------------------------------------ drop-down menus

        private void FillInspect(RectTransform c, DropMenu menu)
        {
            var s = G.Session;
            if (s == null) return;
            Header(c, "IN " + G.Context.DisplayLocation(G.CurrentLocation).ToUpperInvariant());
            Item(c, (_target == null ? "● " : "") + "Inspect the room", () => { SetTarget(null); menu.Close(); _input.ActivateInputField(); }, _target == null);
            var ideas = new List<string> { "Search the room for anything out of place", "Check hidden spots: under the tables, the bins, the shelves" };
            if (G.CurrentLocation == s.Case.crime_location) ideas.Insert(0, $"Examine the crime scene and {G.Context.NameOf(s.Case.victim)}'s body closely");
            else ideas.Add($"Look for any trace of {G.Context.NameOf(s.Case.victim)} here");
            foreach (var idea in ideas)
            {
                string text = idea;
                Item(c, "   → " + text, () => { SetTarget(null); _input.text = text; menu.Close(); _input.ActivateInputField(); }, false, small: true);
            }

            var here = G.NpcsHere();
            Header(c, "TALK TO");
            if (here.Count == 0) UIKit.Label(c, "<i>Nobody here. Use the MAP to find people.</i>", T.Small, color: T.TextDim);
            foreach (var id in here)
            {
                string npc = id;
                Item(c, $"{(_target == npc ? "● " : "")}{G.Context.NameOf(npc)}   {TrustText(s.Trust.Get(npc))}{MoodChip(LastExpressionOf(npc))}",
                     () => { SetTarget(npc); menu.Close(); _input.ActivateInputField(); }, _target == npc);
            }
            Header(c, "MOVE");
            Item(c, "Open the school map", () => { menu.Close(); SchoolMap.Modal(G, Canvas); }, false);
        }

        private void FillClues(RectTransform c, DropMenu menu)
        {
            var s = G.Session;
            if (s == null) return;
            var autopsy = s.Case.AutopsyOrDefault();
            Header(c, "AUTOPSY");
            UIKit.Label(c, $"<b>Death:</b> {autopsy.time_of_death_window}\n{autopsy.cause_of_death}", T.Small);
            Item(c, "Read the full autopsy report", () => AutopsyView.Modal(G, Canvas, s.Case), false, small: true);

            Header(c, "CRIME SCENE");
            var sceneBtn = UIKit.Button(c, "", () => CrimeScenePhoto.Modal(G, Canvas, s.Case), T.Small, T.PanelLight);
            UIKit.Size(sceneBtn, 260);
            var scenePic = UIKit.Picture(sceneBtn.transform, null, "Crime scene");
            TextureFit.Add(scenePic, cover: true);
            UIKit.Place(scenePic.rectTransform, 0, 0, 1, 1, 4, 30, 4, 4);
            CrimeScenePhoto.ShowBest(scenePic, G, s.Case);
            var sceneLabel = sceneBtn.GetComponentInChildren<Text>();
            sceneLabel.text = $"{G.Context.NameOf(s.Case.victim)} in the {G.Context.DisplayLocation(s.Case.crime_location)}  (click to enlarge)";
            UIKit.Place(sceneLabel.rectTransform, 0, 0, 1, 0, 6, 2, 6, -28);
            sceneLabel.transform.SetAsLastSibling();

            var found = G.FoundOrder.Select(id => s.Case.Find(id)).Where(x => x != null).ToList();
            var evidence = found.Where(x => x.ShowsAsEvidence).ToList();
            Header(c, $"EVIDENCE ({evidence.Count})");
            if (evidence.Count == 0) UIKit.Label(c, "<i>No evidence yet. Inspect rooms and question people.</i>", T.Small, color: T.TextDim);
            else
            {
                var grid = UIKit.Rect("Cards", c);
                var g = grid.gameObject.AddComponent<GridLayoutGroup>();
                g.cellSize = new Vector2(132, 150);
                g.spacing = new Vector2(8, 8);
                g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                g.constraintCount = 4;
                foreach (var clue in evidence) Widgets.ClueCard(grid, G, Canvas, clue);
            }

            var notes = found.Where(x => !x.ShowsAsEvidence).ToList();
            Header(c, $"NOTES & TESTIMONIES ({notes.Count})");
            foreach (var n in notes) UIKit.Label(c, "• " + n.Description, T.Small);

            Header(c, "TRUST");
            UIKit.Label(c, string.Join("    ", G.Run.Suspects.Select(id => $"{G.Context.NameOf(id)} {TrustText(s.Trust.Get(id))}")), T.Small);
        }

        private static void Header(RectTransform c, string text)
        {
            var t = UIKit.Label(c, text, T.Small, color: T.Accent2, style: FontStyle.Bold);
            UIKit.Size(t, 30);
        }

        private static void Item(RectTransform c, string text, System.Action onClick, bool active, bool small = false)
        {
            var b = UIKit.Button(c, text, onClick, small ? 17 : T.Small, active ? T.Accent : T.Button);
            var label = b.GetComponentInChildren<Text>();
            label.alignment = TextAnchor.MiddleLeft;
            UIKit.Place(label.rectTransform, 0, 0, 1, 1, 12, 2, 8, 2);
            UIKit.Size(b, small ? 34 : 40);
        }

        // ------------------------------------------------------------------ input

        // Ending a round early wastes points: it needs a second, deliberate click (a double click on "Roll" must not do it).
        private const float EndConfirmMin = 0.4f, EndConfirmWindow = 4f, AfterRollGuard = 0.8f;
        private float _endArmedAt = -100f, _rolledAt = -100f;
        private bool EndArmed => Time.unscaledTime - _endArmedAt < EndConfirmWindow;

        private void RollDice()
        {
            if (DiceRoller.Rolling) return;
            if (G.CanEndRound) // same button: give up the points left
            {
                float now = Time.unscaledTime;
                if (now - _rolledAt < AfterRollGuard) return;
                if (!EndArmed) { _endArmedAt = now; Refresh(); return; }
                if (now - _endArmedAt < EndConfirmMin) return;
                _endArmedAt = -100f;
                G.EndRoundEarly();
                return;
            }
            if (!G.CanRoll) return;
            _endArmedAt = -100f;
            _roll.interactable = false;
            DiceRoller.Play(Canvas, () => G.RollDice(playSound: false), () =>
            {
                if (!G.LastRoll.HasValue) return "";
                var a = G.LastRoll.Value;
                if (a.Tier == ActionTier.LostTurn)
                    return "<color=#FF4D4D>YOU ROLLED A 1 - LOST TURN</color>\n<size=24>" +
                        (G.TrialPending ? "Time for the class trial." : "Roll again for the next round.") + "</size>";
                string head = a.Roll == 6 ? "<color=#FFD166>MASTER ROLL!</color>" : $"YOU ROLLED A {a.Roll}";
                return $"{head}\n<size=24>{GameController.Describe(a)}</size>";
            }, landed: () => { _rolledAt = Time.unscaledTime; Refresh(); });
        }

        private void SetTarget(string npc)
        {
            _target = npc;
            Refresh();
        }

        private void UpdateCounter()
        {
            var s = G.Session;
            if (s == null) return;
            bool enoughPoints = s.ActionsLeft >= DiceRules.SkillCost;
            _ownSkill.interactable = enoughPoints && s.Current?.CanUseOwnSkill == true &&
                G.Context.Character(G.Run.DetectiveId).HasSkill;
            _askSkill.interactable = enoughPoints && s.Current?.CanAskNpcSkill == true &&
                _target != null && s.Trust.WillUseSkill(_target);
            if (!_ownSkill.interactable) _ownSkill.SetIsOnWithoutNotify(false);
            if (!_askSkill.interactable) _askSkill.SetIsOnWithoutNotify(false);
            int cost = DiceRules.Cost(_target != null, _ownSkill.isOn, _askSkill.isOn);
            _targetLabel.text = (_target == null ? $"Inspecting: {G.Context.DisplayLocation(G.CurrentLocation)}" : $"Talking to: {G.Context.NameOf(_target)}") +
                                $"  <color=#9AA0B8><size=18>({cost} AP)</size></color>";

            if (!s.Current.HasValue || s.ActionsLeft == 0)
            {
                _counter.text = G.TrialPending ? "" : "Roll the dice first";
                _counter.color = T.TextDim;
                _send.interactable = false;
                return;
            }
            int words = WordLimiter.Count(_input.text);
            int limit = s.Current.Value.WordLimit;
            _counter.text = $"{words} / {limit} words";
            string why = G.Validate(_input.text, _target, _ownSkill.isOn, _askSkill.isOn);
            _counter.color = words > limit ? T.Danger : T.Text;
            _send.interactable = why == null && !G.Busy;
        }

        private async void Submit()
        {
            var session = G.Session;
            var target = _target;
            string text = _input.text;
            bool own = _ownSkill.isOn, ask = _askSkill.isOn;
            if (G.Validate(text, _target, own, ask) == null)
            {
                _input.text = "";
                _ownSkill.isOn = _askSkill.isOn = false;
            }
            bool done = await G.SubmitAction(text, _target, own, ask);
            // No answer from the Game Master: give the typed text back (unless the player already typed something new).
            if (!done && session != null && G.Session == session && _target == target &&
                _input != null && string.IsNullOrEmpty(_input.text))
            {
                _input.text = text;
                _ownSkill.isOn = own;
                _askSkill.isOn = ask && _target != null;
                UpdateCounter();
            }
        }

        // ------------------------------------------------------------------ helpers

        private string LastExpressionOf(string npc)
        {
            for (int i = G.Log.Count - 1; i >= 0; i--)
                if (G.Log[i].Speaker == npc) return string.IsNullOrEmpty(G.Log[i].Expression) ? "neutral" : G.Log[i].Expression;
            return "neutral";
        }

        public static string TrustText(int trust)
        {
            string color = trust > 0 ? "#5CE08A" : trust < 0 ? "#FF4D4D" : "#9AA0B8";
            return $"<color={color}>{trust:+0;-0;0}</color>";
        }
    }
}
