using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// What's behind <see cref="ModCameras"/>. Hooks (the same on 0.9.6.5 to 1.2):
    /// <list type="bullet">
    /// <item>GameplayCameraManager.CameraPrePostCull (private, reached only through the camera's delegate, so it can't be
    /// inlined): a prefix, so mods run after the onCameraPreCull writers (day-night, weather, ambient) and before the
    /// onCameraPrePostCull subscribers (the planar reflection probes). A HawkAction subscription would run before the others.</item>
    /// <item>GameplayCameraManager.CameraPostRender: a prefix, before onCameraPostRender (where the day-night cycle restores fog colour).</item>
    /// <item>GameplayCamera.SetLocalPlayerid: a postfix. AssignActive runs earlier, from OnEnable inside Instantiate, before the
    /// camera has a controller, id or layer. Even this call can carry a provisional id: a joining player's camera is created
    /// (and told its controller's id, still 0) before BaseGamemode gives the controller its real id, which then reaches the
    /// camera through onLocalPlayeridAssigned. So a camera is Added once its controller's SetLocalPlayerid has run (a prefix
    /// there marks it) and the camera's id matches; a camera still pending after <see cref="PendingLimit"/> seconds is added
    /// as it is, so a path where the id never comes can't hide it. Later calls with another id are Changed.</item>
    /// <item>GameplayCameraManager.AssignActive / UnassignActive: postfixes, after the game re-applied its settings for the new
    /// layout. Unassign is Removed; an Assign of a camera that had an id before (switched on again) is Added again.</item>
    /// </list>
    /// Patch arguments are taken as object by position (__0), so no game type is in their signatures and a renamed parameter
    /// doesn't matter. Main thread only, like the game's cameras.
    /// </summary>
    internal static class CamerasFeature
    {
        internal static bool Ready;
        internal static Action<ModCamera> AddedHandlers, ChangedHandlers, RemovedHandlers;

        private sealed class RefEq : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
        }

        // Every camera the game gave a local id, by its GameplayCamera. Kept after Removed, so one switched on again comes back.
        private static readonly Dictionary<object, ModCamera> Known = new Dictionary<object, ModCamera>(new RefEq());
        // In the game's active list (between AssignActive and UnassignActive).
        private static readonly HashSet<object> Assigned = new HashSet<object>(new RefEq());
        // PlayerControllers whose SetLocalPlayerid has run: their id is the real one.
        private static readonly HashSet<object> IdSet = new HashSet<object>(new RefEq());
        private const float PendingLimit = 2f;
        private static readonly List<ModCamera> Live = new List<ModCamera>();
        private static ReadOnlyCollection<ModCamera> liveView = new ReadOnlyCollection<ModCamera>(new ModCamera[0]);

        private static readonly List<ModCameraHook> Hooks = new List<ModCameraHook>();
        private static ModCameraHook[] before = new ModCameraHook[0], after = new ModCameraHook[0];
        private static long hookSeq;
        private static bool inBefore, inAfter, warned;
        private static FieldInfo useCustomAmbient;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            Patch();
            Ready = true;
            try { useCustomAmbient = AmbientField(); }
            catch (Exception e) { Warn("InAmbientTrigger reads false: " + e.Message); }
            if (useCustomAmbient == null) Warn("InAmbientTrigger reads false: PlayerAmbientManager.bUseCustomAmbient is missing");
            ModdingToolkitPlugin.LogSource?.LogInfo("[cameras] on: per-camera hooks and the camera list");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Patch()
        {
            var mgr = typeof(GameplayCameraManager);
            var cam = typeof(GameplayCamera);
            MethodInfo Need(Type t, string name, Type arg) =>
                AccessTools.Method(t, name, new[] { arg }) ?? throw new MissingMethodException(t.Name, name);
            var prePostCull = Need(mgr, "CameraPrePostCull", cam);
            var postRender = Need(mgr, "CameraPostRender", cam);
            var assign = Need(mgr, "AssignActive", cam);
            var unassign = Need(mgr, "UnassignActive", cam);
            var setId = Need(cam, "SetLocalPlayerid", typeof(int));
            var pcSetId = Need(typeof(PlayerController), "SetLocalPlayerid", typeof(int));
            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".cameras");
            try
            {
                harmony.Patch(prePostCull, prefix: Hook(nameof(PrePostCullPrefix)));
                harmony.Patch(postRender, prefix: Hook(nameof(PostRenderPrefix)));
                harmony.Patch(assign, postfix: Hook(nameof(AssignPostfix)));
                harmony.Patch(unassign, postfix: Hook(nameof(UnassignPostfix)));
                harmony.Patch(setId, postfix: Hook(nameof(SetIdPostfix)));
                harmony.Patch(pcSetId, prefix: Hook(nameof(ControllerIdPrefix)));
            }
            catch { try { harmony.UnpatchSelf(); } catch { } throw; }
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(AccessTools.Method(typeof(CamerasFeature), name));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static FieldInfo AmbientField() => AccessTools.Field(typeof(PlayerAmbientManager), "bUseCustomAmbient");

        // ---- the patches ----

        private static void PrePostCullPrefix(object __0)
        {
            if (Pending > 0) CheckPending(__0);
            Dispatch(true, __0);
        }

        private static void PostRenderPrefix(object __0) => Dispatch(false, __0);

        private static void ControllerIdPrefix(object __instance)
        {
            if (__instance != null) IdSet.Add(__instance);   // its camera's SetLocalPlayerid follows, through onLocalPlayeridAssigned
        }

        private static void SetIdPostfix(object __instance, int __0)
        {
            try
            {
                if (__instance == null) return;
                if (!Known.TryGetValue(__instance, out var mc))
                {
                    mc = new ModCamera(__instance, CameraOf(__instance), __0) { PendingSince = UnityEngine.Time.realtimeSinceStartup };
                    Known[__instance] = mc;
                }
                else if (mc.LocalPlayerId != __0)
                {
                    mc.LocalPlayerId = __0;
                    mc.PlayerLayer = ModCamera.LayerFor(__0);
                    if (mc.Live)
                    {
                        Rebuild();
                        Internal(() => PostFxFeature.CameraChanged(mc));
                        Raise(ChangedHandlers, mc, "ModCameras.Changed");
                        return;
                    }
                }
                if (!mc.Live && Assigned.Contains(__instance) && IdFinal(mc)) Add(mc);
            }
            catch (Exception e) { Warn("a camera's player id: " + e.Message); }
        }

        /// <summary>Its controller's id has been set and the camera has the same one.</summary>
        private static bool IdFinal(ModCamera mc)
        {
            var pc = ControllerOf(mc.Game);
            return pc != null && IdSet.Contains(pc) && ControllerId(pc) == mc.LocalPlayerId;
        }

        private static int Pending => Known.Count - Live.Count;

        /// <summary>A pending camera rendering: add it once its id is final, or after the limit.</summary>
        private static void CheckPending(object game)
        {
            try
            {
                if (game == null || !Known.TryGetValue(game, out var mc) || mc.Live || !Assigned.Contains(game)) return;
                if (mc.PendingSince < 0f) mc.PendingSince = UnityEngine.Time.realtimeSinceStartup;
                if (IdFinal(mc) || UnityEngine.Time.realtimeSinceStartup - mc.PendingSince > PendingLimit) Add(mc);
            }
            catch (Exception e) { Warn("a pending camera: " + e.Message); }
        }

        private static void AssignPostfix(object __0)
        {
            try
            {
                if (__0 == null) return;
                Assigned.Add(__0);
                if (Known.TryGetValue(__0, out var mc) && !mc.Live)
                {
                    mc.PendingSince = UnityEngine.Time.realtimeSinceStartup;
                    if (IdFinal(mc)) Add(mc);
                }
            }
            catch (Exception e) { Warn("a camera switching on: " + e.Message); }
        }

        private static void UnassignPostfix(object __0)
        {
            try
            {
                if (__0 == null) return;
                Assigned.Remove(__0);
                if (Known.TryGetValue(__0, out var mc) && mc.Live) Remove(mc);
                Prune();
            }
            catch (Exception e) { Warn("a camera switching off: " + e.Message); }
        }

        // ---- the registry ----

        private static void Add(ModCamera mc)
        {
            mc.Live = true;
            mc.PendingSince = -1f;
            Live.Add(mc);
            Rebuild();
            Internal(() => PostFxFeature.CameraAdded(mc));   // first, so a mod's Added handler finds its volume
            Raise(AddedHandlers, mc, "ModCameras.Added");
        }

        private static void Remove(ModCamera mc)
        {
            mc.Live = false;
            Live.Remove(mc);
            Rebuild();
            Raise(RemovedHandlers, mc, "ModCameras.Removed");
            Internal(() => PostFxFeature.CameraRemoved(mc));   // after, so a mod's Removed handler can still find its volume
        }

        private static void Rebuild()
        {
            Live.Sort((a, b) => a.LocalPlayerId.CompareTo(b.LocalPlayerId));
            liveView = new ReadOnlyCollection<ModCamera>(Live.ToArray());
        }

        /// <summary>Drops cameras destroyed without an UnassignActive (the manager was already gone, at quit for example).</summary>
        private static void Prune()
        {
            IdSet.RemoveWhere(o => !(o is UnityEngine.Object u) || u == null);
            List<object> dead = null;
            foreach (var kv in Known)
                if (!(kv.Key is UnityEngine.Object o) || o == null) (dead = dead ?? new List<object>()).Add(kv.Key);
            if (dead == null) return;
            foreach (var k in dead)
            {
                var mc = Known[k];
                Known.Remove(k);
                Assigned.Remove(k);
                if (mc.Live) Remove(mc);
            }
        }

        internal static IReadOnlyList<ModCamera> AllNow()
        {
            if (!Ready) return liveView;
            for (int i = 0; i < Live.Count; i++)
                if (!Live[i].IsValid) { Prune(); break; }
            return liveView;
        }

        private static void Raise(Action<ModCamera> handlers, ModCamera mc, string what)
        {
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList())
            {
                try { ((Action<ModCamera>)d)(mc); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError($"[{WorldEvents.Owner(d)}] {what} handler failed: {e}"); }
            }
        }

        // ---- the per-frame hooks ----

        internal static ModCameraHook Hook(bool isBefore, BaseUnityPlugin mod, string name, Action<ModCamera> handler, int order)
        {
            var h = new ModCameraHook(isBefore, mod, name, handler, order, ++hookSeq);
            if (handler == null) { h.Error = "no handler given"; return h; }
            if (!Ready) { h.Error = "ModCameras isn't available on this game version"; return h; }
            h.Active = true;
            Hooks.Add(h);
            RebuildHooks();
            return h;
        }

        internal static void Unhook(ModCameraHook h)
        {
            if (Hooks.Remove(h)) RebuildHooks();
        }

        private static void RebuildHooks()
        {
            // Dispatch reads these arrays; a hook added or removed mid-dispatch takes effect from the next camera.
            before = Hooks.Where(h => h.Before).OrderBy(h => h.Order).ThenBy(h => h.Seq).ToArray();
            after = Hooks.Where(h => !h.Before).OrderByDescending(h => h.Order).ThenByDescending(h => h.Seq).ToArray();
        }

        private static void Dispatch(bool isBefore, object game)
        {
            var list = isBefore ? before : after;
            if (list.Length == 0 || game == null) return;
            if (isBefore ? inBefore : inAfter) return;   // a handler rendered a camera itself: don't re-enter
            if (!Known.TryGetValue(game, out var mc) || !mc.Live) return;
            if (isBefore) inBefore = true; else inAfter = true;
            try
            {
                for (int i = 0; i < list.Length; i++)
                {
                    var h = list[i];
                    if (!h.Active) continue;
                    try { h.Handler(mc); }
                    catch (Exception e) { h.Fail(e); }
                }
            }
            finally { if (isBefore) inBefore = false; else inAfter = false; }
        }

        // ---- game reads, each its own method so a missing member fails only that read ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Camera CameraOf(object game) => game is GameplayCamera gc && gc ? gc.GetCamera() : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object ControllerOf(object game)
        {
            var pc = game is GameplayCamera gc && gc ? gc.GetPlayerController() : null;
            return pc ? pc : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ControllerId(object pc) => ((PlayerController)pc).GetLocalPlayerid();

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int GameCount()
        {
            if (!Ready) return 0;
            try { return UnitySingleton<GameplayCameraManager>.InstanceExists ? UnitySingleton<GameplayCameraManager>.GetRawInstance().GetCameras().Count : 0; }
            catch (Exception e) { Warn("counting cameras: " + e.Message); return Live.Count; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ModPlayer PlayerOf(ModCamera mc)
        {
            try
            {
                var pc = mc.Game is GameplayCamera gc && gc ? gc.GetPlayerController() : null;
                return pc ? Players.For(pc) : null;
            }
            catch (Exception e) { Warn("a camera's player: " + e.Message); return null; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool InAmbient(ModCamera mc)
        {
            try
            {
                if (useCustomAmbient == null || !(mc.Game is GameplayCamera gc) || !gc || !gc.GetPlayerController()) return false;
                if (!UnitySingleton<PlayerAmbientManager>.InstanceExists) return false;
                var flags = useCustomAmbient.GetValue(UnitySingleton<PlayerAmbientManager>.GetRawInstance()) as bool[];
                int id = mc.LocalPlayerId;
                return flags != null && id >= 0 && id < flags.Length && flags[id];
            }
            catch (Exception e) { Warn("InAmbientTrigger: " + e.Message); return false; }
        }

        private static void Internal(Action a)
        {
            if (!PostFxFeature.Ready) return;
            try { a(); } catch (Exception e) { Warn("post-processing volumes: " + e.Message); }
        }

        private static void Warn(string msg)
        {
            if (warned) return;
            warned = true;
            ModdingToolkitPlugin.LogSource?.LogWarning("[cameras] " + msg + " (later problems here aren't logged)");
        }
    }
}
