using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using TMPro;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Behind <see cref="ModHud"/>: per local player, text objects under the same canvas as <see cref="NotifyView"/>, drawn
    /// from the plugin's Update (no component of its own). Each player has two slots, one for a mod on this PC and one for the
    /// host; the one changed last shows.
    /// </summary>
    internal static class HudFeature
    {
        internal const int Here = 0, FromHost = 1;
        private const int ClockPart = 0, MainPart = 1, DetailsPart = 2, Parts = 3;
        private const int MostFailures = 3;
        private const double NoParentAfter = 10d;

        /// <summary>
        /// The dark edge, for the pictures it is picked from: 0 outlined letters over an outlined copy, 1 the same but stronger,
        /// 2 plain letters over a widened dark copy. Goes once one is picked.
        /// </summary>
        internal static int Look = 0;
        private const int Looks = 3, Layered = 2;

        private static readonly Color Gold = new Color32(0xFF, 0xD8, 0x4D, 255), LastSeconds = new Color32(0xFF, 0x9A, 0x3D, 255),
            White = new Color32(255, 255, 255, 255), Cream = new Color32(0xFF, 0xE9, 0xC2, 255),
            Shade = new Color32(0, 0, 0, 255), Edge = new Color32(0x1E, 0x10, 0x04, 255);

        private static readonly Stopwatch Stopwatch = new Stopwatch();

        /// <summary>The one clock of the display: never Time.time, which stops in a pause.</summary>
        internal static double Now => Stopwatch.Elapsed.TotalSeconds;

        internal static bool Ready { get; private set; }

        private sealed class Slot
        {
            internal HudBook.Card Card;
            internal string Guid;
            internal PluginBase Mod;   // this PC's slot only
            internal long Changed;
        }

        private sealed class Hud
        {
            internal object Controller;
            internal readonly Slot[] Slots = { new Slot(), new Slot() };
            internal GameObject Root;
            internal TextMeshProUGUI[] Texts, Shadows;
            internal int Look = -1;
            internal bool Dirty = true, Broken, TopLeft;
            internal int Failures, Views = 1;
            internal double NoParentSince = -1d, NextLook, FreeSince = -1d;
            internal float Unit, Width, Top = HudLayout.TopEdge;
            internal long Shown = -1;
            internal string ClockSlot;
            internal float ClockWidth, ClockSize, Below;
            internal float Left, Wide, High;   // the group, in 1080ths
            internal readonly List<HudLayout.Box> Obstacles = new List<HudLayout.Box>();
        }

        // By GameRef.Key: on Game Pass that's a boxed number, so the keys are compared by value (never ReferenceComparer).
        private static readonly Dictionary<object, Hud> Huds = new Dictionary<object, Hud>();
        private static readonly HashSet<string> Announced = new HashSet<string>();
        private static readonly Vector3[] Corners = new Vector3[4];
        private static readonly Material[] Materials = new Material[Looks * 2];   // per look: the letters', the copy's
        private static TMP_FontAsset materialFont;
        private static long changes;
        private static int errors;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            Probe();
            Stopwatch.Start();
            WorldEvents.UnloadingHandlers += _ => OnUnloading();
            Ready = true;
            try { HudNet.Init(plugin); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("[hud] for other PCs' players it's off: " + e.GetType().Name + ": " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Probe()
        {
            var t = new[] { typeof(PlayerController), typeof(PlayerBasedUI), typeof(TextMeshProUGUI), typeof(ShaderUtilities) };
            if (t.Any(x => x == null)) throw new InvalidOperationException();
        }

        // ---- the API ----

        internal static ModHudReach CanShow(ModPlayer player)
        {
            if (!NetFeature.OnMain || !Ready || player == null) return ModHudReach.No;
            try
            {
                if (!player.IsLocal) return HudNet.CanShow(player);
                bool valid = player.IsValid;
                return HudBook.Decide(new HudBook.Facts { Player = true, Valid = valid, Local = true, Draws = valid && !Broken(player.GameController) });
            }
            catch (Exception e) { Fail("asking about a player", e); return ModHudReach.No; }
        }

        internal static bool Broken(object controller) => Huds.TryGetValue(GameRef.Key(controller), out var hud) && hud.Broken;

        internal static ModSendResult Show(PluginBase mod, ModPlayer player, ModHudCard card)
        {
            if (!NetFeature.OnMain) { OtherThread(); return ModSendResult.Failed; }
            try
            {
                if (!Ready) return ModSendResult.Failed;
                if (player == null) return ModSendResult.NoPeer;
                var made = Make(mod, card);
                if (made == null) return ModSendResult.Failed;
                string guid = NotifyFeature.Guid(mod);
                ModSendResult r;
                if (!player.IsLocal) r = HudNet.Show(player, made, guid);
                else if (!player.IsValid) return ModSendResult.NoPeer;
                else if (Broken(player.GameController)) return ModSendResult.Failed;
                else
                {
                    Put(player.GameController, Here, made, guid, mod);
                    r = ModSendResult.RanHere;
                }
                if (r == ModSendResult.RanHere || r == ModSendResult.Queued) Announce(mod, guid, made);
                return r;
            }
            catch (Exception e) { Fail("show", e); return ModSendResult.Failed; }
        }

        internal static ModSendResult Clear(PluginBase mod, ModPlayer player)
        {
            if (!NetFeature.OnMain) { OtherThread(); return ModSendResult.Failed; }
            try
            {
                if (!Ready) return ModSendResult.Failed;
                if (player == null) return ModSendResult.NoPeer;
                if (!player.IsLocal) return HudNet.Clear(player, NotifyFeature.Guid(mod));
                if (!player.IsValid) return ModSendResult.NoPeer;
                if (Huds.TryGetValue(GameRef.Key(player.GameController), out var hud) && hud.Slots[Here].Guid == NotifyFeature.Guid(mod))
                    Drop(hud, Here);
                return ModSendResult.RanHere;
            }
            catch (Exception e) { Fail("clear", e); return ModSendResult.Failed; }
        }

        private static void OtherThread() =>
            NotifyFeature.Once("hud-thread", "ModHud was called from another thread; it works on the main thread only");

        // One line in the log per mod, at its first card.
        private static void Announce(PluginBase mod, string guid, HudBook.Card card)
        {
            if (!Announced.Add(guid)) return;
            string clock = card.Kind == HudBook.Clock.None ? "" : ", " + HudLayout.Clock(card.Seconds(Now), card.Kind == HudBook.Clock.Left);
            ModdingToolkitPlugin.LogSource?.LogInfo($"[hud] {Callbacks.Name(mod)} shows its first card: \"{card.Text}\"{clock}");
        }

        /// <summary>The card cleaned and cut, or null (logged once) when it can't be shown.</summary>
        private static HudBook.Card Make(PluginBase mod, ModHudCard card)
        {
            HudBook.Card Wrong(string why)
            {
                NotifyFeature.Once("hud-card " + NotifyFeature.Guid(mod) + why, $"[{Callbacks.Name(mod)}] ModHud.Show: {why}; what was there stays");
                return null;
            }
            if (card == null) return Wrong("no card");
            if (card.SecondsLeft.HasValue && card.SecondsPassed.HasValue) return Wrong("a card counts down or up, not both");
            var kind = card.SecondsLeft.HasValue ? HudBook.Clock.Left : card.SecondsPassed.HasValue ? HudBook.Clock.Passed : HudBook.Clock.None;
            float seconds = card.SecondsLeft ?? card.SecondsPassed ?? 0f;
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds > HudBook.MaxSeconds) return Wrong("the seconds aren't a number of at most 24 hours");
            string text = Line(mod, "text", card.Text, HudBook.MaxText);
            if (text.Length == 0) return Wrong("a card without text");
            return HudBook.Card.Of(text, Line(mod, "details", card.Details, HudBook.MaxDetails), kind, Math.Max(0f, seconds), Now);
        }

        // One line in the game's font's characters, "" for a blank one.
        private static string Flat(string s)
        {
            s = NotifyFeature.CleanText((s ?? "").Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' '));
            return s.Trim().Length == 0 ? "" : s;
        }

        /// <summary>The host's text, cleaned and cut again on this PC.</summary>
        internal static string Arrived(string s, int max)
        {
            s = Flat(s);
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        private static string Line(PluginBase mod, string what, string s, int max)
        {
            s = Flat(s);
            if (s.Length <= max) return s;
            NotifyFeature.Once("hud-cut " + NotifyFeature.Guid(mod) + what, $"[{Callbacks.Name(mod)}] ModHud: a {what} over {max} characters was cut");
            return s.Substring(0, max - 1) + "…";
        }

        // ---- the slots ----

        private static Hud Of(object controller)
        {
            var key = GameRef.Key(controller);
            if (!Huds.TryGetValue(key, out var hud)) Huds[key] = hud = new Hud { Controller = controller };
            return hud;
        }

        /// <summary>A card into one of the two slots; the same card again changes nothing.</summary>
        internal static void Put(object controller, int from, HudBook.Card card, string guid, PluginBase mod = null)
        {
            var hud = Of(controller);
            var slot = hud.Slots[from];
            slot.Mod = mod;
            if (slot.Guid == guid && card.Same(slot.Card)) return;
            slot.Card = card;
            slot.Guid = guid;
            slot.Changed = ++changes;
            hud.Dirty = true;
        }

        /// <summary>The same card with a better time: not a change, so the other slot doesn't lose its place.</summary>
        internal static void Retime(object controller, int from, double moment)
        {
            if (!Huds.TryGetValue(GameRef.Key(controller), out var hud) || hud.Slots[from].Card == null) return;
            hud.Slots[from].Card.Moment = moment;
            hud.Dirty = true;
        }

        internal static void Drop(object controller, int from)
        {
            if (Huds.TryGetValue(GameRef.Key(controller), out var hud)) Drop(hud, from);
        }

        private static void Drop(Hud hud, int from)
        {
            if (hud.Slots[from].Card == null) return;
            hud.Slots[from].Card = null;
            hud.Slots[from].Guid = null;
            hud.Slots[from].Mod = null;
            hud.Dirty = true;
        }

        /// <summary>Every local player's slot of that side goes (the host's, when the session changes).</summary>
        internal static void DropAll(int from)
        {
            foreach (var hud in Huds.Values) Drop(hud, from);
        }

        private static Slot Showing(Hud hud)
        {
            Slot a = hud.Slots[Here], b = hud.Slots[FromHost];
            if (a.Card == null) return b.Card == null ? null : b;
            return b.Card == null || a.Changed > b.Changed ? a : b;
        }

        private static void OnUnloading()
        {
            try { HudNet.Unloading(); }
            catch (Exception e) { Fail("the world's end", e); }
            foreach (var hud in Huds.Values)
            {
                Drop(hud, Here); Drop(hud, FromHost); Hide(hud);
                // The next world gets a fresh try.
                hud.Failures = 0; hud.Broken = false; hud.NoParentSince = -1d;
            }
        }

        /// <summary>For the self-test: what is drawn for this player, or null.</summary>
        internal static GameObject RootOf(object controller) =>
            controller != null && Huds.TryGetValue(GameRef.Key(controller), out var hud) ? hud.Root : null;

        /// <summary>The lower edge of this player's display, in canvas units below the view's top; 0 without one.</summary>
        internal static float Below(object controller) =>
            controller != null && Huds.TryGetValue(GameRef.Key(controller), out var hud) && hud.Root && hud.Root.activeSelf ? hud.Below : 0f;

        // ---- each frame ----

        internal static void Tick()
        {
            if (!Ready) return;
            try { HudNet.Tick(); }
            catch (Exception e) { Fail("sending", e); }
            if (Huds.Count == 0) return;
            foreach (var kv in Huds.ToList())
            {
                var hud = kv.Value;
                try
                {
                    if (!NotifyGame.Alive(hud.Controller)) { Remove(hud); Huds.Remove(kv.Key); continue; }
                    // A mod that has been destroyed can't clear its card any more.
                    if ((object)hud.Slots[Here].Mod is UnityEngine.Object mod && !mod) Drop(hud, Here);
                    if (!hud.Broken) Draw(hud);
                }
                catch (Exception e)
                {
                    if (errors++ < 10) ModdingToolkitPlugin.LogSource?.LogWarning("[hud] drawing failed: " + e);
                    Remove(hud);
                    if (++hud.Failures >= MostFailures) Break(hud, "drawing it failed " + MostFailures + " times");
                }
            }
        }

        private static void Break(Hud hud, string why)
        {
            hud.Broken = true;
            Remove(hud);
            ModdingToolkitPlugin.LogSource?.LogWarning("[hud] can't show it to a player of this PC: " + why);
            try { HudNet.CantDraw(hud.Controller); }
            catch (Exception e) { Fail("telling the host", e); }
        }

        private static void Remove(Hud hud)
        {
            if (hud.Root) UnityEngine.Object.Destroy(hud.Root);
            hud.Root = null;
            hud.Texts = hud.Shadows = null;
            hud.Dirty = true;
        }

        private static void Hide(Hud hud)
        {
            if (hud.Root && hud.Root.activeSelf) hud.Root.SetActive(false);
        }

        private static void Draw(Hud hud)
        {
            var slot = Showing(hud);
            if (slot == null) { Hide(hud); return; }
            if (hud.Root && hud.Look != Look) Remove(hud);
            if (!hud.Root && !Build(hud)) return;
            if (!hud.Root.activeSelf) { hud.Root.SetActive(true); hud.Dirty = true; }
            if (!hud.Root.activeInHierarchy) return;   // the game hid its canvas: drawn again when it's back
            var card = slot.Card;
            bool down = card.Kind == HudBook.Clock.Left;
            double now = Now;
            long shown = card.Kind == HudBook.Clock.None ? -1 : HudLayout.Shown(card.Seconds(now), down);

            bool write = hud.Dirty;
            if (hud.Dirty || now >= hud.NextLook)
            {
                hud.NextLook = now + 0.5d;
                var root = (RectTransform)hud.Root.transform;
                var canvas = root.GetComponentInParent<Canvas>();
                if (!canvas) return;
                canvas = canvas.rootCanvas;
                float width = root.rect.width, height = root.rect.height, scale = canvas.scaleFactor;
                if (width <= 0f || height <= 0f || scale <= 0f) { hud.NextLook = now; return; }   // not laid out yet
                float unit = Screen.height / 1080f / scale;
                int views = HudLayout.Views(width * scale / Screen.width, height * scale / Screen.height);
                bool topLeft = TopLeft(root, canvas);
                if (unit != hud.Unit || width != hud.Width || views != hud.Views || topLeft != hud.TopLeft) write = true;
                hud.Unit = unit; hud.Width = width; hud.Views = views; hud.TopLeft = topLeft;
                FindObstacles(hud, root, canvas);
            }
            if (hud.Unit <= 0f) return;
            if (write || shown != hud.Shown) Write(hud, card, shown, down);
            Place(hud, now);
            hud.Dirty = false;
        }

        // Does this view reach the screen's top left corner, where the game's banner is?
        private static bool TopLeft(RectTransform root, Canvas canvas)
        {
            GameArrays.WorldCorners(root, Corners);
            var corner = RectTransformUtility.WorldToScreenPoint(CameraOf(canvas), Corners[1]);
            return corner.x < Screen.width * 0.02f && corner.y > Screen.height * 0.98f;
        }

        private static Camera CameraOf(Canvas c) => c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;

        private static void Write(Hud hud, HudBook.Card card, long shown, bool down)
        {
            float unit = hud.Unit, size = HudLayout.Text(hud.Views), small = HudLayout.Details(hud.Views);
            float view = hud.Width / unit;
            HudLayout.Room(view, hud.TopLeft, out float from, out float to);
            bool clock = card.Kind != HudBook.Clock.None;
            double seconds = card.Seconds(Now);

            float clockWidth = 0f;
            if (clock)
            {
                var t = hud.Texts[ClockPart];
                t.fontSize = size * unit;
                string shape = HudLayout.Slot(seconds, down);
                if (shape != hud.ClockSlot || hud.ClockSize != size * unit)
                {
                    hud.ClockSlot = shape;
                    hud.ClockSize = size * unit;
                    hud.ClockWidth = t.GetPreferredValues(shape.Replace('0', WidestDigit(t))).x;
                }
                clockWidth = hud.ClockWidth / unit;
            }

            // A box lower than the font's line would cut the whole line away, so a row is at least that high.
            var main = hud.Texts[MainPart];
            main.fontSize = size * unit;
            var wanted = main.GetPreferredValues(card.Text);
            float room = Math.Max(size, to - from - (clock ? clockWidth + HudLayout.Gap : 0f));
            bool wraps = wanted.x / unit + 1f > room;
            float mainWidth = wraps ? room : wanted.x / unit + 1f;
            float line = wanted.y / unit + 1f;
            float mainHigh = Math.Max(line, HudLayout.RowDistance * size) * (wraps ? 2f : 1f);

            bool details = card.Details.Length > 0;
            float detailsWidth = 0f, detailsHigh = 0f;
            if (details)
            {
                var t = hud.Texts[DetailsPart];
                t.fontSize = small * unit;
                var size2 = t.GetPreferredValues(card.Details);
                detailsWidth = Math.Min(to - from, size2.x / unit + 1f);
                detailsHigh = Math.Max(size2.y / unit + 1f, HudLayout.RowDistance * small);
            }

            float first = mainWidth + (clock ? clockWidth + HudLayout.Gap : 0f);
            hud.Wide = Math.Max(first, detailsWidth);
            hud.High = mainHigh + detailsHigh;
            hud.Left = HintLayout.Left(view, from, to, hud.Wide);
            float x = (hud.Wide - first) / 2f;

            Both(hud, ClockPart, clock ? HudLayout.Clock(seconds, down) : null, down && shown <= 10 ? LastSeconds : Gold,
                x, 0f, clockWidth + 2f, mainHigh);
            Both(hud, MainPart, card.Text, White, x + first - mainWidth, 0f, mainWidth, mainHigh);
            Both(hud, DetailsPart, details ? card.Details : null, Cream, (hud.Wide - detailsWidth) / 2f, mainHigh, detailsWidth, detailsHigh);
            hud.Shown = shown;
        }

        // A text and its shadow copy, in 1080ths from the group's top left.
        private static void Both(Hud hud, int part, string text, Color colour, float x, float y, float width, float height)
        {
            Put(hud.Texts[part], text, colour, x, y, width, height, hud.Unit);
            var shadow = hud.Shadows[part];
            if (!shadow) return;
            // The same size as the letters: TextMeshPro's own default would lay the copy out wider or narrower than them.
            shadow.fontSize = hud.Texts[part].fontSize;
            float right = hud.Look == 0 ? 2f : hud.Look == 1 ? 3f : 1f, lower = hud.Look == 0 ? 3f : hud.Look == 1 ? 4f : 2f;
            Put(shadow, text, hud.Look == Layered ? Edge : Shade, x + right, y + lower, width, height, hud.Unit);
        }

        private static void Put(TextMeshProUGUI t, string text, Color colour, float x, float y, float width, float height, float unit)
        {
            bool on = text != null;
            if (t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
            if (!on) return;
            t.color = colour;
            var r = t.rectTransform;
            r.anchoredPosition = new Vector2(x * unit, -y * unit);
            r.sizeDelta = new Vector2(width * unit, height * unit);
            if (t.text != text) t.text = text;
        }

        private static char WidestDigit(TextMeshProUGUI t)
        {
            char widest = '0';
            float most = 0f;
            for (char c = '0'; c <= '9'; c++)
            {
                float w = t.GetPreferredValues(new string(c, 4)).x;
                if (w > most) { most = w; widest = c; }
            }
            return widest;
        }

        // The group's place: below the game's job timers and money when they're there.
        private static void Place(Hud hud, double now)
        {
            float wanted = HudLayout.Top(hud.Left, hud.Wide, hud.High, hud.Obstacles);
            hud.Top = HudLayout.Settle(hud.Top, wanted, now, ref hud.FreeSince);
            var group = (RectTransform)hud.Root.transform.GetChild(0);
            group.anchoredPosition = new Vector2(hud.Left * hud.Unit, -hud.Top * hud.Unit);
            hud.Below = (hud.Top + hud.High) * hud.Unit;
        }

        private static void FindObstacles(Hud hud, RectTransform root, Canvas canvas)
        {
            hud.Obstacles.Clear();
            try { Obstacles(hud, root, canvas); }
            catch (Exception e)
            {
                hud.Obstacles.Clear();
                NotifyFeature.Once("hud-obstacles", "[hud] couldn't find the game's timers and money; the display doesn't move for them: " + e.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Obstacles(Hud hud, RectTransform root, Canvas canvas)
        {
            var pc = hud.Controller as PlayerController;
            var ui = pc ? pc.GetPlayerBasedUI() : null;
            if (!ui) return;
            foreach (var c in ui.GetComponentsInChildren<UIJobComponentJobTimer>(false)) Obstacle(hud, root, canvas, c);
            foreach (var c in ui.GetComponentsInChildren<UIJobComponentJobStopwatch>(false)) Obstacle(hud, root, canvas, c);
            foreach (var c in ui.GetComponentsInChildren<UIPlayerBasedGameplayMoney>(false)) Obstacle(hud, root, canvas, c);
        }

        private static void Obstacle(Hud hud, RectTransform root, Canvas mine, Component c)
        {
            if (!c || !c.gameObject.activeInHierarchy) return;
            var rect = c.transform as RectTransform;
            var from = rect ? rect.GetComponentInParent<Canvas>() : null;
            if (!from || !from.enabled || !from.rootCanvas.enabled || rect.rect.width <= 0f) return;
            GameArrays.WorldCorners(rect, Corners);
            float left = float.MaxValue, right = float.MinValue, low = float.MaxValue, high = float.MinValue;
            var camera = CameraOf(from.rootCanvas);
            for (int i = 0; i < 4; i += 2)   // bottom left and top right
            {
                var screen = RectTransformUtility.WorldToScreenPoint(camera, Corners[i]);
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, CameraOf(mine), out var local)) return;
                left = Math.Min(left, local.x); right = Math.Max(right, local.x);
                low = Math.Min(low, local.y); high = Math.Max(high, local.y);
            }
            var view = root.rect;
            hud.Obstacles.Add(new HudLayout.Box((left - view.xMin) / hud.Unit, (view.yMax - high) / hud.Unit,
                (right - view.xMin) / hud.Unit, (view.yMax - low) / hud.Unit));
        }

        // ---- objects ----

        private static bool Build(Hud hud)
        {
            var parent = NotifyGame.OverlayParent(hud.Controller);
            if (!parent)
            {
                // The UI comes after the character; a player who has one for 10 s and still no canvas won't get one.
                if (!HasCharacter(hud.Controller)) hud.NoParentSince = -1d;
                else if (hud.NoParentSince < 0d) hud.NoParentSince = Now;
                else if (Now - hud.NoParentSince >= NoParentAfter) Break(hud, "the game gave them no canvas to draw on");
                return false;
            }
            hud.NoParentSince = -1d;
            // Made under a hidden canvas, TextMeshPro would put its own defaults back later (clicks caught among them).
            if (!parent.gameObject.activeInHierarchy) return false;
            var go = GameTypes.NewObject($"ModHud P{NotifyGame.LocalId(hud.Controller) + 1}{ButtonCloner.Suffix}", typeof(RectTransform));
            hud.Root = go;
            go.layer = parent.gameObject.layer;
            var root = (RectTransform)go.transform;
            root.SetParent(parent, false);
            root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one; root.pivot = new Vector2(0.5f, 0.5f);
            root.offsetMin = root.offsetMax = Vector2.zero;
            root.SetAsLastSibling();

            var group = GameTypes.NewObject("Group", typeof(RectTransform));
            group.layer = go.layer;
            var g = (RectTransform)group.transform;
            g.SetParent(root, false);
            g.anchorMin = g.anchorMax = g.pivot = new Vector2(0f, 1f);
            g.sizeDelta = Vector2.zero;

            hud.Look = Look;
            var font = NotifyGame.Font();
            Material material = MaterialFor(font, hud.Look, false), behind = MaterialFor(font, hud.Look, true);
            hud.Texts = new TextMeshProUGUI[Parts];
            hud.Shadows = new TextMeshProUGUI[Parts];
            // Every shadow first, so all of them are behind all letters.
            for (int i = 0; i < Parts; i++) hud.Shadows[i] = NewText(g, i, " shadow", font, behind);
            for (int i = 0; i < Parts; i++) hud.Texts[i] = NewText(g, i, "", font, material);
            hud.ClockSlot = null;
            hud.Dirty = true;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HasCharacter(object controller) => controller is PlayerController pc && pc && pc.GetPlayerCharacter() != null;

        private static TextMeshProUGUI NewText(RectTransform parent, int part, string suffix, TMP_FontAsset font, Material material)
        {
            var go = GameTypes.NewObject((part == ClockPart ? "Clock" : part == MainPart ? "Text" : "Details") + suffix, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var r = (RectTransform)go.transform;
            r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = font;
            t.richText = false;
            t.parseCtrlCharacters = false;   // a typed \n or \t stays two characters
            t.raycastTarget = false;
            t.alignment = part == ClockPart ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.Top;
            t.enableWordWrapping = part == MainPart;
            t.overflowMode = part == ClockPart ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;
            if (material)
            {
                t.fontSharedMaterial = material;
                t.UpdateMeshPadding();
            }
            return t;
        }

        /// <summary>
        /// Our own copy of the font's material, so that no other text changes: for the letters, or for the dark copy behind
        /// them. Null when it can't be made.
        /// </summary>
        private static Material MaterialFor(TMP_FontAsset font, int look, bool back)
        {
            if (!font || !font.material) return null;
            if (materialFont != font) { Array.Clear(Materials, 0, Materials.Length); materialFont = font; }
            look = Mathf.Clamp(look, 0, Looks - 1);
            if (look != Layered) back = false;   // outlined letters and their copy share one
            int at = look * 2 + (back ? 1 : 0);
            if (Materials[at]) return Materials[at];
            try
            {
                var m = new Material(font.material) { name = font.material.name + " (ModHud " + at.ToString(CultureInfo.InvariantCulture) + ")", hideFlags = HideFlags.DontSave };
                if (look == Layered)
                {
                    // No outline on either: a letter's edge is in the copy behind, so it never lies on the letter beside it.
                    m.DisableKeyword(ShaderUtilities.Keyword_Outline);
                    m.SetFloat(ShaderUtilities.ID_OutlineWidth, 0f);
                    if (back)
                    {
                        m.SetColor(ShaderUtilities.ID_FaceColor, Color.white);   // the text's colour is the edge's
                        m.SetFloat(ShaderUtilities.ID_FaceDilate, 0.45f);
                    }
                }
                else
                {
                    m.EnableKeyword(ShaderUtilities.Keyword_Outline);
                    m.SetFloat(ShaderUtilities.ID_OutlineWidth, look == 0 ? 0.30f : 0.36f);
                    m.SetColor(ShaderUtilities.ID_OutlineColor, Edge);
                    // A thicker outline eats into the letters; the face grows to match.
                    m.SetFloat(ShaderUtilities.ID_FaceDilate, look == 0 ? 0.15f : 0.22f);
                }
                return Materials[at] = GameAssets.Keep(m);
            }
            catch (Exception e)
            {
                NotifyFeature.Once("hud-material", "[hud] couldn't make the outline; plain letters with a shadow: " + e.Message);
                return null;
            }
        }

        private static void Fail(string what, Exception e)
        {
            if (errors++ < 10) ModdingToolkitPlugin.LogSource?.LogWarning("[hud] " + what + " failed: " + e);
        }
    }
}
