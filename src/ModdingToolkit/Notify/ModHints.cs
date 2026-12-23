using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>One entry of <see cref="ModHints"/>: a button and what it does.</summary>
    public sealed class ModHint
    {
        /// <summary>An empty <paramref name="text"/> puts the button right before the next one, so two can share a text.</summary>
        public ModHint(ModFlyButton button, string text)
        {
            Button = button;
            Text = text ?? "";
        }

        /// <summary>The button.</summary>
        public ModFlyButton Button { get; }

        /// <summary>What it does.</summary>
        public string Text { get; }
    }

    /// <summary>
    /// A title and the buttons that work right now, at the bottom of one local player's view: the pad's glyphs while a pad is
    /// in use, else key names. One per player: the last call wins. Cleared when the world unloads. Main thread.
    /// </summary>
    public static class ModHints
    {
        /// <summary>Shows or updates it (cheap to call every frame), with a dot in the middle of the view when <paramref name="dot"/>.</summary>
        public static void Set(PluginBase mod, ModPlayer player, string title, IList<ModHint> hints, bool dot) =>
            Callbacks.Guard(mod, "ModHints.Set", () => HintsFeature.Set(mod, player, title, hints, dot));

        /// <summary>Takes it away, if this mod's is the one showing.</summary>
        public static void Clear(PluginBase mod, ModPlayer player) =>
            Callbacks.Guard(mod, "ModHints.Clear", () => HintsFeature.Clear(mod, player));
    }

    /// <summary>
    /// Behind <see cref="ModHints"/>. Drawn under the same per-player canvas as <see cref="NotifyView"/>, from the plugin's
    /// Update (no component of its own).
    /// </summary>
    internal static class HintsFeature
    {
        private const float Margin = 40f, Bottom = 40f, LineSize = 32f, TitleSize = 40f, LineHeight = 50f;
        private const string Gap = "\u00A0\u00A0\u00A0";

        private static readonly string[] Keys = { "Left click", "Right click", "F", "C", "Wheel down", "Wheel up", "Shift + Wheel up", "Shift + Wheel down" };
        private static readonly string[] PadCaps = { "A", "B", "X", "Y", "D-pad left", "D-pad right", "D-pad up", "D-pad down" };

        private sealed class Bar
        {
            internal object Controller;
            internal string Guid, Title;
            internal ModHint[] Hints;
            internal bool Dot, Dirty = true, Pad;
            internal float Width = -1f;
            internal GameObject Root;
            internal TextMeshProUGUI TitleText, Line;
            internal GameObject DotObject;
        }

        private static readonly Dictionary<object, Bar> Bars = new Dictionary<object, Bar>();
        private static Sprite dotSprite;
        private static int errors;

        internal static void Init() => WorldEvents.UnloadingHandlers += _ =>
        {
            foreach (var bar in Bars.Values) Remove(bar);
            Bars.Clear();
        };

        internal static void Set(PluginBase mod, ModPlayer player, string title, IList<ModHint> hints, bool dot)
        {
            if (player == null || !player.IsLocal || !player.IsValid) return;
            var key = GameRef.Key(player.GameController);
            if (!Bars.TryGetValue(key, out var bar)) Bars[key] = bar = new Bar { Controller = player.GameController };
            title = NotifyFeature.CleanText(title);
            var list = (hints ?? new ModHint[0]).Where(h => h != null).Select(h => new ModHint(h.Button, NotifyFeature.CleanText(h.Text))).ToArray();
            string guid = NotifyFeature.Guid(mod);
            if (bar.Guid == guid && bar.Title == title && bar.Dot == dot && Same(bar.Hints, list)) return;
            bar.Guid = guid;
            bar.Title = title;
            bar.Hints = list;
            bar.Dot = dot;
            bar.Dirty = true;
        }

        private static bool Same(ModHint[] a, ModHint[] b) =>
            a != null && a.Length == b.Length && !a.Where((h, i) => h.Button != b[i].Button || h.Text != b[i].Text).Any();

        internal static void Clear(PluginBase mod, ModPlayer player)
        {
            if (player == null || !player.IsLocal || player.GameController == null) return;
            var key = GameRef.Key(player.GameController);
            if (!Bars.TryGetValue(key, out var bar) || bar.Guid != NotifyFeature.Guid(mod)) return;
            Remove(bar);
            Bars.Remove(key);
        }

        private static void Remove(Bar bar)
        {
            if (bar.Root) UnityEngine.Object.Destroy(bar.Root);
            bar.Root = null;
        }

        internal static void Tick()
        {
            if (Bars.Count == 0) return;
            foreach (var kv in Bars.ToList())
            {
                try
                {
                    if (!NotifyGame.Alive(kv.Value.Controller)) { Remove(kv.Value); Bars.Remove(kv.Key); continue; }
                    Draw(kv.Value);
                }
                catch (Exception e)
                {
                    if (errors++ < 10) ModdingToolkitPlugin.LogSource?.LogWarning("[hints] drawing failed: " + e);
                }
            }
        }

        private static void Draw(Bar bar)
        {
            if (!bar.Root && !Build(bar)) return;
            var pc = (PlayerController)bar.Controller;
            var rp = pc.GetPlayerControllerInputManager()?.GetRewiredPlayer();
            var last = rp == null ? null : GameInput.LastActive(rp);
            bool pad = last != null ? last.type == ControllerType.Joystick : rp != null && !rp.controllers.hasKeyboard;
            float width = ((RectTransform)bar.Root.transform).rect.width;
            if (!bar.Dirty && pad == bar.Pad && width == bar.Width) return;
            bar.Pad = pad;
            bar.Width = width;
            bar.Dirty = false;

            bar.TitleText.text = bar.Title;
            bar.TitleText.gameObject.SetActive(bar.Title.Length > 0);
            bar.DotObject.SetActive(bar.Dot);

            TMP_SpriteAsset asset = null;
            string line = pad ? Glyphs(bar.Hints, rp, out asset) : null;
            if (line == null) line = Line(bar.Hints, i => Cap((pad ? PadCaps : Keys)[i]));
            bar.Line.gameObject.SetActive(line.Length > 0);
            bar.Line.spriteAsset = asset;
            bar.Line.text = line;
            // One line, never wrapped: shrunk when it's wider than the view.
            float wanted = line.Length > 0 ? bar.Line.GetPreferredValues(line).x : 0f;
            float room = width - 2 * Margin;
            float scale = wanted > room && room > 0f ? room / wanted : 1f;
            bar.Line.rectTransform.sizeDelta = new Vector2(Mathf.Max(wanted + 4f, 10f), LineHeight);
            bar.Line.rectTransform.localScale = new Vector3(scale, scale, 1f);
        }

        private static string Line(ModHint[] hints, Func<int, string> button)
        {
            var s = new StringBuilder();
            for (int n = 0; n < hints.Length; n++)
            {
                int i = (int)hints[n].Button;
                if ((uint)i >= (uint)FlyButtonState.Count) continue;
                s.Append(button(i));
                if (hints[n].Text.Length == 0) continue;
                s.Append(" <noparse>").Append(hints[n].Text.Replace("</noparse>", "")).Append("</noparse>");
                if (n < hints.Length - 1) s.Append(Gap);
            }
            return s.ToString();
        }

        /// <summary>The line with the pad's glyphs, or null when the game has none for it (then plain caps).</summary>
        private static string Glyphs(ModHint[] hints, Player rp, out TMP_SpriteAsset asset)
        {
            asset = null;
            if (rp == null || hints.Length == 0) return null;
            try
            {
                string s = InputGlyphs.ReplaceActionTextWithGlypths(Line(hints, i => "<action=" + FlyInput.Actions[i] + ">"), rp, out asset);
                if (!string.IsNullOrEmpty(s) && asset && !s.Contains("<sprite=-1>") && !s.Contains("<action=")) return s;
            }
            catch (Exception) { }
            asset = null;
            return null;
        }

        private static string Cap(string name) => "<mark=#00000080><b>\u00A0" + name + "\u00A0</b></mark>";

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Build(Bar bar)
        {
            var parent = NotifyGame.OverlayParent(bar.Controller);
            if (!parent) return false;
            var root = GameTypes.NewObject($"ModHints P{NotifyGame.LocalId(bar.Controller) + 1}{ButtonCloner.Suffix}", typeof(RectTransform));
            root.layer = parent.gameObject.layer;
            var rt = (RectTransform)root.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            rt.SetAsLastSibling();

            bar.Line = Text(rt, "Hints", LineSize, Bottom);
            bar.Line.richText = true;
            bar.TitleText = Text(rt, "Title", TitleSize, Bottom + LineHeight);
            bar.TitleText.rectTransform.sizeDelta = new Vector2(1200f, LineHeight);

            var dot = GameTypes.NewObject("Dot", typeof(RectTransform));
            dot.layer = root.layer;
            var d = (RectTransform)dot.transform;
            d.SetParent(rt, false);
            d.anchorMin = d.anchorMax = d.pivot = new Vector2(0.5f, 0.5f);
            d.anchoredPosition = Vector2.zero;
            d.sizeDelta = new Vector2(10f, 10f);
            var image = dot.AddComponent<Image>();
            image.sprite = DotSprite();
            image.raycastTarget = false;
            bar.DotObject = dot;

            bar.Root = root;
            bar.Dirty = true;
            return true;
        }

        private static TextMeshProUGUI Text(RectTransform parent, string name, float size, float y)
        {
            var go = GameTypes.NewObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = NotifyGame.Font();
            t.fontSize = size;
            t.richText = false;
            t.raycastTarget = false;
            t.alignment = TextAlignmentOptions.Bottom;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Overflow;
            t.color = Color.white;
            var outline = NotifyView.OutlineMaterial(t.font);
            if (outline) t.fontSharedMaterial = outline;
            var r = t.rectTransform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0f);
            r.anchoredPosition = new Vector2(0f, y);
            return t;
        }

        // A white dot, 6 of the 10 units across, in a dark rim.
        private static Sprite DotSprite()
        {
            if (dotSprite) return dotSprite;
            const int Size = 40;
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float dx = x + 0.5f - Size / 2f, dy = y + 0.5f - Size / 2f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    var c = r <= 12f ? Color.white : new Color(0.08f, 0.05f, 0.02f, 0.85f);
                    c.a *= Mathf.Clamp01(Size / 2f - r);
                    texture.SetPixel(x, y, c);
                }
            texture.Apply();
            GameAssets.Keep(texture);
            dotSprite = GameAssets.Keep(Sprite.Create(texture, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f), 100f));
            return dotSprite;
        }
    }
}
