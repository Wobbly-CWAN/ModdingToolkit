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
            internal BaseUnityPlugin Owner;
            internal string Title;
            internal Action<MenuPage> Build;
        }

        internal const string ConfigSection = "Mods menu";

        private static readonly List<Registration> registrations = new List<Registration>();
        private static readonly HashSet<string> logged = new HashSet<string>();

        internal static ConfigEntry<KeyboardShortcut> OpenKey { get; private set; }
        internal static ConfigEntry<bool> OpenWithSandboxButton { get; private set; }

        /// <summary>True once the game hooks are in.</summary>
        internal static bool Enabled { get; private set; }

        internal static IList<Registration> Pages => registrations;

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

        internal static void Add(BaseUnityPlugin mod, string title, Action<MenuPage> build)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (build == null) throw new ArgumentNullException(nameof(build));
            if (string.IsNullOrEmpty(title)) title = Callbacks.Name(mod);
            foreach (var r in registrations)
                if (r.Owner == mod && r.Title == title) { r.Build = build; return; }
            registrations.Add(new Registration { Owner = mod, Title = title, Build = build });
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

        internal static void Refresh(ModPlayer p)
        {
            if (!Enabled) return;
            try { RefreshGame(p); }
            catch (Exception e) { Once("Refresh", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)] private static bool IsOpenGame(ModPlayer p) => MenuCanvases.IsOpen(p);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void OpenGame(ModPlayer p) => MenuCanvases.Open(p);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void CloseGame(ModPlayer p) => MenuCanvases.Close(p);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void RefreshGame(ModPlayer p) => MenuCanvases.Refresh(p);

        private static void Once(string what, Exception e)
        {
            if (logged.Add(what)) ModdingToolkitPlugin.LogSource?.LogWarning($"ModMenu.{what} failed: {e}");
        }
    }
}
