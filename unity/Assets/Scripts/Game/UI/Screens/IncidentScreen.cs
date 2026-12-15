using MysteryGame.Art;
using MysteryGame.Core;
using UnityEngine;
using UnityEngine.UI;
using T = MysteryGame.UI.UIKit.Theme;

namespace MysteryGame.UI
{
    /// <summary>
    /// Discovery sequence: alarm flash + "generating" while the case file (and crime-scene image) load,
    /// then the crime scene reveal with the Host's announcement and the autopsy report.
    /// Hides the LLM latency (brief §3).
    /// </summary>
    public sealed class IncidentScreen : ScreenView
    {
        private RectTransform _loading, _reveal;
        private Text _loadingText, _announce, _facts, _autopsy;
        private RawImage _scene, _host;
        private Button _begin;
        private RectTransform _failed;

        protected override void Build()
        {
            // --- loading / alarm
            _loading = UIKit.Stretch(UIKit.Rect("Loading", Root));
            var flash = UIKit.Panel(_loading, T.Danger, "Alarm");
            UIKit.Stretch(flash.rectTransform);
            flash.gameObject.AddComponent<Pulse>();
            _loadingText = UIKit.Label(_loading, "", T.Huge, TextAnchor.MiddleCenter, T.Text, FontStyle.Bold);
            UIKit.Place(_loadingText.rectTransform, 0, 0.35f, 1, 1);

            // progress bar: case file + crime scene picture
            var track = UIKit.Card(_loading, new Color(0, 0, 0, 0.7f), "LoadingBar", T.Text, cut: 12);
            UIKit.Place(track.rectTransform, 0.2f, 0.24f, 0.8f, 0.24f, 0, -18, 0, -18);
            var fill = UIKit.Shape(UIKit.Panel(track.transform, T.Accent2, "Fill"), 9);
            fill.rectTransform.anchorMin = Vector2.zero;
            fill.rectTransform.anchorMax = new Vector2(0, 1);
            fill.rectTransform.offsetMin = new Vector2(6, 6);
            fill.rectTransform.offsetMax = new Vector2(-6, -6);
            var stage = UIKit.Label(_loading, "", T.Body, TextAnchor.MiddleCenter, T.Text, FontStyle.Bold);
            UIKit.Place(stage.rectTransform, 0.2f, 0.24f, 0.8f, 0.24f, 0, -80, 0, 26);
            var bar = _loading.gameObject.AddComponent<LoadingBar>();
            bar.Init(G, fill.rectTransform, stage);

            // detective tips while the case loads
            var tipCard = UIKit.Card(_loading, new Color(0.03f, 0.04f, 0.09f, 0.88f), "Tips", T.Accent2, cut: 20);
            UIKit.Place(tipCard.rectTransform, 0.2f, 0.03f, 0.8f, 0.155f);
            var tipHead = UIKit.Label(tipCard.transform, "DETECTIVE TIP", T.Body, TextAnchor.UpperLeft, T.Accent2);
            UIKit.UseDisplay(tipHead, 1.3f);
            UIKit.Place(tipHead.rectTransform, 0, 1, 1, 1, 26, -46, 26, 12);
            var tipText = UIKit.Label(tipCard.transform, "", T.Body, TextAnchor.UpperLeft, T.Text);
            FitText(tipText, 16, T.Body);
            UIKit.Place(tipText.rectTransform, 0, 0, 1, 1, 26, 14, 26, 50);
            tipCard.gameObject.AddComponent<LoadingTips>().Init(tipText);

            // generation failed: retry the same case (the run is kept) or give up
            _failed = UIKit.Rect("Failed", _loading);
            UIKit.Place(_failed, 0.3f, 0.30f, 0.7f, 0.30f, 0, -60, 0, 0);
            UIKit.HStack(_failed, 24);
            var retry = UIKit.Button(_failed, "Retry", () => G.RetryCase(), T.Title, T.Accent);
            UIKit.Size(retry, 60, -1, 1);
            var quit = UIKit.Button(_failed, "Back to title", () => G.BackToTitle(), T.Body, T.Button);
            UIKit.Size(quit, 60, -1, 1);

            // --- reveal: crime scene (left, top)
            _reveal = UIKit.Stretch(UIKit.Rect("Reveal", Root));
            _scene = UIKit.Picture(_reveal, null, "Crime scene");
            TextureFit.Add(_scene, cover: true);
            UIKit.Place(_scene.rectTransform, 0.03f, 0.42f, 0.52f, 0.96f);

            // Host + announcement (left, under the picture)
            var hostRow = UIKit.Rect("HostRow", _reveal);
            UIKit.Place(hostRow, 0.03f, 0.16f, 0.52f, 0.40f);
            UIKit.HStack(hostRow, 16);
            _host = UIKit.Picture(hostRow, null, "Host");
            TextureFit.Add(_host, cover: false);
            UIKit.Size(_host, -1, 200);
            var hostText = UIKit.Rect("HostText", hostRow);
            UIKit.Size(hostText, -1, -1, 1);
            UIKit.VStack(hostText, 10).childAlignment = TextAnchor.MiddleLeft;
            _announce = UIKit.Label(hostText, "", T.Title, color: T.Accent, style: FontStyle.Bold);
            _facts = UIKit.Label(hostText, "", T.Body, color: T.TextDim);

            // Autopsy report (right)
            var report = UIKit.Card(_reveal, T.Panel, "Autopsy", T.Accent2, cut: 28);
            UIKit.Place(report.rectTransform, 0.55f, 0.16f, 0.97f, 0.96f);
            var header = UIKit.Label(report.transform, "AUTOPSY REPORT", T.Title, color: T.Accent2, style: FontStyle.Bold);
            UIKit.Place(header.rectTransform, 0, 1, 1, 1, 24, -64, 24, 16);
            _autopsy = UIKit.Label(report.transform, "", T.Body, TextAnchor.UpperLeft);
            _autopsy.lineSpacing = 1.1f;
            FitText(_autopsy, 14, T.Body);
            FitText(_announce, 16, T.Title);
            FitText(_facts, 13, T.Body);
            UIKit.Place(_autopsy.rectTransform, 0, 0, 1, 1, 24, 20, 24, 80);

            _begin = UIKit.Button(_reveal, "Begin investigation", () => G.BeginInvestigation(), T.Title, T.Accent);
            UIKit.Place(_begin.GetComponent<RectTransform>(), 0.35f, 0.03f, 0.65f, 0.03f, 0, 0, 0, -90);

        }

        public override void Refresh()
        {
            var s = G.Session;
            bool ready = !G.Busy && s != null && s.Phase == CasePhase.Incident;
            _loading.gameObject.SetActive(!ready);
            _reveal.gameObject.SetActive(ready);
            if (!ready)
            {
                _failed.gameObject.SetActive(G.CaseFailed && !G.Busy);
                _loadingText.text = G.CaseFailed && !G.Busy
                    ? $"CASE {G.Run?.CaseNumber}\n<size=32>The Game Master lost the case file. Your progress is safe.</size>"
                    : $"CASE {G.Run?.CaseNumber}\n<size=32>Ding-dong... something has happened.</size>";
                return;
            }

            var c = s.Case;
            // The generated crime scene (waited for during loading); the composite photo only if it failed or is late.
            CrimeScenePhoto.ShowBest(_scene, G, c);
            var hostTex = GameArt.Host();
            _host.texture = hostTex != null ? hostTex : GameArt.Solid("host");
            var arc = G.Run.Arc;
            bool first = c.case_number == 1 && arc != null && !string.IsNullOrEmpty(arc.opening);
            _announce.text = first ? arc.opening + "\n\n" + c.host_announcement : c.host_announcement;
            _facts.text = (first && !string.IsNullOrEmpty(arc.premise) ? $"<i>{arc.premise}</i>\n" : "") +
                          $"Case {c.case_number} of {GameRun.TotalCases}. You have {CaseSession.RoundsPerCase} rounds before the trial.\n" +
                          "The autopsy stays in your CLUES panel.";
            _autopsy.text = AutopsyView.Body(G, c);
        }

        /// <summary>Shrink-to-fit inside the label's rect (never overflow onto the next block).</summary>
        private static void FitText(Text t, int min, int max)
        {
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = min;
            t.resizeTextMaxSize = max;
            t.verticalOverflow = VerticalWrapMode.Truncate;
        }
    }

    /// <summary>
    /// Rotating advice on the loading screen: how to spend action points, read the autopsy, question people and vote,
    /// so players investigate properly. A new tip every few seconds (cross-fade); starts at a random one.
    /// </summary>
    public sealed class LoadingTips : MonoBehaviour
    {
        private const float Every = 6f, Fade = 0.35f;
        private static readonly string[] Tips =
        {
            "Roll the dice first. A 1 costs you the round. Higher rolls give you more action points and longer actions.",
            $"Talking to someone costs {DiceRules.TalkCost} AP, inspecting a room {DiceRules.InspectCost} AP, a special skill {DiceRules.SkillCost} AP. Plan the round before you spend.",
            "Compare every alibi with the time of death in the autopsy report. Whoever lies about the hour is hiding something.",
            "Inspect the crime scene early: the strongest evidence is usually where the body was found.",
            "Ask short, concrete questions: where were they, at what time, with whom, and what did they see?",
            "Trust matters. Students who trust you say more, and only they will lend you their special skill.",
            "Check the map: it shows how many people are in each room. Nobody changes rooms during the case.",
            "An initial on a note points to someone, but evidence can be planted. Confirm it against the alibis.",
            "When two students tell different stories about the same moment, one of them is lying. Ask both again.",
            "Your own special skill needs a 6. Save it for the room or the person where it matters most.",
            "Everything you find stays in the CLUES panel. Review it before the bell rings.",
            "In the class trial, read every statement before you vote. A wrong vote ends the game.",
        };

        private Text _text;
        private int _index;
        private float _shownAt;

        public void Init(Text text)
        {
            _text = text;
            _index = Random.Range(0, Tips.Length);
            Show();
        }

        private void OnEnable()
        {
            if (_text == null) return;
            _index = (_index + 1) % Tips.Length;   // a different tip every time the loading screen comes back
            Show();
        }

        private void Show()
        {
            _text.text = Tips[_index];
            _shownAt = Time.unscaledTime;
        }

        private void Update()
        {
            if (_text == null) return;
            float t = Time.unscaledTime - _shownAt;
            if (t >= Every)
            {
                _index = (_index + 1) % Tips.Length;
                Show();
                t = 0;
            }
            float a = Mathf.Min(Mathf.Clamp01(t / Fade), Mathf.Clamp01((Every - t) / Fade));
            var c = _text.color;
            c.a = a;
            _text.color = c;
        }
    }

    /// <summary>Fills the incident loading bar every frame from GameController.LoadingProgress.</summary>
    public sealed class LoadingBar : MonoBehaviour
    {
        private GameController _g;
        private RectTransform _fill;
        private Text _label;
        private float _shown;

        public void Init(GameController g, RectTransform fill, Text label) { _g = g; _fill = fill; _label = label; }

        private void OnEnable() => _shown = 0f;

        private void Update()
        {
            if (_g == null || _fill == null) return;
            // never go backwards (a new stage starts where the last one ended), glide instead of jumping
            float target = Mathf.Clamp01(_g.LoadingProgress);
            _shown = Mathf.Max(_shown, Mathf.MoveTowards(_shown, target, Time.unscaledDeltaTime * 0.8f));
            _fill.anchorMax = new Vector2(_shown, 1);
            _label.text = $"{_g.LoadingStage}   {Mathf.RoundToInt(_shown * 100)}%";
        }
    }
}
