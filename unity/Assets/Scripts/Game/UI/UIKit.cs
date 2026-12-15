using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MysteryGame.UI
{
    /// <summary>
    /// Builds uGUI widgets from code so the game runs from an empty scene.
    /// Look-and-feel lives in <see cref="Theme"/>; restyle there (or swap these for prefabs later).
    /// </summary>
    public static class UIKit
    {
        public static class Theme
        {
            public static Color Background = new Color32(0x12, 0x16, 0x24, 0xFF); // charcoal navy
            public static Color Panel = new Color32(0x1C, 0x22, 0x36, 0xF2);
            public static Color PanelLight = new Color32(0x2A, 0x32, 0x4D, 0xFF);
            public static Color Accent = new Color32(0xFF, 0x2E, 0x88, 0xFF);    // neon pink
            public static Color Accent2 = new Color32(0x2E, 0xE6, 0xFF, 0xFF);   // cyan
            public static Color Text = new Color32(0xEE, 0xEE, 0xF5, 0xFF);
            public static Color TextDim = new Color32(0x9A, 0xA0, 0xB8, 0xFF);
            public static Color Danger = new Color32(0xFF, 0x4D, 0x4D, 0xFF);
            public static Color Ok = new Color32(0x5C, 0xE0, 0x8A, 0xFF);
            public static Color Button = new Color32(0x35, 0x3F, 0x63, 0xFF);
            public const int Small = 18, Body = 22, Title = 34, Huge = 64;
        }

        private static Font _font, _display;

        /// <summary>Body text: Chakra Petch (OFL, Resources/Fonts; its Bold/Italic files are picked up for rich text).</summary>
        public static Font Font
        {
            get
            {
                if (_font == null) _font = Resources.Load<Font>("Fonts/ChakraPetch-Regular");
                if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return _font;
            }
        }

        /// <summary>Headlines and big buttons: Bebas Neue (OFL, Resources/Fonts).</summary>
        public static Font Display
        {
            get
            {
                if (_display == null) _display = Resources.Load<Font>("Fonts/BebasNeue-Regular");
                return _display != null ? _display : Font;
            }
        }

        /// <summary>Labels at this size or larger use the display face.</summary>
        public const int DisplayFrom = 30;

        /// <summary>Switch a label to the display face (taller, condensed, all caps): bigger size, no faux bold.</summary>
        public static Text UseDisplay(Text t, float grow = 1.25f)
        {
            if (t.font == Display) return t;
            t.font = Display;
            t.fontSize = Mathf.RoundToInt(t.fontSize * grow);
            t.fontStyle = FontStyle.Normal;
            return t;
        }

        // ------------------------------------------------------------------ roots

        public static Canvas CreateCanvas(string name, int sortOrder = 0)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortOrder;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            // The detective grid and school map use fixed sizes. Keep both design dimensions visible.
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            go.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        public static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM && HAS_INPUT_SYSTEM
            go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
        }

        // ------------------------------------------------------------------ layout helpers

        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>Anchor to a normalized region of the parent, with pixel insets.</summary>
        public static RectTransform Place(RectTransform rt, float xMin, float yMin, float xMax, float yMax,
                                          float left = 0, float bottom = 0, float right = 0, float top = 0)
        {
            rt.anchorMin = new Vector2(xMin, yMin);
            rt.anchorMax = new Vector2(xMax, yMax);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        public static RectTransform Stretch(RectTransform rt, float inset = 0) => Place(rt, 0, 0, 1, 1, inset, inset, inset, inset);

        public static LayoutElement Size(Component c, float height = -1, float width = -1, float flexW = -1, float flexH = -1)
        {
            if (!c.TryGetComponent(out LayoutElement le)) le = c.gameObject.AddComponent<LayoutElement>();
            if (height >= 0) { le.preferredHeight = height; le.minHeight = height; }
            if (width >= 0) { le.preferredWidth = width; le.minWidth = width; }
            if (flexW >= 0) le.flexibleWidth = flexW;
            if (flexH >= 0) le.flexibleHeight = flexH;
            return le;
        }

        public static VerticalLayoutGroup VStack(Component c, float spacing = 8, int padding = 0)
        {
            var g = c.gameObject.AddComponent<VerticalLayoutGroup>();
            g.spacing = spacing;
            g.padding = new RectOffset(padding, padding, padding, padding);
            g.childControlWidth = g.childControlHeight = true;
            g.childForceExpandWidth = true;
            g.childForceExpandHeight = false;
            return g;
        }

        public static HorizontalLayoutGroup HStack(Component c, float spacing = 8, int padding = 0)
        {
            var g = c.gameObject.AddComponent<HorizontalLayoutGroup>();
            g.spacing = spacing;
            g.padding = new RectOffset(padding, padding, padding, padding);
            g.childControlWidth = g.childControlHeight = true;
            g.childForceExpandWidth = false;
            g.childForceExpandHeight = true;
            g.childAlignment = TextAnchor.MiddleLeft;
            return g;
        }

        public static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                var child = t.GetChild(i);
                child.SetParent(null, false);
                UnityEngine.Object.Destroy(child.gameObject);
            }
        }

        // ------------------------------------------------------------------ widgets

        public static Image Panel(Transform parent, Color color, string name = "Panel")
        {
            var rt = Rect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            return img;
        }

        public static Text Label(Transform parent, string text, int size = Theme.Body, TextAnchor align = TextAnchor.MiddleLeft,
                                 Color? color = null, FontStyle style = FontStyle.Normal)
        {
            var rt = Rect("Label", parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            if (size >= DisplayFrom) UseDisplay(t, 1.15f);
            t.alignment = align;
            t.color = color ?? Theme.Text;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        public static Button Button(Transform parent, string label, Action onClick, int size = Theme.Body, Color? color = null)
        {
            var fill = color ?? Theme.Button;
            var frame = Color.Lerp(fill, Color.white, 0.45f);
            frame.a = 0.9f;
            var img = Card(parent, fill, "Button: " + label, frame, cut: 18);
            var b = img.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var colors = b.colors;
            colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.6f);
            b.colors = colors;
            var t = Label(img.transform, label, size, TextAnchor.MiddleCenter);
            Stretch(t.rectTransform, 6);
            // Text buttons speak in the display face; empty ones are cards whose label the caller fills with body text.
            if (!string.IsNullOrEmpty(label) && size >= Theme.Body) UseDisplay(t, 1.3f);
            var sh = t.gameObject.AddComponent<Shadow>();
            sh.effectColor = new Color(0, 0, 0, 0.55f);
            sh.effectDistance = new Vector2(2, -2);
            img.gameObject.AddComponent<ButtonFx>();
            if (onClick != null) b.onClick.AddListener(() => onClick());
            return b;
        }

        public static void SetButtonText(Button b, string text) => b.GetComponentInChildren<Text>().text = text;

        public static InputField Input(Transform parent, string placeholder, int size = Theme.Body)
        {
            var img = Card(parent, Theme.PanelLight, "Input", new Color(Theme.Accent2.r, Theme.Accent2.g, Theme.Accent2.b, 0.7f), cut: 12);
            img.gameObject.SetActive(false); // configure before OnEnable runs
            var input = img.gameObject.AddComponent<InputField>();
            var text = Label(img.transform, "", size);
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            Stretch(text.rectTransform, 10);
            var ph = Label(img.transform, placeholder, size, color: Theme.TextDim, style: FontStyle.Italic);
            Stretch(ph.rectTransform, 10);
            input.textComponent = text;
            input.placeholder = ph;
            input.targetGraphic = img;
            input.lineType = UnityEngine.UI.InputField.LineType.SingleLine;
            img.gameObject.SetActive(true);
            return input;
        }

        public static Toggle Toggle(Transform parent, string label, Action<bool> onChange)
        {
            var root = Rect("Toggle: " + label, parent);
            var toggle = root.gameObject.AddComponent<Toggle>();
            var box = Card(root, Theme.PanelLight, "Box", Theme.Accent2, cut: 6);
            Place(box.rectTransform, 0, 0.5f, 0, 0.5f);
            box.rectTransform.sizeDelta = new Vector2(26, 26);
            box.rectTransform.anchoredPosition = new Vector2(13, 0);
            var check = Panel(box.transform, Theme.Accent, "Check");
            Shape(check, 4);
            Stretch(check.rectTransform, 6);
            var t = Label(root, label, Theme.Small);
            Place(t.rectTransform, 0, 0, 1, 1, 34);
            toggle.targetGraphic = box;
            toggle.graphic = check;
            toggle.isOn = false;
            if (onChange != null) toggle.onValueChanged.AddListener(v => onChange(v));
            Size(root, 30, 200);
            return toggle;
        }

        /// <summary>Vertical scroll list. Add children to the returned content.</summary>
        public static RectTransform ScrollList(Transform parent, out ScrollRect scroll, float spacing = 6, int padding = 8)
        {
            var bg = Panel(parent, new Color(0, 0, 0, 0.28f), "Scroll");
            Shape(bg, 12);
            scroll = bg.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;

            var viewport = Rect("Viewport", bg.transform);
            Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();

            var content = Rect("Content", viewport);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.offsetMin = content.offsetMax = Vector2.zero;
            VStack(content, spacing, padding);
            var fit = content.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = viewport;
            scroll.content = content;
            return content;
        }

        // ------------------------------------------------------------------ styled shapes

        /// <summary>Give an image the cut-corner (chamfer) shape; <paramref name="cut"/> is the corner size in pixels.</summary>
        public static Image Shape(Image img, float cut = 18)
        {
            img.sprite = Shapes.Chamfer;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = Shapes.ChamferCut / Mathf.Max(cut, 1f);
            return img;
        }

        /// <summary>
        /// A panel with cut corners and a thin neon frame (thicker on the cut edges). The frame is a child that the
        /// layout ignores and that never takes clicks.
        /// </summary>
        public static Image Card(Transform parent, Color color, string name = "Card", Color? frame = null, float cut = 22)
        {
            var img = Shape(Panel(parent, color, name), cut);
            var f = Rect("Frame", img.transform);
            Stretch(f);
            var fi = f.gameObject.AddComponent<Image>();
            fi.sprite = Shapes.ChamferFrame;
            fi.type = Image.Type.Sliced;
            fi.pixelsPerUnitMultiplier = img.pixelsPerUnitMultiplier;
            fi.color = frame ?? new Color(Theme.Accent2.r, Theme.Accent2.g, Theme.Accent2.b, 0.55f);
            fi.raycastTarget = false;
            f.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            return img;
        }

        /// <summary>A glowing neon line along one edge of a bar (top = true: along its top edge).</summary>
        public static void Edge(Transform bar, Color color, bool top)
        {
            var glow = Panel(bar, new Color(color.r, color.g, color.b, 0.22f), "EdgeGlow");
            glow.raycastTarget = false;
            Place(glow.rectTransform, 0, top ? 1 : 0, 1, top ? 1 : 0, 0, top ? -8 : 0, 0, top ? 0 : -8);
            var line = Panel(bar, color, "Edge");
            line.raycastTarget = false;
            Place(line.rectTransform, 0, top ? 1 : 0, 1, top ? 1 : 0, 0, top ? -3 : 0, 0, top ? 0 : -3);
            glow.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            line.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        }

        public static RawImage Picture(Transform parent, Texture tex, string name = "Picture")
        {
            var rt = Rect(name, parent);
            var img = rt.gameObject.AddComponent<RawImage>();
            img.texture = tex;
            return img;
        }

        /// <summary>Full-screen dimmer + centered box. Returns the box; destroy the dimmer (box.parent) to close.</summary>
        public static RectTransform Modal(Transform canvas, Vector2 size)
        {
            var dim = Panel(canvas, new Color(0, 0, 0, 0.75f), "Modal");
            Stretch(dim.rectTransform);
            var box = Card(dim.transform, Theme.Panel, "Box", Theme.Accent, cut: 34);
            box.rectTransform.sizeDelta = size;
            box.gameObject.AddComponent<PopIn>();
            return box.rectTransform;
        }
    }
}
