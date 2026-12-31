using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// A title and the buttons that work right now, at the bottom of one local player's view, beside the minimap: the pad's glyphs while a pad is
    /// in use, else the game's pictures of mouse and keys (words when it has none). A title alone works: pass an empty list. One per player: the last call wins. Cleared when the world unloads. Main thread.
    /// </summary>
    public static class ModHints
    {
        /// <summary>Shows or updates it (cheap to call every frame), with a dot in the middle of the view when <paramref name="dot"/>.</summary>
        public static void Set(PluginBase mod, ModPlayer player, string title, IList<ModHint> hints, bool dot) =>
            Callbacks.Guard(mod, "ModHints.Set", () => HintsFeature.Set(mod, player, title, hints, dot));

        /// <summary>
        /// A square of <paramref name="color"/> beside the middle of the view (a colour picked from the world), and the dot, if
        /// any, becomes a ring with an open middle, so the middle stays readable. Null takes the square away. It goes with the
        /// hints: <see cref="Clear"/>, or another mod's <see cref="Set"/>. (0.7.0)
        /// </summary>
        public static void SetSwatch(PluginBase mod, ModPlayer player, Color32? color) =>
            Callbacks.Guard(mod, "ModHints.SetSwatch", () => HintsFeature.SetSwatch(mod, player, color));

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
        // By ModFlyButton. The pictures are the game's own; null: this button has none here and is
        // left out.
        private static readonly string[] PadPictures = { "A", "B", "X", "Y", "LB", "RB", "Dpad_Up", "Dpad_Down", "LT", "RT", "Dpad_Left", "Dpad_Right", "Right_Stick_Click", "Y", "Left_Stick", "Dpad", "Dpad" };
        private static readonly string[] PadWords = { "A", "B", "X", "Y", "LB", "RB", "Up", "Down", "LT", "RT", "Left", "Right", "Right stick click", "Y", "Left stick", "D-pad", null };
        private static readonly string[][] KeyPictures =
        {
            new[] { "Mouse_Left" }, new[] { "Mouse_Right" }, new[] { "F" }, new[] { "C" }, null, new[] { "Mouse_Middle" },
            null, new[] { "Ctrl", "Mouse_Middle" }, new[] { "Q" }, new[] { "E" }, new[] { "Ctrl", "Z" }, new[] { "Ctrl", "Y" },
            new[] { "X" }, new[] { "Tab" },
            new[] { "W", "A", "S", "D" }, new[] { "Arrow_Left", "Arrow_Up", "Arrow_Down", "Arrow_Right" }, new[] { "Shift", "Mouse_Middle" },
        };
        private static readonly string[] KeyWords = { "Click", "Right click", "F", "C", null, "Wheel", null, "Ctrl + wheel", "Q", "E", "Ctrl + Z", "Ctrl + Y", "X", "Tab", "WASD", "Arrows", "Shift + wheel" };
        private const string PadSet = "XboxOne_", KeySet = "Keyboard_White_";

        private sealed class Bar
        {
            internal object Controller;
            internal string Guid, Title;
            internal ModHint[] Hints;
            internal string GivenTitle;    // as Set got them, before cleaning: compared on every call
            internal ModHint[] Given;
            internal bool Dot, Dirty = true, Pad;
            internal float Width = -1f, Unit, MinimapRight, NextLook;
            internal int LastController = -1;
            internal GameObject Root;
            internal RectTransform Minimap;
            internal TextMeshProUGUI TitleText;
            internal RectTransform DotRect;
            internal Color32? Swatch;
            internal Image SwatchRim, SwatchFill, Ring;
            internal readonly List<TextMeshProUGUI> Texts = new List<TextMeshProUGUI>();
            internal readonly List<Image> Pictures = new List<Image>(), Backs = new List<Image>();
            internal readonly List<Cap> Caps = new List<Cap>();
            internal float RetryAt;   // a key square stands in for a picture the game hasn't loaded yet; 0: none
            // For the self-test, in pixels of the screen.
            internal int Rows, Shown, ShownCaps;
            internal bool Words;
            internal float LeftPx, MinimapPx, TextPx;
        }

        private static readonly Dictionary<object, Bar> Bars = new Dictionary<object, Bar>();
        private static Sprite dotSprite, ringSprite;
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
            string guid = NotifyFeature.Guid(mod);
            if (bar.Guid == guid && bar.GivenTitle == title && bar.Dot == dot && HintList.Same(hints, bar.Given)) return;
            if (bar.Guid != guid) bar.Swatch = null;
            bar.Guid = guid;
            bar.GivenTitle = title;
            bar.Given = (hints ?? new ModHint[0]).Where(h => h != null).ToArray();
            bar.Title = NotifyFeature.CleanText(title);
            bar.Hints = bar.Given.Select(h => h.With(NotifyFeature.CleanText(h.Text))).ToArray();
            bar.Dot = dot;
            bar.Dirty = true;
        }

        internal static void SetSwatch(PluginBase mod, ModPlayer player, Color32? colour)
        {
            if (player == null || !player.IsLocal || !player.IsValid) return;
            var key = GameRef.Key(player.GameController);
            string guid = NotifyFeature.Guid(mod);
            if (!Bars.TryGetValue(key, out var bar) || bar.Guid != guid)
            {
                if (colour == null) return;
                if (bar == null) Bars[key] = bar = new Bar { Controller = player.GameController };
                bar.Guid = guid;
                bar.Title = bar.GivenTitle = "";
                bar.Hints = bar.Given = new ModHint[0];
                bar.Dot = false;
                bar.Swatch = null;
                bar.Dirty = true;
            }
            if (bar.Swatch.HasValue == colour.HasValue && (colour == null || Equal(bar.Swatch.Value, colour.Value))) return;
            bar.Swatch = colour;
            bar.Dirty = true;
        }

        private static bool Equal(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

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
            bar.Texts.Clear();
            bar.Pictures.Clear();
            bar.Caps.Clear();
            bar.Backs.Clear();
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
            bool pad = KitInput.ForcedPad ?? (last != null ? last.type == ControllerType.Joystick : rp != null && !rp.controllers.hasKeyboard);   // forced: the self-test
            int controller = last != null ? last.id : -1;
            var root = (RectTransform)bar.Root.transform;
            float width = root.rect.width, scale = root.GetComponentInParent<Canvas>().rootCanvas.scaleFactor;
            if (width <= 0f || scale <= 0f) return;
            float unit = Screen.height / 1080f / scale;   // canvas units in a 1080th of the screen's height
            float minimap = MinimapRight(bar, root);
            if (!bar.Dirty && pad == bar.Pad && controller == bar.LastController && width == bar.Width && unit == bar.Unit
                && Mathf.Abs(minimap - bar.MinimapRight) < 2f && !(bar.Words && Time.unscaledTime >= nextSearch) && !(bar.RetryAt > 0f && Time.unscaledTime >= bar.RetryAt)) return;
            bar.Pad = pad;
            bar.LastController = controller;
            bar.Width = width;
            bar.Unit = unit;
            bar.MinimapRight = minimap;
            bar.Dirty = false;

            bool split = width * scale < Screen.width * 0.75f || root.rect.height * scale < Screen.height * 0.75f;
            bool picked = bar.Swatch.HasValue;
            bar.DotRect.gameObject.SetActive(bar.Dot && !picked);
            bar.DotRect.sizeDelta = Vector2.one * (HintLayout.Dot * unit);
            bar.Ring.gameObject.SetActive(picked);
            bar.SwatchRim.gameObject.SetActive(picked);
            if (picked)
            {
                // The ring's open middle is 36 of its picture's 64: 18 units of the 32.
                bar.Ring.rectTransform.sizeDelta = Vector2.one * (32f * unit);
                var square = bar.SwatchRim.rectTransform;
                square.sizeDelta = Vector2.one * (84f * unit);
                square.anchoredPosition = new Vector2(60f * unit, 60f * unit);
                var frame = (RectTransform)square.GetChild(0);
                KitText.Stretch(frame, 3f * unit, 3f * unit, 3f * unit, 3f * unit);
                KitText.Stretch(bar.SwatchFill.rectTransform, 4f * unit, 4f * unit, 4f * unit, 4f * unit);
                var c = bar.Swatch.Value;
                bar.SwatchFill.color = new Color32(c.r, c.g, c.b, 255);
            }

            // A pair (a hint without text) belongs to the hint after it.
            // A pad has no finer turn and no keys: those hints are left out, before the pictures are matched to the hints.
            var hints = HintList.Shown(bar.Hints, pad);
            var pictures = PicturesFor(hints, pad, rp);
            bar.Words = pictures == null;
            bool waits = pictures != null && !UnitySingleton<InputGlyphs>.Instance
                && pictures.Any(p => p.Any(piece => piece.Cap != null));
            bar.RetryAt = waits ? Time.unscaledTime + 1f : 0f;
            var groups = new List<Group>();
            var group = new Group();
            for (int n = 0; n < hints.Length; n++)
            {
                var h = hints[n];
                int i = (int)h.Button;
                bool key = h.Keyed && !pad;
                if (!h.Keyed && (uint)i >= (uint)PadWords.Length) continue;
                if (pictures != null) group.Pieces.AddRange(pictures[n]);
                else if ((key ? KeyWord(h.Key) : (uint)i < (uint)PadWords.Length ? (pad ? PadWords : KeyWords)[i] : null) is string word)
                    group.Text += (group.Text.Length > 0 ? " " : "") + "[" + word + "]";
                if (hints[n].Text.Length == 0) continue;
                group.Text += (group.Text.Length > 0 ? " " : "") + hints[n].Text;
                groups.Add(group);
                group = new Group();
            }

            float height = HintLayout.Picture(split) * unit;
            var widths = new List<float>();
            for (int g = 0; g < groups.Count; g++)
            {
                var t = TextAt(bar, g);
                t.fontSize = HintLayout.Text(split) * unit;
                t.text = groups[g].Text;
                groups[g].TextWidth = t.GetPreferredValues(groups[g].Text).x;
                float w = groups[g].TextWidth;
                for (int p = 0; p < groups[g].Pieces.Count; p++)
                    w += PieceSize(bar, groups[g].Pieces[p], height).x + (p > 0 ? HintLayout.Pair : HintLayout.Near) * unit;
                widths.Add(w);
            }

            float from = minimap + HintLayout.AfterMinimap * unit, to = width - HintLayout.Edge * unit;
            float between = HintLayout.Between * unit, pad2 = HintLayout.RowPad * unit;
            var rows = HintLayout.Rows(widths, to - from, between);
            float y = HintLayout.Bottom * unit, most = 0f, leftmost = width;
            int picture = 0, caps = 0, backs = 0;
            for (int r = rows.Length - 1; r >= 0 && groups.Count > 0; r--)
            {
                int end = r + 1 < rows.Length ? rows[r + 1] : groups.Count;
                float row = HintLayout.Width(widths, rows[r], end, between);
                float x = HintLayout.Left(width, from, to, row);
                leftmost = Mathf.Min(leftmost, x);
                most = Mathf.Max(most, row);
                Put(BackAt(bar, backs++).rectTransform, x - 2f * pad2, y - pad2, row + 4f * pad2, height + 2f * pad2);
                for (int g = rows[r]; g < end; g++)
                {
                    for (int p = 0; p < groups[g].Pieces.Count; p++)
                    {
                        var piece = groups[g].Pieces[p];
                        Vector2 size;
                        if (piece.Picture)
                        {
                            var image = PictureAt(bar, picture++);
                            image.sprite = piece.Picture;
                            size = PictureSize(image.sprite, height);
                            Put(image.rectTransform, x, y + (height - size.y) / 2f, size.x, size.y);
                        }
                        else
                        {
                            var cap = CapAt(bar, caps++);
                            size = KitCap.Fill(cap.Letters, piece.Cap, height / 1.2f);
                            Put(cap.Back, x, y, size.x, size.y);
                        }
                        x += size.x + (p + 1 < groups[g].Pieces.Count ? HintLayout.Pair : HintLayout.Near) * unit;
                    }
                    Put(TextAt(bar, g).rectTransform, x, y, groups[g].TextWidth + 4f, height);
                    x += groups[g].TextWidth + between;
                }
                y += height + 2f * pad2 + HintLayout.Pair * unit;
            }
            for (int i = 0; i < bar.Texts.Count; i++) bar.Texts[i].gameObject.SetActive(i < groups.Count);
            for (int i = 0; i < bar.Pictures.Count; i++) bar.Pictures[i].gameObject.SetActive(i < picture);
            for (int i = 0; i < bar.Caps.Count; i++) bar.Caps[i].Back.gameObject.SetActive(i < caps);
            for (int i = 0; i < bar.Backs.Count; i++) bar.Backs[i].gameObject.SetActive(i < backs);

            bar.TitleText.gameObject.SetActive(bar.Title.Length > 0);
            bar.TitleText.fontSize = HintLayout.Title(split) * unit;
            bar.TitleText.text = bar.Title;
            float title = bar.TitleText.GetPreferredValues(bar.Title).x;
            Put(bar.TitleText.rectTransform, HintLayout.Left(width, from, to, title), y, title + 4f, HintLayout.Title(split) * unit * 1.25f);

            bar.Rows = backs;
            bar.Shown = picture;
            bar.ShownCaps = caps;
            bar.LeftPx = (leftmost - 2f * pad2) * scale;
            bar.MinimapPx = minimap * scale;
            bar.TextPx = HintLayout.Text(split) * unit * scale;
        }

        /// <summary>A key in front of a hint: the game's picture, or else a square with the key's name.</summary>
        internal struct Piece
        {
            internal Sprite Picture;
            internal string Cap;
        }

        private sealed class Cap
        {
            internal RectTransform Back;
            internal TextMeshProUGUI Letters;
        }

        private sealed class Group
        {
            internal readonly List<Piece> Pieces = new List<Piece>();
            internal string Text = "";
            internal float TextWidth;
        }

        /// <summary>For the self-test: what is drawn for this player, in pixels of the screen, or null.</summary>
        internal static string Probe(ModPlayer player)
        {
            if (player?.GameController == null || !Bars.TryGetValue(GameRef.Key(player.GameController), out var bar) || !bar.Root) return null;
            string said = FormattableString.Invariant($"rows {bar.Rows}, pictures {bar.Shown}, caps {bar.ShownCaps}, words {bar.Words}, left {bar.LeftPx:F0}, minimap {bar.MinimapPx:F0}, text {bar.TextPx:F1}");
            if (bar.Swatch is Color32 c && bar.SwatchRim && bar.SwatchRim.gameObject.activeSelf)
            {
                var r = KitHost.OnScreen(bar.SwatchRim.rectTransform);
                var ring = KitHost.OnScreen(bar.Ring.rectTransform);
                said += FormattableString.Invariant($", swatch {c.r:x2}{c.g:x2}{c.b:x2} {r.xMin:F0} {r.yMin:F0} {r.width:F0} {r.height:F0}, ring {ring.center.x:F0} {ring.center.y:F0} {ring.width:F0}");
            }
            return said;
        }

        private static Vector2 PictureSize(Sprite s, float height)
        {
            var r = s.rect;
            float w = height * r.width / r.height, most = height * HintLayout.Widest;
            return w <= most ? new Vector2(w, height) : new Vector2(most, height * most / w);
        }

        private static Vector2 PieceSize(Bar bar, Piece piece, float height) =>
            piece.Picture ? PictureSize(piece.Picture, height) : KitCap.Fill(CapAt(bar, 0).Letters, piece.Cap, height / 1.2f);

        // What a key says in a line of words.
        private static string KeyWord(KeyCode key) =>
            key == KeyCode.None ? null
            : key == KeyCode.Mouse0 ? KeyWords[(int)ModFlyButton.Use]
            : key == KeyCode.Mouse1 ? KeyWords[(int)ModFlyButton.Back]
            : key == KeyCode.Mouse2 ? KeyWords[(int)ModFlyButton.TurnLeft]
            : KeyCaps.Text(key);

        private static void Put(RectTransform r, float x, float y, float width, float height)
        {
            r.anchorMin = r.anchorMax = r.pivot = Vector2.zero;
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(width, height);
        }

        /// <summary>
        /// The right edge of the player's minimap in this view, read twice a second as NotifyView reads its top. Without a
        /// sane answer: 350 units, measured on 1.2 in the full view and in two-way split.
        /// </summary>
        private static float MinimapRight(Bar bar, RectTransform root)
        {
            const float Usual = 350f;
            float now = Time.unscaledTime;
            if (now < bar.NextLook && !bar.Dirty) return bar.MinimapRight;
            bar.NextLook = now + 0.5f;
            if (!bar.Minimap) bar.Minimap = NotifyGame.MinimapRect(bar.Controller);
            var from = bar.Minimap ? bar.Minimap.GetComponentInParent<Canvas>() : null;
            if (!from) return Usual;
            var to = root.GetComponentInParent<Canvas>();
            Camera Cam(Canvas c) => c.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.rootCanvas.worldCamera;
            GameArrays.WorldCorners(bar.Minimap, Corners);
            var edge = RectTransformUtility.WorldToScreenPoint(Cam(from), Corners[2]);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(root, edge, Cam(to), out var local)) return Usual;
            float x = local.x - root.rect.xMin;
            return x > 200f && x < 600f ? x : Usual;
        }

        private static readonly Vector3[] Corners = new Vector3[4];

        // ------------------------------------------------------------------ pictures

        private static readonly Dictionary<string, Sprite> Found = new Dictionary<string, Sprite>();
        private static float nextSearch;

        /// <summary>
        /// Each hint's pictures, or null when one is missing (then all are words). A pad's come from the game's InputGlyphs for
        /// the pad in use when the game has pictures for that type, else the Xbox ones by name. The mouse's and keys' are only reachable by name: InputGlyphs answers
        /// for bound actions, and these keys are the toolkit's own.
        /// </summary>
        private static List<Piece>[] PicturesFor(ModHint[] hints, bool pad, Player rp)
        {
            try
            {
                var last = pad && rp != null ? GameInput.LastActive(rp) : null;
                bool ask = last != null && FlyPad.HasPictures(last.hardwareTypeGuid.ToString());
                // Move and Arrows aren't actions of the game: the stick and D-pad of the set the pad's A button comes from.
                string set = null;
                return (ask ? Pictures(hints, pad, rp, i => new[] { i < FlyPad.Glyphs.Length ? InputGlyphs.GetGlyph(rp, FlyPad.Glyphs[i])
                        : Named((set ?? (set = FlyPad.StickSet(InputGlyphs.GetGlyph(rp, FlyPad.Glyphs[0]) is Sprite a && a ? a.name : null))) + PadPictures[i]) }) : null)
                    ?? Pictures(hints, pad, rp, i => pad ? new[] { Named(PadSet + PadPictures[i]) } : KeyPictures[i]?.Select(k => Named(KeySet + k)).ToArray());
            }
            catch (Exception e)
            {
                if (errors++ < 10) ModdingToolkitPlugin.LogSource?.LogWarning("[hints] no button pictures: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// The picture of a key named as in KitHintList ("A", "LB", "Mouse_Left", "Esc"), or null: a pad's from the player's
        /// own set (PlayStation shapes) where the game knows it, as <see cref="PicturesFor"/> does.
        /// </summary>
        internal static Sprite KeyPicture(string name, bool pad, Player rp)
        {
            try
            {
                if (!pad) return Named(KeySet + name);
                int i = Array.IndexOf(PadWords, name);
                var last = rp != null ? GameInput.LastActive(rp) : null;
                if (i >= 0 && i < FlyPad.Glyphs.Length && last != null && FlyPad.HasPictures(last.hardwareTypeGuid.ToString()))
                {
                    var own = InputGlyphs.GetGlyph(rp, FlyPad.Glyphs[i]);
                    if (own) return own;
                }
                return Named(PadSet + name);
            }
            catch (Exception e)
            {
                if (errors++ < 10) ModdingToolkitPlugin.LogSource?.LogWarning("[hints] no button picture: " + e.Message);
                return null;
            }
        }

        private static List<Piece>[] Pictures(ModHint[] hints, bool pad, Player rp, Func<int, Sprite[]> of)
        {
            var all = new List<Piece>[hints.Length];
            for (int n = 0; n < hints.Length; n++)
            {
                all[n] = new List<Piece>();
                var h = hints[n];
                if (h.Keyed && !pad)
                {
                    if (h.Key == KeyCode.None) continue;
                    var name = KeyCaps.Picture(h.Key);
                    var own = name != null ? KeyPicture(name, false, rp) : null;
                    if (own) all[n].Add(new Piece { Picture = own });
                    else if (KeyCaps.Text(h.Key) is string cap) all[n].Add(new Piece { Cap = cap });   // never turns the line into words
                    else return null;   // a mouse button without its picture
                    continue;
                }
                int i = (int)h.Button;
                var some = (uint)i < (uint)PadWords.Length ? of(i) : null;
                if (some == null) continue;
                foreach (var s in some)
                {
                    if (!s) return null;
                    all[n].Add(new Piece { Picture = s });
                }
            }
            return all;
        }

        // The game's InputGlyphs (loaded on first use) refers to all of them, so they are in memory once it is.
        internal static Sprite Named(string name)
        {
            if (Found.TryGetValue(name, out var known) && known) return known;
            if (Time.unscaledTime < nextSearch || !UnitySingleton<InputGlyphs>.Instance) return null;
            nextSearch = Time.unscaledTime + 5f;
            var wanted = new HashSet<string>(PadPictures.Select(p => PadSet + p).Concat(KeyPictures.Where(k => k != null).SelectMany(k => k).Select(k => KeySet + k))
                .Concat(FlyPad.StickSets.SelectMany(set => PadPictures.Skip(FlyPad.Glyphs.Length).Select(p => set + p)))
                .Concat(new[] { KeySet + "Esc" })
                .Concat(((KeyCode[])Enum.GetValues(typeof(KeyCode))).Select(KeyCaps.Picture).Where(k => k != null).Select(k => KeySet + k)));
            foreach (var s in Resources.FindObjectsOfTypeAll<Sprite>())
                if (s && wanted.Contains(s.name)) Found[s.name] = GameAssets.Keep(s);
            return Found.TryGetValue(name, out known) && known ? known : null;
        }

        // ------------------------------------------------------------------ objects

        private static TextMeshProUGUI TextAt(Bar bar, int i)
        {
            while (bar.Texts.Count <= i) bar.Texts.Add(Text((RectTransform)bar.Root.transform, "Hint", TextAlignmentOptions.MidlineLeft));
            return bar.Texts[i];
        }

        private static Image PictureAt(Bar bar, int i)
        {
            while (bar.Pictures.Count <= i) bar.Pictures.Add(Picture((RectTransform)bar.Root.transform, "Picture"));
            return bar.Pictures[i];
        }

        private static Cap CapAt(Bar bar, int i)
        {
            while (bar.Caps.Count <= i)
            {
                var back = Picture((RectTransform)bar.Root.transform, "Cap").rectTransform;
                var letters = KitCap.Make(back, null);
                var font = NotifyGame.Font();
                if (font) letters.font = font;
                letters.richText = false;
                bar.Caps.Add(new Cap { Back = back, Letters = letters });
            }
            return bar.Caps[i];
        }

        private static Image BackAt(Bar bar, int i)
        {
            while (bar.Backs.Count <= i)
            {
                var back = Picture((RectTransform)bar.Root.transform, "Back");
                back.color = new Color(0f, 0f, 0f, 0.5f);
                back.transform.SetAsFirstSibling();   // under the pictures and texts
                bar.Backs.Add(back);
            }
            return bar.Backs[i];
        }

        private static Image Picture(RectTransform parent, string name)
        {
            var go = GameTypes.NewObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.raycastTarget = false;
            return image;
        }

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

            bar.TitleText = Text(rt, "Title", TextAlignmentOptions.Midline);
            var dot = Picture(rt, "Dot");
            dot.sprite = DotSprite();
            bar.DotRect = dot.rectTransform;
            bar.DotRect.anchorMin = bar.DotRect.anchorMax = bar.DotRect.pivot = new Vector2(0.5f, 0.5f);
            bar.DotRect.anchoredPosition = Vector2.zero;

            var ring = Picture(rt, "Ring");
            ring.sprite = RingSprite();
            bar.Ring = ring;
            bar.SwatchRim = Picture(rt, "Swatch");
            bar.SwatchRim.color = new Color(0.08f, 0.05f, 0.02f, 1f);
            var white = Picture(bar.SwatchRim.rectTransform, "Frame");
            bar.SwatchFill = Picture(white.rectTransform, "Colour");
            foreach (var r in new[] { ring.rectTransform, bar.SwatchRim.rectTransform })
                r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
            ring.rectTransform.anchoredPosition = Vector2.zero;
            ring.gameObject.SetActive(false);
            bar.SwatchRim.gameObject.SetActive(false);

            bar.Root = root;
            bar.Dirty = true;
            return true;
        }

        private static TextMeshProUGUI Text(RectTransform parent, string name, TextAlignmentOptions align)
        {
            var go = GameTypes.NewObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = NotifyGame.Font();
            t.richText = false;
            t.raycastTarget = false;
            t.alignment = align;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Overflow;
            t.color = Color.white;
            var outline = NotifyView.OutlineMaterial(t.font);
            if (outline) t.fontSharedMaterial = outline;
            return t;
        }

        // A white ring from 36 to 48 of 64 across, dark rimmed on both sides, open in the middle.
        private static Sprite RingSprite()
        {
            if (ringSprite) return ringSprite;
            ringSprite = KitColourWheel.Drawn(64, (x, y) =>
            {
                float r = Mathf.Sqrt((x - 32f) * (x - 32f) + (y - 32f) * (y - 32f));
                var c = r >= 21f && r <= 25f ? Color.white : new Color(0.08f, 0.05f, 0.02f, 0.85f);
                c.a *= Mathf.Clamp01(r - 18f) * Mathf.Clamp01(29f - r);
                return c;
            });
            return ringSprite;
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
