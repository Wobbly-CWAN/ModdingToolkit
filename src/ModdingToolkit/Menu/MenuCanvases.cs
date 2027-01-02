using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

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
            internal KitPageView Kit;     // made the first time a kit page shows
            internal float NextShownCheck;   // when the entries' shown callbacks are asked again
            internal bool AskShown;          // ModMenu.Refresh: ask them at the next chance
            internal readonly MenuButtonWait Wait = new MenuButtonWait();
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
        private static float pauseClosedAt = -10f;
        private const float PauseGuard = 0.25f;

        // ---- private game members, resolved once in Install ----
        private static GameField<ModdablePlayerController, UIPlayerBasedCanvas> sandboxPrefab;
        private static GameField<UIPlayerBasedSandBoxMenuCanvas, bool> canvasOpen;
        private static GameField<UIPlayerBasedSandBoxMenuCanvas, UIPlayerBasedSandBoxTextMenu> canvasTextMenu;
        private static GameField<UIPlayerBasedSandBoxMenuCanvas, SandboxMenuBase> canvasCurrentMenu;
        private static GameField<UIPlayerBasedSandBoxMenuCanvas, GameMenuList> canvasHistory;
        private static GameField<UIPlayerBasedSandBoxTextMenu, GameTextButtonList> textMenuButtons;
        private static GameField<UIPlayerBasedSandBoxTextMenuButton, TextMeshProUGUI> buttonTitle;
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
            canvasHistory = Field<UIPlayerBasedSandBoxMenuCanvas, GameMenuList>("menuHistory");
            textMenuButtons = Field<UIPlayerBasedSandBoxTextMenu, GameTextButtonList>("menuButtons");
            buttonTitle = Field<UIPlayerBasedSandBoxTextMenuButton, TextMeshProUGUI>("titleText");
            canvasOpenM = Method(c, "Open");
            canvasCloseM = Method(c, "Close");
            canvasForceCloseM = Method(c, "ForceClose");
            var displayMainMenu = Method(c, "DisplayMainMenu");
            var displayMenuInternal = Method(c, "DisplayMenu_Internal", typeof(SandboxMenuBase), typeof(bool));
            var onOpenFinished = Method(c, "OnOpenFinished");
            var onCloseFinished = Method(c, "OnCloseFinished");
            KitPrefabs.Resolve();
            // Optional: without them the menu still works, only a press could reach both the menu and what's over it.
            var update = AccessTools.DeclaredMethod(c, "Update", Type.EmptyTypes);
            var togglePause = AccessTools.Method(typeof(UIPauseMenuCanvas), "TogglePauseMenu", new[] { typeof(PlayerController) });
            var onMove = AccessTools.Method(typeof(PlayerEventSystem), "OnMove", new[] { typeof(UnityEngine.UI.Selectable), typeof(AxisEventData), typeof(AxisEventData) });

            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".menu");
            try
            {
                harmony.Patch(displayMainMenu, prefix: Hook(nameof(DisplayMainMenuPrefix)));
                harmony.Patch(displayMenuInternal, postfix: Hook(nameof(DisplayMenuPostfix)));
                harmony.Patch(onOpenFinished, prefix: Hook(nameof(OpenFinishedPrefix)));
                try { harmony.Patch(onCloseFinished, prefix: Hook(nameof(CloseFinishedPrefix)), postfix: Hook(nameof(CloseFinishedPostfix))); }
                catch (Exception e) when (AccessTools.DeclaredMethod(c, "ForceClose_Internal", Type.EmptyTypes) is MethodInfo forceCloseInternal)
                {
                    // Game Pass: IL2CPP compiled OnCloseFinished to the same code as Close()'s animation callback, which calls
                    // it, and a loader that refuses shared code turns the patch down. ForceClose_Internal, called by both
                    // OnCloseFinished and ForceClose, has its own code.
                    harmony.Patch(forceCloseInternal, prefix: Hook(nameof(CloseFinishedPrefix)), postfix: Hook(nameof(ForceCloseInternalPostfix)));
                    ModdingToolkitPlugin.LogSource?.LogInfo("Mods menu: closing is hooked on ForceClose_Internal (OnCloseFinished can't be patched here: " + (e.InnerException ?? e).Message.Split('\n')[0] + ")");
                }
                if (update != null) harmony.Patch(update, prefix: Hook(nameof(UpdatePrefix)));
                else Once("no update", "Mods menu: the Sandbox screen has no Update; Back on a prompt over the menu may also go back a page");
                if (togglePause != null) harmony.Patch(togglePause, prefix: Hook(nameof(TogglePausePrefix)));
                else Once("no pause", "Mods menu: the pause menu has no TogglePauseMenu; a pad's Start opens the pause menu over the mods menu");
                if (onMove != null) harmony.Patch(onMove, prefix: Hook(nameof(OnMovePrefix)), postfix: Hook(nameof(OnMovePostfix)));
                else Once("no onmove", "Mods menu: the game's event system has no OnMove; a pad's left/right on a kit row may scroll the page");
                GameInstance.onUnassignedPlayerController += GameDelegate.Keep<GameInstance.OnUnassignedPlayerController>((Action<PlayerController>)OnUnassigned);
                MenuRunner.Ensure(owner.gameObject);
                MenuRunner.MenuOn = true;
            }
            catch
            {
                MenuRunner.MenuOn = false;
                try { harmony.UnpatchSelf(); } catch { }
                try { GameInstance.onUnassignedPlayerController -= GameDelegate.Keep<GameInstance.OnUnassignedPlayerController>((Action<PlayerController>)OnUnassigned); } catch { }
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

        /// <summary>The player's open Tab menu canvas (a window over it mutes it), or null.</summary>
        internal static UIPlayerBasedSandBoxMenuCanvas OpenCanvasOf(PlayerController pc)
        {
            if (!MenuRunner.MenuOn) return null;
            var inst = Find(pc);
            return inst != null && IsOpen(inst) ? inst.Canvas : null;
        }

        internal static void Close(ModPlayer p)
        {
            var inst = Find(p.GameController as PlayerController);
            if (inst != null) CloseNow(inst);
        }

        /// <summary>Queued: the kit rebuilds the page on screen at the end of the frame. Ignored while that page is building.</summary>
        internal static void Refresh(ModPlayer p)
        {
            foreach (var inst in instances)
            {
                if (p != null && !ReferenceEquals(inst.Pc, p.GameController)) continue;
                inst.AskShown = true;
                if (inst.Kit != null && IsOpen(inst) && inst.Kit.Shown != null && !inst.Kit.Shown.Building) inst.Kit.Dirty = true;
            }
        }

        internal static void Focus(RowSpec s)
        {
            if (s.View is KitRowView v && v.Host != null) v.Host.Focus(s);
            else if (!s.Expired && KitHost.BuildingHost != null) KitHost.BuildingHost.FocusNext = s;   // asked while building: the cursor starts there
        }

        internal static void Redraw(RowSpec s)
        {
            if (s.View is KitRowView v && v.Host != null) v.Host.Redraw(s);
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

        // =====================================================================================================
        // The test seam (ModdingToolkit.Testing's KitProbe, through MenuFeature)
        // =====================================================================================================

        /// <summary>The Tab menu's kit page open for <paramref name="pc"/>, or null.</summary>
        internal static KitPageView OpenKitOf(PlayerController pc)
        {
            var inst = pc ? Find(pc) : null;
            return inst != null && IsOpen(inst) && inst.Kit != null && inst.Kit.Shown != null ? inst.Kit : null;
        }

        private static KitPageView OpenKit(ModPlayer p)
        {
            var inst = Find(p.GameController as PlayerController);
            return inst != null && IsOpen(inst) && inst.Kit != null && inst.Kit.Shown != null ? inst.Kit : null;
        }

        internal static List<KitProbeInfo> ProbeRows(ModPlayer p)
        {
            var list = new List<KitProbeInfo>();
            var kit = OpenKit(p);
            if (kit == null) return list;
            foreach (var line in kit.InfoLines)
                list.Add(new KitProbeInfo { Index = list.Count, Kind = "info", Label = GameFont.Clean(line), Value = "", Enabled = true });
            var selected = kit.Canvas.GetSelected();
            foreach (var v in kit.AllViews())
            {
                var info = RowInfo(v, selected, list.Count);
                if (info != null) list.Add(info);
            }
            var back = KitPrefabs.CanvasBack[kit.Canvas];
            if (back && back.gameObject.activeInHierarchy)
                list.Add(new KitProbeInfo { Index = list.Count, Kind = "back", Label = "Back", Value = "", Enabled = true, Focused = back.gameObject == selected, Object = back.gameObject });
            return list;
        }

        /// <summary>One drawn row as the test seam reports it, or null for a row that isn't showing.</summary>
        internal static KitProbeInfo RowInfo(KitRowView v, GameObject selected, int index)
        {
            if (v.Spec == null || !v.Root || !v.Root.gameObject.activeSelf) return null;
            var s = v.Spec;
            var info = new KitProbeInfo
            {
                Index = index, Kind = KindName(s.Kind), Label = GameFont.Clean(s.Label ?? ""), Value = v.ShownValue,
                Help = s.Help ?? s.ListSpec?.Help, Badge = s.Badge, BadgeColor = s.BadgeColor, Enabled = s.Enabled, Greyed = v.Greyed, Focused = selected && (v.Root.gameObject == selected || (v is CustomRowView && selected.transform.IsChildOf(v.Root))),
                HasIcon = v.IconImage && v.IconImage.gameObject.activeSelf, Object = v.Root.gameObject,
            };
            if (s.Kind == RowKind.Toggle || s.Kind == RowKind.Checkbox) info.Checked = KitValues.GetBool(s);
            if (s.Kind == RowKind.Item || s.Kind == RowKind.Cell) info.Checked = s.Item?.Checked;
            if (v.LabelText)
            {
                var corners = new Vector3[4];
                GameArrays.WorldCorners(v.Root, corners);
                var left = corners[0];
                var lc = new Vector3[4];
                GameArrays.WorldCorners(v.LabelText.rectTransform, lc);
                float scale = v.Root.lossyScale.x > 0f ? v.Root.lossyScale.x : 1f;
                var lt = v.LabelText;
                float room = lt.rectTransform.rect.width - lt.margin.x - lt.margin.z;
                info.LabelWidth = string.IsNullOrEmpty(lt.text) ? 0f : lt.GetPreferredValues(lt.text).x;
                info.LabelRoom = room;
                info.LabelFits = info.LabelWidth <= room + 0.5f;
                info.LabelLeft = (lc[0].x - left.x) / scale + v.LabelText.margin.x;
                if (info.HasIcon)
                {
                    GameArrays.WorldCorners(v.IconImage.rectTransform, lc);
                    info.IconLeft = (lc[0].x - left.x) / scale;
                }
            }
            return info;
        }

        internal static string KindName(RowKind k)
        {
            switch (k)
            {
                case RowKind.SubMenu: return "submenu";
                case RowKind.GamePage: return "gamepage";
                case RowKind.TextView: return "textview";
                case RowKind.Text: return "note";
                case RowKind.ListHeader: return "columns";
                case RowKind.Search: return "search";
                default: return k.ToString().ToLowerInvariant();
            }
        }

        private static KitRowView ViewNamed(KitPageView kit, string label) => kit.ViewLabelled(label);

        /// <summary>The seam's actions, through the same objects a player's input reaches: open (a root entry), press, move, back, focus.</summary>
        internal static bool Probe(ModPlayer p, string action, string label, int dir)
        {
            var pc = p.GameController as PlayerController;
            var inst = Find(pc);
            if (inst == null || !IsOpen(inst)) return false;
            if (action == "open")
            {
                if (inst.Kit?.Shown == null || !inst.Kit.Shown.IsRoot) ShowRoot(inst);
                var kit0 = inst.Kit;
                if (kit0 == null) return false;
                foreach (var v in kit0.Views)
                    if (v.Spec != null && v.Spec.Kind == RowKind.Root && GameFont.Clean(v.Spec.Label ?? "") == GameFont.Clean(label ?? ""))
                    { PressView(kit0, v); return true; }
                return false;
            }
            if (action == "key")
            {
                // A key as the menu reads it while it holds the keyboard (on kit pages and the game's own pages alike).
                if (!KitKeys.Holding || inst.Kit == null) return false;
                if (label == "escape") { inst.Kit.Escape(); return true; }
                if (label == "close") { CloseNow(inst); return true; }
                return false;
            }
            var kit = OpenKit(p);
            if (kit == null) return false;
            if (action == "back")
            {
                var back = KitPrefabs.CanvasBack[kit.Canvas];
                if (!back) return false;
                back.onClick.Invoke();
                return true;
            }
            var view = ViewNamed(kit, label);
            if (view == null) return false;
            switch (action)
            {
                case "press": PressView(kit, view); return true;
                case "focus":
                    if (!view.Sel) return false;
                    kit.Select(view.Go);
                    return kit.Canvas.GetSelected() == view.Go;
                case "move":
                {
                    if (view is ArrowRowView)
                    {
                        // As the game's event system sends a pad's left/right: IUIMove on the row, which submits to an arrow button.
                        var e = new AxisEventData(EventSystem.current) { moveDir = dir < 0 ? MoveDirection.Left : MoveDirection.Right, moveVector = new Vector2(dir < 0 ? -1f : 1f, 0f) };
                        var moves = new List<IUIMove>();
                        moves.AddRange(GameList.InParent<IUIMove>(view.Go, false));
                        foreach (var m in moves) m.OnUIMove(e);
                    }
                    else kit.Move(view, dir);
                    return true;
                }
            }
            return false;
        }

        internal static void PressView(KitHost kit, KitRowView v)
        {
            var b = v.Go ? v.Go.GetComponent<UnityEngine.UI.Button>() : null;
            if (b && (v is ButtonRowView || v is CheckboxRowView || v is InputRowView || v is ItemRowView || v is GridCellView)) b.onClick.Invoke();   // the game's button: its Set callback (or the kit's listener)
            else if (v.Go) ExecuteEvents.Execute(v.Go, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
        }

        internal static string ProbeText(ModPlayer p, string what)
        {
            if (what == "held") return KitKeys.Holding ? "true" : "false";
            if (what == "on" || what == "off") { var oo = KitPrefabs.OnOff(); return what == "on" ? oo[1] : oo[0]; }
            if (what == "page")
            {
                // The page showing: a kit page's title, or the game's own page's title.
                var pi = Find(p?.GameController as PlayerController);
                if (pi == null || !IsOpen(pi)) return null;
                return canvasCurrentMenu[pi.Canvas] is SandboxMenuBase m ? m.title : null;
            }
            var kit = OpenKit(p);
            if (kit == null) return null;
            switch (what)
            {
                case "help": return kit.HelpText;
                case "hints": return kit.HintsText;
                case "hintsfit": return kit.HintsFit ? "true" : "false";
                case "infogap": return KitHost.InfoGapText(kit.InfoRoot, kit);
                case "title": return kit.Shown?.Title;
                case "infoheight": return KitHost.InfoText(kit.InfoRoot, kit);
                case "band": return kit.BandShown.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
                case "ontop": return KitStack.OnTop(kit.Canvas, kit.Pc) ? "true" : "false";
                default: return null;
            }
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

        private static bool IsOpen(Instance inst) => inst.Canvas && canvasOpen[inst.Canvas] && inst.Canvas.gameObject.activeSelf;

        /// <summary>Free roam only: not arcade (its ModdablePlayerController keeps the real Sandbox screen), not the main menu, not the arcade lobby.</summary>
        private static bool Eligible(PlayerController pc)
        {
            if (!pc || pc is ModdablePlayerController || !pc.IsLocal()) return false;
            LoadScene scene;
            try { scene = WorldEvents.ActiveLoadScene(); } catch { scene = LoadScene.Invaild; }
            if (scene == LoadScene.MainMenu || scene == LoadScene.Arcade_Lobby) return false;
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
            return mpc ? sandboxPrefab[mpc] : null;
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
            while (c && canvasOpen[c]) yield return null;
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
            if (canvasOpen[c] && c.gameObject.activeSelf) return;
            inst.ClosedSince = -1f;
            sandboxKeyLooked = false;   // the player may have rebound the Sandbox key since the last open
            if (!c.gameObject.activeSelf) c.Show();
            Invoke(canvasOpenM, c);   // turns the player's gameplay input off and shows the cursor; the root page shows when the animation ends
        }

        /// <summary>A root action: closes <paramref name="pc"/>'s menu and runs it once the menu is off the screen.</summary>
        internal static void RunAction(PlayerController pc, MenuFeature.Registration entry)
        {
            var inst = Find(pc);
            if (inst == null || !inst.Canvas || !canvasOpen[inst.Canvas]) return;   // closing already: a second press doesn't run it twice
            var player = Players.For(pc);
            CloseNow(inst);
            plugin.StartCoroutine(AfterClose(inst, pc, player, entry));
        }

        private static IEnumerator AfterClose(Instance inst, PlayerController pc, ModPlayer player, MenuFeature.Registration entry)
        {
            float until = Time.unscaledTime + 3f;
            while (inst.Canvas && inst.Canvas.gameObject.activeInHierarchy)
            {
                if (canvasOpen[inst.Canvas]) yield break;   // the player opened the menu again while it closed: that's what they want now
                if (Time.unscaledTime >= until) { ForceHide(inst); break; }
                yield return null;
            }
            yield return null;
            if (!pc || player == null) yield break;   // the player or the world went while it closed
            Callbacks.Guard(entry.Owner, $"menu action '{entry.Title}'", () => entry.Run(player));
        }

        /// <summary>Always Close/ForceClose before hiding: input handles aren't dropped for hidden or destroyed canvases.</summary>
        private static void CloseNow(Instance inst)
        {
            inst.OpenWhenReady = false;
            var c = inst.Canvas;
            if (!c || !canvasOpen[c]) return;
            if (c.gameObject.activeInHierarchy) Invoke(canvasCloseM, c);   // animates; OnCloseFinished hides it
            else ForceHide(inst);
        }

        private static void ForceHide(Instance inst)
        {
            var c = inst.Canvas;
            if (!c) return;
            if (canvasOpen[c]) Invoke(canvasForceCloseM, c);
            inst.Kit?.Hide();
            c.Hide();
            inst.ClosedSince = -1f;
        }

        private static void Teardown(Instance inst)
        {
            instances.Remove(inst);
            // The player or the world went: a field being typed in drops its text, as a window's does.
            if (inst.Kit != null && KitField.EditingHost == inst.Kit) KitField.End(false);
            try { inst.Kit?.Destroy(); } catch (Exception e) { Once("kit teardown", "Removing the mods menu rows failed: " + e); }
            inst.Kit = null;
            var c = inst.Canvas;
            if (ReferenceEquals(c, null)) return;
            // Also for a canvas already destroyed with the player's UI: ForceClose gives the player's input and cursor
            // handles back before its visual part touches destroyed objects and throws.
            try { if (canvasOpen[c]) Invoke(canvasForceCloseM, c); }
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

        /// <summary>Every frame. The keyboard hold is let go whenever the body didn't reach the keys (an early return, an exception).</summary>
        internal static void Tick()
        {
            try { TickBody(); }
            finally { if (!KitKeys.TickedThisFrame) KitKeys.Release(); }
        }

        private static void TickBody()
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
                bool open = canvasOpen[c], active = c.gameObject.activeSelf;
                if (open && active && !c.gameObject.activeInHierarchy) { ForceHide(inst); continue; }
                // Closed but still shown: normally the close animation, ended by OnCloseFinished. It runs on Time.time,
                // so at timeScale 0, or when the animation never started, hide it here.
                if (active && !open)
                {
                    if (inst.ClosedSince < 0f) inst.ClosedSince = now;
                    else if (now - inst.ClosedSince > 1f) { inst.Kit?.Hide(); c.Hide(); inst.ClosedSince = -1f; }
                }
                else inst.ClosedSince = -1f;
                if (inst.OpenWhenReady) OpenNow(inst);
                if (open) CheckShown(inst, now);
                if (inst.Kit != null)
                {
                    if (!open) inst.Kit.EndHandles();
                    else if (c.gameObject.activeInHierarchy)
                    {
                        try { inst.Kit.Tick(KitStack.OnTop(c, inst.Pc)); }
                        catch (Exception e) { Once("kit tick", "Mods menu upkeep failed: " + e); }
                    }
                }
            }

            // The keyboard: the keyboard owner's menu, while it's on top, on kit pages and the game's own pages alike (Esc goes
            // Back on both; let go, Esc would also reach the game's pause action).
            KitPageView keysKit = null; Instance keysInst = null;
            if (havePages)
            {
                keysInst = Find(KeyboardOwner());
                if (keysInst != null && keysInst.Ready && keysInst.Kit != null && IsOpen(keysInst) && keysInst.Canvas.gameObject.activeInHierarchy
                    && KitStack.OnTop(keysInst.Canvas, keysInst.Pc))
                    keysKit = keysInst.Kit;
            }
            var closing = keysInst;
            var windowKeys = KitWindows.KeysHost;   // a window on top for the keyboard owner (or the main menu's) takes the keys
            if (windowKeys != null) KitKeys.Tick(windowKeys, true, KitWindows.KeysCloser, KeyCode.Tab);
            else KitKeys.Tick(keysKit, keysKit != null, () => CloseNow(closing), SandboxKey());

            // No hotkeys while a console window is open: the keys are being typed.
            if (!havePages || ConsoleCaptured()) return;
            // LateUpdate, and only for inactive canvases: an open one closes itself on SandboxMenu in its own Update,
            // so the press that closes it is never seen here as a press that opens it.
            if (MenuFeature.OpenWithSandboxButton != null && MenuFeature.OpenWithSandboxButton.Value && SandboxActionId() >= 0)
                for (int i = 0; i < instances.Count; i++)
                {
                    var inst = instances[i];
                    // First, every frame: the press that ends a flight must be seen while it's still down.
                    var rp = RewiredOf(inst.Pc);
                    var player = Players.For(inst.Pc);
                    bool fedPress = ReadFed(player, out bool fedDown);
                    bool blocked = inst.Wait.Blocks(player != null && FlyCameraFeature.Flies(player),
                        fedDown || rp != null && (rp.GetButton(sandboxActionId) || rp.GetButtonDown(sandboxActionId)));
                    if (!inst.Ready || !inst.Canvas || inst.Canvas.gameObject.activeSelf) continue;
                    if (!blocked && (fedPress || rp != null && rp.GetButtonDown(sandboxActionId)) && CanHotkeyOpen(inst.Pc)) OpenNow(inst);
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

        // The test seam: per player, whether the fed button is down, and whether it was at the last read.
        private static readonly Dictionary<uint, (bool down, bool was)> fedButtons = new Dictionary<uint, (bool, bool)>();

        internal static void FeedButton(ModPlayer player, bool down)
        {
            fedButtons.TryGetValue(player.NetworkId, out var f);
            fedButtons[player.NetworkId] = (down, f.was);
        }

        /// <summary>True in the frame in which the fed button went down.</summary>
        private static bool ReadFed(ModPlayer player, out bool down)
        {
            down = false;
            if (player == null || fedButtons.Count == 0 || !fedButtons.TryGetValue(player.NetworkId, out var f)) return false;
            down = f.down;
            if (f.down) fedButtons[player.NetworkId] = (true, true);
            else fedButtons.Remove(player.NetworkId);
            return f.down && !f.was;
        }

        internal static bool HotkeyAllowed(ModPlayer player) =>
            player?.GameController is PlayerController pc && pc && CanHotkeyOpen(pc);

        /// <summary>The keyboard key bound to the Sandbox action (Tab by default): it closes the menu while the kit holds the keyboard.</summary>
        internal static KeyCode SandboxKey()
        {
            if (sandboxKeyLooked) return sandboxKey;
            if (!ReInput.isReady || SandboxActionId() < 0) return KeyCode.Tab;
            sandboxKeyLooked = true;
            sandboxKey = KeyCode.Tab;
            try
            {
                foreach (var rp in GameList.Items(ReInput.players.Players))
                {
                    if (rp == null || !rp.controllers.hasKeyboard) continue;
                    var map = rp.controllers.maps.GetFirstButtonMapWithAction(ControllerType.Keyboard, sandboxActionId, true);
                    if (map != null && map.keyCode != KeyCode.None) { sandboxKey = map.keyCode; break; }
                }
            }
            catch { }
            return sandboxKey;
        }

        internal static string CloseKeyName() => SandboxKey().ToString();

        private static KeyCode sandboxKey = KeyCode.Tab;
        private static bool sandboxKeyLooked;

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
                foreach (var rp in GameList.Items(ReInput.players.Players))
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
                if (canvasOpen[__instance]) ShowRoot(inst);
            }
            catch (Exception e) { Once("root", "Showing the mods menu failed: " + e); }
            return false;
        }

        /// <summary>Every menu a Sandbox screen shows or keeps in its history (Back can return to it).</summary>
        internal static List<SandboxMenuBase> ShownMenus()
        {
            var r = new List<SandboxMenuBase>();
            foreach (var inst in instances)
            {
                try
                {
                    if (!inst.Canvas) continue;
                    var m = canvasCurrentMenu[inst.Canvas];
                    if (m != null) r.Add(m);
                    var history = canvasHistory[inst.Canvas];
                    if (history != null) foreach (var h in history) if (h != null) r.Add(h);
                }
                catch (Exception e) { Once("shown menus", "Reading a Sandbox screen's menus failed: " + e); }
            }
            return r;
        }

        private static void ShowRoot(Instance inst)
        {
            var c = inst.Canvas;
            canvasHistory[c]?.Clear();
            canvasCurrentMenu[c] = null;
            c.DisplayMenu(ToolkitMenuPage.Root(c, inst.Pc).Menu);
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
                    if (inst.Ready && IsOpen(inst)) RefreshRoot(inst);
                }
                catch (Exception e) { Once("refresh roots", "Updating an open mods menu after an activation change failed: " + e); }
            }
        }

        /// <summary>
        /// Asks the entries' shown callbacks for an open menu about once a second, and after ModMenu.Refresh. While its player
        /// types or something is over the menu (a question), it waits for the end of that.
        /// </summary>
        private static void CheckShown(Instance inst, float now)
        {
            if (!inst.AskShown && now < inst.NextShownCheck) return;
            try
            {
                if (!MenuFeature.AnyShown || !IsOpen(inst)) { inst.AskShown = false; inst.NextShownCheck = now + HookInterval; return; }
                if ((inst.Kit != null && KitField.EditingHost == inst.Kit) || !KitStack.OnTop(inst.Canvas, inst.Pc)) return;
                inst.AskShown = false;
                inst.NextShownCheck = now + HookInterval;
                RefreshRoot(inst);
            }
            catch (Exception e)
            {
                inst.NextShownCheck = now + HookInterval;
                Once("shown check", "Asking which mods menu entries to show failed: " + e);
            }
        }

        /// <summary>A fresh root when a page shown or in the history is stale; the root's cursor stays on its entry, else its place.</summary>
        private static void RefreshRoot(Instance inst)
        {
            var c = inst.Canvas;
            // The page shown and every page Back can return to (the root included): one stale page means a fresh root,
            // or Back would show a mod that's off now, or miss one that's on.
            var pagesBack = new List<ToolkitMenuPage>();
            if (ToolkitMenuPage.Of(canvasCurrentMenu[c]) is ToolkitMenuPage shown) pagesBack.Add(shown);
            var history = canvasHistory[c];
            if (history != null)
                foreach (var h in history) if (ToolkitMenuPage.Of(h) is ToolkitMenuPage tp) pagesBack.Add(tp);
            bool stale = false;
            foreach (var page in pagesBack) if (page.Stale()) { stale = true; break; }
            if (!stale) return;

            // The entry the cursor stands for: the root's focused row, or the entry whose page is open above it.
            MenuFeature.Registration at = null;
            ToolkitMenuPage root = null;
            foreach (var page in pagesBack)
            {
                if (page.IsRoot) root = page;
                else if (at == null) at = page.Entry;
            }
            if (inst.Kit != null && inst.Kit.Shown != null && inst.Kit.Shown.IsRoot) at = inst.Kit.ViewOf(c.GetSelected())?.Spec?.Entry;
            int index = at != null && root?.Listed != null ? root.Listed.IndexOf(at) : -1;

            ShowRoot(inst);
            if (at != null && inst.Kit != null && inst.Kit.Shown != null) PlaceOnEntry(inst.Kit, at, index);
        }

        private static void PlaceOnEntry(KitPageView kit, MenuFeature.Registration entry, int index)
        {
            var rows = kit.Selectables();
            if (rows.Count == 0) return;
            KitRowView target = null;
            foreach (var v in rows)
                if (v.Spec?.Entry is MenuFeature.Registration r && r.Owner == entry.Owner && r.Title == entry.Title) { target = v; break; }
            if (target == null && index >= 0) target = rows[Mathf.Clamp(index, 0, rows.Count - 1)];
            if (target != null) kit.Select(target.Go);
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
                        foreach (var p in GameList.Items(ReInput.players.Players)) if (p != null && p.controllers.hasKeyboard) { kb = p; break; }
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

        /// <summary>A page was shown: the kit draws a kit page into the list the game just emptied, and hides itself for one of the game's menus.</summary>
        private static void DisplayMenuPostfix(UIPlayerBasedSandBoxMenuCanvas __instance)
        {
            try
            {
                var inst = FindCanvas(__instance);
                if (inst == null) return;
                if (ToolkitMenuPage.Of(canvasCurrentMenu[__instance]) is ToolkitMenuPage page)
                {
                    if (inst.Kit == null) inst.Kit = KitPageView.Make(__instance, inst.Pc, canvasTextMenu[__instance], plugin);
                    inst.Kit?.Show(page, false);
                }
                else inst.Kit?.Hide();
            }
            catch (Exception e) { Once("kit show", "Drawing the mods menu page failed: " + e); }
        }

        /// <summary>A left/right move on a kit row: the scroll before the game's ScrollToCenter (see KitHost.MoveScrollBefore).</summary>
        internal sealed class MoveScroll { internal RectTransform Content; internal float Y; }

        private static void OnMovePrefix(UnityEngine.UI.Selectable selectable, AxisEventData axisEvent, out MoveScroll __state)
        {
            __state = null;
            var c = KitHost.MoveScrollBefore(selectable, axisEvent, out float y);
            if (c) __state = new MoveScroll { Content = c, Y = y };
        }

        private static void OnMovePostfix(UnityEngine.UI.Selectable selectable, MoveScroll __state)
        {
            if (__state != null) KitHost.MoveScrollAfter(selectable, __state.Content, __state.Y);
        }

        /// <summary>The Sandbox screen reads Back and Close straight from Rewired: not while something is over the open menu, or in the frame after.</summary>
        private static bool UpdatePrefix(UIPlayerBasedSandBoxMenuCanvas __instance)
        {
            try
            {
                var inst = FindCanvas(__instance);
                if (inst == null || !canvasOpen[__instance]) return true;
                return KitStack.OnTop(__instance, inst.Pc);
            }
            catch (Exception e) { Once("update prefix", "Mods menu: checking what's on top failed: " + e); return true; }
        }

        /// <summary>A pad's Start on the open menu closes the menu instead of pausing (and not right after either).</summary>
        private static bool TogglePausePrefix(PlayerController playerController)
        {
            try
            {
                if (NotifyPrompts.TakesEscape(playerController)) return false;   // Esc answers a prompt
                if (Time.unscaledTime - pauseClosedAt < PauseGuard) return false;
                if (KitWindows.CloseTopOnPause(playerController)) { pauseClosedAt = Time.unscaledTime; return false; }
                var inst = Find(playerController);
                if (inst == null || !inst.Ready || !IsOpen(inst) || !inst.Canvas.gameObject.activeInHierarchy) return true;
                if (!KitStack.OnTop(inst.Canvas, inst.Pc)) return true;
                CloseNow(inst);
                pauseClosedAt = Time.unscaledTime;
                return false;
            }
            catch (Exception e) { Once("pause prefix", "Mods menu: closing on the pause button failed: " + e); return true; }
        }

        // The game never stores its animation coroutine, so Open and Close don't stop each other's animation.
        // A closed canvas skips the open animation's end (it would show the root page), and an open one skips the
        // close animation's end (it would hide the menus), so a fast close-then-open or open-then-close comes out right.
        private static bool OpenFinishedPrefix(UIPlayerBasedSandBoxMenuCanvas __instance) =>
            FindCanvas(__instance) == null || canvasOpen[__instance];

        private static bool CloseFinishedPrefix(UIPlayerBasedSandBoxMenuCanvas __instance) =>
            FindCanvas(__instance) == null || !canvasOpen[__instance];

        // The game's own close paths (Back at the root, SandboxMenu, UICancel) leave the canvas active, and an active
        // closed canvas opens again on Tab/R3 in its own Update: hide it once closed.
        private static void CloseFinishedPostfix(UIPlayerBasedSandBoxMenuCanvas __instance)
        {
            try
            {
                var inst = FindCanvas(__instance);
                if (inst == null || canvasOpen[__instance]) return;
                inst.Kit?.Hide();
                __instance.Hide();
                inst.ClosedSince = -1f;
            }
            catch (Exception e) { Once("closefinished", "Hiding a closed mods menu failed: " + e); }
        }

        // The fallback hook also runs for ForceClose, Start()'s included: before Ready, FirstLifecycle does the hiding.
        private static void ForceCloseInternalPostfix(UIPlayerBasedSandBoxMenuCanvas __instance)
        {
            var inst = FindCanvas(__instance);
            if (inst == null || !inst.Ready) return;
            CloseFinishedPostfix(__instance);
        }

        // =====================================================================================================
        // helpers
        // =====================================================================================================

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(AccessTools.Method(typeof(MenuCanvases), name));

        private static GameField<T, F> Field<T, F>(string name) where T : class => new GameField<T, F>(name);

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
    internal sealed partial class MenuRunner : MonoBehaviour
    {
        /// <summary>The Tab menu is installed (its upkeep runs); windows tick either way.</summary>
        internal static bool MenuOn;
        private int errors;
        private bool off;

        internal static void Ensure(GameObject host)
        {
            if (host && !host.GetComponent<MenuRunner>()) host.AddComponent<MenuRunner>();
        }

        private void LateUpdate()
        {
            KitWindows.Tick();
            if (!MenuOn) { KitWindows.TickKeysAlone(); return; }
            if (off) return;
            try { MenuCanvases.Tick(); errors = 0; }
            catch (Exception e)
            {
                try { KitKeys.Release(); } catch { }
                if (++errors == 1) ModdingToolkitPlugin.LogSource?.LogWarning("Mods menu update failed: " + e);
                if (errors >= 100) { off = true; ModdingToolkitPlugin.LogSource?.LogWarning("Mods menu hotkeys and upkeep are off after repeated errors"); }
            }
        }
    }
}
