using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// The squares of <see cref="MenuPage.AddSwatches"/>, a custom block: a Button each, so the pad, Enter and a click press
    /// them and the block's lines give the cursor its way. The cursor is read from the host, so each player has their own.
    /// </summary>
    internal sealed class KitSwatches : KitBlockState
    {
        private const float Cell = 48f, Gap = 6f, Pad = 4f;
        private static readonly Color Rim = new Color(0.08f, 0.05f, 0.02f, 1f);
        private static Sprite tickSprite;

        private sealed class Swatch
        {
            internal RectTransform Root;
            internal Image Frame, Fill, Tick;
            internal Button Button;
        }

        private readonly List<Swatch> cells = new List<Swatch>();
        private List<Color32> colours;
        private Action<int> pick;
        private MenuSwatchOptions options;
        private PluginBase owner;
        private string key;                   // the row's key, as the mod gave it
        private RectTransform block;
        private float width = -1f;
        private int cursorAt = -1, mouseAt = -1, focus = -1;
        private Vector3 lastMouse;

        internal static float Height(int lines) => lines * Cell + (lines - 1) * Gap + 2f * Pad;

        internal static void Wire(RowSpec spec, List<Color32> colours, Action<int> onPick, MenuSwatchOptions options)
        {
            spec.CustomCreate = rt => spec.CustomState = new KitSwatches { block = rt, lastMouse = Input.mousePosition };
            spec.CustomUpdate = rt =>
            {
                if (!(spec.CustomState is KitSwatches s)) return;
                s.owner = spec.Owner;
                s.key = spec.Label;
                s.colours = colours; s.pick = onPick; s.options = options;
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

        private void Pick(int index)
        {
            if (pick != null && index < cells.Count) Callbacks.Guard(owner, "a colour pick", () => pick(index));
        }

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
            float size = Mathf.Floor(Mathf.Min(Cell, (room - (columns - 1) * Gap) / columns));
            float left = Mathf.Floor((room - (columns * size + (columns - 1) * Gap)) / 2f);
            for (int i = 0; i < cells.Count; i++)
            {
                var r = cells[i].Root;
                r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
                r.sizeDelta = new Vector2(size, size);
                r.anchoredPosition = new Vector2(left + (i % columns) * (size + Gap), -Pad - (i / columns) * (size + Gap));
            }
        }

        private void Tick(KitHost h, bool onTop)
        {
            if (!block) return;
            var host = h;
            if (Mathf.Abs(block.rect.width - width) > 0.5f) Place();
            var selected = host.Selected;
            int cursor = -1;
            for (int i = 0; i < cells.Count; i++) if (selected && cells[i].Root && cells[i].Root.gameObject == selected) { cursor = i; break; }
            int mouse = mouseAt;
            if (KitInput.HoverFed(host.Pc, key, out int fed)) mouse = fed >= 0 && fed < cells.Count ? fed : -1;
            else if (onTop && Input.mousePosition != lastMouse) mouse = UnderMouse();
            lastMouse = Input.mousePosition;
            // The last one to move says where the focus is; when it left the squares, the other one has it if it's on one.
            int now = focus;
            if (cursor != cursorAt) now = cursor >= 0 ? cursor : mouse;
            else if (mouse != mouseAt) now = mouse >= 0 ? mouse : cursor;
            cursorAt = cursor;
            mouseAt = mouse;
            if (now >= cells.Count) now = -1;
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
