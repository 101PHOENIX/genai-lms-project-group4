using System.Linq;
using MysteryGame.Core;
using UnityEngine;
using UnityEngine.UI;
using T = MysteryGame.UI.UIKit.Theme;

namespace MysteryGame.UI
{
    /// <summary>
    /// Cover: the locked school at night (Resources/UI/title.jpg, data/visuals/menu.jpg) with a slow push-in,
    /// the title on a dark band on the left, and the AI agents in a corner.
    /// </summary>
    public sealed class TitleScreen : ScreenView
    {
        private Text _school, _gm;
        private RawImage _cover;

        protected override void Build()
        {
            _cover = UIKit.Picture(Root, Resources.Load<Texture2D>("UI/title"), "Cover");
            UIKit.Stretch(_cover.rectTransform);
            TextureFit.Add(_cover, cover: true);
            if (_cover.texture == null) _cover.color = T.Background;
            float t0 = Time.unscaledTime;
            _cover.gameObject.AddComponent<UiTicker>().Tick = () =>
            {
                // slow 40 s push-in, then back (Ken Burns)
                float u = (Mathf.Sin((Time.unscaledTime - t0) * Mathf.PI / 40f - Mathf.PI / 2) + 1) / 2;
                _cover.rectTransform.localScale = Vector3.one * (1f + 0.07f * u);
            };

            // left-to-right darkening so the text reads over the art
            var band = UIKit.Panel(Root, new Color(0.03f, 0.04f, 0.09f, 0.82f), "Band");
            UIKit.Place(band.rectTransform, 0, 0, 0.42f, 1);
            var fade = UIKit.Panel(Root, new Color(0.03f, 0.04f, 0.09f, 0.45f), "Fade");
            UIKit.Place(fade.rectTransform, 0.42f, 0, 0.52f, 1);

            var col = UIKit.Rect("Column", Root);
            UIKit.Place(col, 0.04f, 0.12f, 0.38f, 0.88f);
            var stack = UIKit.VStack(col, 22);
            stack.childAlignment = TextAnchor.MiddleLeft;

            var kicker = UIKit.Label(col, "THE DOORS ARE LOCKED. SOMEONE IS WATCHING.", T.Small, TextAnchor.MiddleLeft, T.Accent2, FontStyle.Bold);
            UIKit.Size(kicker, 30);
            _school = UIKit.Label(col, "", 84, TextAnchor.MiddleLeft, T.Text, FontStyle.Bold);
            var glow = _school.gameObject.AddComponent<Outline>();
            glow.effectColor = new Color(T.Accent.r, T.Accent.g, T.Accent.b, 0.8f);
            glow.effectDistance = new Vector2(3, -3);
            var sub = UIKit.Label(col, "A locked-school murder mystery.\nThree cases. One trial each. Every playthrough is written live by AI.",
                                  T.Body, TextAnchor.MiddleLeft, new Color(0.85f, 0.87f, 0.93f));
            UIKit.Size(sub, 70);
            UIKit.Size(UIKit.Rect("Gap", col), 20);
            var play = UIKit.Button(col, "NEW GAME", () => G.GoToCharacterSelect(), T.Title, T.Accent);
            UIKit.Size(play, 84, 460);
            play.gameObject.AddComponent<UiTicker>().Tick = () =>
                play.targetGraphic.color = Color.Lerp(T.Accent, new Color(1f, 0.45f, 0.65f), (Mathf.Sin(Time.unscaledTime * 2.2f) + 1) / 2);
            UIKit.Size(UIKit.Button(col, "Quit", Application.Quit, T.Body), 56, 460);

            _gm = UIKit.Label(Root, "", 15, TextAnchor.LowerRight, new Color(0.8f, 0.82f, 0.9f, 0.85f));
            UIKit.Place(_gm.rectTransform, 1, 0, 1, 0, -620, 20, 24, -230);
            _gm.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.9f);
        }

        public override void Refresh()
        {
            _school.text = (G.Context.school_name ?? "").ToUpperInvariant();
            _gm.text = "<b>AI agents</b>\n" + G.GameMasterLabel;
        }
    }

    public sealed class CharacterSelectScreen : ScreenView
    {
        private RectTransform _grid;

        protected override void Build()
        {
            var title = UIKit.Label(Root, "Choose your Detective", T.Title, TextAnchor.MiddleCenter, T.Accent, FontStyle.Bold);
            UIKit.Place(title.rectTransform, 0, 1, 1, 1, 0, -110, 0, 30);
            var hint = UIKit.Label(Root, "The Detective can never be the victim or the killer. The other 9 become AI-controlled NPCs.",
                                   T.Body, TextAnchor.MiddleCenter, T.TextDim);
            UIKit.Place(hint.rectTransform, 0, 1, 1, 1, 0, -160, 0, 110);

            _grid = UIKit.Rect("Grid", Root);
            UIKit.Place(_grid, 0.08f, 0.15f, 0.92f, 0.82f);
            var grid = _grid.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(280, 360);
            grid.spacing = new Vector2(20, 20);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            grid.childAlignment = TextAnchor.MiddleCenter;

            var back = UIKit.Button(Root, "Back", () => G.BackToTitle());
            UIKit.Place(back.GetComponent<RectTransform>(), 0, 0, 0, 0, 30, 30, -230, -100);
        }

        public override void Refresh()
        {
            UIKit.Clear(_grid);
            foreach (var ch in G.Context.characters)
            {
                string id = ch.id;
                var card = UIKit.Button(_grid, "", () => G.ChooseDetective(id), T.Body, T.Panel);
                var pic = Widgets.Portrait(card.transform, G.Context, id);
                UIKit.Place(pic.rectTransform, 0, 0.3f, 1, 1, 8, 0, 8, 8);
                var label = card.GetComponentInChildren<Text>();
                label.text = $"<b>{ch.name}</b>\n<color=#2EE6FF>{(ch.HasSkill ? ch.skill : "Skill: TBD")}</color>";
                UIKit.Place(label.rectTransform, 0, 0, 1, 0.3f, 6, 6, 6, 0);
                label.transform.SetAsLastSibling();
            }
        }
    }

    public sealed class EndingScreen : ScreenView
    {
        private Text _title, _body;

        protected override void Build()
        {
            var col = UIKit.Rect("Column", Root);
            UIKit.Place(col, 0.15f, 0.08f, 0.85f, 0.92f);
            UIKit.VStack(col, 20).childAlignment = TextAnchor.MiddleCenter;
            UIKit.Label(col, "ALL CASES SOLVED", T.Huge, TextAnchor.MiddleCenter, T.Ok, FontStyle.Bold);
            _title = UIKit.Label(col, "", T.Title, TextAnchor.MiddleCenter, T.Accent, FontStyle.Bold);
            _body = UIKit.Label(col, "", T.Body, TextAnchor.MiddleCenter);
            UIKit.Size(UIKit.Button(col, "Back to title", () => G.BackToTitle(), T.Title), 70);
        }

        public override void Refresh()
        {
            var run = G.Run;
            string survivors = string.Join(", ", run.Alive.Select(G.Context.NameOf));
            _title.text = run.Arc?.title ?? "";
            // The plot agent writes the final revelation from the arc and the cases actually solved.
            string ending = G.EndingText ?? "<i>The speakers crackle. The Host is about to reveal the truth...</i>";
            _body.text = $"{ending}\n\n<color=#9AA0B4>Survivors: {survivors}</color>";
        }
    }
}
