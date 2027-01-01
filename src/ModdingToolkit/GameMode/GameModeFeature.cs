using System;
using System.Collections.Generic;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// The game mode switch: the state, the one hold, and what happens on a change. The state is one immutable object (null in
    /// free roam) because ActiveHere and the values sent to joined PCs are read off the main thread; everything else here is
    /// main thread only.
    /// </summary>
    internal static class GameModeFeature
    {
        private static volatile ModGameModeInfo state;
        private static ModGameModeHold hold;
        private static ModdingToolkitPlugin toolkit;

        // depth: above 0 inside a round of handlers; Begin is refused there and Dispose and Change wait. loadedDepth: of those,
        // inside ModWorld.Loaded.
        private static int depth, loadedDepth;
        // Remembered Changes being carried out inside one another.
        private static int chained;
        private static bool raiseOwed;
        // The one remembered call; null options: Dispose.
        private static ModGameModeHold waiting;
        private static ModGameModeOptions waitingChange;
        private static readonly HashSet<string> Refusals = new HashSet<string>();
        private static bool warnedThread;

        internal static readonly HashSet<string> CarryingOn = new HashSet<string>();

        internal static ModGameModeInfo State => state;
        internal static event Action Changed;

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[gamemode] " + s);
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[gamemode] " + s);

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!NetFeature.Ready) throw new InvalidOperationException("the network feature is off, so the host can't be known");
            if (!WorldEvents.Ready) throw new InvalidOperationException("world events are off, so a world can't be seen ending");
            toolkit = plugin;
            NetFeature.SessionChanged += OnSessionChanged;
            DebugScreen.AddSection(plugin, "Game mode", () => new[] { GameModeTexts.Debug(state) });
            GameModeRules.Ready = true;
            // The switch works on this PC without it.
            Guard("the game mode channel", () => GameModeNet.Init(plugin));
        }

        internal static void CarriesOn(PluginBase mod)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            var guid = Guid(mod);
            lock (CarryingOn) CarryingOn.Add(guid);
        }

        private static string Guid(PluginBase mod)
        {
            try { return mod.Info.Metadata.GUID; } catch { return mod.GetType().FullName; }
        }

        internal static ModGameModeHold Begin(PluginBase mod, ModGameModeOptions mode, out string whyNot)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            whyNot = Refusal();
            if (whyNot != null)
            {
                var asks = Callbacks.Name(mod);
                // Once per asking mod and reason until the hold changes: a mod may ask again every few seconds.
                if (!NetFeature.Ready || !NetFeature.OnMain) Warn(asks + " can't take control: " + whyNot);
                else if (Refusals.Add(asks + "\n" + whyNot)) Warn(asks + " can't take control: " + whyNot);
                return null;
            }
            var info = GameModeRules.Make(Guid(mod), Callbacks.Name(mod), mode, s => Warn(Callbacks.Name(mod) + ": " + s));
            var h = hold = new ModGameModeHold(mod);
            Refusals.Clear();
            Log($"{info.OwnerName} takes control: {info.Name} ({info.Pack}:{info.Mode})");
            Apply(info, true);
            return h;
        }

        private static string Refusal()
        {
            var never = GameModeRules.NeverWhy();
            if (never != null) return never;
            if (!NetFeature.OnMain) return GameModeTexts.NotMain;
            var s = state;
            if (hold != null && !hold.Ended && s != null) return GameModeTexts.HasControl(s.OwnerName, s.Name);
            if (NetFeature.IsOnlineClient()) return GameModeTexts.OnlyHost;
            if (WorldEvents.Unloading || ModWorld.Kind == WorldKind.None) return GameModeTexts.NoWorld;
            if (loadedDepth > 0) return GameModeTexts.InLoaded;
            if (depth > 0) return GameModeTexts.InChanged;
            return null;
        }

        private static bool OffMain()
        {
            if (NetFeature.OnMain) return false;
            if (!warnedThread) { warnedThread = true; Warn("a game mode hold was used off the main thread; nothing happened"); }
            return true;
        }

        internal static void Change(ModGameModeHold h, ModGameModeOptions mode)
        {
            if (OffMain() || h.Ended || h != hold || WorldEvents.Unloading) return;
            if (depth > 0) { waiting = h; waitingChange = mode ?? new ModGameModeOptions(); return; }
            var owner = h.Owner;
            var info = GameModeRules.Make(Guid(owner), Callbacks.Name(owner), mode, s => Warn(Callbacks.Name(owner) + ": " + s));
            Log($"{info.OwnerName} changes to {info.Name} ({info.Pack}:{info.Mode})");
            Apply(info);
        }

        internal static void End(ModGameModeHold h)
        {
            if (OffMain() || h.Ended || h != hold) return;
            // The state stays until the world is gone, so nothing starts in the world that's closing.
            if (WorldEvents.Unloading) { h.Ended = true; return; }
            if (depth > 0) { waiting = h; waitingChange = null; return; }
            Drop("let go");
        }

        private static void Drop(string why)
        {
            var h = hold;
            if (h == null) return;
            h.Ended = true;
            hold = null;
            waiting = null;
            Refusals.Clear();
            Log("free roam (" + why + ")");
            Apply(null);
        }

        /// <summary>On a joined PC: the host's state is this PC's.</summary>
        internal static void ApplyFromHost(ModGameModeInfo next)
        {
            if (!GameModeRules.Ready) return;
            Log(next != null ? $"the host's game mode: {next.Name} ({next.Pack}:{next.Mode})" : "free roam (the host says so)");
            Apply(next);
        }

        // "On a change", in this order. One round around all of it: what a handler asks for is carried out after the last step.
        private static void Apply(ModGameModeInfo next, bool started = false)
        {
            WorldEvents.EnterDispatch();
            depth++;
            try
            {
                Guard("checking ActiveHere", () => Here.Check());   // what went off for another reason isn't the mode's
                var previous = state;
                state = next;
                List<WorldConfigFile> off = null;
                Guard("checking ActiveHere", () => off = Here.Check());
                Guard("permissions", PermissionsFeature.MarkDirty);
                RaiseChanged();
                Guard("the Mods menu", () => ModMenu.Refresh());
                if (started) Guard("the host's notice", () => Announce(next, off));
                Guard("telling the other PCs", () => GameModeNet.Changed(previous, next));
            }
            finally
            {
                try { WorldEvents.ExitDispatch(); }
                finally { Leave(); }
            }
        }

        // What went off, for the host's player 1: cheats, and each mod that stepped back by name.
        private static void Announce(ModGameModeInfo mode, List<WorldConfigFile> wentOff)
        {
            var names = new List<string>();
            if (ModCheats.On) names.Add(GameModeRules.Cheats);
            if (wentOff != null)
                foreach (var f in wentOff)
                {
                    if (!WorldFeature.HasFeature(f)) continue;
                    var name = Callbacks.Name(f.Owner);
                    if (!names.Contains(name)) names.Add(name);
                }
            if (names.Count == 0) return;
            foreach (var p in Net.LocalPlayers)
            {
                if (!p.CanChangeHostRules) continue;
                ModNotify.Show(toolkit, p, ModNotifyPlace.Feed, GameModeTexts.Started(mode.Name, mode.OwnerName, names));
                return;
            }
        }

        private static void Guard(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { Warn(what + " failed: " + e); }
        }

        private static void RaiseChanged()
        {
            var handlers = Changed;
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList())
            {
                var one = (Action)d;
                try { one(); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"[{WorldEvents.Owner(one)}] ModGameMode.Changed handler failed: {e}")); }
            }
        }

        // Rounds of handlers outside Apply: ActiveHereChanged (Here.Check) and ModWorld.Loaded.
        internal static void Enter() => depth++;

        internal static void Leave()
        {
            if (--depth > 0 || waiting == null) return;
            var h = waiting;
            var change = waitingChange;
            waiting = null;
            waitingChange = null;
            if (h != hold || h.Ended) return;   // a world unload dropped it meanwhile
            if (change == null) { End(h); return; }
            // Change leads back here: a mod that calls it from every Changed handler would otherwise overflow the stack.
            if (chained >= 8)
            {
                Warn(Callbacks.Name(h.Owner) + " changes the game mode from its own Changed handler again and again; the last change was dropped");
                return;
            }
            chained++;
            try { Change(h, change); }
            finally { chained--; }
        }

        internal static void EnterLoaded() { loadedDepth++; Enter(); }

        internal static void LeaveLoaded() { loadedDepth--; Leave(); }

        // ---- the world ----

        /// <summary>
        /// From WorldEvents.BeginUnload, after Kind reads None and before the unload counts as over: the state goes without a
        /// word. <see cref="RaiseOwed"/> tells the mods once every ActiveHere has been checked.
        /// </summary>
        internal static void ClearForUnload()
        {
            Guard("the game mode channel", () => GameModeNet.Unloading(state != null));
            if (hold == null && state == null) return;
            if (hold != null) hold.Ended = true;
            hold = null;
            waiting = null;
            Refusals.Clear();
            state = null;
            raiseOwed = true;
            Log("free roam (the world is unloading)");
        }

        internal static void RaiseOwed()
        {
            if (!raiseOwed) return;
            raiseOwed = false;
            Enter();
            try
            {
                Guard("permissions", PermissionsFeature.MarkDirty);
                RaiseChanged();
                Guard("the Mods menu", () => ModMenu.Refresh());
            }
            finally { Leave(); }
        }

        /// <summary>Four times a second, from Here.Tick.</summary>
        internal static void Tick()
        {
            RaiseOwed();
            Guard("sending the game mode", GameModeNet.Tick);
            // A destroyed plugin reads as null through Unity's check. On Game Pass a plugin isn't a Unity object.
            if (hold != null && (object)hold.Owner is UnityEngine.Object o && !o) End(hold);
        }

        private static void OnSessionChanged()
        {
            GameModeNet.SessionChanged();
            if (hold != null && !NetFeature.IsAuthority()) End(hold);
            // A state without a hold is the former host's. During an unload it goes with the world.
            else if (hold == null && state != null && !WorldEvents.Unloading) Apply(null);
        }
    }
}
