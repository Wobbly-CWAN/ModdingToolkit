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
        private static bool starting;           // Start is closing the window (its done mustn't reopen the World page)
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
            if (AccessTools.Method(typeof(UISaveSystemCanvas), "PlaySlotSelectionSystem_HostOwnIfTutorial", new[] { typeof(GameAction) }) == null)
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
                // The World page again before the game left the main menu: the custom hosting didn't happen (the game's Play
                // returned early), so there's no custom session.
                if (HostSetupFeature.Current != null && !playing && KitWindows.OnMainMenu()) HostSetupFeature.Current = null;
                // The game shows the World page from its camera animator's state callback (MainMenuAnimationStateMachine.OnStateEnter),
                // where Unity refuses DestroyImmediate: a button made there kept the copy's localizers, which wrote "Tutorial" back
                // into it. So the first button is made in the kit's upkeep (MenuRunner's LateUpdate, later this frame).
                if (button == null || !button.Clone) makePending = true;
                else RefreshButton();
            }
            catch (Exception e) { HostSetupFeature.Log("show", "Custom game: adding the button to the World page failed: " + e); }
        }

        /// <summary>The column's spacer above Back, folded away while the button shows so the column keeps its height.</summary>
        private static GameObject spacer;
        private static bool spacerWasActive;
        /// <summary>The World page showed before its button was made: <see cref="Tick"/> makes it, outside the animator callback.</summary>
        private static bool makePending;

        /// <summary>
        /// The button shows once a section is registered. It's a small button like Tutorial and "Friends Only?", the Host row's
        /// own options: on 1.2 the World page is a VerticalLayoutGroup of rows (a big button with its art, then its small
        /// options), so the button goes in as a row of its own after Host's options, and the spacer above Back folds away so the
        /// column keeps its bounds. A page without that column gets the copy placed below the lowest button instead.
        /// </summary>
        internal static void RefreshButton()
        {
            if (!world) return;
            bool want = HostSetupFeature.Sections.Count > 0;
            if (button == null || !button.Clone)
            {
                if (!want) return;
                var host = ButtonCloner.FindByPersistent(world.transform, "OnHostButtonClicked");
                if (!host) { HostSetupFeature.Log("no host", "Custom game: the World page has no Host button on this game version; the custom game button isn't shown"); return; }
                button = MakeButton(host);
                if (button == null) return;
            }
            button.SetVisible(want);
            if (spacer) spacer.SetActive(spacerWasActive && !want);
        }

        private static ClonedButton MakeButton(Button host)
        {
            spacer = null; spacerWasActive = false;
            // The look: a small button of the same page (Tutorial; Back on a page without one).
            var small = ButtonCloner.FindByPersistent(world.transform, "OnTutorialButtonClicked") ?? ButtonCloner.FindByPersistent(world.transform, "OnBackButtonClicked") ?? host;
            // The column: the layout group that holds Host's row.
            Transform row = host.transform;
            while (row.parent && row.parent != world.transform && !row.parent.GetComponent<VerticalLayoutGroup>()) row = row.parent;
            var column = row.parent ? row.parent.GetComponent<VerticalLayoutGroup>() : null;
            if (!column || small.transform.parent != column.transform)
            {
                HostSetupFeature.Log("no column", "Custom game: the World page has no button column like 1.2's; the button goes below the lowest button");
                return ButtonCloner.Clone(small, HostSetupFeature.ButtonLabel, GameDelegate.Ui(OnButton));
            }
            // After Host's own options: the rows right below it whose buttons have no click set in the scene ("Friends Only?" gets
            // its click in code; the next big button has its own).
            int at = row.GetSiblingIndex();
            Selectable before = host;
            for (int i = at + 1; i < column.transform.childCount; i++)
            {
                var c = column.transform.GetChild(i);
                if (!c.gameObject.activeSelf) continue;
                var b = c.GetComponentInChildren<Button>(true);
                if (!b || b.onClick.GetPersistentEventCount() > 0) break;
                at = i; before = b;
            }
            var bc = ButtonCloner.Clone(small, HostSetupFeature.ButtonLabel, GameDelegate.Ui(OnButton), place: false);
            bc.Unit.transform.SetSiblingIndex(at + 1);
            // The arrows: after the row it follows, as the cloner links them.
            bc.Source = before as Button ?? host;
            bc.Horizontal = false;
            bc.NavFixed = bc.Source.navigation.mode == Navigation.Mode.Explicit;
            // Fold the spacer below it (the gap above Back), so the column stays as tall as the game's.
            for (int i = bc.Unit.transform.GetSiblingIndex() + 1; i < column.transform.childCount; i++)
            {
                var c = column.transform.GetChild(i);
                if (c.gameObject.activeSelf && !c.GetComponentInChildren<Selectable>(true) && c.name.StartsWith("Spacer", StringComparison.OrdinalIgnoreCase))
                { spacer = c.gameObject; spacerWasActive = true; break; }
            }
            return bc;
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
                                          new ModWindowOptions { Size = ModWindowSize.Large, Footer = Footer() }, true);   // Large: the sections and the reason fit without scrolling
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
            if (starting) return;   // Start: it shows the World page itself
            cancelReason = null;    // a reason shows once, on the window that reopened with it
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
                var sp = new MenuPage(s.Mod, null, s.Title, null);   // as documented: Window is null on the custom game window
                var sec = s;
                Callbacks.Guard(sec.Mod, $"host section '{sec.Title}'", () => sec.Build(sp));
                foreach (var r in sp.Rows)
                {
                    if (r == null) continue;
                    if (r.Kind == RowKind.Info || r.Kind == RowKind.Text) r.Kind = RowKind.Note;   // a section's text stays in its section
                    p.Rows.Add(r);
                }
            }
            string reason = HostSetupFeature.Reason();
            lastReason = reason;
            if (reason != null) { p.AddSeparator(); p.AddNote(reason); }
        }

        /// <summary>Start, in the window's footer beside Cancel (owner): greyed with the reason as its help while a section says no.</summary>
        private static KitFooterAction Footer() => new KitFooterAction
        {
            Label = "Start",
            Press = OnStart,
            Reason = HostSetupFeature.Reason,
            Help = "Pick a save slot next, then the game hosts with these settings.",
        };

        private static void OnStart()
        {
            if (HostSetupFeature.Reason() != null) { window?.Refresh(); return; }
            cancelReason = null;
            var w = window;
            window = null;
            starting = true;
            try { w?.End(ModWindowEnd.Closed, null); }
            finally { starting = false; }
            ShowWorld();
            var picker = UnitySingleton<UISaveSystemCanvas>.Instance;
            if (!picker) { HostSetupFeature.Log("picker", "Custom game: the game's save slot picker isn't there"); return; }
            PickerCalls++;
            picker.PlaySlotSelectionSystem_HostOwnIfTutorial(GameDelegate.Of<GameAction>((Action)OnSlotChosen));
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
                HostSetupFeature.Current = ctx;   // set from BeforeHost on, as documented
                leftMainMenu = false;
                if (!HostSetupFeature.RunBeforeHost(ctx))
                {
                    HostSetupFeature.Current = null;
                    cancelReason = ctx.CancelReason;
                    ModdingToolkitPlugin.LogSource?.LogInfo("Custom game: not hosted: " + ctx.CancelReason);
                    if (!TestNoPlay) OpenWindow();
                    return;
                }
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

        private static bool relabelLogged;

        /// <summary>Every frame (from the kit's upkeep): the button's label, the window's reason, and the session's end.</summary>
        internal static void Tick()
        {
            if (makePending)
            {
                makePending = false;
                try { RefreshButton(); }
                catch (Exception e) { HostSetupFeature.Log("show", "Custom game: adding the button to the World page failed: " + e); }
            }
            // The label: a localizer left on the copy writes the source's text back (it happened when the button was made inside
            // the game's animator callback, where its removal was refused), so it's put back while it shows.
            if (button != null && button.Unit && button.Unit.activeInHierarchy)
            {
                var t = button.Unit.GetComponentInChildren<TMPro.TMP_Text>(true);
                if (t && t.text != HostSetupFeature.ButtonLabel)
                {
                    if (!relabelLogged) { relabelLogged = true; ModdingToolkitPlugin.LogSource?.LogInfo($"Custom game: the button's label read '{t.text}'; set back to '{HostSetupFeature.ButtonLabel}'"); }
                    ButtonCloner.SetLabel(button.Unit, HostSetupFeature.ButtonLabel, button.Upper);
                }
            }
            if (HostSetupFeature.Current != null)
            {
                bool menu = KitWindows.OnMainMenu();
                if (!menu)
                {
                    leftMainMenu = true;
                    // The session is custom only while this machine hosts it: connected as a client (a failed hosting, then a
                    // join) it isn't.
                    if (IsClient()) { HostSetupFeature.Current = null; leftMainMenu = false; }
                }
                else if (leftMainMenu) { HostSetupFeature.Current = null; leftMainMenu = false; }
            }
            if (window != null && window.Active && Time.unscaledTime >= nextCheck)
            {
                nextCheck = Time.unscaledTime + 0.25f;
                string r = HostSetupFeature.Reason();
                if (r != lastReason) { lastReason = r; window.Refresh(); }
            }
        }

        private static bool IsClient()
        {
            try { return IsClientCore(); } catch { return false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsClientCore()
        {
            if (!HawkNetworking.HawkNetworkManager.InstanceExists) return false;
            var m = HawkNetworking.HawkNetworkManager.DefaultInstance;
            return m != null && m.IsConnected() && !m.IsServer();
        }

        internal static ModWindow Window => window != null && window.Active ? window : null;
    }
}
