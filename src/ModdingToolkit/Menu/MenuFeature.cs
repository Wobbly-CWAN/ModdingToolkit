using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The in-game mods menu (feature B) and its hotkeys (C): the page registry, the hotkey config and the API
    /// dispatch. No game types in here, so <see cref="ModMenu"/> works on any game version; the game side is
    /// <see cref="MenuCanvases"/>, reached only through the non-inlined wrappers below, inside a try.
    /// </summary>
    internal static class MenuFeature
    {
        internal sealed class Registration
        {
            internal PluginBase Owner;
            internal string Title;
            internal Action<MenuPage> Build;            // a page of rows, or
            internal Func<ModPlayer, object> Make;      // one of the game's own menus
            internal ModIcon Icon;
            internal Action<ModPlayer> Run;             // or an action: the menu closes first
            internal Func<ModPlayer, bool> Shown;       // null: always listed
            internal bool ShownFailed;                  // its Shown threw and that's in the log
        }

        private static ModIcon actionIcon;
        private static ModIcon ActionIcon => actionIcon ?? (actionIcon = ModIcon.FromResource(typeof(MenuFeature).Assembly, "ModdingToolkit.action-icon.png"));

        internal const string ConfigSection = "Mods menu";

        private static readonly List<Registration> registrations = new List<Registration>();
        private static readonly HashSet<string> logged = new HashSet<string>();

        internal static ConfigEntry<KeyboardShortcut> OpenKey { get; private set; }
        internal static ConfigEntry<bool> OpenWithSandboxButton { get; private set; }

        /// <summary>True once the game hooks are in.</summary>
        internal static bool Enabled { get; private set; }

        internal static IList<Registration> Pages => registrations;

        private static readonly HashSet<WorldConfigFile> hookedFiles = new HashSet<WorldConfigFile>();
        private static readonly HashSet<WorldSetting<bool>> hookedActivations = new HashSet<WorldSetting<bool>>();
        private static bool rootsDirty;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            Install(plugin);
            // Bound after the hooks are in: on a game where the menu is off, its keys don't show on the settings page.
            OpenWithSandboxButton = plugin.Config.Bind(ConfigSection, "OpenWithSandboxButton", true,
                "Open the mods menu in free roam with the game's Sandbox menu button: R3 on a controller, Tab on the keyboard. Each player opens their own.");
            OpenKey = plugin.Config.Bind(ConfigSection, "OpenKey", new KeyboardShortcut(KeyCode.F2),
                "Opens and closes the mods menu of the player who plays on the keyboard.");
            SettingsFeature.ToolkitLabels[ConfigSection + "/OpenWithSandboxButton"] = "Mods menu on R3 / Tab";
            SettingsFeature.ToolkitLabels[ConfigSection + "/OpenKey"] = "Mods menu key";
            Enabled = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Install(ModdingToolkitPlugin plugin) => MenuCanvases.Install(plugin);

        /// <summary>A root entry, keyed by mod and title: a second call with the same key replaces the first.</summary>
        internal static void Add(PluginBase mod, string title, ModIcon icon, Action<MenuPage> build, Func<ModPlayer, object> make,
                                 Func<ModPlayer, bool> shown = null)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (build == null && make == null) throw new ArgumentNullException(nameof(build));
            Put(new Registration { Owner = mod, Title = title, Build = build, Make = make, Icon = icon, Shown = shown });
        }

        internal static void AddAction(PluginBase mod, string title, ModIcon icon, Action<ModPlayer> run, Func<ModPlayer, bool> shown = null)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            Put(new Registration { Owner = mod, Title = title, Run = run, Icon = icon ?? ActionIcon, Shown = shown });
        }

        private static void Put(Registration entry)
        {
            var mod = entry.Owner;
            if (string.IsNullOrEmpty(entry.Title)) entry.Title = Callbacks.Name(mod);
            var title = entry.Title;
            for (int i = 0; i < registrations.Count; i++)
            {
                {
                    // A new object in the same place: a root drawn for the old one sees it changed (icon, page, game page) and redraws.
                    var r = registrations[i];
                    if (r.Owner == mod && r.Title == title)
                    {
                        registrations[i] = entry;
                        rootsDirty = true;
                        return;
                    }
                }
            }
            registrations.Add(entry);
            rootsDirty = true;
        }

        /// <summary>A mod is listed when it's on in this world: it has no per-world file, doesn't use activation, or its switch is on.</summary>
        internal static bool Listed(PluginBase mod)
        {
            try
            {
                var file = WorldFeature.Find(mod);
                return file == null || file.Activation == null || file.IsActivated;
            }
            catch (Exception e) { Once("Listed", e); return true; }
        }

        /// <summary>The registered pages whose mod is on in this world, in registration order.</summary>
        internal static List<Registration> ListedPages()
        {
            var list = new List<Registration>(registrations.Count);
            foreach (var r in registrations) if (Listed(r.Owner)) list.Add(r);
            return list;
        }

        /// <summary>Those of <paramref name="entries"/> that are shown to <paramref name="player"/> now.</summary>
        internal static List<Registration> Shown(List<Registration> entries, ModPlayer player)
        {
            var list = new List<Registration>(entries.Count);
            foreach (var r in entries)
            {
                bool on = true;
                if (r.Shown != null)
                    try { on = r.Shown(player); }
                    catch (Exception e)
                    {
                        // Asked about once a second, so the log gets it once.
                        if (!r.ShownFailed) { r.ShownFailed = true; ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"[{Callbacks.Name(r.Owner)}] menu entry '{r.Title}' (shown) failed, so it's listed (said once): {e}")); }
                    }
                if (on) list.Add(r);
            }
            return list;
        }

        /// <summary>Some entry has a shown callback, so an open root is asked now and then.</summary>
        internal static bool AnyShown
        {
            get
            {
                foreach (var r in registrations) if (r.Shown != null) return true;
                return false;
            }
        }

        /// <summary>
        /// Watches every menu mod's activation switch and world loads, so an open root can follow them. Called now and then:
        /// a mod may create its per-world file or call UseActivation after it added its page.
        /// </summary>
        internal static void HookActivations()
        {
            foreach (var r in registrations)
            {
                WorldConfigFile file;
                try { file = WorldFeature.Find(r.Owner); } catch { continue; }
                if (file == null) continue;
                if (hookedFiles.Add(file)) file.WorldChanged += MarkRootsDirty;
                var act = file.Activation;
                if (act != null && hookedActivations.Add(act)) act.Changed += _ => MarkRootsDirty();
            }
        }

        private static void MarkRootsDirty() => rootsDirty = true;

        /// <summary>True once after an activation switch changed or a world loaded or unloaded.</summary>
        internal static bool TakeRootsDirty()
        {
            if (!rootsDirty) return false;
            rootsDirty = false;
            return true;
        }

        /// <summary>
        /// The keys that open the mods menu, for the Mods window ("Mods menu: R3 / Tab / F2"), from the game's bindings for
        /// <paramref name="playerController"/> (a PlayerController, or null). Null when the menu is off or nothing opens it.
        /// </summary>
        internal static string Hint(object playerController)
        {
            if (!Enabled || registrations.Count == 0) return null;
            try { return HintGame(playerController); }
            catch (Exception e) { Once("Hint", e); return null; }
        }

        internal static bool IsOpen(ModPlayer p)
        {
            if (!Enabled || p == null) return false;
            try { return IsOpenGame(p); }
            catch (Exception e) { Once("IsOpen", e); return false; }
        }

        internal static void Open(ModPlayer p)
        {
            if (!Enabled || p == null) return;
            try { OpenGame(p); }
            catch (Exception e) { Once("Open", e); }
        }

        internal static void Close(ModPlayer p)
        {
            if (!Enabled || p == null) return;
            try { CloseGame(p); }
            catch (Exception e) { Once("Close", e); }
        }

        /// <summary>Queued: the open page is rebuilt at the end of the frame (once, however often it's asked).</summary>
        internal static void Refresh(ModPlayer p)
        {
            if (!Enabled) return;
            try { RefreshGame(p); }
            catch (Exception e) { Once("Refresh", e); }
        }

        /// <summary>A row handle's Focus: the cursor goes there at the end of the frame.</summary>
        internal static void Focus(RowSpec s)
        {
            // A drawn row's host takes it directly (windows work without the Tab menu); during a build, the building host.
            if (s.View is KitRowView v && v.Host != null) { v.Host.Focus(s); return; }
            if (!s.Expired && KitHost.BuildingHost != null) { KitHost.BuildingHost.FocusNext = s; return; }
            if (!Enabled) return;
            try { FocusGame(s); }
            catch (Exception e) { Once("Focus", e); }
        }

        /// <summary>A row handle changed a drawn row.</summary>
        internal static void Redraw(RowSpec s)
        {
            if (s.View is KitRowView v && v.Host != null) { v.Host.Redraw(s); return; }
            if (!Enabled) return;
            try { RedrawGame(s); }
            catch (Exception e) { Once("Redraw", e); }
        }

        // ---- the test seam (ModdingToolkit.Testing's KitProbe) ----

        internal static List<KitProbeInfo> ProbeRows(ModPlayer p)
        {
            if (!Enabled || p == null) return new List<KitProbeInfo>();
            try { return ProbeRowsGame(p); }
            catch (Exception e) { Once("ProbeRows", e); return new List<KitProbeInfo>(); }
        }

        internal static bool Probe(ModPlayer p, string action, string label, int dir)
        {
            if (!Enabled || p == null) return false;
            try { return ProbeGame(p, action, label, dir); }
            catch (Exception e) { Once("Probe " + action, e); return false; }
        }

        internal static string ProbeText(ModPlayer p, string what)
        {
            if (!Enabled || (p == null && what != "held" && what != "on" && what != "off")) return null;
            try { return ProbeTextGame(p, what); }
            catch (Exception e) { Once("ProbeText " + what, e); return null; }
        }

        /// <summary>The keyboard key that closes the mods menu (the Sandbox action's key, Tab by default), for the keyboard hold's release.</summary>
        internal static KeyCode CloseKey()
        {
            if (!Enabled) return KeyCode.None;
            try { return CloseKeyGame(); }
            catch { return KeyCode.Tab; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)] private static KeyCode CloseKeyGame() => MenuCanvases.SandboxKey();
        [MethodImpl(MethodImplOptions.NoInlining)] private static void FocusGame(RowSpec s) => MenuCanvases.Focus(s);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void RedrawGame(RowSpec s) => MenuCanvases.Redraw(s);
        [MethodImpl(MethodImplOptions.NoInlining)] private static List<KitProbeInfo> ProbeRowsGame(ModPlayer p) => MenuCanvases.ProbeRows(p);
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool ProbeGame(ModPlayer p, string action, string label, int dir) => MenuCanvases.Probe(p, action, label, dir);
        [MethodImpl(MethodImplOptions.NoInlining)] private static string ProbeTextGame(ModPlayer p, string what) => MenuCanvases.ProbeText(p, what);
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool IsOpenGame(ModPlayer p) => MenuCanvases.IsOpen(p);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void OpenGame(ModPlayer p) => MenuCanvases.Open(p);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void CloseGame(ModPlayer p) => MenuCanvases.Close(p);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void RefreshGame(ModPlayer p) => MenuCanvases.Refresh(p);
        [MethodImpl(MethodImplOptions.NoInlining)] private static string HintGame(object pc) => MenuCanvases.BindingHint(pc);

        private static void Once(string what, Exception e)
        {
            if (logged.Add(what)) ModdingToolkitPlugin.LogSource?.LogWarning($"ModMenu.{what} failed: {e}");
        }
    }

    /// <summary>One row as the test seam sees it (ModdingToolkit.Testing's KitProbe maps it to its KitProbeRow). No game types.</summary>
    internal sealed class KitProbeInfo
    {
        internal int Index;
        internal string Kind, Label, Value, Help, Badge;
        internal bool Enabled, Focused, Greyed, HasIcon;
        internal bool LabelFits = true;                   // the whole label shows (no ellipsis)
        internal float LabelWidth = -1f, LabelRoom = -1f;  // the label's text width and the room it has
        internal bool? Checked;
        internal Color? BadgeColor;
        internal float LabelLeft = -1f, IconLeft = -1f;   // from the row's left edge, in the row's units
        internal object Object;                           // the row's GameObject
    }
}
