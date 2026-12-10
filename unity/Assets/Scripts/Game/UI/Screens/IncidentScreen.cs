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

        protected override void Build()
        {
            // --- loading / alarm
            _loading = UIKit.Stretch(UIKit.Rect("Loading", Root));
            var flash = UIKit.Panel(_loading, T.Danger, "Alarm");
            UIKit.Stretch(flash.rectTransform);
            flash.gameObject.AddComponent<Pulse>();
            _loadingText = UIKit.Label(_loading, "", T.Huge, TextAnchor.MiddleCenter, T.Text, FontStyle.Bold);
            UIKit.Stretch(_loadingText.rectTransform);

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
            var report = UIKit.Panel(_reveal, T.Panel, "Autopsy");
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
                _loadingText.text = $"CASE {G.Run?.CaseNumber}\n<size=32>Ding-dong... something has happened.</size>";
                return;
            }

            var c = s.Case;
            // Show the static composite as fallback while/if the live-generated crime scene is unavailable.
            CrimeScenePhoto.Show(_scene, G.Context, c);
            G.Images.Request(ImageKeys.CrimeScene, (tex, live) =>
            {
                if (!live || tex == null || _scene == null) return;
                var body = _scene.transform.Find("Body");
                if (body != null) Object.Destroy(body.gameObject);
                _scene.color = Color.white;
                _scene.texture = tex;
            });
            var hostTex = GameArt.Host();
            _host.texture = hostTex != null ? hostTex : GameArt.Solid("host");
            var arc = G.Run.Arc;
            bool first = c.case_number == 1 && arc != null && !string.IsNullOrEmpty(arc.opening);
            _announce.text = first ? arc.opening + "\n\n" + c.host_announcement : c.host_announcement;
            _facts.text = (first && !string.IsNullOrEmpty(arc.premise) ? $"<i>{arc.premise}</i>\n" : "") +
                          $"Case {c.case_number} of {GameRun.TotalCases}. You have {CaseSession.RoundsPerCase} rounds before the trial.\n" +
                          "The autopsy stays in your Evidence panel.";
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
}
