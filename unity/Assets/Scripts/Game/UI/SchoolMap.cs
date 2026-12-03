using System;
using System.Collections.Generic;
using System.Linq;
using MysteryGame.Core;
using UnityEngine;
using UnityEngine.UI;
using T = MysteryGame.UI.UIKit.Theme;

namespace MysteryGame.UI
{
    /// <summary>
    /// The school floor plan (Resources/UI/map.jpg, data/visuals/map.jpg) with a clickable hotspot on every room:
    /// the current room glows pink, rooms with people show how many, the crime scene gets a red "!".
    /// Used as the minimap in the investigation scene and as the full-screen map.
    /// </summary>
    public static class SchoolMap
    {
        // Room rectangles in pixels of the 2576x1438 reference copy of map.jpg (x0, y0, x1, y1, y going down).
        private const float RefW = 2576f, RefH = 1438f;
        private static readonly Dictionary<string, Vector4> Rooms = new Dictionary<string, Vector4>
        {
            ["cafeteria"] = new Vector4(1125, 148, 1530, 470),
            ["gym"] = new Vector4(1540, 148, 1915, 470),
            ["swimming_pool"] = new Vector4(1922, 148, 2405, 468),
            ["infirmary"] = new Vector4(1125, 568, 1530, 865),
            ["library"] = new Vector4(1538, 568, 1918, 865),
            ["laboratory"] = new Vector4(2012, 572, 2400, 860),
            ["dance_room"] = new Vector4(845, 965, 1240, 1290),
            ["computer_lab"] = new Vector4(1250, 965, 1635, 1290),
            ["greenhouse"] = new Vector4(1645, 965, 1975, 1290),
            ["chapel"] = new Vector4(2040, 872, 2400, 1290),
        };
        // Ten dorm cells, two rows of five; character i of game_context.json sleeps in cell i.
        private static readonly float[] DormX = { 172, 340, 508, 677, 845, 1010 };
        private static readonly Vector2[] DormRows = { new Vector2(140, 360), new Vector2(445, 660) };

        public const float Aspect = RefW / RefH;

        private static Texture2D _tex;
        public static Texture Texture => _tex != null ? _tex : (_tex = Resources.Load<Texture2D>("UI/map"));

        /// <summary>Pixel rectangle of a location on the map, or null if it is not drawn.</summary>
        public static Vector4? RectOf(GameContext ctx, string location)
        {
            if (Rooms.TryGetValue(location, out var r)) return r;
            string owner = ctx.DormOwner(location);
            if (owner == null) return null;
            int i = ctx.characters.FindIndex(c => c.id == owner);
            if (i < 0 || i >= 10) return null;
            var row = DormRows[i / 5];
            return new Vector4(DormX[i % 5], row.x, DormX[i % 5 + 1] - 5, row.y);
        }

        /// <summary>
        /// Builds the map inside <paramref name="parent"/> (kept at the image's aspect ratio).
        /// <paramref name="onPick"/> runs when the player clicks a room they can walk to.
        /// </summary>
        public static RectTransform Build(Transform parent, GameController g, Action<string> onPick, bool compact)
        {
            var holder = UIKit.Rect("SchoolMap", parent);
            UIKit.Stretch(holder);
            var map = UIKit.Picture(holder, Texture, "Plan");
            var fitter = map.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = Aspect;
            if (map.texture == null) map.color = T.PanelLight;

            var s = g.Session;
            var reachable = new HashSet<string>(g.Run?.Locations ?? new List<string>());
            var all = g.Context.locations.Concat(g.Context.characters.Select(c => g.Context.DormOf(c.id)));
            foreach (var loc in all)
            {
                var px = RectOf(g.Context, loc);
                if (!px.HasValue) continue;
                var p = px.Value;
                bool canGo = reachable.Contains(loc);
                bool here = loc == g.CurrentLocation;
                bool crime = s != null && loc == s.Case.crime_location;
                int people = g.NpcLocations?.Count(kv => kv.Value == loc) ?? 0;

                var spot = UIKit.Panel(map.transform, new Color(1, 1, 1, 0), "Room " + loc);
                UIKit.Place(spot.rectTransform, p.x / RefW, 1 - p.w / RefH, p.z / RefW, 1 - p.y / RefH);
                if (here)
                {
                    spot.color = new Color(T.Accent.r, T.Accent.g, T.Accent.b, 0.28f);
                    var glow = spot.gameObject.AddComponent<Outline>();
                    glow.effectColor = T.Accent;
                    glow.effectDistance = new Vector2(3, -3);
                }
                else if (!canGo) spot.color = new Color(0, 0, 0, 0.55f); // the dorm of someone who died

                if (canGo)
                {
                    var b = spot.gameObject.AddComponent<Button>();
                    b.transition = Selectable.Transition.None; // HoverTint does the highlight
                    if (!here) spot.color = new Color(1, 1, 1, 0.01f);
                    var hover = spot.gameObject.AddComponent<HoverTint>();
                    hover.Normal = spot.color;
                    hover.Hover = new Color(T.Accent2.r, T.Accent2.g, T.Accent2.b, 0.3f);
                    string target = loc;
                    b.onClick.AddListener(() => onPick?.Invoke(target));
                }

                if (!compact || here || people > 0 || crime)
                {
                    string label = compact ? "" : $"<b>{g.Context.DisplayLocation(loc)}</b>";
                    if (people > 0) label += (label.Length > 0 ? "\n" : "") + $"<color=#FFD166>{people} {(people == 1 ? "person" : "people")}</color>";
                    if (crime) label += (label.Length > 0 ? "\n" : "") + "<color=#FF4D4D><b>! CRIME SCENE</b></color>";
                    if (compact) label = (crime ? "<color=#FF4D4D><b>!</b></color>" : "") + (people > 0 ? $"<color=#FFD166><b>{people}</b></color>" : "");
                    if (label.Length > 0)
                    {
                        var t = UIKit.Label(spot.transform, label, compact ? 15 : T.Small, TextAnchor.MiddleCenter);
                        UIKit.Stretch(t.rectTransform, 2);
                        t.horizontalOverflow = HorizontalWrapMode.Overflow;
                        var sh = t.gameObject.AddComponent<Outline>();
                        sh.effectColor = new Color(0, 0, 0, 0.9f);
                        sh.effectDistance = new Vector2(2, -2);
                    }
                }
            }
            return holder;
        }

        /// <summary>Full-screen map. Clicking a room walks there and closes the map.</summary>
        public static void Modal(GameController g, Canvas canvas)
        {
            var box = UIKit.Modal(canvas.transform, new Vector2(1760, 1010));
            var title = UIKit.Label(box, "SCHOOL MAP  <size=18><color=#9AA0B8>click a room to walk there (free, no action spent)</color></size>",
                                    T.Title, TextAnchor.MiddleLeft, T.Accent2, FontStyle.Bold);
            UIKit.Place(title.rectTransform, 0, 1, 1, 1, 24, -60, 200, 8);
            var area = UIKit.Rect("Area", box);
            UIKit.Place(area, 0, 0, 1, 1, 16, 16, 16, 64);
            Build(area, g, loc => { UnityEngine.Object.Destroy(box.parent.gameObject); g.MoveTo(loc); }, compact: false);
            var close = UIKit.Button(box, "Close", () => UnityEngine.Object.Destroy(box.parent.gameObject), T.Body);
            UIKit.Place(close.GetComponent<RectTransform>(), 1, 1, 1, 1, -176, -56, 16, 10);
        }
    }

    /// <summary>Swaps an Image colour on hover (transparent hotspots can't use Button tints).</summary>
    public sealed class HoverTint : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerExitHandler
    {
        public Color Normal, Hover;
        private Graphic _g;
        private void Awake() => _g = GetComponent<Graphic>();
        public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e) { if (_g != null) _g.color = Hover; }
        public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e) { if (_g != null) _g.color = Normal; }
    }
}
