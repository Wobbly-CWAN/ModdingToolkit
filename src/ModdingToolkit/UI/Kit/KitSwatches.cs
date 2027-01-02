using System;
using System.Collections.Generic;
using BepInEx;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// The squares of <see cref="MenuPage.AddSwatches"/>, a custom block: a Button each, so the pad, Enter and a click press
    /// them and the block's lines give the cursor its way. The cursor is read from the host, so each player has their own.
    /// With <see cref="MenuSwatchOptions.Side"/>, tiles stand beside them at the height of lines 1, 3 and 5, which is what
    /// puts each on a line with its squares.
    /// </summary>
    internal sealed class KitSwatches : KitBlockState
    {
        internal const int MostSide = 3;
        private const float Cell = 48f, Gap = 6f, Pad = 4f;
        // With the column beside them.
        private const float SideCellWidth = 40f, SideCellHeight = 44f, SidePad = 10f, SideLeft = 4f, SideGap = 14f, SideWidth = 150f, SideEdge = 4f;
        private const float TileHeight = 60f, TileRim = 3f, IconSize = 40f, IconLeft = 8f, TextRight = 6f, TextSize = 22f;
        private const int OnTile = -2;   // the cursor is on a tile, not on a square
        private static readonly Color Rim = new Color(0.08f, 0.05f, 0.02f, 1f);
        private static Sprite tickSprite;

        private sealed class Swatch
        {
            internal RectTransform Root;
            internal Image Frame, Fill, Tick;
            internal Button Button;
        }

        internal sealed class Tile
        {
            internal RectTransform Root;
            internal Image Frame, Icon;
            internal Button Button;
            internal TextMeshProUGUI Text;
            internal string Label;
        }

        private readonly List<Swatch> cells = new List<Swatch>();
        private readonly List<Tile> tiles = new List<Tile>();
        internal IReadOnlyList<Tile> Tiles => tiles;
        private List<MenuSwatchAction> side;
        private KitHost host;
        private TMP_Text styled;   // the style the tiles' texts have
        private int tileAt = -1;
        private List<Color32> colours;
        private Action<int> pick;
        private MenuSwatchOptions options;
        private PluginBase owner;
        private string key;                   // the row's key, as the mod gave it
        private RectTransform block;
        private float width = -1f;
        private int cursorAt = -1, mouseAt = -1, focus = -1;
        private Vector3 lastMouse;

        /// <summary>The block's height for so many lines of squares and so many tiles beside them.</summary>
        internal static float Height(int lines, int tiles)
        {
            if (tiles == 0) return lines * Cell + (lines - 1) * Gap + 2f * Pad;
            lines = Math.Max(lines, 2 * tiles - 1);   // the last tile's line
            return lines * SideCellHeight + (lines - 1) * Gap + 2f * SidePad;
        }

        internal static void Wire(RowSpec spec, List<Color32> colours, Action<int> onPick, MenuSwatchOptions options, List<MenuSwatchAction> side)
        {
            spec.CustomCreate = rt => spec.CustomState = new KitSwatches { block = rt, lastMouse = Input.mousePosition };
            spec.CustomUpdate = rt =>
            {
                if (!(spec.CustomState is KitSwatches s)) return;
                s.owner = spec.Owner;
                s.key = spec.Label;
                s.colours = colours; s.pick = onPick; s.options = options; s.side = side;
                s.Draw();
            };
            spec.CustomTick = (host, rt, onTop) => (spec.CustomState as KitSwatches)?.Tick(host, onTop);
        }

        private void Draw()
        {
            while (cells.Count > colours.Count)
            {
                var last = cells[cells.Count - 1];
                if (last.Root) UnityEngine.Object.DestroyImmediate(last.Root.gameObject);
                cells.RemoveAt(cells.Count - 1);
            }
            while (cells.Count < colours.Count) cells.Add(Make(cells.Count));
            for (int i = 0; i < cells.Count; i++) cells[i].Fill.color = new Color32(colours[i].r, colours[i].g, colours[i].b, 255);
            while (tiles.Count > side.Count)
            {
                var last = tiles[tiles.Count - 1];
                if (last.Root) UnityEngine.Object.DestroyImmediate(last.Root.gameObject);
                tiles.RemoveAt(tiles.Count - 1);
            }
            while (tiles.Count < side.Count) tiles.Add(MakeTile(tiles.Count));
            for (int i = 0; i < tiles.Count; i++)
            {
                var t = tiles[i];
                t.Label = side[i].Label ?? "";
                t.Text.text = t.Label;
                var sprite = side[i].Icon?.Sprite;
                t.Icon.sprite = sprite;
                t.Icon.enabled = sprite;
            }
            Place();
            Show();
        }

        private Swatch Make(int index)
        {
            var c = new Swatch { Root = KitText.NewUI("Swatch " + index, block) };
            c.Frame = c.Root.gameObject.AddComponent<Image>();
            var rim = KitText.NewUI("Rim", c.Root).gameObject.AddComponent<Image>();
            KitText.Stretch(rim.rectTransform, 3f, 3f, 3f, 3f);
            rim.color = Rim; rim.raycastTarget = false;
            c.Fill = KitText.NewUI("Colour", c.Root).gameObject.AddComponent<Image>();
            KitText.Stretch(c.Fill.rectTransform, 5f, 5f, 5f, 5f);
            c.Fill.raycastTarget = false;
            c.Tick = KitText.NewUI("Tick", c.Root).gameObject.AddComponent<Image>();
            KitText.Stretch(c.Tick.rectTransform, 11f, 11f, 11f, 11f);
            c.Tick.sprite = TickSprite(); c.Tick.preserveAspect = true; c.Tick.raycastTarget = false;
            c.Button = c.Root.gameObject.AddComponent<Button>();
            c.Button.transition = Selectable.Transition.None;
            c.Button.targetGraphic = c.Frame;
            c.Button.onClick.AddListener(GameDelegate.Ui(() => Pick(index)));
            return c;
        }

        private Tile MakeTile(int index)
        {
            var t = new Tile { Root = KitText.NewUI("Tile " + index, block) };
            t.Frame = t.Root.gameObject.AddComponent<Image>();
            t.Frame.color = Rim;
            var fill = KitText.NewUI("Fill", t.Root).gameObject.AddComponent<Image>();
            KitText.Stretch(fill.rectTransform, TileRim, TileRim, TileRim, TileRim);
            fill.color = KitLayout.FieldFill; fill.raycastTarget = false;
            t.Icon = KitText.NewUI("Icon", t.Root).gameObject.AddComponent<Image>();
            var ir = t.Icon.rectTransform;
            ir.anchorMin = ir.anchorMax = ir.pivot = new Vector2(0f, 0.5f);
            ir.sizeDelta = new Vector2(IconSize, IconSize);
            ir.anchoredPosition = new Vector2(IconLeft, 0f);
            t.Icon.preserveAspect = true; t.Icon.raycastTarget = false;
            t.Text = KitText.NewText("Text", t.Root, "", TextSize, KitLayout.Paper, TextAlignmentOptions.Left, styled);
            KitText.Stretch(t.Text.rectTransform, IconLeft + IconSize + IconLeft, 0f, TextRight, 0f);
            t.Text.maxVisibleLines = 2;
            t.Text.overflowMode = TextOverflowModes.Ellipsis;
            t.Button = t.Root.gameObject.AddComponent<Button>();
            t.Button.transition = Selectable.Transition.None;
            t.Button.targetGraphic = t.Frame;
            t.Button.onClick.AddListener(GameDelegate.Ui(() => PressTile(index)));
            return t;
        }

        private void PressTile(int index)
        {
            if (side == null || index >= side.Count) return;
            if (!TakeKeptText(tiles[index].Root)) return;
            var action = side[index];
            if (action.SubPage != null)
            {
                if (host != null && host.HasPage) Callbacks.Guard(owner, $"opening '{action.Label}'", () => host.OpenFrom(owner, action.Label, action.SubPage, tiles[index].Root.gameObject));
            }
            else if (action.OnPress != null) Callbacks.Guard(owner, $"'{action.Label}'", action.OnPress);
        }

        /// <summary>Up and down go from tile to tile; from the first up and from the last down stay as the block's lines gave them.</summary>
        internal override void Wire(Action<Selectable, Navigation> set)
        {
            for (int i = 0; i < tiles.Count; i++)
            {
                var b = tiles[i].Button;
                if (!b) continue;
                var nav = b.navigation;
                if (i > 0 && tiles[i - 1].Button) nav.selectOnUp = tiles[i - 1].Button;
                if (i < tiles.Count - 1 && tiles[i + 1].Button) nav.selectOnDown = tiles[i + 1].Button;
                set(b, nav);
            }
        }

        internal override int NumberOf(GameObject control) => tiles.FindIndex(t => t.Root && t.Root.gameObject == control);

        internal override GameObject Control(int number) =>
            number >= 0 && number < tiles.Count && tiles[number].Root ? tiles[number].Root.gameObject : null;

        private void Pick(int index)
        {
            if (pick != null && index < cells.Count && TakeKeptText(cells[index].Root)) Callbacks.Guard(owner, "a colour pick", () => pick(index));
        }

        private bool TakeKeptText(RectTransform control) =>
            host == null || !control || (host.TakeKeptText(host.ViewOf(control.gameObject)?.Spec) && control);

        internal bool Press(int index)
        {
            if (index < 0 || index >= cells.Count || !cells[index].Button) return false;
            cells[index].Button.onClick.Invoke();
            return true;
        }

        private void Place()
        {
            if (!block) return;
            int columns = Mathf.Clamp(options.Columns, 1, 16);
            width = block.rect.width;
            float room = width > 1f ? width : 453f;
            bool beside = tiles.Count > 0;
            float w, h, left, top;
            if (beside)
            {
                w = KitGridMath.CellWidth(room - SideWidth - SideGap, columns, SideCellWidth, Gap);
                h = SideCellHeight; left = SideLeft; top = SidePad;
            }
            else
            {
                w = h = KitGridMath.CellWidth(room, columns, Cell, Gap);
                left = Mathf.Floor((room - (columns * w + (columns - 1) * Gap)) / 2f);
                top = Pad;
            }
            for (int i = 0; i < cells.Count; i++)
                Put(cells[i].Root, left + (i % columns) * (w + Gap), top + (i / columns) * (h + Gap), w, h);
            float x = left + columns * w + (columns - 1) * Gap + SideGap;
            for (int i = 0; i < tiles.Count; i++)
                Put(tiles[i].Root, x, SidePad + 2 * i * (SideCellHeight + Gap) + (SideCellHeight - TileHeight) / 2f, Mathf.Max(1f, room - SideEdge - x), TileHeight);
        }

        private static void Put(RectTransform r, float x, float y, float width, float height)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
            r.sizeDelta = new Vector2(width, height);
            r.anchoredPosition = new Vector2(x, -y);
        }

        private void Tick(KitHost h, bool onTop)
        {
            if (!block) return;
            host = h;
            if (tiles.Count > 0 && styled != host.Style)
            {
                // The game's font: the style isn't known where the block is made.
                styled = host.Style;
                foreach (var t in tiles) KitText.Style(t.Text, styled, TextSize);
            }
            if (Mathf.Abs(block.rect.width - width) > 0.5f) Place();
            var selected = host.Selected;
            int cursor = -1;
            for (int i = 0; i < cells.Count; i++) if (selected && cells[i].Root && cells[i].Root.gameObject == selected) { cursor = i; break; }
            tileAt = -1;
            for (int i = 0; i < tiles.Count; i++) if (selected && tiles[i].Root && tiles[i].Root.gameObject == selected) { tileAt = i; break; }
            if (tileAt >= 0) cursor = OnTile - tileAt;   // each its own number, so a step from tile to tile is a move too
            int mouse = mouseAt;
            if (KitInput.HoverFed(host.Pc, key, out int fed)) mouse = fed >= 0 && fed < cells.Count ? fed : -1;
            else if (onTop && Input.mousePosition != lastMouse) mouse = UnderMouse();
            lastMouse = Input.mousePosition;
            // The last one to move says where the focus is; when it left the squares, the other one has it if it's on one.
            int now = focus;
            if (cursor != cursorAt) now = cursor >= 0 ? cursor : cursor <= OnTile ? -1 : mouse;   // a tile isn't a colour
            else if (mouse != mouseAt) now = mouse >= 0 ? mouse : cursor;
            cursorAt = cursor;
            mouseAt = mouse;
            if (now >= cells.Count || now < 0) now = -1;
            if (now != focus)
            {
                focus = now;
                if (focus < 0) Leave();
                else if (options.OnFocus != null) { int at = focus; Callbacks.Guard(owner, "a colour's focus", () => options.OnFocus(at)); }
            }
            Show();
        }

        private void Show()
        {
            int chosen = -1;
            if (options.Selected != null) Callbacks.Guard(owner, "the chosen colour", () => chosen = options.Selected());
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                if (!c.Root) continue;
                c.Frame.color = i == cursorAt || i == focus ? Color.white : Rim;
                if (c.Tick.gameObject.activeSelf != (i == chosen)) c.Tick.gameObject.SetActive(i == chosen);
            }
            for (int i = 0; i < tiles.Count; i++)
                if (tiles[i].Root) tiles[i].Frame.color = i == tileAt ? Color.white : Rim;
        }

        private int UnderMouse()
        {
            var canvas = block.GetComponentInParent<Canvas>();
            if (!canvas) return -1;
            var cam = KitColourWheel.CameraOf(canvas);
            var scroll = block.GetComponentInParent<ScrollRect>();
            var mouse = (Vector2)Input.mousePosition;
            if (scroll && scroll.viewport && !RectTransformUtility.RectangleContainsScreenPoint(scroll.viewport, mouse, cam)) return -1;
            for (int i = 0; i < cells.Count; i++)
                if (cells[i].Root && RectTransformUtility.RectangleContainsScreenPoint(cells[i].Root, mouse, cam)) return i;
            return -1;
        }

        private void Leave()
        {
            if (options?.OnLeave != null) Callbacks.Guard(owner, "leaving the colours", () => options.OnLeave());
        }

        internal override void Gone()
        {
            if (focus < 0) return;
            focus = -1;
            Leave();
        }

        internal static Sprite TickSprite()
        {
            if (tickSprite) return tickSprite;
            tickSprite = KitColourWheel.Drawn(48, (x, y) =>
            {
                float d = Mathf.Min(Line(x, y, 10f, 25f, 20f, 14f), Line(x, y, 20f, 14f, 39f, 35f));
                var c = d <= 4f ? Color.white : Rim;
                c.a = Mathf.Clamp01(7.5f - d);
                return c;
            });
            return tickSprite;
        }

        /// <summary>The distance from a point to a piece of a line.</summary>
        internal static float Line(float x, float y, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            float t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy));
            float ex = x - ax - t * dx, ey = y - ay - t * dy;
            return Mathf.Sqrt(ex * ex + ey * ey);
        }
    }
}
