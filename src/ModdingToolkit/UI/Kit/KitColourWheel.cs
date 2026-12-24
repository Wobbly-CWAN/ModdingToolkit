using System;
using BepInEx;
using Rewired;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// <see cref="MenuPage.AddColorWheel"/>, a custom block: the disc (hue the angle, saturation the distance from the
    /// middle), the light bar, Before and Now. While it shows it is its host's <see cref="KitHost.Wheel"/>: the host's own
    /// keys, B and LB / RB come here, and the disc's Selectable leads nowhere, so the cursor stays. Per host, not static:
    /// another player's window goes on working.
    /// </summary>
    internal sealed class KitColourWheel : KitBlockState
    {
        internal const float Height = 300f;
        private const float Radius = 120f, Speed = 1f / 1.2f, Dead = 0.2f, Step = 1f / 16f;
        private const int Size = 256, Lights = 32;
        private static readonly Color Rim = new Color(0.08f, 0.05f, 0.02f, 1f);
        private static Sprite dotSprite, barSprite, backSprite;

        private KitHost host;
        private PluginBase owner;
        private Action<Color32> change, take;
        private Action back;
        private Color32 before, now;
        private float x, y, light;
        private bool left, seenUp, pressed;
        private int drag, discStep = -1;
        private int submitId = -2, horizontal = -2, vertical = -2;
        private RectTransform block, discRect, barRect, dot, marker;
        private Texture2D disc;
        private RawImage discImage;
        private Image beforeImage, nowImage;
        private Selectable cursor;
        private byte[] pixels;

        internal Color32 Now => now;

        internal static void Wire(RowSpec spec, KitHost on, Color32 before, Action<Color32> change, Action<Color32> take, Action back)
        {
            spec.CustomCreate = rt =>
            {
                var w = new KitColourWheel { host = on, block = rt, before = before, now = before };
                KitColour.ToHsl(before.r / 255f, before.g / 255f, before.b / 255f, out float h, out float s, out float l);
                KitColour.ToWheel(h, s, out w.x, out w.y);
                w.light = l;
                spec.CustomState = w;
                w.Make();
            };
            spec.CustomUpdate = rt =>
            {
                if (!(spec.CustomState is KitColourWheel w)) return;
                w.host = on;
                w.owner = spec.Owner;
                w.change = change; w.take = take; w.back = back;
                w.left = false;
                if (spec.Enabled) on.Wheel = w;
                w.Draw();
            };
            spec.CustomTick = (host, rt, onTop) => (spec.CustomState as KitColourWheel)?.Tick(host, onTop);
        }

        private void Make()
        {
            var area = KitText.NewUI("Wheel", block);
            area.anchorMin = area.anchorMax = area.pivot = new Vector2(0.5f, 1f);
            area.sizeDelta = new Vector2(292f, Height - 8f);
            area.anchoredPosition = new Vector2(0f, -4f);

            discRect = Part(area, "Disc", 0f, 0f, 2f * Radius, 2f * Radius);
            disc = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            discImage = discRect.gameObject.AddComponent<RawImage>();
            discImage.texture = disc;
            cursor = discRect.gameObject.AddComponent<Selectable>();
            cursor.transition = Selectable.Transition.None;
            cursor.navigation = new Navigation { mode = Navigation.Mode.Explicit };   // leads nowhere; the kit leaves it so

            dot = Part(discRect, "Dot", 0f, 0f, 24f, 24f);
            dot.anchorMin = dot.anchorMax = dot.pivot = new Vector2(0.5f, 0.5f);
            var di = dot.gameObject.AddComponent<Image>(); di.sprite = DotSprite(); di.raycastTarget = false;

            barRect = Part(area, "Light", 2f * Radius + 20f, 0f, 32f, 2f * Radius);
            var bar = barRect.gameObject.AddComponent<Image>(); bar.sprite = BarSprite();
            marker = Part(barRect, "Marker", 0f, 0f, 44f, 10f);
            marker.anchorMin = marker.anchorMax = new Vector2(0.5f, 0f); marker.pivot = new Vector2(0.5f, 0.5f);
            var mi = marker.gameObject.AddComponent<Image>(); mi.color = Rim; mi.raycastTarget = false;
            var mid = KitText.NewUI("Middle", marker).gameObject.AddComponent<Image>();
            KitText.Stretch(mid.rectTransform, 3f, 3f, 3f, 3f); mid.raycastTarget = false;

            beforeImage = Box(area, "Before", 40f);
            nowImage = Box(area, "Now", 146f);
        }

        private static RectTransform Part(RectTransform parent, string name, float left, float top, float width, float height)
        {
            var r = KitText.NewUI(name, parent);
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
            r.sizeDelta = new Vector2(width, height);
            r.anchoredPosition = new Vector2(left, -top);
            return r;
        }

        private static Image Box(RectTransform area, string name, float left)
        {
            var rim = Part(area, name, left, 2f * Radius + 10f, 100f, 40f);
            var back = rim.gameObject.AddComponent<Image>(); back.color = Rim; back.raycastTarget = false;
            var fill = KitText.NewUI("Colour", rim).gameObject.AddComponent<Image>();
            KitText.Stretch(fill.rectTransform, 3f, 3f, 3f, 3f); fill.raycastTarget = false;
            return fill;
        }

        /// <summary>The disc (when the light's step changed), the dot, the bar's marker and the two boxes.</summary>
        private void Draw()
        {
            if (!disc) return;
            int step = Mathf.RoundToInt(light * Lights);
            if (step != discStep)
            {
                discStep = step;
                if (pixels == null) pixels = new byte[Size * Size * 4];
                KitColour.Disc(pixels, Size, step / (float)Lights);
                disc.LoadRawTextureData(pixels);
                disc.Apply(false);
            }
            dot.anchoredPosition = new Vector2(x * Radius, y * Radius);
            marker.anchoredPosition = new Vector2(0f, light * 2f * Radius);
            beforeImage.color = new Color32(before.r, before.g, before.b, 255);
            nowImage.color = new Color32(now.r, now.g, now.b, 255);
        }

        /// <summary>Puts the dot and the light where they were asked to and tells the mod when that's another colour.</summary>
        private void Set(float toX, float toY, float toLight)
        {
            KitColour.Inside(ref toX, ref toY);
            toLight = KitColour.Clamp01(toLight);
            if (toX == x && toY == y && toLight == light) return;
            x = toX; y = toY; light = toLight;
            KitColour.FromWheel(x, y, out float h, out float s);
            KitColour.FromHsl(h, s, light, out float r, out float g, out float b);
            var c = new Color32(KitColour.Byte(r), KitColour.Byte(g), KitColour.Byte(b), 255);
            bool other = c.r != now.r || c.g != now.g || c.b != now.b;
            now = c;
            Draw();
            if (other && change != null) Callbacks.Guard(owner, "a colour change", () => change(c));
        }

        /// <summary>A (<paramref name="use"/>) or B.</summary>
        internal void Leave(bool use)
        {
            if (left || host == null) return;
            left = true;
            host.Wheel = null;
            var colour = now;
            var taker = take;
            var backer = back;
            host.LeaveWheel(() =>
            {
                if (use) { if (taker != null) Callbacks.Guard(owner, "taking a colour", () => taker(colour)); }
                else if (backer != null) Callbacks.Guard(owner, "leaving the colour wheel", () => backer());
            });
        }

        /// <summary>The keys, from <see cref="KitKeys"/> (the keyboard's owner only).</summary>
        internal void Keys()
        {
            if (KitInput.Down(KeyCode.Escape)) { host.Escape(); return; }
            if (KitInput.Down(KeyCode.Return) || KitInput.Down(KeyCode.KeypadEnter)) { Leave(true); return; }
            float dx = Held(KeyCode.RightArrow) - Held(KeyCode.LeftArrow), dy = Held(KeyCode.UpArrow) - Held(KeyCode.DownArrow);
            float dl = Held(KeyCode.E) - Held(KeyCode.Q);
            float move = Speed * Time.unscaledDeltaTime;
            if (dx != 0f || dy != 0f || dl != 0f) Set(x + dx * move, y + dy * move, light + dl * move);
        }

        private static float Held(KeyCode k) => Input.GetKey(k) || KitInput.Down(k) ? 1f : 0f;

        private void Tick(KitHost h, bool onTop)
        {
            host = h;
            if (h.Wheel != this || !onTop) { pressed = false; drag = 0; return; }
            // A click on a button under the wheel moves the cursor there; the pad's cursor belongs on the wheel.
            if (cursor && h.Selected != cursor.gameObject && !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0)) h.Select(cursor.gameObject, false);
            Mouse();
            Pad();
        }

        private void Pad()
        {
            float dx = 0f, dy = 0f, dl = 0f;
            bool submit = false;
            var pc = host.Pc;
            try
            {
                if (ReInput.isReady)
                {
                    if (submitId == -2) { submitId = ReInput.mapping.GetActionId("UISubmit"); horizontal = ReInput.mapping.GetActionId("UIHorizontal"); vertical = ReInput.mapping.GetActionId("UIVertical"); }
                    if (pc) Read(pc.GetPlayerControllerInputManager()?.GetRewiredPlayer(), ref dx, ref dy, ref submit);
                    else foreach (var p in GameList.Items(ReInput.players.Players)) Read(p, ref dx, ref dy, ref submit);
                }
            }
            catch { }
            dl = KitInput.Trigger(pc, true) - KitInput.Trigger(pc, false);
            if (KitInput.WheelFed(pc, out var stick, out float fed)) { dx = stick.x; dy = stick.y; dl = fed; }
            if (Mathf.Abs(dx) < Dead) dx = 0f;
            if (Mathf.Abs(dy) < Dead) dy = 0f;
            if (Mathf.Abs(dl) < Dead) dl = 0f;
            float move = Speed * Time.unscaledDeltaTime;
            float steps = (KitInput.PadFed(pc, "RB") || Bumper("UIRB") ? Step : 0f) - (KitInput.PadFed(pc, "LB") || Bumper("UILB") ? Step : 0f);
            if (dx != 0f || dy != 0f || dl != 0f || steps != 0f) Set(x + dx * move, y + dy * move, light + dl * move + steps);

            // A takes the colour when it's let go, so the press can't also reach what shows next; the A that opened the page is
            // still down on the first frames and must be seen up first.
            bool down = submit;
            if (KitInput.PadFed(pc, "A")) { Leave(true); return; }
            if (!seenUp) seenUp = !down;
            else if (down) pressed = true;
            else if (pressed) { pressed = false; Leave(true); }
        }

        private void Read(Player p, ref float dx, ref float dy, ref bool submit)
        {
            if (p == null) return;
            if (horizontal >= 0) { float v = p.GetAxis(horizontal); if (Mathf.Abs(v) > Mathf.Abs(dx)) dx = v; }
            if (vertical >= 0) { float v = p.GetAxis(vertical); if (Mathf.Abs(v) > Mathf.Abs(dy)) dy = v; }
            // The keyboard's Enter is KitKeys'.
            if (submitId >= 0 && p.GetButton(submitId) && GameInput.LastActive(p)?.type == ControllerType.Joystick) submit = true;
        }

        private bool Bumper(string action)
        {
            try
            {
                if (!ReInput.isReady) return false;
                int id = ReInput.mapping.GetActionId(action);
                if (id < 0) return false;
                if (host.Pc)
                {
                    var rp = host.Pc.GetPlayerControllerInputManager()?.GetRewiredPlayer();
                    return rp != null && rp.GetButtonDown(id) && GameInput.LastActive(rp)?.type == ControllerType.Joystick;
                }
                foreach (var p in GameList.Items(ReInput.players.Players))
                    if (p != null && p.GetButtonDown(id) && GameInput.LastActive(p)?.type == ControllerType.Joystick) return true;
            }
            catch { }
            return false;
        }

        private void Mouse()
        {
            if (!discRect || !barRect) return;
            if (!Input.GetMouseButton(0)) { drag = 0; return; }
            var canvas = block.GetComponentInParent<Canvas>();
            if (!canvas) return;
            var cam = CameraOf(canvas);
            var mouse = (Vector2)Input.mousePosition;
            if (Input.GetMouseButtonDown(0))
            {
                var scroll = block.GetComponentInParent<ScrollRect>();
                if (scroll && scroll.viewport && !RectTransformUtility.RectangleContainsScreenPoint(scroll.viewport, mouse, cam)) return;
                drag = RectTransformUtility.RectangleContainsScreenPoint(discRect, mouse, cam) ? 1
                    : RectTransformUtility.RectangleContainsScreenPoint(barRect, mouse, cam) ? 2 : 0;
            }
            if (drag == 0) return;
            var rect = drag == 1 ? discRect : barRect;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, mouse, cam, out var at)) return;
            var from = at - rect.rect.center;
            if (drag == 1) Set(from.x / Radius, from.y / Radius, light);
            else Set(x, y, 0.5f + from.y / rect.rect.height);
        }

        internal static Camera CameraOf(Canvas canvas)
        {
            var root = canvas.rootCanvas;
            return root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
        }

        internal override void Gone()
        {
            if (host != null && host.Wheel == this) host.Wheel = null;
            if (disc) UnityEngine.Object.Destroy(disc);
            disc = null;
        }

        // ------------------------------------------------------------------ small pictures, drawn once

        internal static Sprite Drawn(int size, Func<float, float, Color> at, Vector4 border = default(Vector4))
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int j = 0; j < size; j++)
                for (int i = 0; i < size; i++) texture.SetPixel(i, j, at(i + 0.5f, j + 0.5f));
            texture.Apply();
            GameAssets.Keep(texture);
            return GameAssets.Keep(Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border));
        }

        /// <summary>A white ring in a dark rim, open in the middle.</summary>
        private static Sprite DotSprite()
        {
            if (dotSprite) return dotSprite;
            dotSprite = Drawn(48, (px, py) =>
            {
                float r = Mathf.Sqrt((px - 24f) * (px - 24f) + (py - 24f) * (py - 24f));
                var c = r >= 15f && r <= 20f ? Color.white : Rim;
                c.a = Mathf.Clamp01(r - 11f) * Mathf.Clamp01(24f - r);
                return c;
            });
            return dotSprite;
        }

        /// <summary>Black at the bottom, white at the top.</summary>
        private static Sprite BarSprite()
        {
            if (barSprite) return barSprite;
            barSprite = Drawn(64, (px, py) =>
            {
                float v = (py - 0.5f) / 63f;
                return new Color(v, v, v, 1f);
            });
            return barSprite;
        }

        internal static Sprite BackSprite()
        {
            if (backSprite) return backSprite;
            backSprite = Drawn(48, (px, py) =>
            {
                float d = Mathf.Min(KitSwatches.Line(px, py, 10f, 24f, 40f, 24f),
                    Mathf.Min(KitSwatches.Line(px, py, 10f, 24f, 22f, 36f), KitSwatches.Line(px, py, 10f, 24f, 22f, 12f)));
                var c = d <= 4f ? Color.white : Rim;
                c.a = Mathf.Clamp01(7.5f - d);
                return c;
            });
            return backSprite;
        }
    }
}
