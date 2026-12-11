using System;
using System.Collections;
using MysteryGame.Audio;
using MysteryGame.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using T = MysteryGame.UI.UIKit.Theme;

namespace MysteryGame.UI
{
    /// <summary>
    /// Generated sprites (no art files needed): a soft circle, a rounded square, and the cut-corner "chamfer" card
    /// (fill + neon frame) every panel and button of the UI uses, plus a diagonal hatch for backgrounds.
    /// </summary>
    public static class Shapes
    {
        private static Sprite _circle, _rounded, _chamfer, _chamferFrame;
        private static Texture2D _hatch;

        /// <summary>Corner cut of the chamfer sprites, in texture pixels (= UI pixels at multiplier 1).</summary>
        public const float ChamferCut = 24f;
        private const int ChamferSize = 96, ChamferBorder = 34;

        public static Sprite Chamfer => _chamfer != null ? _chamfer : (_chamfer = MakeChamfer(false));
        public static Sprite ChamferFrame => _chamferFrame != null ? _chamferFrame : (_chamferFrame = MakeChamfer(true));

        private static Texture2D _vignette;

        /// <summary>Radial vignette: transparent centre, opaque (white, tint it) corners.</summary>
        public static Texture2D Vignette
        {
            get
            {
                if (_vignette != null) return _vignette;
                const int n = 128;
                _vignette = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2 - 1, dy = (y + 0.5f) / n * 2 - 1;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / Mathf.Sqrt(2f);
                    _vignette.SetPixel(x, y, new Color(1, 1, 1, Mathf.SmoothStep(0, 1, (d - 0.35f) / 0.65f)));
                }
                _vignette.Apply();
                return _vignette;
            }
        }

        /// <summary>Tileable diagonal hatch (white lines on transparent), for RawImage backgrounds with a uvRect.</summary>
        public static Texture2D Hatch
        {
            get
            {
                if (_hatch != null) return _hatch;
                const int n = 32;
                _hatch = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Abs(Mathf.Repeat(x + y, n) - n / 2f);   // distance to the diagonal line
                    _hatch.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(1.5f - d)));
                }
                _hatch.Apply();
                return _hatch;
            }
        }

        // Square with the top-left and bottom-right corners cut at 45 degrees. Signed distance to the convex
        // polygon (positive inside) gives anti-aliased edges; the frame is the band within a few pixels of the edge,
        // thicker along the two cut edges for the "tech" look.
        private static Sprite MakeChamfer(bool frame)
        {
            int n = ChamferSize;
            float c = ChamferCut, S = n;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            float k = 1f / Mathf.Sqrt(2f);
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float left = px, right = S - px, bottom = py, top = S - py;
                float cutTL = (S - c - (py - px)) * k;      // line through (0,S-c)-(c,S): py - px = S - c
                float cutBR = (px - py - (S - c)) * -k;     // line through (S-c,0)-(S,c): px - py = S - c
                float d = Mathf.Min(Mathf.Min(left, right), Mathf.Min(bottom, top));
                float dc = Mathf.Min(cutTL, cutBR);
                float dist = Mathf.Min(d, dc);
                float a = Mathf.Clamp01(dist);
                if (frame)
                {
                    float w = dc <= d + 0.01f ? 4f : 2f;   // thicker on the cut edges
                    a *= Mathf.Clamp01(w + 1f - dist);
                }
                tex.SetPixel(x, y, new Color(1, 1, 1, a));
            }
            tex.Apply();
            var b = ChamferBorder;
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
        }

        public static Sprite Circle => _circle != null ? _circle : (_circle = Make(64, 32f, 32f));
        public static Sprite Rounded => _rounded != null ? _rounded : (_rounded = Make(96, 22f, 48f, border: 26));

        // Signed-distance rounded box: radius r, half size h (h == r gives a circle).
        private static Sprite Make(int size, float r, float h, int border = 0)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            float c = (size - 1) / 2f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float qx = Mathf.Abs(x - c) - (h - r), qy = Mathf.Abs(y - c) - (h - r);
                float d = new Vector2(Mathf.Max(qx, 0), Mathf.Max(qy, 0)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0) - r;
                tex.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(0.5f - d)));
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect,
                                 new Vector4(border, border, border, border));
        }
    }

    /// <summary>
    /// The dice roll, animated: the die tumbles across the screen flashing random faces, lands on the real
    /// result with a punch, shows what the roll gives this round, then fades. Click to skip the wait.
    /// </summary>
    public sealed class DiceRoller : MonoBehaviour
    {
        // Pip positions (-1..1) for faces 1-6.
        private static readonly Vector2[][] Pips =
        {
            new[] { Vector2.zero },
            new[] { new Vector2(-1, 1), new Vector2(1, -1) },
            new[] { new Vector2(-1, 1), Vector2.zero, new Vector2(1, -1) },
            new[] { new Vector2(-1, 1), new Vector2(1, 1), new Vector2(-1, -1), new Vector2(1, -1) },
            new[] { new Vector2(-1, 1), new Vector2(1, 1), Vector2.zero, new Vector2(-1, -1), new Vector2(1, -1) },
            new[] { new Vector2(-1, 1), new Vector2(1, 1), new Vector2(-1, 0), new Vector2(1, 0), new Vector2(-1, -1), new Vector2(1, -1) },
        };

        public static bool Rolling { get; private set; }

        private RectTransform _die, _pipRoot;
        private Image _face;
        private Text _caption;
        private CanvasGroup _group;
        private bool _skip;
        private Action _landed;

        private void Landed()
        {
            Rolling = false;
            var a = _landed;
            _landed = null;
            try { a?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); }
        }

        /// <summary>Plays the animation, calls <paramref name="roll"/> at the landing, and shows the face it returns.</summary>
        /// <paramref name="landed"/> runs once the die has landed and <see cref="Rolling"/> is false again: the screen
        /// refreshes its buttons there (the state changed while Rolling was still true, which kept them disabled).
        public static void Play(Canvas canvas, Func<int?> roll, Func<string> caption, Action landed = null)
        {
            if (Rolling) return;
            var dim = UIKit.Panel(canvas.transform, new Color(0, 0, 0, 0.35f), "DiceRoll");
            UIKit.Stretch(dim.rectTransform);
            var fx = dim.gameObject.AddComponent<DiceRoller>();
            fx.BuildUi(dim);
            fx._landed = landed;
            fx.StartCoroutine(fx.Run(roll, caption));
        }

        private void BuildUi(Image dim)
        {
            _group = gameObject.AddComponent<CanvasGroup>();
            var btn = gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => _skip = true);

            var shadow = UIKit.Panel(dim.transform, new Color(0, 0, 0, 0.45f), "Shadow");
            shadow.sprite = Shapes.Circle;
            shadow.rectTransform.sizeDelta = new Vector2(210, 50);
            shadow.rectTransform.anchoredPosition = new Vector2(0, -150);

            _face = UIKit.Panel(dim.transform, Color.white, "Die");
            _face.sprite = Shapes.Rounded;
            _face.type = Image.Type.Sliced;
            _die = _face.rectTransform;
            _die.sizeDelta = new Vector2(220, 220);
            var edge = _face.gameObject.AddComponent<Outline>();
            edge.effectColor = T.Accent;
            edge.effectDistance = new Vector2(5, -5);
            _pipRoot = UIKit.Rect("Pips", _die);
            UIKit.Stretch(_pipRoot);

            _caption = UIKit.Label(dim.transform, "", T.Title, TextAnchor.MiddleCenter, T.Text, FontStyle.Bold);
            _caption.rectTransform.sizeDelta = new Vector2(1400, 140);
            _caption.rectTransform.anchoredPosition = new Vector2(0, -260);
            var o = _caption.gameObject.AddComponent<Outline>();
            o.effectColor = new Color(0, 0, 0, 0.9f);
            o.effectDistance = new Vector2(2, -2);
        }

        private void ShowFace(int n)
        {
            UIKit.Clear(_pipRoot);
            foreach (var p in Pips[Mathf.Clamp(n, 1, 6) - 1])
            {
                var pip = UIKit.Panel(_pipRoot, n == 1 ? T.Accent : new Color(0.1f, 0.12f, 0.2f), "Pip");
                pip.sprite = Shapes.Circle;
                pip.rectTransform.sizeDelta = n == 1 ? new Vector2(56, 56) : new Vector2(40, 40);
                pip.rectTransform.anchoredPosition = p * 58f;
            }
        }

        private IEnumerator Run(Func<int?> roll, Func<string> caption)
        {
            Rolling = true;
            GameAudio.Play(Sfx.Dice);
            var rng = new System.Random();
            const float tumble = 1.1f;
            Vector2 from = new Vector2(-700, -380), to = Vector2.zero;
            float t = 0, nextFace = 0;
            while (t < tumble && !_skip)
            {
                float u = t / tumble;
                float ease = 1 - Mathf.Pow(1 - u, 3);
                // A throw: across the screen, with three shrinking bounces.
                float bounce = Mathf.Abs(Mathf.Sin(u * Mathf.PI * 3)) * 260f * (1 - u);
                _die.anchoredPosition = Vector2.LerpUnclamped(from, to, ease) + new Vector2(0, bounce);
                _die.localRotation = Quaternion.Euler(0, 0, (1 - ease) * 900f);
                _die.localScale = Vector3.one * (0.7f + 0.3f * ease);
                if (t >= nextFace) { ShowFace(rng.Next(1, 7)); nextFace = t + Mathf.Lerp(0.05f, 0.16f, u); }
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            _skip = false;

            int? result = null;
            try { result = roll(); }
            catch (Exception e) { Debug.LogException(e); }
            if (!result.HasValue) { Landed(); Destroy(gameObject); yield break; }

            ShowFace(result.Value);
            _die.anchoredPosition = to;
            _die.localRotation = Quaternion.identity;
            _face.color = result.Value == 1 ? new Color(1f, 0.75f, 0.8f) : result.Value == 6 ? new Color(1f, 0.95f, 0.7f) : Color.white;
            _caption.text = caption?.Invoke() ?? "";
            Landed();

            // Landing punch.
            for (float p = 0; p < 0.25f; p += Time.unscaledDeltaTime)
            {
                _die.localScale = Vector3.one * (1 + 0.35f * Mathf.Sin(p / 0.25f * Mathf.PI));
                yield return null;
            }
            _die.localScale = Vector3.one;

            for (float hold = 0; hold < 1.6f && !_skip; hold += Time.unscaledDeltaTime) yield return null;
            for (float f = 0; f < 0.3f; f += Time.unscaledDeltaTime)
            {
                _group.alpha = 1 - f / 0.3f;
                yield return null;
            }
            Destroy(gameObject);
        }

        private void OnDestroy() => Landed();
    }

    /// <summary>A quick reaction on a character sprite when their mood changes: hop, shake (angry/nervous) or sag (sad).</summary>
    public sealed class MoodFx : MonoBehaviour
    {
        public string Mood = "neutral";
        private float _t;
        private RectTransform _rt;
        private Vector2 _home;

        private void Start()
        {
            _rt = (RectTransform)transform;
            _home = _rt.anchoredPosition;
        }

        private void Update()
        {
            _t += Time.unscaledDeltaTime;
            float u = _t / 0.6f;
            if (u >= 1) { _rt.anchoredPosition = _home; _rt.localScale = Vector3.one; enabled = false; return; }
            float fade = 1 - u;
            switch (Mood)
            {
                case "angry":
                    _rt.anchoredPosition = _home + new Vector2(Mathf.Sin(_t * 70) * 14 * fade, 0);
                    _rt.localScale = Vector3.one * (1 + 0.06f * fade);
                    break;
                case "nervous":
                case "surprised":
                    _rt.anchoredPosition = _home + new Vector2(Mathf.Sin(_t * 45) * 6 * fade, Mathf.Abs(Mathf.Sin(u * Mathf.PI)) * 30);
                    break;
                case "sad":
                    _rt.anchoredPosition = _home - new Vector2(0, Mathf.Sin(u * Mathf.PI) * 18);
                    break;
                default:
                    _rt.anchoredPosition = _home + new Vector2(0, Mathf.Sin(u * Mathf.PI) * 22);
                    break;
            }
        }
    }

    /// <summary>Buttons: grow a little and light the frame on hover, squash on press, ease back.</summary>
    public sealed class ButtonFx : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        private float _target = 1f, _scale = 1f;
        private bool _over;
        private Image _frame;
        private Color _frameColor;
        private Selectable _sel;

        private void Awake()
        {
            _sel = GetComponent<Selectable>();
            var f = transform.Find("Frame");
            if (f != null && f.TryGetComponent(out _frame)) _frameColor = _frame.color;
        }

        private bool Live => _sel == null || _sel.IsInteractable();
        public void OnPointerEnter(PointerEventData e) { _over = true; if (Live) _target = 1.04f; Light(true); }
        public void OnPointerExit(PointerEventData e) { _over = false; _target = 1f; Light(false); }
        public void OnPointerDown(PointerEventData e) { if (Live) _target = 0.96f; }
        public void OnPointerUp(PointerEventData e) => _target = _over && Live ? 1.04f : 1f;

        private void Light(bool on)
        {
            if (_frame == null) return;
            _frame.color = on && Live ? new Color(1f, 1f, 1f, 1f) : _frameColor;
        }

        private void OnDisable() { _scale = _target = 1f; transform.localScale = Vector3.one; Light(false); }

        private void Update()
        {
            if (Mathf.Abs(_scale - _target) < 0.001f) return;
            _scale = Mathf.Lerp(_scale, _target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 18f));
            transform.localScale = Vector3.one * _scale;
        }
    }

    /// <summary>
    /// Screen transition: five angled shutters cover the screen the instant the screen changes, then slide away one
    /// after another, each with a glowing neon leading edge. Never blocks clicks.
    /// </summary>
    public sealed class ScreenWipe : MonoBehaviour
    {
        private const float Duration = 0.55f, Stagger = 0.05f, Travel = 3200f;
        private readonly RectTransform[] _bars = new RectTransform[5];
        private readonly Image[] _edges = new Image[5], _glows = new Image[5];
        private CanvasGroup _group;
        private float _t = 99f;

        public static ScreenWipe Create(Transform canvas)
        {
            var root = UIKit.Stretch(UIKit.Rect("ScreenWipe", canvas));
            var w = root.gameObject.AddComponent<ScreenWipe>();
            w._group = root.gameObject.AddComponent<CanvasGroup>();
            w._group.blocksRaycasts = false;
            w._group.interactable = false;
            // a tilted holder, oversized so the tilted shutters still cover the corners
            var holder = UIKit.Rect("Tilt", root);
            holder.anchorMin = holder.anchorMax = new Vector2(0.5f, 0.5f);
            holder.sizeDelta = new Vector2(2600, 1700);
            holder.localRotation = Quaternion.Euler(0, 0, -14f);
            float h = 1700f / w._bars.Length;
            for (int i = 0; i < w._bars.Length; i++)
            {
                var bar = UIKit.Panel(holder, i % 2 == 0 ? new Color(0.03f, 0.04f, 0.08f, 1f) : new Color(0.07f, 0.08f, 0.14f, 1f), "Shutter");
                bar.raycastTarget = false;
                var rt = bar.rectTransform;
                rt.anchorMin = new Vector2(0, 1 - (i + 1f) / w._bars.Length);
                rt.anchorMax = new Vector2(1, 1 - (float)i / w._bars.Length);
                rt.offsetMin = new Vector2(0, -2);
                rt.offsetMax = new Vector2(0, 2);
                var glow = UIKit.Panel(rt, Color.white, "EdgeGlow");
                glow.raycastTarget = false;
                UIKit.Place(glow.rectTransform, 0, 0, 0, 1, -26, 0, 0, 0);
                var edge = UIKit.Panel(rt, Color.white, "Edge");
                edge.raycastTarget = false;
                UIKit.Place(edge.rectTransform, 0, 0, 0, 1, -7, 0, 0, 0);
                w._bars[i] = rt;
                w._edges[i] = edge;
                w._glows[i] = glow;
            }
            w._group.alpha = 0;
            return w;
        }

        public void Play(Color accent)
        {
            _t = 0f;
            _group.alpha = 1f;
            for (int i = 0; i < _edges.Length; i++)
            {
                _edges[i].color = accent;
                _glows[i].color = new Color(accent.r, accent.g, accent.b, 0.35f);
            }
            Apply();
        }

        private void Update()
        {
            if (_t > Duration + Stagger * _bars.Length) return;
            _t += Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);   // a long first frame (screen build) must not skip it
            Apply();
        }

        private void Apply()
        {
            bool done = true;
            for (int i = 0; i < _bars.Length; i++)
            {
                float u = Mathf.Clamp01((_t - i * Stagger) / Duration);
                if (u < 1f) done = false;
                float e = u * u * (3 - 2 * u);
                e = e * e;                                        // slow start, fast exit
                _bars[i].anchoredPosition = new Vector2(e * Travel, 0);
            }
            if (done) _group.alpha = 0f;
        }
    }

    /// <summary>The new screen settles in: fades up and eases from slightly zoomed.</summary>
    public sealed class ScreenEnter : MonoBehaviour
    {
        private CanvasGroup _group;
        private float _t;

        public static void Play(RectTransform root)
        {
            if (!root.TryGetComponent(out ScreenEnter fx)) fx = root.gameObject.AddComponent<ScreenEnter>();
            if (!root.TryGetComponent(out fx._group)) fx._group = root.gameObject.AddComponent<CanvasGroup>();
            fx._t = 0f;
            fx.Apply();
        }

        private void Update()
        {
            if (_t >= 1f) return;
            _t = Mathf.Min(1f, _t + Mathf.Min(Time.unscaledDeltaTime, 1f / 30f) / 0.45f);
            Apply();
        }

        private void Apply()
        {
            float e = 1 - Mathf.Pow(1 - _t, 3);
            _group.alpha = Mathf.Lerp(0.35f, 1f, e);
            transform.localScale = Vector3.one * Mathf.Lerp(1.035f, 1f, e);
        }
    }

    /// <summary>Pop a modal box in: quick scale-up with a little overshoot.</summary>
    public sealed class PopIn : MonoBehaviour
    {
        private float _t;
        private void OnEnable() { _t = 0; transform.localScale = Vector3.one * 0.85f; }

        private void Update()
        {
            if (_t >= 1f) return;
            _t = Mathf.Min(1f, _t + Time.unscaledDeltaTime / 0.22f);
            float s = 1f + 0.12f * Mathf.Sin(_t * Mathf.PI) * (1 - _t) - 0.15f * Mathf.Pow(1 - _t, 3);
            transform.localScale = Vector3.one * s;
        }
    }

    /// <summary>Calls <see cref="Tick"/> every frame (countdowns on screens that are not MonoBehaviours).</summary>
    public sealed class UiTicker : MonoBehaviour
    {
        public Action Tick;
        private void Update() => Tick?.Invoke();
    }

    /// <summary>
    /// A compact drop-down panel under a button. Clicking outside closes it. The content is rebuilt by
    /// <see cref="Rebuild"/>, so it stays up to date while open (new clues, host lines).
    /// </summary>
    public sealed class DropMenu
    {
        private readonly Canvas _canvas;
        private readonly Func<RectTransform> _anchor;
        private readonly Vector2 _size;
        private readonly Action<RectTransform, DropMenu> _fill;
        private GameObject _blocker;
        private RectTransform _content;

        public bool IsOpen => _blocker != null;

        public DropMenu(Canvas canvas, Func<RectTransform> anchor, Vector2 size, Action<RectTransform, DropMenu> fill)
        {
            _canvas = canvas; _anchor = anchor; _size = size; _fill = fill;
        }

        public void Toggle() { if (IsOpen) Close(); else Open(); }

        public void Open()
        {
            Close();
            var blocker = UIKit.Panel(_canvas.transform, new Color(0, 0, 0, 0.001f), "DropBlocker");
            UIKit.Stretch(blocker.rectTransform);
            blocker.gameObject.AddComponent<Button>().onClick.AddListener(Close);
            _blocker = blocker.gameObject;

            var panel = UIKit.Card(blocker.transform, new Color(0.08f, 0.1f, 0.17f, 0.97f), "Drop", T.Accent2, cut: 20);
            panel.gameObject.AddComponent<PopIn>();
            var rt = panel.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(1, 1);
            rt.sizeDelta = _size;
            // Right-aligned just under the button, kept on screen.
            var a = _anchor();
            var corners = new Vector3[4];
            a.GetWorldCorners(corners);
            Vector3 bottomRight = corners[3];
            rt.position = bottomRight + new Vector3(0, -6 * _canvas.scaleFactor, 0);
            var canvasRt = (RectTransform)_canvas.transform;
            var lp = rt.anchoredPosition;
            float halfW = canvasRt.rect.width / 2, halfH = canvasRt.rect.height / 2;
            lp.x = Mathf.Clamp(lp.x, -halfW + _size.x + 8, halfW - 8);
            lp.y = Mathf.Clamp(lp.y, -halfH + _size.y + 8, halfH - 8);
            rt.anchoredPosition = lp;

            _content = UIKit.ScrollList(panel.transform, out _, 6, 10);
            UIKit.Stretch((RectTransform)_content.parent.parent, 2);
            Rebuild();
        }

        public void Rebuild()
        {
            if (!IsOpen) return;
            UIKit.Clear(_content);
            _fill(_content, this);
        }

        public void Close()
        {
            if (_blocker != null) UnityEngine.Object.Destroy(_blocker);
            _blocker = null;
            _content = null;
        }
    }
}
