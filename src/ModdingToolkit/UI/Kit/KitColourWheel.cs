using System;
using System.Collections.Generic;
using BepInEx;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// <see cref="MenuPage.AddColorWheel(string, Color32, Action{Color32}, Action{Color32}, Action)"/>, a custom block: the disc
    /// (hue the angle, saturation the distance from the middle) in its frame, the light bar, Before and Now, the last colours,
    /// the two buttons and the name line, placed by <see cref="KitWheelLayout"/> for the room the page has. While it shows it is
    /// its host's <see cref="KitHost.Wheel"/>: the host's own keys, B and LB / RB come here, and the disc's Selectable leads
    /// nowhere, so the cursor stays. Nothing else in the block is Selectable: the mouse's clicks go by the layout's rects.
    /// Per host, not static: another player's window goes on working.
    /// </summary>
    internal sealed class KitColourWheel : KitBlockState
    {
        /// <summary>The row's height until the block knows its room.</summary>
        internal const float Height = 300f;
        private const float Speed = 1f / 1.2f, Dead = 0.2f, Step = 1f / 16f;
        private const int Size = 384, Lights = 32, Strip = 64;
        private const float Edge = 4f;   // above and under the block in its row
        private const int NoPart = 0, DiscPart = 1, BarPart = 2, UsePart = 3, BackPart = 4, CellPart = 10;
        private static readonly Color Rim = new Color(0.08f, 0.05f, 0.02f, 1f);
        private static readonly Color Brown = new Color32(78, 39, 0, 255), FrameFill = new Color32(189, 125, 49, 255), Green = new Color32(52, 138, 58, 255);
        private static Sprite circle, backSprite;
        private static bool timeLogged;
        private static float[] shape;

        /// <summary>The slowest redraw of a disc so far, in milliseconds (for the test seam).</summary>
        internal static double SlowestDisc;

        private sealed class Box
        {
            internal RectTransform Root;
            internal Image Outline, Fill;
        }

        private sealed class Button
        {
            internal Box Box;
            internal RectTransform Cap;
            internal TextMeshProUGUI Key, Text;
        }

        private sealed class Cell
        {
            internal Box Box;
            internal Box Mark;
        }

        private KitHost host;
        private PluginBase owner;
        private RowSpec spec;
        private MenuColorWheelOptions options;
        private Action<Color32> change, take;
        private Action back;
        private Color32 before, now;
        private float x, y, light;
        private bool left, seenUp, pressed;
        private int drag, held, discStep = -1, cellAt = -1;
        private float stripH = -1f, stripS = -1f;
        private int submitId = -2, horizontal = -2, vertical = -2;

        private KitWheelLayout layout;
        private float leastText;   // no text of the block is smaller; 0 unless the layout is squeezed
        private float roomW, roomH;
        private int viewKind = -1, laidCells = -1;
        private bool capsPad;
        private Color32? named;

        private RectTransform block, area, ring, discRect, dot, dotWhite, dotColour, marker, markerWhite, strip, topCap, bottomCap, arrow;
        private Box frame, bar, beforeBox, nowBox;
        private TextMeshProUGUI beforeLabel, nowLabel, cellsLabel, cellsKey, cellsNext, nameLine;
        private RectTransform cellsCap;
        private Button use, backButton;
        private readonly List<Cell> cells = new List<Cell>();
        private readonly List<Color32> recent = new List<Color32>();
        private Texture2D disc, shades;
        private Selectable cursor;
        private ScrollRect still;   // the page's scrolling, off while the disc or the bar is dragged
        private byte[] pixels, shadePixels;

        internal Color32 Now => now;
        internal bool HasCells => layout != null && layout.Cells.Length > 0;
        internal string UseText => options?.UseText ?? "";
        internal string BackText => options?.BackText ?? "";

        internal static void Wire(RowSpec spec, KitHost on, Color32 before, Action<Color32> change, Action<Color32> take, Action back, MenuColorWheelOptions options)
        {
            spec.CustomCreate = rt =>
            {
                var w = new KitColourWheel { host = on, block = rt, before = before, now = before, spec = spec, options = options };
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
                w.spec = spec;
                w.owner = spec.Owner;
                w.options = options;
                w.change = change; w.take = take; w.back = back;
                w.left = false;
                w.named = null;
                w.recent.Clear();
                var last = options.Recent;
                for (int i = 0; last != null && i < last.Count && i < KitWheelLayout.MostCells; i++) w.recent.Add(last[i]);
                if (w.cellAt >= w.recent.Count || (w.cellAt >= 0 && !Same(w.recent[w.cellAt], w.now))) w.cellAt = -1;
                if (spec.Enabled) on.Wheel = w;
                w.Arrange();
                w.Draw();
            };
            spec.CustomTick = (host, rt, onTop) => (spec.CustomState as KitColourWheel)?.Tick(host, onTop);
        }

        // ------------------------------------------------------------------ the parts, made once

        private void Make()
        {
            area = KitText.NewUI("Wheel", block);
            area.anchorMin = area.anchorMax = area.pivot = new Vector2(0.5f, 1f);
            area.anchoredPosition = new Vector2(0f, -Edge);

            frame = MakeBox(area, "Frame");
            ring = Disc(area, "Ring", Brown);
            discRect = Part(area, "Disc");
            disc = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            discRect.gameObject.AddComponent<RawImage>().texture = disc;
            cursor = discRect.gameObject.AddComponent<Selectable>();
            cursor.transition = Selectable.Transition.None;
            cursor.navigation = new Navigation { mode = Navigation.Mode.Explicit };   // leads nowhere; the kit leaves it so

            dot = Disc(discRect, "Dot", Brown);
            dot.anchorMin = dot.anchorMax = dot.pivot = new Vector2(0.5f, 0.5f);
            dotWhite = Centred(Disc(dot, "White", Color.white));
            dotColour = Centred(Disc(dot, "Colour", Color.white));

            bar = MakeBox(area, "Light");
            topCap = Disc(bar.Root, "Top", Color.white);
            bottomCap = Disc(bar.Root, "Bottom", Color.black);
            strip = Part(bar.Root, "Shades");
            shades = new Texture2D(1, Strip, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var raw = strip.gameObject.AddComponent<RawImage>();
            raw.texture = shades; raw.raycastTarget = false;
            marker = Part(bar.Root, "Marker");
            marker.anchorMin = marker.anchorMax = new Vector2(0.5f, 1f); marker.pivot = new Vector2(0.5f, 0.5f);
            Rounded(marker.gameObject.AddComponent<Image>(), Brown);
            markerWhite = Part(marker, "White");
            Rounded(markerWhite.gameObject.AddComponent<Image>(), Color.white);

            beforeLabel = Words(area, "Before label", TextAlignmentOptions.Center);
            nowLabel = Words(area, "Now label", TextAlignmentOptions.Center);
            beforeBox = MakeBox(area, "Before");
            nowBox = MakeBox(area, "Now");
            arrow = Part(area, "Arrow");
            var ai = arrow.gameObject.AddComponent<Image>(); ai.sprite = BackSprite(); ai.preserveAspect = true; ai.raycastTarget = false;
            arrow.pivot = new Vector2(0.5f, 0.5f);
            arrow.localRotation = Quaternion.Euler(0f, 0f, 180f);

            cellsLabel = Words(area, "Cells label", TextAlignmentOptions.MidlineLeft);
            cellsCap = Part(area, "Cells key");
            cellsKey = KitCap.Make(cellsCap, host.Style);
            cellsNext = Words(area, "Cells next", TextAlignmentOptions.MidlineLeft);

            use = MakeButton("Use");
            backButton = MakeButton("Back");
            nameLine = Words(area, "Name", TextAlignmentOptions.Center);
        }

        private static RectTransform Part(RectTransform parent, string name)
        {
            var r = KitText.NewUI(name, parent);
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
            return r;
        }

        private static void Put(RectTransform r, float left, float top, float width, float height)
        {
            r.sizeDelta = new Vector2(width, height);
            r.anchoredPosition = new Vector2(left, -top);
        }

        private static void Put(RectTransform r, KitWheelRect at) => Put(r, at.X, at.Y, at.W, at.H);

        private static void Rounded(Image image, Color colour)
        {
            image.sprite = KitCap.Round();
            image.type = Image.Type.Sliced;
            image.color = colour;
            image.raycastTarget = false;
        }

        /// <summary>A rounded box with a brown outline; <see cref="Shape"/> places it.</summary>
        private static Box MakeBox(RectTransform parent, string name)
        {
            var box = new Box { Root = Part(parent, name) };
            box.Outline = box.Root.gameObject.AddComponent<Image>();
            Rounded(box.Outline, Brown);
            box.Fill = KitText.NewUI("Fill", box.Root).gameObject.AddComponent<Image>();
            Rounded(box.Fill, Color.white);
            return box;
        }

        private static void Shape(Box box, KitWheelRect at, float outline, float radius)
        {
            Put(box.Root, at);
            KitText.Stretch(box.Fill.rectTransform, outline, outline, outline, outline);
            // The rounded sprite's corners are 12.5 across at a multiplier of 1.
            box.Outline.pixelsPerUnitMultiplier = 12.5f / Mathf.Max(1f, radius);
            box.Fill.pixelsPerUnitMultiplier = 12.5f / Mathf.Max(1f, radius - outline);
        }

        private static RectTransform Disc(RectTransform parent, string name, Color colour)
        {
            var r = Part(parent, name);
            var image = r.gameObject.AddComponent<Image>();
            image.sprite = CircleSprite(); image.color = colour; image.raycastTarget = false;
            return r;
        }

        private static RectTransform Centred(RectTransform r)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
            r.anchoredPosition = Vector2.zero;
            return r;
        }

        private TextMeshProUGUI Words(RectTransform parent, string name, TextAlignmentOptions align)
        {
            var t = KitText.NewText(name, parent, "", 28f, KitLayout.Ink, align, host.Style);
            t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Ellipsis;
            var r = t.rectTransform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
            return t;
        }

        private Button MakeButton(string name)
        {
            var b = new Button { Box = MakeBox(area, name) };
            b.Cap = Part(b.Box.Root, "Key");
            b.Cap.anchorMin = b.Cap.anchorMax = b.Cap.pivot = new Vector2(0f, 0.5f);
            b.Key = KitCap.Make(b.Cap, host.Style);
            b.Text = Words(b.Box.Root, "Words", TextAlignmentOptions.Center);
            b.Text.color = Color.white;
            return b;
        }

        // ------------------------------------------------------------------ the room, and where the parts go in it

        /// <summary>The page's room for the block. The width counts the scrollbar whether it shows or not, so it stays put.</summary>
        private void Room(out float width, out float height)
        {
            width = host.ColumnWidth;
            height = 0f;
            var scroll = block ? block.GetComponentInParent<ScrollRect>() : null;
            if (!scroll) return;
            var view = ((RectTransform)scroll.transform).rect;
            float w = view.width;
            var sb = scroll.verticalScrollbar;
            if (sb) w -= ((RectTransform)sb.transform).rect.width + Mathf.Max(0f, scroll.verticalScrollbarSpacing);
            if (w > 10f) width = Mathf.Min(width, w);
            // The rows above and below count, but a long list under the wheel doesn't make it tiny: the page scrolls then.
            if (view.height > 10f) height = Mathf.Max(0.6f * view.height, view.height - host.OtherRows(spec)) - 2f * Edge;
        }

        private int Kind()
        {
            host.ViewKind(out bool split, out bool quarter, out bool low);
            return (split ? 1 : 0) + (quarter ? 2 : 0) + (low ? 4 : 0);
        }

        private bool RoomChanged()
        {
            Room(out float w, out float h);
            return Mathf.Abs(w - roomW) > 2f || Mathf.Abs(h - roomH) > 2f || Kind() != viewKind;
        }

        private void Arrange()
        {
            if (!area) return;
            Room(out roomW, out roomH);
            viewKind = Kind();
            laidCells = recent.Count;
            layout = KitWheelLayout.Of(roomW, roomH, (viewKind & 1) != 0, (viewKind & 2) != 0, (viewKind & 4) != 0, recent.Count);
            var at = layout;
            float s = at.Scale, outline = 8f * s;
            leastText = at.Squeezed ? host.HintSize : 0f;
            spec.CustomHeight = at.Height + 2f * Edge;
            area.sizeDelta = new Vector2(at.Width, at.Height);

            Shape(frame, at.Frame, outline, 22f * s);
            frame.Fill.color = FrameFill;
            Put(ring, at.Disc.X - 10f * s, at.Disc.Y - 10f * s, at.Disc.W + 20f * s, at.Disc.H + 20f * s);
            Put(discRect, at.Disc);
            dot.sizeDelta = new Vector2(52f * s, 52f * s);
            dotWhite.sizeDelta = new Vector2(44f * s, 44f * s);
            dotColour.sizeDelta = new Vector2(28f * s, 28f * s);

            Shape(bar, at.Bar, outline, at.Bar.W / 2f);
            bar.Fill.enabled = false;
            float across = at.Bar.W - 2f * outline;
            Put(topCap, outline, outline, across, across);
            Put(bottomCap, outline, at.Bar.H - outline - across, across, across);
            var track = Track();
            Put(strip, outline, track.Y - at.Bar.Y, across, track.H);
            marker.sizeDelta = new Vector2(at.Bar.W + 14f * s, 30f * s);
            markerWhite.anchorMin = Vector2.zero; markerWhite.anchorMax = Vector2.one;
            markerWhite.offsetMin = new Vector2(6f * s, 6f * s); markerWhite.offsetMax = new Vector2(-6f * s, -6f * s);

            Label(beforeLabel, at.BeforeLabel, options.BeforeText, TextSize(30f * s));
            Label(nowLabel, at.NowLabel, options.NowText, TextSize(30f * s));
            Shape(beforeBox, at.Before, outline, 18f * s);
            Shape(nowBox, at.Now, outline, 18f * s);
            arrow.gameObject.SetActive(at.Arrow.Shown);
            arrow.sizeDelta = new Vector2(at.Arrow.W, at.Arrow.H);
            arrow.anchoredPosition = new Vector2(at.Arrow.CentreX, -at.Arrow.CentreY);

            ArrangeCells(s);
            capsPad = host.PadActive();
            ArrangeButton(use, at.Use, options.UseText, capsPad ? "A" : "Enter", Green, s);
            ArrangeButton(backButton, at.Back, options.BackText, capsPad ? "B" : "Esc", FrameFill, s);
            Label(nameLine, at.Name, null, TextSize(40f * s));
        }

        private float TextSize(float scaled) => Mathf.Max(scaled, leastText);

        private static void Label(TextMeshProUGUI text, KitWheelRect at, string words, float size)
        {
            text.gameObject.SetActive(at.Shown);
            if (!at.Shown) return;
            float high = Mathf.Max(at.H, size * 1.3f);
            Put(text.rectTransform, at.X, at.Y - (high - at.H) / 2f, at.W, high);
            text.fontSize = size;
            if (words != null) text.text = GameFont.Clean(words);
        }

        private void ArrangeCells(float s)
        {
            var at = layout;
            while (cells.Count > at.Cells.Length)
            {
                var gone = cells[cells.Count - 1];
                UnityEngine.Object.DestroyImmediate(gone.Mark.Root.gameObject);
                UnityEngine.Object.DestroyImmediate(gone.Box.Root.gameObject);
                cells.RemoveAt(cells.Count - 1);
            }
            while (cells.Count < at.Cells.Length)
            {
                var mark = MakeBox(area, "Cell mark " + cells.Count);
                mark.Outline.color = Color.white;
                mark.Fill.color = Brown;
                cells.Add(new Cell { Mark = mark, Box = MakeBox(area, "Cell " + cells.Count) });
            }
            for (int i = 0; i < cells.Count; i++)
            {
                var r = at.Cells[i];
                Shape(cells[i].Mark, new KitWheelRect(r.X - 5f * s, r.Y - 5f * s, r.W + 10f * s, r.H + 10f * s), 5f * s, 17f * s);
                Shape(cells[i].Box, r, 7f * s, 13f * s);
            }

            bool shown = cells.Count > 0;
            cellsLabel.gameObject.SetActive(shown);
            cellsCap.gameObject.SetActive(shown);
            cellsNext.gameObject.SetActive(shown);
            if (!shown) return;
            var label = at.CellsLabel;
            float size = TextSize(28f * s), high = Mathf.Max(label.H, size * 1.3f), top = label.Y - (high - label.H) / 2f;
            cellsLabel.fontSize = size;
            cellsLabel.text = "Last colours";
            float words = Mathf.Ceil(cellsLabel.GetPreferredValues(cellsLabel.text).x) + 2f;
            // The cap's letters are 0.8 of the size it is asked for.
            var cap = KitCap.Fill(cellsKey, host.PadActive() ? "Y" : "Tab", Mathf.Max(28f * s, leastText / 0.8f));
            cellsNext.fontSize = TextSize(size * 0.85f);
            cellsNext.text = "next";
            float next = Mathf.Max(90f * s, Mathf.Ceil(cellsNext.GetPreferredValues(cellsNext.text).x) + 2f);
            // Short of room, the caption's box gives way, not its letters.
            if (leastText > 0f) words = Mathf.Min(words, Mathf.Max(1f, label.W - cap.x - next - 20f * s));
            Put(cellsLabel.rectTransform, label.X, top, words, high);
            Put(cellsCap, label.X + words + 12f * s, label.Y + (label.H - cap.y) / 2f, cap.x, cap.y);
            Put(cellsNext.rectTransform, label.X + words + cap.x + 20f * s, top, next, high);
        }

        private void ArrangeButton(Button b, KitWheelRect at, string words, string key, Color fill, float s)
        {
            Shape(b.Box, at, 7f * s, 18f * s);
            b.Box.Fill.color = fill;
            var cap = KitCap.Fill(b.Key, key, Mathf.Max(28f * s, leastText / 0.8f));
            b.Cap.sizeDelta = cap;
            b.Cap.anchoredPosition = new Vector2(14f * s, 0f);
            float from = 14f * s + cap.x + 6f * s;
            Put(b.Text.rectTransform, from, 0f, Mathf.Max(1f, at.W - from - 10f * s), at.H);
            b.Text.enableAutoSizing = true;
            b.Text.fontSizeMin = Mathf.Max(10f, leastText);
            b.Text.fontSizeMax = TextSize(32f * s);
            b.Text.text = GameFont.Clean(words ?? "");
        }

        /// <summary>The bar's shaded part, between its round ends: the light goes from 0 at its bottom to 1 at its top.</summary>
        private KitWheelRect Track()
        {
            var b = layout.Bar;
            float outline = 8f * layout.Scale, across = b.W - 2f * outline, end = outline + across / 2f;
            return new KitWheelRect(b.X + outline, b.Y + end, across, Mathf.Max(1f, b.H - 2f * end));
        }

        // ------------------------------------------------------------------ the colours

        private void Draw()
        {
            if (!disc || layout == null) return;
            int step = Mathf.RoundToInt(light * Lights);
            if (step != discStep)
            {
                discStep = step;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                bool first = shape == null;
                if (first) shape = KitColour.DiscShape(Size);   // once, for every wheel
                if (pixels == null) pixels = new byte[Size * Size * 4];
                KitColour.Disc(pixels, shape, step / (float)Lights);
                disc.LoadRawTextureData(pixels);
                disc.Apply(false);
                double ms = clock.Elapsed.TotalMilliseconds;
                if (!first && ms > SlowestDisc) SlowestDisc = ms;   // the first one is in the log, with the shape
                if (!timeLogged)
                {
                    timeLogged = true;
                    ModdingToolkitPlugin.LogSource?.LogInfo($"Kit: the colour wheel's disc ({Size}) was drawn in {ms:0.0} ms");
                }
            }
            KitColour.FromWheel(x, y, out float h, out float s);
            if (h != stripH || s != stripS)
            {
                stripH = h; stripS = s;
                if (shadePixels == null) shadePixels = new byte[Strip * 4];
                for (int i = 0; i < Strip; i++)
                {
                    KitColour.FromHsl(h, s, i / (Strip - 1f), out float r, out float g, out float b);
                    shadePixels[4 * i] = KitColour.Byte(r);
                    shadePixels[4 * i + 1] = KitColour.Byte(g);
                    shadePixels[4 * i + 2] = KitColour.Byte(b);
                    shadePixels[4 * i + 3] = 255;
                }
                shades.LoadRawTextureData(shadePixels);
                shades.Apply(false);
            }
            var solid = new Color32(now.r, now.g, now.b, 255);
            dot.anchoredPosition = new Vector2(x * layout.Disc.W / 2f, y * layout.Disc.W / 2f);
            dotColour.GetComponent<Image>().color = solid;
            var track = Track();
            marker.anchoredPosition = new Vector2(0f, -(track.Y - layout.Bar.Y + (1f - light) * track.H));
            beforeBox.Fill.color = new Color32(before.r, before.g, before.b, 255);
            nowBox.Fill.color = solid;

            int on = cellAt >= 0 ? cellAt : recent.FindIndex(c => Same(c, now));
            for (int i = 0; i < cells.Count && i < recent.Count; i++)
            {
                cells[i].Box.Fill.color = new Color32(recent[i].r, recent[i].g, recent[i].b, 255);
                cells[i].Mark.Root.gameObject.SetActive(i == on);
            }
            ShowName();
        }

        /// <summary>The mod's name for the colour, asked only when the colour changed (or the page was built again).</summary>
        private void ShowName()
        {
            if (named is Color32 was && Same(was, now)) return;
            named = now;
            var colour = now;
            string words = null;
            var name = options.Name;
            if (name != null) Callbacks.Guard(owner, "naming a colour", () => words = name(colour));
            nameLine.text = GameFont.Clean(words ?? $"#{colour.r:X2}{colour.g:X2}{colour.b:X2}");
        }

        private static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b;

        /// <summary>Puts the dot and the light where they were asked to and tells the mod when that's another colour.</summary>
        private void Set(float toX, float toY, float toLight)
        {
            KitColour.Inside(ref toX, ref toY);
            toLight = KitColour.Clamp01(toLight);
            if (toX == x && toY == y && toLight == light) return;
            x = toX; y = toY; light = toLight;
            cellAt = -1;
            KitColour.FromWheel(x, y, out float h, out float s);
            KitColour.FromHsl(h, s, light, out float r, out float g, out float b);
            Take(new Color32(KitColour.Byte(r), KitColour.Byte(g), KitColour.Byte(b), 255));
        }

        /// <summary>One of the last colours, exactly as it is, onto the wheel.</summary>
        private void Pick(int index)
        {
            if (index < 0 || index >= recent.Count) return;
            var c = recent[index];
            KitColour.ToHsl(c.r / 255f, c.g / 255f, c.b / 255f, out float h, out float s, out float l);
            KitColour.ToWheel(h, s, out x, out y);
            light = l;
            cellAt = index;
            Take(new Color32(c.r, c.g, c.b, 255));
        }

        /// <summary>The pad's Y and the keyboard's Tab: the next of the last colours, newest first, round at the end.</summary>
        private void Next()
        {
            if (!HasCells) return;
            // The first press starts from the colour on the wheel, so it always shows another one.
            int from = cellAt >= 0 ? cellAt : recent.FindIndex(c => Same(c, now));
            Pick((from + 1) % layout.Cells.Length);
        }

        private void Take(Color32 c)
        {
            bool other = !Same(c, now);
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
            if (KitInput.Down(KeyCode.Tab)) Next();
            float dx = Held(KeyCode.RightArrow) - Held(KeyCode.LeftArrow), dy = Held(KeyCode.UpArrow) - Held(KeyCode.DownArrow);
            float dl = Held(KeyCode.E) - Held(KeyCode.Q);
            float move = Speed * Time.unscaledDeltaTime;
            if (dx != 0f || dy != 0f || dl != 0f) Set(x + dx * move, y + dy * move, light + dl * move);
        }

        private static float Held(KeyCode k) => Input.GetKey(k) || KitInput.Down(k) ? 1f : 0f;

        private void Tick(KitHost h, bool onTop)
        {
            host = h;
            // The view can change while the wheel shows (a player joins): the parts move, the colour stays.
            if (layout != null && spec != null && !spec.Expired && (RoomChanged() || laidCells != recent.Count)) h.Redraw(spec);
            if (h.Wheel != this || !onTop) { pressed = false; Release(); return; }
            if (capsPad != h.PadActive()) { Arrange(); Draw(); }
            // A click on the plate moves the cursor off; the pad's cursor belongs on the wheel.
            if (cursor && h.Selected != cursor.gameObject && !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0)) h.Select(cursor.gameObject, false);
            Mouse();
            if (!left) Pad();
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
            if (KitInput.PadY(pc)) Next();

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

        // ------------------------------------------------------------------ the mouse

        /// <summary>The part at a point of the block (from its left and its top).</summary>
        private int PartAt(float px, float py)
        {
            if (layout.Disc.Holds(px, py)) return DiscPart;
            if (layout.Bar.Holds(px, py)) return BarPart;
            if (layout.Use.Holds(px, py)) return UsePart;
            if (layout.Back.Holds(px, py)) return BackPart;
            for (int i = 0; i < layout.Cells.Length; i++)
                if (layout.Cells[i].Holds(px, py)) return CellPart + i;
            return NoPart;
        }

        /// <summary>The button went down at this point: a drag on the disc or the bar starts, or a press on something to click.</summary>
        private void Down(float px, float py)
        {
            Release();
            int part = PartAt(px, py);
            drag = part == DiscPart || part == BarPart ? part : NoPart;
            held = drag == NoPart ? part : NoPart;
            if (drag == NoPart || !block) return;
            // The disc has no drag handler of its own, so the page would take the drag too and move along.
            var scroll = block.GetComponentInParent<ScrollRect>();
            if (scroll && scroll.vertical) { still = scroll; still.vertical = false; }
        }

        /// <summary>Nothing is held or dragged, and the page scrolls again.</summary>
        private void Release()
        {
            drag = held = NoPart;
            if (still) still.vertical = true;
            still = null;
        }

        private void Drag(float px, float py)
        {
            if (drag == DiscPart)
            {
                float radius = layout.Disc.W / 2f;
                Set((px - layout.Disc.CentreX) / radius, (layout.Disc.CentreY - py) / radius, light);
            }
            else if (drag == BarPart)
            {
                var track = Track();
                Set(x, y, (track.Bottom - py) / track.H);
            }
        }

        /// <summary>The button came up at this point: a click, when it went down on the same thing.</summary>
        private void Up(float px, float py)
        {
            int was = held;
            Release();
            if (was == NoPart || PartAt(px, py) != was) return;
            if (was == UsePart) Leave(true);
            else if (was == BackPart) Leave(false);
            else Pick(was - CellPart);
        }

        private void Mouse()
        {
            if (!area || layout == null) return;
            bool down = Input.GetMouseButtonDown(0), up = Input.GetMouseButtonUp(0);
            if (!down && !up && !Input.GetMouseButton(0)) { Release(); return; }
            var canvas = block.GetComponentInParent<Canvas>();
            if (!canvas) return;
            var cam = CameraOf(canvas);
            var mouse = (Vector2)Input.mousePosition;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(area, mouse, cam, out var local)) return;
            float px = local.x - area.rect.xMin, py = area.rect.yMax - local.y;
            if (down)
            {
                var scroll = block.GetComponentInParent<ScrollRect>();
                if (scroll && scroll.viewport && !RectTransformUtility.RectangleContainsScreenPoint(scroll.viewport, mouse, cam)) return;
                Down(px, py);
            }
            Drag(px, py);
            if (up && !left) Up(px, py);
        }

        /// <summary>
        /// The test seam: a click on "disc" (<paramref name="fx"/> and <paramref name="fy"/> from its middle, 1 the rim, y up),
        /// "bar" (<paramref name="fx"/> the light, 0 to 1), "cell" (number <paramref name="fx"/>), "use" or "back", through the
        /// hit tests the mouse's clicks take.
        /// </summary>
        internal bool Click(string part, float fx, float fy)
        {
            if (layout == null || left) return false;
            KitWheelRect r;
            float px, py;
            switch (part)
            {
                case "disc": px = layout.Disc.CentreX + fx * layout.Disc.W / 2f; py = layout.Disc.CentreY - fy * layout.Disc.W / 2f; break;
                case "bar": var track = Track(); px = track.CentreX; py = track.Bottom - KitColour.Clamp01(fx) * track.H; break;
                case "cell":
                    if (fx < 0f || (int)fx >= layout.Cells.Length) return false;
                    r = layout.Cells[(int)fx]; px = r.CentreX; py = r.CentreY; break;
                case "use": px = layout.Use.CentreX; py = layout.Use.CentreY; break;
                case "back": px = layout.Back.CentreX; py = layout.Back.CentreY; break;
                default: return false;
            }
            Down(px, py);
            if (drag == NoPart && held == NoPart) return false;
            Drag(px, py);
            Up(px, py);
            return true;
        }

        /// <summary>The test seam: the layout in a line.</summary>
        internal string Describe()
        {
            if (layout == null) return "not laid out";
            var scroll = block ? block.GetComponentInParent<ScrollRect>() : null;
            float page = scroll ? ((RectTransform)scroll.transform).rect.height : 0f;
            return FormattableString.Invariant($"disc={layout.Disc.W:0} cells={layout.Cells.Length} scale={layout.Scale:0.00} block={layout.Width:0}x{layout.Height:0} room={roomW:0}x{roomH:0} page={page:0} view={viewKind} ms={SlowestDisc:0.0}");
        }

        internal static Camera CameraOf(Canvas canvas)
        {
            var root = canvas.rootCanvas;
            return root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
        }

        internal override void Gone()
        {
            if (host != null && host.Wheel == this) host.Wheel = null;
            Release();
            if (disc) UnityEngine.Object.Destroy(disc);
            if (shades) UnityEngine.Object.Destroy(shades);
            disc = shades = null;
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

        private static Sprite CircleSprite()
        {
            if (circle) return circle;
            circle = Drawn(256, (px, py) => new Color(1f, 1f, 1f, Mathf.Clamp01(127.5f - Mathf.Sqrt((px - 128f) * (px - 128f) + (py - 128f) * (py - 128f)))));
            return circle;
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
