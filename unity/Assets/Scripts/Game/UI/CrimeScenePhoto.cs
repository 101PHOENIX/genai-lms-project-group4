using MysteryGame.Art;
using MysteryGame.Core;
using UnityEngine;
using UnityEngine.UI;
using T = MysteryGame.UI.UIKit.Theme;

namespace MysteryGame.UI
{
    /// <summary>
    /// The report photo of the crime scene, built from the game's own art: the room where it happened, the real
    /// victim sprite lying on the floor and a pool of blood spreading under them. It always shows the right
    /// character (a generated image drew a generic anime girl instead) and needs no network.
    /// </summary>
    public static class CrimeScenePhoto
    {
        private static readonly Color Blood = new Color(0.42f, 0.01f, 0.03f, 0.93f);
        private static readonly Color BloodDark = new Color(0.25f, 0.0f, 0.02f, 0.95f);

        /// <summary>
        /// The generated crime scene (FLUX.2 klein 4B) when there is one; the composite photo meanwhile or if
        /// generation failed. Swaps in the generated picture if it lands later.
        /// </summary>
        public static void ShowBest(RawImage photo, GameController g, CaseFile c)
        {
            if (photo == null || c == null) return;
            Show(photo, g.Context, c);
            g.Images.Request(ImageKeys.CrimeScene, (tex, live) =>
            {
                if (!live || tex == null || photo == null) return;
                RemoveBodies(photo); // the generated picture already has the victim: never a second body on top
                photo.color = Color.white;
                photo.texture = tex;
            });
        }

        /// <summary>Big view of the crime scene photo (from the CLUES menu).</summary>
        public static void Modal(GameController g, Canvas canvas, CaseFile c)
        {
            var box = UIKit.Modal(canvas.transform, new Vector2(1280, 820));
            var title = UIKit.Label(box, $"CRIME SCENE  -  {g.Context.DisplayLocation(c.crime_location)}", T.Title, color: T.Accent, style: FontStyle.Bold);
            UIKit.Place(title.rectTransform, 0, 1, 1, 1, 30, -66, 30, 16);
            var pic = UIKit.Picture(box, null, "Crime scene");
            TextureFit.Add(pic, cover: false);
            UIKit.Place(pic.rectTransform, 0, 0, 1, 1, 30, 90, 30, 76);
            ShowBest(pic, g, c);
            var close = UIKit.Button(box, "Close", null);
            UIKit.Place(close.GetComponent<RectTransform>(), 0.4f, 0, 0.6f, 0, 0, 20, 0, -70);
            close.onClick.AddListener(() => Object.Destroy(box.parent.gameObject));
        }

        /// <summary>
        /// Removes every composite victim layer. Detached first: Destroy only happens at the end of the frame, and a
        /// still-attached old "Body" made Find() miss the new one (the victim sprite then stayed over the generated scene).
        /// </summary>
        private static void RemoveBodies(RawImage photo)
        {
            for (int i = photo.transform.childCount - 1; i >= 0; i--)
            {
                var child = photo.transform.GetChild(i);
                if (child.name != "Body") continue;
                child.SetParent(null, false);
                Object.Destroy(child.gameObject);
            }
        }

        /// <summary>Fills <paramref name="photo"/> (a RawImage that keeps the room background) with the scene.</summary>
        public static void Show(RawImage photo, GameContext ctx, CaseFile c)
        {
            if (photo == null || c == null) return;
            var room = GameArt.Background(c.crime_location, ctx.IsDorm(c.crime_location));
            photo.texture = room != null ? room : GameArt.Solid(c.crime_location);
            photo.color = new Color(0.78f, 0.78f, 0.86f); // a little darker: it is night

            RemoveBodies(photo);
            var scene = UIKit.Rect("Body", photo.transform);
            UIKit.Stretch(scene);
            var mask = scene.gameObject.AddComponent<RectMask2D>();
            mask.padding = Vector4.zero;

            // The victim: their own art lying on the floor in a pool of blood (Characters/<id>_victim.png,
            // baked by tools/make_victim_sprites.py). Missing art: the sad sprite, rotated, over a drawn pool.
            var baked = Resources.Load<Texture2D>("Characters/" + c.victim + "_victim");
            if (baked != null)
            {
                var victim = UIKit.Picture(scene, baked, "Victim");
                TextureFit.Add(victim, cover: false); // keeps the aspect, bottom-aligned
                UIKit.Place(victim.rectTransform, 0.08f, 0.03f, 0.92f, 0.70f);
            }
            else
            {
                Pool(scene, new Vector2(0.45f, 0.20f), new Vector2(520, 150), Blood);
                Pool(scene, new Vector2(0.42f, 0.21f), new Vector2(300, 80), BloodDark);
                var tex = GameArt.Character(c.victim, "sad");
                var body = UIKit.Picture(scene, tex != null ? tex : GameArt.Solid(c.victim), "Victim");
                var rt = body.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.30f);
                rt.sizeDelta = new Vector2(300, 400); // the sprites are 3:4
                rt.localRotation = Quaternion.Euler(0, 0, 84);
                body.color = new Color(0.82f, 0.8f, 0.85f);
            }

            // Crime scene tape across the top corner.
            var tape = UIKit.Panel(scene, new Color(1f, 0.82f, 0.1f, 0.95f), "Tape");
            var trt = tape.rectTransform;
            trt.anchorMin = trt.anchorMax = new Vector2(0.86f, 0.88f);
            trt.sizeDelta = new Vector2(620, 44);
            trt.localRotation = Quaternion.Euler(0, 0, -24);
            var label = UIKit.Label(tape.transform, "CRIME SCENE  -  DO NOT CROSS  -  CRIME SCENE", 20, TextAnchor.MiddleCenter, Color.black, FontStyle.Bold);
            UIKit.Stretch(label.rectTransform);

            // Vignette so it reads like a flash photo.
            var vig = UIKit.Panel(scene, new Color(0, 0, 0, 0.35f), "Flash");
            UIKit.Stretch(vig.rectTransform);
            vig.raycastTarget = false;
            vig.transform.SetSiblingIndex(0);
        }

        private static void Pool(Transform parent, Vector2 at, Vector2 size, Color color)
        {
            var img = UIKit.Panel(parent, color, "Blood");
            img.sprite = Shapes.Circle;
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = at;
            rt.sizeDelta = size;
        }
    }
}
