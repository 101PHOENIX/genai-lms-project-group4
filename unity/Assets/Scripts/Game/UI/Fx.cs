using System;
using System.Collections;
using MysteryGame.Audio;
using MysteryGame.Core;
using UnityEngine;
using UnityEngine.UI;
using T = MysteryGame.UI.UIKit.Theme;

namespace MysteryGame.UI
{
    /// <summary>Generated sprites (no art files needed): a soft circle and a rounded square.</summary>
    public static class Shapes
    {
        private static Sprite _circle, _rounded;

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

        /// <summary>Plays the animation, calls <paramref name="roll"/> at the landing, and shows the face it returns.</summary>
        public static void Play(Canvas canvas, Func<int?> roll, Func<string> caption)
        {
            if (Rolling) return;
            var dim = UIKit.Panel(canvas.transform, new Color(0, 0, 0, 0.35f), "DiceRoll");
            UIKit.Stretch(dim.rectTransform);
            var fx = dim.gameObject.AddComponent<DiceRoller>();
            fx.BuildUi(dim);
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
            if (!result.HasValue) { Rolling = false; Destroy(gameObject); yield break; }

            ShowFace(result.Value);
            _die.anchoredPosition = to;
            _die.localRotation = Quaternion.identity;
            _face.color = result.Value == 1 ? new Color(1f, 0.75f, 0.8f) : result.Value == 6 ? new Color(1f, 0.95f, 0.7f) : Color.white;
            _caption.text = caption?.Invoke() ?? "";
            Rolling = false;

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

        private void OnDestroy() => Rolling = false;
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

            var panel = UIKit.Panel(blocker.transform, new Color(0.08f, 0.1f, 0.17f, 0.97f), "Drop");
            panel.gameObject.AddComponent<Outline>().effectColor = T.Accent2;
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
