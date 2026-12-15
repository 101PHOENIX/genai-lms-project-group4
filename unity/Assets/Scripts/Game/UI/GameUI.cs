using System;
using System.Collections.Generic;
using MysteryGame.Art;
using MysteryGame.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using T = MysteryGame.UI.UIKit.Theme;

namespace MysteryGame.UI
{
    /// <summary>Creates the canvas and every screen, and shows the one matching GameController.Screen.</summary>
    public sealed class GameUI : IDisposable
    {
        private readonly GameController _g;
        private readonly Canvas _canvas;
        private readonly Dictionary<GameScreen, ScreenView> _screens = new Dictionary<GameScreen, ScreenView>();
        private readonly Toast _toast;
        private readonly IntroVideo _intro;
        private GameScreen _lastScreen = GameScreen.Title;
        private readonly ScreenWipe _wipe;

        public GameUI(GameController g)
        {
            _g = g;
            EnsureCamera();
            UIKit.EnsureEventSystem();
            _canvas = UIKit.CreateCanvas("GameUI");
            UnityEngine.Object.DontDestroyOnLoad(_canvas.gameObject);
            BuildBackground(_canvas.transform);

            Add(GameScreen.Title, new TitleScreen());
            Add(GameScreen.CharacterSelect, new CharacterSelectScreen());
            Add(GameScreen.Incident, new IncidentScreen());
            Add(GameScreen.Investigation, new InvestigationScreen());
            Add(GameScreen.Trial, new TrialScreen());
            Add(GameScreen.Verdict, new VerdictScreen());
            Add(GameScreen.Ending, new EndingScreen());

            _intro = new IntroVideo(_canvas.transform);
            _intro.Preload(); // open the video on the title screen, so "New Game" starts it at once
            _wipe = ScreenWipe.Create(_canvas.transform);
            _toast = Toast.Create(_canvas.transform);
            g.Changed += Refresh;
            g.Notice += _toast.Show;
            g.ClueFound += c => _toast.Show("New evidence: " + c.Title);
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        // The canvas survives scene loads; the camera and EventSystem belong to the scene, so re-create them if missing.
        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureCamera();
            UIKit.EnsureEventSystem();
        }

        private void Add(GameScreen s, ScreenView view)
        {
            var root = UIKit.Stretch(UIKit.Rect(s.ToString(), _canvas.transform));
            view.Init(_g, root, _canvas);
            root.gameObject.SetActive(false);
            _screens[s] = view;
        }

        private void Refresh()
        {
            bool changed = _g.Screen != _lastScreen;
            foreach (var kv in _screens)
            {
                bool show = kv.Key == _g.Screen;
                if (show) kv.Value.Refresh();
                kv.Value.Root.gameObject.SetActive(show);
                if (show && changed) ScreenEnter.Play(kv.Value.Root);
            }
            // Screen changed: close any open drop-down, then angled shutters (closed over the new screen) open with a neon edge.
            if (changed)
            {
                foreach (Transform child in _canvas.transform)
                    if (child.name == "DropBlocker") UnityEngine.Object.Destroy(child.gameObject);
                _wipe.Play(WipeColor(_g.Screen));
            }
            // Detective picked: play the intro while the AI finishes the story/case and prefetches the images.
            if (_lastScreen == GameScreen.CharacterSelect && _g.Screen == GameScreen.Incident) _intro.PlayOnce();
            if (_g.Screen != GameScreen.Incident && _intro.Playing) _intro.Stop();
            _lastScreen = _g.Screen;
            _wipe.transform.SetAsLastSibling();
            _toast.transform.SetAsLastSibling();
        }

        private static Color WipeColor(GameScreen s) =>
            s == GameScreen.Incident || s == GameScreen.Trial || s == GameScreen.Verdict ? T.Danger
            : s == GameScreen.Investigation ? T.Accent2 : T.Accent;

        /// <summary>Navy base, a faint diagonal hatch and a vignette, so empty space never looks flat.</summary>
        private static void BuildBackground(Transform canvas)
        {
            UIKit.Stretch(UIKit.Panel(canvas, T.Background, "Background").rectTransform);
            var hatch = UIKit.Picture(canvas, Shapes.Hatch, "Hatch");
            UIKit.Stretch(hatch.rectTransform);
            hatch.uvRect = new Rect(0, 0, 1920f / 22f, 1080f / 22f);
            hatch.color = new Color(T.Accent2.r, T.Accent2.g, T.Accent2.b, 0.035f);
            hatch.raycastTarget = false;
            var vig = UIKit.Picture(canvas, Shapes.Vignette, "Vignette");
            UIKit.Stretch(vig.rectTransform);
            vig.color = new Color(0, 0, 0, 0.85f);
            vig.raycastTarget = false;
        }

        public void Dispose()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (_g != null) _g.Changed -= Refresh;
            if (_canvas != null) UnityEngine.Object.Destroy(_canvas.gameObject);
        }

        private static void EnsureCamera()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                cam = new GameObject("Main Camera", typeof(Camera)).GetComponent<Camera>();
                cam.tag = "MainCamera";
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = T.Background;
            }
            // Without an AudioListener Unity plays no sound at all (music, effects, Animalese voices, intro video).
            if (UnityEngine.Object.FindAnyObjectByType<AudioListener>() == null) cam.gameObject.AddComponent<AudioListener>();
        }
    }

    /// <summary>One screen. Build() once, Refresh() every time the game state changes while visible.</summary>
    public abstract class ScreenView
    {
        protected GameController G { get; private set; }
        public RectTransform Root { get; private set; }
        protected Canvas Canvas { get; private set; }

        public void Init(GameController g, RectTransform root, Canvas canvas)
        {
            G = g; Root = root; Canvas = canvas;
            Build();
        }

        protected abstract void Build();
        public virtual void Refresh() { }
    }

    /// <summary>Reusable game widgets (portraits, clue cards, clue modal).</summary>
    public static class Widgets
    {
        /// <summary>Character sprite from Resources, or a coloured block with the name.</summary>
        public static RawImage Portrait(Transform parent, GameContext ctx, string id, string expression = "neutral")
        {
            var tex = GameArt.Character(id, expression);
            var img = UIKit.Picture(parent, tex != null ? tex : GameArt.Solid(id), "Portrait " + id);
            // Sized as a 3:4 sprite: art wider than that (Pablo's arms, the transparent margins)
            // spills sideways instead of making the character shorter.
            TextureFit.Add(img, cover: false).RefAspect = 0.75f;
            if (tex == null)
            {
                var label = UIKit.Label(img.transform, ctx.NameOf(id) + "\n<size=14>" + expression + "</size>", T.Body, TextAnchor.MiddleCenter);
                UIKit.Stretch(label.rectTransform, 4);
            }
            return img;
        }

        /// <summary>Square evidence card (splash art + title). Click opens the detail modal.</summary>
        public static Button ClueCard(Transform parent, GameController g, Canvas canvas, ClueView clue)
        {
            var b = UIKit.Button(parent, "", () => ClueModal(g, canvas, clue), T.Small, T.PanelLight);
            var pic = UIKit.Picture(b.transform, null, "Art");
            TextureFit.Add(pic, cover: true);
            UIKit.Place(pic.rectTransform, 0, 0.25f, 1, 1, 4, 0, 4, 4);
            g.Images.Request(clue.Id, (tex, live) => { if (pic != null) pic.texture = tex; });
            var title = b.GetComponentInChildren<Text>();
            title.text = clue.Title;
            title.fontSize = 14;
            UIKit.Place(title.rectTransform, 0, 0, 1, 0.25f, 4, 2, 4, 0);
            title.transform.SetAsLastSibling();
            return b;
        }

        public static void ClueModal(GameController g, Canvas canvas, ClueView clue)
        {
            var box = UIKit.Modal(canvas.transform, new Vector2(1000, 640));
            var pic = UIKit.Picture(box, null, "Art");
            TextureFit.Add(pic, cover: true);
            UIKit.Place(pic.rectTransform, 0, 0, 0.55f, 1, 20, 20, 10, 20);
            g.Images.Request(clue.Id, (tex, live) => { if (pic != null) pic.texture = tex; });

            var info = UIKit.Rect("Info", box);
            UIKit.Place(info, 0.55f, 0, 1, 1, 10, 80, 20, 20);
            UIKit.VStack(info, 12);
            UIKit.Label(info, clue.Title, T.Title, color: T.Accent, style: FontStyle.Bold);
            UIKit.Label(info, "Found in: " + g.Context.DisplayLocation(clue.Location), T.Small, color: T.TextDim);
            UIKit.Label(info, clue.Description, T.Body);

            var close = UIKit.Button(box, "Close", null);
            UIKit.Place(close.GetComponent<RectTransform>(), 0.55f, 0, 1, 0, 10, 20, 20, -70);
            close.onClick.AddListener(() => UnityEngine.Object.Destroy(box.parent.gameObject));
        }
    }

    /// <summary>Autopsy report text (rich text), shared by the incident, investigation and trial screens.</summary>
    public static class AutopsyView
    {
        public static string Body(GameController g, CaseFile c, bool includeHeader = false)
        {
            var a = c.AutopsyOrDefault();
            string found = a.found_by == "scene" || string.IsNullOrEmpty(a.found_by)
                ? $"Reported by the Host's announcement at {a.found_at}"
                : $"{g.Context.NameOf(a.found_by)}, at {a.found_at}";
            string text =
                $"<b>Victim:</b> {g.Context.NameOf(c.victim)}\n" +
                $"<b>Place:</b> {g.Context.DisplayLocation(c.crime_location)}\n" +
                $"<b>Estimated time of death:</b> <color=#FF2E88>{a.time_of_death_window}</color>\n" +
                $"<b>Cause of death:</b> {a.cause_of_death}\n" +
                $"<b>Body:</b> {a.body_condition}\n" +
                $"<b>Signs of struggle:</b> {a.signs_of_struggle}\n" +
                $"<b>Body found by:</b> {found}" +
                (string.IsNullOrEmpty(a.notes) ? "" : $"\n<b>Forensic notes:</b> {a.notes}");
            return includeHeader ? "<color=#2EE6FF><b>AUTOPSY REPORT</b></color>\n" + text : text;
        }

        public static void Modal(GameController g, Canvas canvas, CaseFile c)
        {
            var box = UIKit.Modal(canvas.transform, new Vector2(900, 620));
            var title = UIKit.Label(box, "AUTOPSY REPORT", T.Title, color: T.Accent, style: FontStyle.Bold);
            UIKit.Place(title.rectTransform, 0, 1, 1, 1, 30, -70, 30, 20);
            var body = UIKit.Label(box, Body(g, c), T.Body, TextAnchor.UpperLeft);
            body.resizeTextForBestFit = true;
            body.resizeTextMinSize = 14;
            body.resizeTextMaxSize = T.Body;
            body.verticalOverflow = VerticalWrapMode.Truncate;
            UIKit.Place(body.rectTransform, 0, 0, 1, 1, 30, 90, 30, 90);
            var close = UIKit.Button(box, "Close", null);
            UIKit.Place(close.GetComponent<RectTransform>(), 0.35f, 0, 0.65f, 0, 0, 20, 0, -70);
            close.onClick.AddListener(() => UnityEngine.Object.Destroy(box.parent.gameObject));
        }
    }

    /// <summary>Short message at the bottom of the screen that fades out.</summary>
    public sealed class Toast : MonoBehaviour
    {
        private Text _text;
        private CanvasGroup _group;
        private float _until;

        public static Toast Create(Transform canvas)
        {
            var bg = UIKit.Card(canvas, new Color(0.02f, 0.03f, 0.07f, 0.92f), "Toast", T.Accent2, cut: 16);
            UIKit.Place(bg.rectTransform, 0.3f, 0, 0.7f, 0, 0, 30, 0, -90);
            bg.raycastTarget = false;
            var t = bg.gameObject.AddComponent<Toast>();
            t._group = bg.gameObject.AddComponent<CanvasGroup>();
            t._group.blocksRaycasts = false;
            t._group.alpha = 0;
            t._text = UIKit.Label(bg.transform, "", T.Body, TextAnchor.MiddleCenter, T.Accent2);
            UIKit.Stretch(t._text.rectTransform, 8);
            return t;
        }

        public void Show(string message)
        {
            _text.text = message;
            _until = Time.unscaledTime + 3f;
            _group.alpha = 1;
        }

        private void Update()
        {
            if (_group.alpha <= 0) return;
            float left = _until - Time.unscaledTime;
            _group.alpha = Mathf.Clamp01(left / 0.5f);
        }
    }

    /// <summary>
    /// Keeps a RawImage's texture at its real aspect ratio, whatever the rect: cover = fill and crop the
    /// centre (rooms, crime scene, evidence); contain = whole image, bottom-centred (character sprites).
    /// Re-checks every frame because live images arrive later and rects change with the layout.
    /// </summary>
    [RequireComponent(typeof(RawImage))]
    public sealed class TextureFit : MonoBehaviour
    {
        public bool Cover = true;
        /// <summary>
        /// Portraits: size the art as if it had this width/height ratio and let a wider texture
        /// overflow the rect sideways (the rect is widened, centred). 0 = plain contain/cover.
        /// </summary>
        public float RefAspect;
        private float _extra; // pixels added on each side of the rect
        private RawImage _img;
        private Texture _lastTex;
        private Vector2 _lastSize;

        public static TextureFit Add(RawImage img, bool cover)
        {
            var f = img.gameObject.AddComponent<TextureFit>();
            f.Cover = cover;
            return f;
        }

        private void Awake() => _img = GetComponent<RawImage>();

        private void LateUpdate()
        {
            var tex = _img.texture;
            var rt = _img.rectTransform;
            var size = rt.rect.size;
            if (tex == _lastTex && size == _lastSize) return;
            if (RefAspect > 0 && !Cover && tex != null && tex.width > 4 && tex.height > 4)
            {
                float baseW = size.x - 2 * _extra;
                float h = Mathf.Min(size.y, baseW / RefAspect);
                float extra = Mathf.Max(0, (h * tex.width / tex.height - baseW) / 2);
                if (Mathf.Abs(extra - _extra) > 0.5f)
                {
                    rt.offsetMin -= new Vector2(extra - _extra, 0);
                    rt.offsetMax += new Vector2(extra - _extra, 0);
                    _extra = extra;
                    size = rt.rect.size;
                }
            }
            _lastTex = tex;
            _lastSize = size;
            _img.uvRect = Uv(tex, size, Cover);
        }

        public static Rect Uv(Texture tex, Vector2 size, bool cover)
        {
            // Flat-colour placeholders (2x2) and degenerate rects just stretch.
            if (tex == null || tex.width <= 4 || tex.height <= 4 || size.x <= 1 || size.y <= 1) return new Rect(0, 0, 1, 1);
            float texAspect = (float)tex.width / tex.height, rectAspect = size.x / size.y;
            if (cover)
            {
                if (texAspect > rectAspect) { float w = rectAspect / texAspect; return new Rect((1 - w) / 2, 0, w, 1); }
                float h = texAspect / rectAspect;
                return new Rect(0, (1 - h) / 2, 1, h);
            }
            // contain: show more than the texture (uv > 1) on the sides / top; Clamp keeps the transparent border.
            tex.wrapMode = TextureWrapMode.Clamp;
            if (texAspect < rectAspect) { float w = rectAspect / texAspect; return new Rect((1 - w) / 2, 0, w, 1); }
            return new Rect(0, 0, 1, texAspect / rectAspect);
        }
    }

    /// <summary>Pulses an Image's alpha (alarm flash during the discovery sequence).</summary>
    public sealed class Pulse : MonoBehaviour
    {
        public float Speed = 4f, Min = 0.05f, Max = 0.45f;
        private Graphic _g;

        private void Awake() => _g = GetComponent<Graphic>();

        private void Update()
        {
            var c = _g.color;
            c.a = Mathf.Lerp(Min, Max, (Mathf.Sin(Time.unscaledTime * Speed) + 1) / 2);
            _g.color = c;
        }
    }
}
