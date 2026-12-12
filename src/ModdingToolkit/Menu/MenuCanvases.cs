using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Rewired;
using TMPro;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Game side of the mods menu: one instance of the game's Sandbox screen per local player in free roam, its
    /// lifecycle and hooks, and the hotkeys. Private game members are reached through HarmonyLib only (release
    /// builds compile against GameLibs, where a direct access throws at JIT time).
    /// </summary>
    internal static class MenuCanvases
    {
        private const string SandboxAction = "SandboxMenu";
        private const int MaxCreateAttempts = 5;
        private const float HookInterval = 1f;

        private sealed class Instance
        {
            internal PlayerController Pc;
            internal UIPlayerBasedSandBoxMenuCanvas Canvas;
            internal bool Ready;          // Start() has run its ForceClose and the canvas is hidden again
            internal bool OpenWhenReady;
            internal float ClosedSince = -1f;
        }

        private sealed class Retry { internal int Attempts; internal float At; }

        private static readonly List<Instance> instances = new List<Instance>();
        private static readonly Dictionary<PlayerController, Retry> retries = new Dictionary<PlayerController, Retry>();
        private static readonly List<PlayerController> locals = new List<PlayerController>();
        private static readonly HashSet<string> logged = new HashSet<string>();
        private static ModdingToolkitPlugin plugin;
        private static int sandboxActionId = -1;
        private static bool sandboxActionLooked;
        private static float nextHook;

        // ---- private game members, resolved once in Install ----
        private static AccessTools.FieldRef<ModdablePlayerController, UIPlayerBasedCanvas> sandboxPrefab;
        private static AccessTools.FieldRef<UIPlayerBasedSandBoxMenuCanvas, bool> canvasOpen;
        private static AccessTools.FieldRef<UIPlayerBasedSandBoxMenuCanvas, UIPlayerBasedSandBoxTextMenu> canvasTextMenu;
        private static AccessTools.FieldRef<UIPlayerBasedSandBoxMenuCanvas, SandboxMenuBase> canvasCurrentMenu;
        private static AccessTools.FieldRef<UIPlayerBasedSandBoxMenuCanvas, List<SandboxMenuBase>> canvasHistory;
        private static AccessTools.FieldRef<UIPlayerBasedSandBoxTextMenu, List<UIPlayerBasedSandBoxTextMenuButton>> textMenuButtons;
        private static AccessTools.FieldRef<UIPlayerBasedSandBoxTextMenuButton, TextMeshProUGUI> buttonTitle;
        private static MethodInfo canvasOpenM, canvasCloseM, canvasForceCloseM;

        internal static void Install(ModdingToolkitPlugin owner)
        {
            plugin = owner;
            var c = typeof(UIPlayerBasedSandBoxMenuCanvas);
            // Resolve everything first: a game without one of these leaves the feature off with nothing patched.
            sandboxPrefab = Field<ModdablePlayerController, UIPlayerBasedCanvas>("sandboxUIPrefab");
            canvasOpen = Field<UIPlayerBasedSandBoxMenuCanvas, bool>("bOpen");
            canvasTextMenu = Field<UIPlayerBasedSandBoxMenuCanvas, UIPlayerBasedSandBoxTextMenu>("textMenu");
            canvasCurrentMenu = Field<UIPlayerBasedSandBoxMenuCanvas, SandboxMenuBase>("currentMenu");
            canvasHistory = Field<UIPlayerBasedSandBoxMenuCanvas, List<SandboxMenuBase>>("menuHistory");
            textMenuButtons = Field<UIPlayerBasedSandBoxTextMenu, List<UIPlayerBasedSandBoxTextMenuButton>>("menuButtons");
            buttonTitle = Field<UIPlayerBasedSandBoxTextMenuButton, TextMeshProUGUI>("titleText");
            canvasOpenM = Method(c, "Open");
            canvasCloseM = Method(c, "Close");
            canvasForceCloseM = Method(c, "ForceClose");
            var displayMainMenu = Method(c, "DisplayMainMenu");
            var displayMenuInternal = Method(c, "DisplayMenu_Internal", typeof(SandboxMenuBase), typeof(bool));
            var onOpenFinished = Method(c, "OnOpenFinished");
            var onCloseFinished = Method(c, "OnCloseFinished");

            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".menu");
            try
            {
                harmony.Patch(displayMainMenu, prefix: Hook(nameof(DisplayMainMenuPrefix)));
                harmony.Patch(displayMenuInternal, postfix: Hook(nameof(DisplayMenuPostfix)));
                harmony.Patch(onOpenFinished, prefix: Hook(nameof(OpenFinishedPrefix)));
                harmony.Patch(onCloseFinished, prefix: Hook(nameof(CloseFinishedPrefix)), postfix: Hook(nameof(CloseFinishedPostfix)));
                GameInstance.onUnassignedPlayerController += OnUnassigned;
                owner.gameObject.AddComponent<MenuRunner>();
            }
            catch
            {
                try { harmony.UnpatchSelf(); } catch { }
                try { GameInstance.onUnassignedPlayerController -= OnUnassigned; } catch { }
                throw;
            }
        }

        // =====================================================================================================
        // API (called through MenuFeature)
        // =====================================================================================================

        internal static bool IsOpen(ModPlayer p)
        {
            var inst = Find(p.GameController as PlayerController);
            return inst != null && IsOpen(inst);
        }

        internal static void Open(ModPlayer p) => Open(p.GameController as PlayerController);

        internal static void Close(ModPlayer p)
        {
            var inst = Find(p.GameController as PlayerController);
            if (inst != null) CloseNow(inst);
        }

        internal static void Refresh(ModPlayer p)
        {
            foreach (var inst in instances)
            {
                if (p != null && !ReferenceEquals(inst.Pc, p.GameController)) continue;
                if (IsOpen(inst) && canvasCurrentMenu(inst.Canvas) is ToolkitMenuPage page) page.Rebuild();
            }
        }

        private static void Open(PlayerController pc)
        {
            if (!pc || MenuFeature.Pages.Count == 0 || !Eligible(pc)) return;
            var inst = Find(pc);
            if (inst == null)
            {
                if (!UiReady(pc)) return;
                inst = Create(pc);
                if (inst == null) return;
            }
            OpenNow(inst);
        }

        // ---- helpers for ToolkitMenuPage ----

        internal static bool IsShowing(UIPlayerBasedSandBoxMenuCanvas canvas, SandboxMenuBase page) =>
            canvas && canvasOpen(canvas) && canvas.gameObject.activeInHierarchy && canvasCurrentMenu(canvas) == page;

        internal static List<UIPlayerBasedSandBoxTextMenuButton> ButtonsOf(UIPlayerBasedSandBoxMenuCanvas canvas)
        {
            var tm = canvas ? canvasTextMenu(canvas) : null;
            return tm ? textMenuButtons(tm) : null;
        }

        internal static void SetButtonText(UIPlayerBasedSandBoxTextMenuButton button, string text)
        {
            var t = button ? buttonTitle(button) : null;
            if (t) t.text = text;
        }

        // =====================================================================================================
        // Instances: one per local player in free roam, created when the player's UI exists, gone with the controller
        // =====================================================================================================

        private static Instance Find(PlayerController pc)
        {
            if (!pc) return null;
            foreach (var inst in instances) if (inst.Pc == pc) return inst;
            return null;
        }

        private static Instance FindCanvas(UIPlayerBasedSandBoxMenuCanvas canvas)
        {
            if (!canvas) return null;
            foreach (var inst in instances) if (inst.Canvas == canvas) return inst;
            return null;
        }

        private static bool IsOpen(Instance inst) => inst.Canvas && canvasOpen(inst.Canvas) && inst.Canvas.gameObject.activeSelf;

        /// <summary>Free roam only: not arcade (its ModdablePlayerController keeps the real Sandbox screen), not the main menu, not the arcade lobby.</summary>
        private static bool Eligible(PlayerController pc)
        {
            if (!pc || pc is ModdablePlayerController || !pc.IsLocal()) return false;
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            if (gi)
            {
                LoadScene scene;
                try { scene = gi.GetActiveLoadScene(); } catch { scene = LoadScene.Invaild; }
                if (scene == LoadScene.MainMenu || scene == LoadScene.Arcade_Lobby) return false;
            }
            var arcade = UnitySingleton<ArcadeInstance>.GetRawInstance();
            var lobby = arcade ? arcade.GetLobbyInstance() : null;
            return !lobby || lobby.GetArcadeMode() == ArcadeMode.None;
        }

        private static bool UiReady(PlayerController pc)
        {
            var pbui = pc.GetPlayerBasedUI();
            if (!pbui || !pc.GetPlayerControllerUI()) return false;
            var gameplay = pbui.GetUIGameplayCanvas();
            return gameplay && gameplay.GetExternalCanvas();
        }

        private static UIPlayerBasedCanvas SandboxPrefab()
        {
            // Loaded at startup by the content manager; null until then.
            var pcm = UnitySingleton<PersistentContentManager>.GetRawInstance();
            var mpc = pcm ? pcm.GetModdablePlayerControllerPrefab() : null;
            return mpc ? sandboxPrefab(mpc) : null;
        }

        private static Instance Create(PlayerController pc)
        {
            if (retries.TryGetValue(pc, out var retry) && (retry.Attempts >= MaxCreateAttempts || Time.unscaledTime < retry.At)) return null;
            var prefab = SandboxPrefab();
            if (!prefab) return null;   // not loaded yet: tried again next frame
            UIPlayerBasedSandBoxMenuCanvas canvas = null;
            try
            {
                // The UIElement overload (the other takes ModWobblyLife's ModUIElement). Without this call the instance
                // has no PlayerBasedUI and GetPlayerEventSystem throws.
                var el = pc.GetPlayerControllerUI().CreateUIOnGameplayCanvas((UIElement)prefab);
                canvas = el as UIPlayerBasedSandBoxMenuCanvas;
                if (!canvas && el) UnityEngine.Object.Destroy(el.gameObject);
            }
            catch (Exception e) { Once("create", "Creating the mods menu failed: " + e); }
            if (!canvas)
            {
                if (retry == null) retries[pc] = retry = new Retry();
                retry.Attempts++;
                retry.At = Time.unscaledTime + 2f;
                if (retry.Attempts >= MaxCreateAttempts) Once("create gave up", $"No mods menu for local player {pc.GetLocalPlayerid() + 1}: the game's Sandbox screen could not be created");
                return null;
            }
            retries.Remove(pc);
            canvas.name = $"Mods menu P{pc.GetLocalPlayerid() + 1}{ButtonCloner.Suffix}";
            var inst = new Instance { Pc = pc, Canvas = canvas };
            instances.Add(inst);
            plugin.StartCoroutine(FirstLifecycle(inst));
            return inst;
        }

        /// <summary>bOpen starts true and Start() calls ForceClose (which skips OnCloseFinished): show, wait for that, hide. Open() before Start does nothing.</summary>
        private static IEnumerator FirstLifecycle(Instance inst)
        {
            var c = inst.Canvas;
            c.Show();
            while (c && canvasOpen(c)) yield return null;
            if (!c) yield break;
            c.Hide();   // kept inactive while closed, so its own Update never reacts to SandboxMenu or UICancel
            inst.Ready = true;
            if (inst.OpenWhenReady) OpenNow(inst);
        }

        private static void OpenNow(Instance inst)
        {
            var c = inst.Canvas;
            if (!c) return;
            if (!inst.Ready) { inst.OpenWhenReady = true; return; }
            inst.OpenWhenReady = false;
            if (!Eligible(inst.Pc)) return;
            // The player's UI is hidden (a cutscene, say): Open() would turn their input off with no animation to finish it.
            if (!c.transform.parent || !c.transform.parent.gameObject.activeInHierarchy) return;
            if (canvasOpen(c) && c.gameObject.activeSelf) return;
            inst.ClosedSince = -1f;
            if (!c.gameObject.activeSelf) c.Show();
            Invoke(canvasOpenM, c);   // turns the player's gameplay input off and shows the cursor; the root page shows when the animation ends
        }

        /// <summary>Always Close/ForceClose before hiding: input handles aren't dropped for hidden or destroyed canvases.</summary>
        private static void CloseNow(Instance inst)
        {
            inst.OpenWhenReady = false;
            var c = inst.Canvas;
            if (!c || !canvasOpen(c)) return;
            if (c.gameObject.activeInHierarchy) Invoke(canvasCloseM, c);   // animates; OnCloseFinished hides it
            else ForceHide(inst);
        }

        private static void ForceHide(Instance inst)
        {
            var c = inst.Canvas;
            if (!c) return;
            if (canvasOpen(c)) Invoke(canvasForceCloseM, c);
            c.Hide();
            inst.ClosedSince = -1f;
        }

        private static void Teardown(Instance inst)
        {
            instances.Remove(inst);
            var c = inst.Canvas;
            if (ReferenceEquals(c, null)) return;
            // Also for a canvas already destroyed with the player's UI: ForceClose gives the player's input and cursor
            // handles back before its visual part touches destroyed objects and throws.
            try { if (canvasOpen(c)) Invoke(canvasForceCloseM, c); }
            catch (Exception e) { if (c) Once("teardown", "Closing a mods menu before removing it failed: " + e); }
            if (c) UnityEngine.Object.Destroy(c.gameObject);
        }

        private static void OnUnassigned(PlayerController pc)
        {
            try
            {
                var inst = Find(pc);
                if (inst != null) Teardown(inst);
                if (pc) retries.Remove(pc);
            }
            catch (Exception e) { Once("unassign", "Removing a mods menu failed: " + e); }
        }

        // =====================================================================================================
        // Per frame (LateUpdate, from MenuRunner): create, keep closed instances hidden, hotkeys
        // =====================================================================================================

        internal static void Tick()
        {
            for (int i = instances.Count - 1; i >= 0; i--)
                if (!instances[i].Pc || !instances[i].Canvas) Teardown(instances[i]);
            if (retries.Count > 0)
            {
                var dead = new List<PlayerController>();
                foreach (var k in retries.Keys) if (!k) dead.Add(k);
                foreach (var k in dead) retries.Remove(k);
            }

            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            if (!gi) return;
            locals.Clear();
            var list = gi.GetLocalPlayerControllers();
            if (list != null) foreach (var pc in list) if (pc) locals.Add(pc);
            bool havePages = MenuFeature.Pages.Count > 0;

            if (havePages)
                foreach (var pc in locals)
                    if (Find(pc) == null && Eligible(pc) && UiReady(pc)) Create(pc);

            if (havePages && Time.unscaledTime >= nextHook)
            {
                nextHook = Time.unscaledTime + HookInterval;
                MenuFeature.HookActivations();
            }
            if (MenuFeature.TakeRootsDirty()) RefreshRoots();

            float now = Time.unscaledTime;
            for (int i = 0; i < instances.Count; i++)
            {
                var inst = instances[i];
                var c = inst.Canvas;
                if (!inst.Ready || !c) continue;
                bool open = canvasOpen(c), active = c.gameObject.activeSelf;
                if (open && active && !c.gameObject.activeInHierarchy) { ForceHide(inst); continue; }
                // Closed but still shown: normally the close animation, ended by OnCloseFinished. It runs on Time.time,
                // so at timeScale 0, or when the animation never started, hide it here.
                if (active && !open)
                {
                    if (inst.ClosedSince < 0f) inst.ClosedSince = now;
                    else if (now - inst.ClosedSince > 1f) { c.Hide(); inst.ClosedSince = -1f; }
                }
                else inst.ClosedSince = -1f;
                if (inst.OpenWhenReady) OpenNow(inst);
            }

            // No hotkeys while a console window is open: the keys are being typed.
            if (!havePages || ConsoleCaptured()) return;
            // LateUpdate, and only for inactive canvases: an open one closes itself on SandboxMenu in its own Update,
            // so the press that closes it is never seen here as a press that opens it.
            if (MenuFeature.OpenWithSandboxButton != null && MenuFeature.OpenWithSandboxButton.Value && SandboxActionId() >= 0)
                for (int i = 0; i < instances.Count; i++)
                {
                    var inst = instances[i];
                    if (!inst.Ready || !inst.Canvas || inst.Canvas.gameObject.activeSelf) continue;
                    var rp = RewiredOf(inst.Pc);
                    if (rp != null && rp.GetButtonDown(sandboxActionId) && CanHotkeyOpen(inst.Pc)) OpenNow(inst);
                }
            var key = MenuFeature.OpenKey;
            if (key != null && key.Value.IsDown())
            {
                var inst = Find(KeyboardOwner());
                if (inst != null && inst.Ready)
                {
                    if (IsOpen(inst)) CloseNow(inst);
                    else if (!inst.Canvas.gameObject.activeSelf && CanHotkeyOpen(inst.Pc)) OpenNow(inst);
                }
            }
        }

        private static bool ConsoleCaptured()
        {
            try { return ConsoleFeature.InputCaptured; }
            catch { return false; }
        }

        /// <summary>Hotkeys don't open over the pause menu, Options or the Mods window (PauseInput greys player canvases), nor while something else holds the player's input.</summary>
        private static bool CanHotkeyOpen(PlayerController pc)
        {
            if (SettingsFeature.WindowShowing) return false;
            var pause = UnitySingleton<UIPauseMenuCanvas>.GetRawInstance();
            if (pause && pause.IsShowing()) return false;
            var options = UnitySingleton<UIOptionsCanvas>.GetRawInstance();
            if (options && options.IsShowing()) return false;
            var im = pc.GetPlayerControllerInputManager();
            return im && im.IsGameplayInputEnabled() && Eligible(pc);
        }

        private static Player RewiredOf(PlayerController pc)
        {
            var im = pc ? pc.GetPlayerControllerInputManager() : null;
            return im ? im.GetRewiredPlayer() : null;
        }

        private static int SandboxActionId()
        {
            if (sandboxActionLooked) return sandboxActionId;
            if (!ReInput.isReady) return -1;
            sandboxActionLooked = true;
            var action = ReInput.mapping.GetAction(SandboxAction);
            sandboxActionId = action != null ? action.id : -1;
            if (sandboxActionId < 0) Once("action", $"The game has no Rewired action '{SandboxAction}'; R3/Tab don't open the mods menu");
            return sandboxActionId;
        }

        /// <summary>The local player whose Rewired player has the keyboard, else local player 1.</summary>
        private static PlayerController KeyboardOwner()
        {
            if (ReInput.isReady)
                foreach (var rp in ReInput.players.Players)
                {
                    if (rp == null || !rp.controllers.hasKeyboard) continue;
                    foreach (var pc in locals) if (RewiredOf(pc) == rp) return pc;
                }
            foreach (var pc in locals) if (pc.GetLocalPlayerid() == 0) return pc;
            return locals.Count > 0 ? locals[0] : null;
        }

        // =====================================================================================================
        // Patches on the Sandbox screen: they touch the toolkit's instances only, so arcade's real Sandbox is untouched
        // =====================================================================================================

        private static bool DisplayMainMenuPrefix(UIPlayerBasedSandBoxMenuCanvas __instance)
        {
            var inst = FindCanvas(__instance);
            if (inst == null) return true;
            try
            {
                if (canvasOpen(__instance)) ShowRoot(inst);
            }
            catch (Exception e) { Once("root", "Showing the mods menu failed: " + e); }
            return false;
        }

        private static void ShowRoot(Instance inst)
        {
            var c = inst.Canvas;
            canvasHistory(c)?.Clear();
            canvasCurrentMenu(c) = null;
            c.DisplayMenu(ToolkitMenuPage.Root(c, Players.For(inst.Pc)));
        }

        /// <summary>
        /// An activation switch changed or a world loaded: an open menu goes back to a fresh root when its root lists other
        /// mods now, or when the page shown or any page in its history belongs to a mod that's no longer on.
        /// </summary>
        private static void RefreshRoots()
        {
            foreach (var inst in instances)
            {
                try
                {
                    if (!inst.Ready || !IsOpen(inst)) continue;
                    var c = inst.Canvas;
                    // The page shown and every page Back can return to (the root included): one stale page means a fresh root,
                    // or Back would show a mod that's off now, or miss one that's on.
                    bool stale = canvasCurrentMenu(c) is ToolkitMenuPage shown && shown.Stale();
                    var history = canvasHistory(c);
                    if (!stale && history != null)
                        foreach (var h in history) if (h is ToolkitMenuPage tp && tp.Stale()) { stale = true; break; }
                    if (stale) ShowRoot(inst);
                }
                catch (Exception e) { Once("refresh roots", "Updating an open mods menu after an activation change failed: " + e); }
            }
        }

        /// <summary>"Mods menu: R3 / Tab / F2" from the player's bindings; only the key when the Sandbox button path is off.</summary>
        internal static string BindingHint(object controller)
        {
            var pc = controller as PlayerController;
            var parts = new List<string>();
            var sandbox = MenuFeature.OpenWithSandboxButton;
            if (sandbox != null && sandbox.Value && SandboxActionId() >= 0)
            {
                string pad = null, keys = null;
                var rp = RewiredOf(pc);
                if (rp == null && ReInput.isReady && ReInput.players.playerCount > 0) rp = ReInput.players.GetPlayer(0);
                try
                {
                    var map = rp?.controllers.maps.GetFirstButtonMapWithAction(ControllerType.Joystick, sandboxActionId, true);
                    pad = PadName(map?.elementIdentifierName);
                }
                catch { }
                try
                {
                    Player kb = rp != null && rp.controllers.hasKeyboard ? rp : null;
                    if (kb == null && ReInput.isReady)
                        foreach (var p in ReInput.players.Players) if (p != null && p.controllers.hasKeyboard) { kb = p; break; }
                    var map = kb?.controllers.maps.GetFirstButtonMapWithAction(ControllerType.Keyboard, sandboxActionId, true);
                    keys = map?.elementIdentifierName;
                }
                catch { }
                parts.Add(string.IsNullOrEmpty(pad) ? "R3" : pad);
                parts.Add(string.IsNullOrEmpty(keys) ? "Tab" : keys);
            }
            var key = MenuFeature.OpenKey;
            if (key != null && key.Value.MainKey != KeyCode.None) parts.Add(key.Value.ToString());
            return parts.Count == 0 ? null : "Mods menu: " + string.Join(" / ", parts.ToArray());
        }

        // Rewired names the stick click after the hardware ("Right Stick Button" on an Xbox pad); the game calls it R3.
        private static string PadName(string element)
        {
            if (string.IsNullOrEmpty(element)) return null;
            return element.IndexOf("Right Stick", StringComparison.OrdinalIgnoreCase) >= 0 ? "R3" : element;
        }

        private static void DisplayMenuPostfix(UIPlayerBasedSandBoxMenuCanvas __instance)
        {
            try
            {
                if (FindCanvas(__instance) != null && canvasCurrentMenu(__instance) is ToolkitMenuPage page) page.AttachMoves();
            }
            catch (Exception e) { Once("moves", "Adding left/right to the mods menu rows failed: " + e); }
        }

        // The game never stores its animation coroutine, so Open and Close don't stop each other's animation.
        // A closed canvas skips the open animation's end (it would show the root page), and an open one skips the
        // close animation's end (it would hide the menus), so a fast close-then-open or open-then-close comes out right.
        private static bool OpenFinishedPrefix(UIPlayerBasedSandBoxMenuCanvas __instance) =>
            FindCanvas(__instance) == null || canvasOpen(__instance);

        private static bool CloseFinishedPrefix(UIPlayerBasedSandBoxMenuCanvas __instance) =>
            FindCanvas(__instance) == null || !canvasOpen(__instance);

        // The game's own close paths (Back at the root, SandboxMenu, UICancel) leave the canvas active, and an active
        // closed canvas opens again on Tab/R3 in its own Update: hide it once closed.
        private static void CloseFinishedPostfix(UIPlayerBasedSandBoxMenuCanvas __instance)
        {
            try
            {
                var inst = FindCanvas(__instance);
                if (inst == null || canvasOpen(__instance)) return;
                __instance.Hide();
                inst.ClosedSince = -1f;
            }
            catch (Exception e) { Once("closefinished", "Hiding a closed mods menu failed: " + e); }
        }

        // =====================================================================================================
        // helpers
        // =====================================================================================================

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(AccessTools.Method(typeof(MenuCanvases), name));

        private static AccessTools.FieldRef<T, F> Field<T, F>(string name)
        {
            if (AccessTools.DeclaredField(typeof(T), name) == null) throw new MissingFieldException(typeof(T).Name, name);
            return AccessTools.FieldRefAccess<T, F>(name);
        }

        private static MethodInfo Method(Type t, string name, params Type[] args) =>
            (args.Length == 0 ? AccessTools.DeclaredMethod(t, name, Type.EmptyTypes) : AccessTools.Method(t, name, args))
            ?? throw new MissingMethodException(t.Name, name);

        private static object Invoke(MethodInfo m, object target)
        {
            try { return m.Invoke(target, null); }
            catch (TargetInvocationException e) when (e.InnerException != null) { throw e.InnerException; }
        }

        private static void Once(string key, string message)
        {
            if (logged.Add(key)) ModdingToolkitPlugin.LogSource?.LogWarning(message);
        }
    }

    /// <summary>Drives the mods menu each frame. Late, so a SandboxMenu press that closed a menu in its own Update can't reopen it.</summary>
    internal sealed class MenuRunner : MonoBehaviour
    {
        private int errors;
        private bool off;

        private void LateUpdate()
        {
            if (off) return;
            try { MenuCanvases.Tick(); errors = 0; }
            catch (Exception e)
            {
                if (++errors == 1) ModdingToolkitPlugin.LogSource?.LogWarning("Mods menu update failed: " + e);
                if (errors >= 100) { off = true; ModdingToolkitPlugin.LogSource?.LogWarning("Mods menu hotkeys and upkeep are off after repeated errors"); }
            }
        }
    }
}
