using System;
using System.Collections.Generic;
using System.Threading;
using BepInEx;
using Rewired;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The open kit windows, in stacking order (a later one is on top of its player's earlier ones), their upkeep each frame
    /// (from <see cref="MenuRunner"/>), and how they end: the mod, the player (B at a tab's top page, the pause button), the
    /// game taking the view away, the player leaving, the world unloading. Main thread.
    /// </summary>
    internal static class KitWindows
    {
        private static readonly List<ModWindow> open = new List<ModWindow>();
        private static readonly HashSet<string> logged = new HashSet<string>();
        private static bool installed;
        private static int mainThread;
        private static int errors;

        /// <summary>The window the keyboard drives this frame (the keyboard owner's top window, or the main menu's), or null.</summary>
        internal static KitHost KeysHost { get; private set; }

        /// <summary>Set beside <see cref="KeysHost"/>: closes the top window on Tab, when its options say so; else null.</summary>
        internal static Action KeysCloser { get; private set; }

        internal static IReadOnlyList<ModWindow> Open => open;

        internal static void Install(ModdingToolkitPlugin plugin)
        {
            if (installed) return;
            mainThread = Thread.CurrentThread.ManagedThreadId;
            KitPrefabs.Resolve();
            GameInstance.onUnassignedPlayerController += GameDelegate.Of<GameInstance.OnUnassignedPlayerController>((Action<PlayerController>)OnUnassigned);
            MenuRunner.Ensure(plugin.gameObject);
            installed = true;
        }

        // =====================================================================================================
        // opening
        // =====================================================================================================

        /// <summary>A window in <paramref name="player"/>'s view (in a world), or in the main menu's when <paramref name="player"/> is null and <paramref name="mainMenu"/>. Never throws.</summary>
        internal static ModWindow OpenWindow(PluginBase mod, ModPlayer player, string title, IList<ModWindowTab> tabs, Action<ModWindow> done, ModWindowOptions options, bool mainMenu)
        {
            var w = new ModWindow(mod, player, title, tabs, done, options);
            string why = null;
            PlayerController pc = null;
            try
            {
                if (!installed) why = "kit windows are off on this game version";
                else if (Thread.CurrentThread.ManagedThreadId != mainThread) why = "OpenWindow was called off the main thread";
                else if (w.Tabs.Count == 0) why = "no page to show (no build, or no tabs)";
                else if (mainMenu)
                {
                    if (!OnMainMenu()) why = "the main menu isn't showing";
                }
                else
                {
                    pc = player?.GameController as PlayerController;
                    if (player == null || !pc) why = "no player";
                    else if (!pc.IsLocal()) why = "the player isn't local";
                    else if (OnMainMenu()) why = "not in a world";
                }
                if (why == null)
                {
                    var view = KitWindowView.Make(w, pc, out why);
                    if (view != null)
                    {
                        w.View = view;
                        open.Add(w);
                        view.Open(pc ? MenuCanvases.OpenCanvasOf(pc) : null);
                        return w;
                    }
                }
            }
            catch (Exception e) { why = "opening it failed: " + e.Message; Once("open", "Kit window: opening failed: " + e); }
            if (logged.Add("notshown " + Callbacks.Name(mod) + "/" + why))
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(mod)}] the window '{title}' can't open: {why}");
            w.End(ModWindowEnd.NotShown, why);
            return w;
        }

        internal static bool OnMainMenu() => CurrentScene() == LoadScene.MainMenu;

        /// <summary>The world is being left (the game is loading another scene): its windows end as WorldUnloaded.</summary>
        private static bool WorldGoing()
        {
            try
            {
                var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                return active.IsValid() && (active.name == "LoadingScene" || active.name == "MainMenu");
            }
            catch { return false; }
        }

        /// <summary>The game's loaded scene (a window ends when it changes: the world unloaded, or the main menu left).</summary>
        internal static LoadScene CurrentScene()
        {
            try { return WorldEvents.ActiveLoadScene(); } catch { return LoadScene.Invaild; }
        }

        internal static void Forget(ModWindow w) => open.Remove(w);

        /// <summary>The open windows' views.</summary>
        internal static IEnumerable<KitWindowView> Views()
        {
            foreach (var w in open) if (w.View != null) yield return w.View;
        }

        internal static bool HasWindow(PlayerController pc)
        {
            foreach (var w in open) if (w.View != null && w.View.Pc == pc && pc) return true;
            return false;
        }

        /// <summary>The top window of <paramref name="pc"/> (null: the main menu's).</summary>
        internal static KitWindowView Top(PlayerController pc)
        {
            for (int i = open.Count - 1; i >= 0; i--)
            {
                var v = open[i].View;
                if (v != null && (pc ? v.Pc == pc : v.MainMenu)) return v;
            }
            return null;
        }

        internal static bool IsTop(KitWindowView v) => v != null && Top(v.Pc) == v;

        /// <summary>A pad's Start with a window on top for that player closes it (instead of pausing).</summary>
        internal static bool CloseTopOnPause(PlayerController pc)
        {
            var top = pc ? Top(pc) : null;
            if (top == null || !KitStack.OnTop(top)) return false;
            top.Window.End(ModWindowEnd.ClosedByPlayer, null);
            return true;
        }

        // =====================================================================================================
        // per frame
        // =====================================================================================================

        internal static void Tick()
        {
            KeysHost = null;
            KeysCloser = null;
            try
            {
                KitField.Tick();
                if (HostSetupFeature.Available) HostSetupGame.Tick();
                if (open.Count == 0) return;
                var snapshot = open.ToArray();
                foreach (var w in snapshot)
                {
                    var v = w.View;
                    if (v == null || !w.Active) continue;
                    // The scene first: a world unloading takes the player's UI (and the window) with it.
                    var scene = CurrentScene();
                    if (scene != v.OpenedScene || (!v.MainMenu && WorldGoing()))
                    {
                        w.End(v.MainMenu ? ModWindowEnd.ClosedByGame : ModWindowEnd.WorldUnloaded, null);
                        continue;
                    }
                    if (v.Destroyed || !v.Alive)
                    {
                        w.End(v.Pc || v.MainMenu ? ModWindowEnd.ClosedByGame : ModWindowEnd.PlayerLeft, null);
                        continue;
                    }
                    if (!v.MainMenu && !v.Pc) { w.End(ModWindowEnd.PlayerLeft, null); continue; }
                    try { v.Tick(KitStack.OnTop(v)); }
                    catch (Exception e) { Once("tick " + Callbacks.Name(w.Mod), "Kit window upkeep failed: " + e); }
                }
                var keysPc = KeyboardPc();
                var top = keysPc ? Top(keysPc) : null;
                if (top == null && OnMainMenu()) top = Top(null);
                if (top != null && top.Window.Active && KitStack.OnTop(top))
                {
                    KeysHost = top;
                    var window = top.Window;
                    if (window.Options.TabCloses) KeysCloser = window.Close;
                }
                errors = 0;
            }
            catch (Exception e)
            {
                if (++errors == 1) ModdingToolkitPlugin.LogSource?.LogWarning("Kit windows update failed: " + e);
            }
        }

        /// <summary>The keys when the Tab menu isn't installed (its upkeep drives them otherwise).</summary>
        internal static void TickKeysAlone()
        {
            try { KitKeys.Tick(KeysHost, KeysHost != null, KeysCloser, KeyCode.Tab); }
            catch { KitKeys.Release(); }
        }

        /// <summary>The local player whose Rewired player has the keyboard, else local player 1.</summary>
        internal static PlayerController KeyboardPc()
        {
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            var list = gi ? gi.GetLocalPlayerControllers() : null;
            if (list == null) return null;
            PlayerController p1 = null, any = null;
            foreach (var pc in list)
            {
                if (!pc) continue;
                try
                {
                    var rp = pc.GetPlayerControllerInputManager()?.GetRewiredPlayer();
                    if (rp != null && rp.controllers.hasKeyboard) return pc;
                }
                catch { }
                if (pc.GetLocalPlayerid() == 0) p1 = pc;
                if (!any) any = pc;
            }
            return p1 ? p1 : any;
        }

        private static void OnUnassigned(PlayerController pc)
        {
            try
            {
                foreach (var w in open.ToArray())
                    if (w.View != null && w.View.Pc == pc) w.End(ModWindowEnd.PlayerLeft, null);
            }
            catch (Exception e) { Once("unassign", "Closing a leaving player's windows failed: " + e); }
        }

        private static void Once(string key, string message)
        {
            if (logged.Add(key)) ModdingToolkitPlugin.LogSource?.LogWarning(message);
        }
    }
}
