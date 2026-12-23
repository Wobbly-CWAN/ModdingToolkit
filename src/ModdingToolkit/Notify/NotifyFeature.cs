using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// What's behind <see cref="ModNotify"/>'s text: per local player, the feed's lines and the centre and headline messages,
    /// drawn by a <see cref="NotifyView"/> under that player's external UI canvas. State is kept per player controller, so
    /// text sent before the player's UI exists shows once it does. A message from the host carries a sequence number
    /// (<see cref="NotifyNet"/>): with ordered delivery off, the EOS exe can deliver out of order, so older ones are skipped.
    /// </summary>
    internal static class NotifyFeature
    {
        internal static bool Ready;
        internal const int FeedLines = 8;
        internal const int MaxText = 200;
        private const float FadeSeconds = 0.5f;

        internal sealed class Msg
        {
            internal string Text, Guid;
            internal Color Color;
            internal float Shown, Seconds;   // Seconds <= 0: until replaced or cleared
            internal uint? Seq;              // from the host
            internal bool Sticky => Seconds <= 0f;
            internal float Alpha(float now)
            {
                if (Sticky) return 1f;
                float left = Shown + Seconds - now;
                return left <= 0f ? 0f : Mathf.Clamp01(left / FadeSeconds);
            }
        }

        internal sealed class State
        {
            internal object Controller;
            internal NotifyView View;
            internal readonly List<Msg> Feed = new List<Msg>();
            internal Msg Center, Upper;
            // The host's sequence numbers (its messages can arrive out of order): per place, the newest Show applied
            // (Center and UpperCenter replace), and per place and mod, the newest Clear.
            internal readonly uint?[] ShowSeq = new uint?[3];
            internal readonly Dictionary<string, uint>[] ClearSeq = { new Dictionary<string, uint>(), new Dictionary<string, uint>(), new Dictionary<string, uint>() };
            internal bool Dirty = true;
        }

        private static readonly Dictionary<object, State> States = new Dictionary<object, State>(ReferenceComparer.Instance);
        private static readonly List<object> Locals = new List<object>();
        private static readonly List<object> Gone = new List<object>();
        private static readonly HashSet<string> Logged = new HashSet<string>();
        private static int errors;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            NotifyGame.Probe();
            Ready = true;
            WorldEvents.UnloadingHandlers += _ => OnUnloading();
            Start("the prompt", () => NotifyPrompts.Init(plugin));
            Start("the input line", () => NotifyInput.Init(plugin));
            Start("text for other machines' players", () => NotifyNet.Init(plugin));
            Start("banners", NotifyBanner.Init);
            ModdingToolkitPlugin.LogSource?.LogInfo("[notify] on: text in each player's view" + (NotifyPrompts.Ready ? $", prompts with up to {NotifyPrompts.MaxChoices} choices" : "")
                + (NotifyInput.Ready ? ", the input line" : "") + (NotifyNet.Ready ? ", to other machines' players from the host" : ""));
        }

        private static void Start(string what, Action init)
        {
            try { init(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning($"[notify] {what} is off: {e.GetType().Name}: {e.Message}"); }
        }

        // ---- the API ----

        internal static ModSendResult Show(PluginBase mod, ModPlayer player, ModNotifyPlace place, string text, ModNotifyOptions o)
        {
            if (!NetFeature.OnMain) { Once("thread", "ModNotify was called from another thread; it works on the main thread only"); return ModSendResult.Failed; }
            try
            {
                if (!Ready) return ModSendResult.Failed;
                if (player == null) return ModSendResult.NoPeer;
                if (!Valid(place)) { Once("place " + (int)place, $"[{Callbacks.Name(mod)}] ModNotify.Show: no place {(int)place} in this toolkit"); return ModSendResult.Failed; }
                text = Cut(mod, "text", text, MaxText);
                if (text.Length == 0) return ModSendResult.Failed;
                float seconds = o?.Seconds ?? DefaultSeconds(place);
                var color = o?.Color ?? Color.white;
                string guid = Guid(mod);
                ModSendResult r;
                if (player.IsLocal)
                {
                    if (!player.IsValid) return ModSendResult.NoPeer;
                    Apply(player.GameController, place, text, seconds, color, guid, null);
                    r = ModSendResult.RanHere;
                }
                else r = NotifyNet.SendShow(player, place, text, seconds, color, guid);
                Echo(mod, player, place, text, r);
                return r;
            }
            catch (Exception e) { Fail("show", e); return ModSendResult.Failed; }
        }

        internal static ModSendResult Clear(PluginBase mod, ModPlayer player, ModNotifyPlace place)
        {
            if (!NetFeature.OnMain) { Once("thread", "ModNotify was called from another thread; it works on the main thread only"); return ModSendResult.Failed; }
            try
            {
                if (!Ready) return ModSendResult.Failed;
                if (player == null) return ModSendResult.NoPeer;
                if (!Valid(place)) return ModSendResult.Failed;
                if (!player.IsLocal) return NotifyNet.SendClear(player, place, Guid(mod));
                if (!player.IsValid) return ModSendResult.NoPeer;
                ApplyClear(player.GameController, place, Guid(mod), null);
                return ModSendResult.RanHere;
            }
            catch (Exception e) { Fail("clear", e); return ModSendResult.Failed; }
        }

        // ---- state ----

        internal static State StateOf(object controller)
        {
            if (controller == null) return null;
            if (!States.TryGetValue(controller, out var s)) States[controller] = s = new State { Controller = controller };
            return s;
        }

        /// <summary>Puts a message up. <paramref name="seq"/> is the host's, for messages from it.</summary>
        internal static void Apply(object controller, ModNotifyPlace place, string text, float seconds, Color color, string guid, uint? seq)
        {
            var s = StateOf(controller);
            if (s == null) return;
            float now = Time.unscaledTime;
            var m = new Msg { Text = text, Guid = guid, Color = color, Shown = now, Seconds = seconds, Seq = seq };
            int p = (int)place;
            // Sent before a Clear from the same mod that already arrived: it was cleared.
            if (seq.HasValue && s.ClearSeq[p].TryGetValue(guid ?? "", out var cleared) && !Newer(seq.Value, cleared)) return;
            if (place == ModNotifyPlace.Feed)
            {
                // The same text while it shows only restarts its time (and takes the newer sequence number).
                foreach (var l in s.Feed)
                    if (l.Text == text && l.Guid == guid && l.Alpha(now) > 0f)
                    {
                        l.Shown = now; l.Seconds = seconds; l.Color = color; s.Dirty = true;
                        if (seq.HasValue && (!l.Seq.HasValue || Newer(seq.Value, l.Seq.Value))) l.Seq = seq;
                        return;
                    }
                int at = s.Feed.Count;
                if (seq.HasValue)   // in by sequence among the host's lines
                    while (at > 0 && s.Feed[at - 1].Seq.HasValue && Newer(s.Feed[at - 1].Seq.Value, seq.Value)) at--;
                s.Feed.Insert(at, m);
                while (s.Feed.Count > FeedLines * 2) s.Feed.RemoveAt(0);   // history kept for the input line's view
            }
            else
            {
                if (seq.HasValue)
                {
                    if (s.ShowSeq[p].HasValue && !Newer(seq.Value, s.ShowSeq[p].Value)) return;   // a newer one replaced it
                    s.ShowSeq[p] = seq;
                }
                if (place == ModNotifyPlace.Center) s.Center = m; else s.Upper = m;
            }
            s.Dirty = true;
        }

        internal static void ApplyClear(object controller, ModNotifyPlace place, string guid, uint? seq)
        {
            var s = StateOf(controller);
            if (s == null) return;
            int p = (int)place;
            if (seq.HasValue)
            {
                var d = s.ClearSeq[p];
                string g = guid ?? "";
                if (!d.TryGetValue(g, out var c) || Newer(seq.Value, c)) d[g] = seq.Value;
            }
            // Only that mod's text, and from the host only what it sent before this Clear.
            bool Older(Msg l) => !seq.HasValue || !l.Seq.HasValue || Newer(seq.Value, l.Seq.Value);
            if (place == ModNotifyPlace.Feed) s.Feed.RemoveAll(l => l.Guid == guid && Older(l));
            else if (place == ModNotifyPlace.Center) { if (s.Center != null && s.Center.Guid == guid && Older(s.Center)) s.Center = null; }
            else if (s.Upper != null && s.Upper.Guid == guid && Older(s.Upper)) s.Upper = null;
            s.Dirty = true;
        }

        /// <summary>a is after b, allowing for wrap-around.</summary>
        internal static bool Newer(uint a, uint b) => (int)(a - b) > 0;

        // ---- each frame ----

        private static readonly List<Action> Deferred = new List<Action>();

        /// <summary>
        /// Runs on the next frame, on the main thread, from any thread: the callbacks of what was never shown (after the
        /// caller has its handle), and calls made off the main thread. Drained even when ModNotify is off on this game.
        /// </summary>
        internal static void Later(Action a) { lock (Deferred) Deferred.Add(a); }

        internal static void Tick()
        {
            Action[] later = null;
            lock (Deferred) if (Deferred.Count > 0) { later = Deferred.ToArray(); Deferred.Clear(); }
            if (later != null) foreach (var a in later) { try { a(); } catch (Exception e) { Fail("a deferred call", e); } }
            if (!Ready) return;
            try
            {
                NotifyGame.LocalControllers(Locals);
                Gone.Clear();
                foreach (var kv in States) if (!Locals.Contains(kv.Key) || !NotifyGame.Alive(kv.Key)) Gone.Add(kv.Key);
                foreach (var c in Gone) { if (States[c].View) UnityEngine.Object.Destroy(States[c].View.gameObject); States.Remove(c); }
                float now = Time.unscaledTime;
                foreach (var s in States.Values)
                {
                    bool typing = NotifyInput.IsOpenFor(s.Controller);
                    if (!s.View && (Visible(s, now) || typing)) s.View = NotifyView.Create(s.Controller);
                    if (s.View) s.View.Draw(s, now, typing);
                    // Faded lines and messages go; the feed keeps a short history for the input line's view.
                    if (s.Center != null && s.Center.Alpha(now) <= 0f) { s.Center = null; s.Dirty = true; }
                    if (s.Upper != null && s.Upper.Alpha(now) <= 0f) { s.Upper = null; s.Dirty = true; }
                }
            }
            catch (Exception e) { Fail("drawing", e); }
            NotifyPrompts.Tick();
            NotifyNet.Tick();
        }

        private static bool Visible(State s, float now)
        {
            if (s.Center != null || s.Upper != null) return true;
            foreach (var l in s.Feed) if (l.Alpha(now) > 0f) return true;
            return false;
        }

        private static void OnUnloading()
        {
            foreach (var s in States.Values)
            {
                s.Feed.Clear(); s.Center = s.Upper = null;
                for (int i = 0; i < s.ShowSeq.Length; i++) { s.ShowSeq[i] = null; s.ClearSeq[i].Clear(); }
                s.Dirty = true;
            }
        }

        /// <summary>The session changed: the host's sequence numbers start again.</summary>
        internal static void ResetSequences()
        {
            foreach (var s in States.Values)
                for (int i = 0; i < s.ShowSeq.Length; i++) { s.ShowSeq[i] = null; s.ClearSeq[i].Clear(); }
        }

        // ---- helpers ----

        internal static bool Valid(ModNotifyPlace place) => place == ModNotifyPlace.Feed || place == ModNotifyPlace.Center || place == ModNotifyPlace.UpperCenter;

        internal static float DefaultSeconds(ModNotifyPlace place) => place == ModNotifyPlace.Center ? 2f : place == ModNotifyPlace.UpperCenter ? 4f : 5f;

        internal static string Guid(PluginBase mod)
        {
            try { return mod?.Info?.Metadata?.GUID ?? ""; } catch { return ""; }
        }

        /// <summary>Characters the game's font lacks show as '?' instead of blank (a chat would log every message, so once).</summary>
        internal static string CleanText(string s)
        {
            s = (s ?? "").Replace("\r", "");
            var c = GameFont.Clean(s, log: false);
            if (!ReferenceEquals(c, s) && c != s) Once("font", "[notify] some text had characters the game's font can't draw (it has ASCII and Latin-1 only); they show as '?'");
            return c;
        }

        /// <summary>The text cleaned for the game's font and cut to <paramref name="max"/> characters (with "…"), line breaks kept; logged once per mod and field.</summary>
        internal static string Cut(PluginBase mod, string what, string s, int max)
        {
            s = CleanText(s);
            if (s.Length <= max) return s;
            Once("cut " + Guid(mod) + what, $"[{Callbacks.Name(mod)}] ModNotify: a {what} over {max} characters was cut");
            return s.Substring(0, max - 1) + "…";
        }

        private static void Echo(PluginBase mod, ModPlayer player, ModNotifyPlace place, string text, ModSendResult r)
        {
            try
            {
                string to = player.IsLocal ? $"P{player.LocalPlayerId + 1}" : player.Name;
                ConsoleFeature.Print($"[{Callbacks.Name(mod)}] {to} {place}: {text}" + (r == ModSendResult.RanHere || r == ModSendResult.Queued ? "" : $" ({r})"));
            }
            catch { }
        }

        internal static void Once(string key, string message)
        {
            lock (Logged) { if (Logged.Count >= 500 || !Logged.Add(key)) return; }
            ModdingToolkitPlugin.LogSource?.LogWarning(message);
        }

        internal static void Fail(string what, Exception e)
        {
            if (errors++ < 10) ModdingToolkitPlugin.LogSource?.LogWarning("[notify] " + what + " failed: " + e);
        }
    }
}
