using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// The custom-hosting flow on the game (same on 0.9.6.5 to 1.2): a copy of the World page's Host button, the window
    /// (a main-menu kit window), Start → the game's slot picker (UISaveSystemCanvas.PlaySlotSelectionSystem_HostOwnIfTutorial,
    /// which plays the tutorial offline instead when it isn't done) → BeforeHost → GameInstance.Play(online, the slot's last
    /// scene, Game), as Host does. <see cref="ModHostSetup.Current"/> is cleared by any other Play and by a return to the main
    /// menu. Main thread.
    /// </summary>
    internal static class HostSetupGame
    {
        private static ModdingToolkitPlugin plugin;
        private static UIMainMenuWorldCanvas world;
        private static ClonedButton button;
        private static ModWindow window;
        private static bool playing;            // our own Play call: the Play prefix keeps Current
        private static bool leftMainMenu;       // the session has left the main menu since Current was set
        private static string lastReason, cancelReason;
        private static float nextCheck;
        /// <summary>The test seam: the slot picker's callback runs BeforeHost but doesn't Play.</summary>
        internal static bool TestNoPlay;
        internal static int PickerCalls;

        internal static void Install(ModdingToolkitPlugin owner)
        {
            plugin = owner;
            var show = AccessTools.DeclaredMethod(typeof(UIMainMenuWorldCanvas), "Show", Type.EmptyTypes) ?? throw new MissingMethodException("UIMainMenuWorldCanvas", "Show");
            var play = AccessTools.Method(typeof(GameInstance), "Play", new[] { typeof(bool), typeof(LoadScene), typeof(WobblyNetworkFilter), typeof(bool) }) ?? throw new MissingMethodException("GameInstance", "Play");
            if (AccessTools.Method(typeof(UISaveSystemCanvas), "PlaySlotSelectionSystem_HostOwnIfTutorial", new[] { typeof(Action) }) == null)
                throw new MissingMethodException("UISaveSystemCanvas", "PlaySlotSelectionSystem_HostOwnIfTutorial");
            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".hostsetup");
            harmony.Patch(show, postfix: new HarmonyMethod(AccessTools.Method(typeof(HostSetupGame), nameof(ShowPostfix))));
            harmony.Patch(play, prefix: new HarmonyMethod(AccessTools.Method(typeof(HostSetupGame), nameof(PlayPrefix))));
        }

        // =====================================================================================================
        // the button
        // =====================================================================================================

        private static void ShowPostfix(UIMainMenuWorldCanvas __instance)
        {
            try
            {
                world = __instance;
                RefreshButton();
            }
            catch (Exception e) { HostSetupFeature.Log("show", "Custom game: adding the button to the World page failed: " + e); }
        }

        /// <summary>The button shows once a section is registered (and the World page has a Host button to copy).</summary>
        internal static void RefreshButton()
        {
            if (!world) return;
            bool want = HostSetupFeature.Sections.Count > 0;
            if (button == null || !button.Clone)
            {
                if (!want) return;
                var host = ButtonCloner.FindByPersistent(world.transform, "OnHostButtonClicked");
                if (!host) { HostSetupFeature.Log("no host", "Custom game: the World page has no Host button on this game version; the custom game button isn't shown"); return; }
                button = ButtonCloner.Clone(host, HostSetupFeature.ButtonLabel, OnButton);
            }
            button.SetVisible(want);
        }

        internal static Button ButtonObject => button != null && button.Clone && button.Unit && button.Unit.activeInHierarchy ? button.Clone : null;

        // =====================================================================================================
        // the window
        // =====================================================================================================

        private static void OnButton()
        {
            try { OpenWindow(); }
            catch (Exception e) { HostSetupFeature.Log("open", "Custom game: opening the window failed: " + e); }
        }

        internal static ModWindow OpenWindow()
        {
            if (window != null && window.Active) return window;
            if (HostSetupFeature.Sections.Count == 0) return null;
            lastReason = HostSetupFeature.Reason();
            var w = KitWindows.OpenWindow(plugin, null, HostSetupFeature.WindowTitle, new[] { new ModWindowTab(HostSetupFeature.WindowTitle, Build) }, OnWindowDone,
                                          new ModWindowOptions { Size = ModWindowSize.Medium }, true);
            if (!w.Active) return w;
            window = w;
            if (world) world.Hide();
            nextCheck = Time.unscaledTime + 0.25f;
            return w;
        }

        /// <summary>Closed without Start (B, Esc, Close): the World page again, with the cursor on the button.</summary>
        private static void OnWindowDone(ModWindow w)
        {
            if (window == w) window = null;
            if (w.How == ModWindowEnd.Closed) return;   // Start (it shows the World page itself), or a scene change
            if (w.How == ModWindowEnd.ClosedByGame && !KitWindows.OnMainMenu()) return;
            ShowWorld();
        }

        private static void ShowWorld()
        {
            if (!world) return;
            world.Show();
            var b = ButtonObject;
            if (b)
            {
                try { world.SetSelected(b.gameObject); } catch { }
            }
        }

        private static void Build(MenuPage p)
        {
            p.Info("Host a game with these settings. Nothing applies until you pick a save slot; the Host button stays the game's own.");
            if (!string.IsNullOrEmpty(cancelReason)) p.AddNote("Not hosted: " + cancelReason);
            foreach (var s in HostSetupFeature.Sections.ToArray())
            {
                p.AddHeader(s.Title);
                var sp = new MenuPage(s.Mod, null, s.Title, p.Window);
                var sec = s;
                Callbacks.Guard(sec.Mod, $"host section '{sec.Title}'", () => sec.Build(sp));
                foreach (var r in sp.Rows)
                {
                    if (r == null) continue;
                    if (r.Kind == RowKind.Info || r.Kind == RowKind.Text) r.Kind = RowKind.Note;   // a section's text stays in its section
                    p.Rows.Add(r);
                }
            }
            p.AddSeparator();
            string reason = HostSetupFeature.Reason();
            lastReason = reason;
            if (reason != null) p.AddNote(reason);
            var start = p.AddButton("Start", OnStart);
            start.Enabled = reason == null;
            start.Help = reason ?? "Pick a save slot next, then the game hosts with these settings.";
        }

        private static void OnStart()
        {
            if (HostSetupFeature.Reason() != null) { window?.Refresh(); return; }
            cancelReason = null;
            var w = window;
            window = null;
            w?.End(ModWindowEnd.Closed, null);
            ShowWorld();
            var picker = UnitySingleton<UISaveSystemCanvas>.Instance;
            if (!picker) { HostSetupFeature.Log("picker", "Custom game: the game's save slot picker isn't there"); return; }
            PickerCalls++;
            picker.PlaySlotSelectionSystem_HostOwnIfTutorial(OnSlotChosen);
        }

        /// <summary>The picker's callback (a slot picked, the tutorial done): BeforeHost, then host.</summary>
        internal static void OnSlotChosen()
        {
            try
            {
                int slot = 0, playerSlot = -1;
                try
                {
                    var data = SaveGameManager.InstanceRaw ? SaveGameManager.InstanceRaw.GetActiveSlotData() : null;
                    if (data != null) { slot = data.GetSaveSlot(); playerSlot = data.lastSelectedPlayerSlot; }
                }
                catch { }
                var ctx = new ModHostContext(slot, playerSlot);
                if (!HostSetupFeature.RunBeforeHost(ctx))
                {
                    cancelReason = ctx.CancelReason;
                    ModdingToolkitPlugin.LogSource?.LogInfo("Custom game: not hosted: " + ctx.CancelReason);
                    if (!TestNoPlay) OpenWindow();
                    return;
                }
                HostSetupFeature.Current = ctx;
                leftMainMenu = false;
                if (TestNoPlay) return;
                var gi = UnitySingleton<GameInstance>.Instance;
                if (!gi) { HostSetupFeature.Current = null; return; }
                playing = true;
                try { gi.Play(true, LastScene(), WobblyNetworkFilter.Game); }
                finally { playing = false; }
            }
            catch (Exception e)
            {
                HostSetupFeature.Current = null;
                ModdingToolkitPlugin.LogSource?.LogWarning("Custom game: hosting failed: " + e);
            }
        }

        /// <summary>The slot's last scene, as Host uses on 1.0+; 0.9.6.5 has no such call and hosts Wobbly Island, as its Host does.</summary>
        private static LoadScene LastScene()
        {
            try { return LastSceneGame(); }
            catch (Exception) { return LoadScene.WobblyIsland; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static LoadScene LastSceneGame() => SaveGameManager.InstanceRaw.GetLastLoadedScene();

        private static void PlayPrefix()
        {
            if (!playing && HostSetupFeature.Current != null) HostSetupFeature.Current = null;
        }

        /// <summary>Every frame (from the kit's upkeep): the window's reason, and the session's end on the main menu.</summary>
        internal static void Tick()
        {
            if (HostSetupFeature.Current != null)
            {
                bool menu = KitWindows.OnMainMenu();
                if (!menu) leftMainMenu = true;
                else if (leftMainMenu) { HostSetupFeature.Current = null; leftMainMenu = false; }
            }
            if (window != null && window.Active && Time.unscaledTime >= nextCheck)
            {
                nextCheck = Time.unscaledTime + 0.25f;
                string r = HostSetupFeature.Reason();
                if (r != lastReason) { lastReason = r; window.Refresh(); }
            }
        }

        internal static ModWindow Window => window != null && window.Active ? window : null;
    }
}
