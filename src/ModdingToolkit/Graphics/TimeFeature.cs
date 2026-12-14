using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// What's behind <see cref="ModTime"/>. A prefix and postfix on the public DayNightCycle.UpdateTimeOfDay (0.9.6.5 to 1.2)
    /// compare IsDayFast before and after: the host's cycle calls it every other frame, and DayNightCycleNetwork calls it on
    /// clients, so no per-cycle subscription is needed.
    /// <list type="bullet">
    /// <item>No event while a world loads (<see cref="ModWorld.Kind"/> is None, from Unloading until Loaded). The cycle's Awake
    /// starts it at its default time, and its NetworkStart then sets the saved time, at least two frames after its scene loads.
    /// A flip in between only moves the baseline, so a mod reading IsDay in Loaded and then following DayChanged stays right.</item>
    /// <item>The first update each cycle sees only sets the baseline too: its day flag starts false.</item>
    /// <item>Reads use the cycle the patch last saw (Awake runs the first update, so that's at once). The game's own
    /// DayNightCycle.instance is filled lazily, only when game code asks for Instance, so InstanceExists can be false for a
    /// live cycle; it's only the fallback here.</item>
    /// <item>Each game call is its own NoInlining method called inside a try, so a member a game update renames fails only its
    /// read (a JIT failure is raised at the caller). A read that failed once isn't tried again.</item>
    /// </list>
    /// </summary>
    internal static class TimeFeature
    {
        internal static bool Ready;
        internal static Action<bool> DayHandlers;
        private static UnityEngine.Object live;
        private static readonly List<UnityEngine.Object> Seen = new List<UnityEngine.Object>();
        private static FieldInfo sunField, moonField;
        private static bool raising, cycleBroken, timeBroken, dayBroken;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            Patch();
            Ready = true;
            try { Fields(); } catch (Exception e) { Warn("lights", "the sun and moon read null: " + e.Message); }
            ModdingToolkitPlugin.LogSource?.LogInfo("[time] on: time of day reads and day changes");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Patch()
        {
            var update = AccessTools.Method(typeof(DayNightCycle), "UpdateTimeOfDay", new[] { typeof(float), typeof(bool) })
                         ?? throw new MissingMethodException("DayNightCycle", "UpdateTimeOfDay");
            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".time");
            try { harmony.Patch(update, prefix: Hook(nameof(UpdatePrefix)), postfix: Hook(nameof(UpdatePostfix))); }
            catch { try { harmony.UnpatchSelf(); } catch { } throw; }
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(AccessTools.Method(typeof(TimeFeature), name));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Fields()
        {
            sunField = AccessTools.Field(typeof(DayNightCycle), "sunLight");
            moonField = AccessTools.Field(typeof(DayNightCycle), "moonLight");
        }

        // ---- the patches ----

        private static void UpdatePrefix(object __instance, out bool __state)
        {
            __state = false;
            if (dayBroken) return;
            try { __state = DayFlagGame(__instance); } catch { }
        }

        private static void UpdatePostfix(object __instance, bool __state)
        {
            if (dayBroken || !(__instance is UnityEngine.Object cycle)) return;
            bool now;
            try { now = DayFlagGame(__instance); }
            catch (Exception e) { dayBroken = true; Warn("day", "DayChanged is off and IsDay reads true: " + e.Message); return; }
            live = cycle;
            if (!Seen.Contains(cycle))
            {
                Seen.RemoveAll(o => o == null);
                Seen.Add(cycle);
                return;   // a cycle's first update only sets the baseline
            }
            if (now == __state || DayHandlers == null || raising) return;
            if (WorldEvents.Ready && WorldEvents.Current == WorldKind.None) return;   // a world is loading: its starting time isn't a change
            Raise(__instance, now);
        }

        /// <summary>
        /// A handler that changes the time again (and so flips the flag) gets no nested event; once every handler has run with
        /// this state, the new one goes out the same way. At most three rounds.
        /// </summary>
        private static void Raise(object cycle, bool now)
        {
            raising = true;
            try
            {
                for (int round = 0; round < 3; round++)
                {
                    foreach (var d in DayHandlers.GetInvocationList())
                    {
                        try { ((Action<bool>)d)(now); }
                        catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError($"[{WorldEvents.Owner(d)}] ModTime.DayChanged handler failed: {e}"); }
                    }
                    bool after;
                    try { after = DayFlagGame(cycle); } catch { break; }
                    if (after == now || DayHandlers == null) break;
                    now = after;
                }
            }
            finally { raising = false; }
        }

        // ---- reads: a guarded wrapper, then the game call ----

        internal static object Cycle()
        {
            if (!Ready) return null;
            if (live != null) return live;   // UnityEngine.Object's ==: null once destroyed
            if (cycleBroken) return null;
            try { return CycleGame(); }
            catch (Exception e) { cycleBroken = true; Warn("cycle", "finding the cycle: " + e.Message); return null; }
        }

        internal static float TimeOfDay()
        {
            var c = Cycle();
            if (c == null || timeBroken) return 90f;
            float t;
            try { t = TimeGame(c) % 360f; }
            catch (Exception e) { timeBroken = true; Warn("time", "TimeOfDay reads 90: " + e.Message); return 90f; }
            return t < 0f ? t + 360f : t;
        }

        internal static bool IsDay()
        {
            var c = Cycle();
            if (c == null || dayBroken) return true;
            try { return DayFlagGame(c); }
            catch (Exception e) { dayBroken = true; Warn("day", "DayChanged is off and IsDay reads true: " + e.Message); return true; }
        }

        internal static Light Light(bool sun)
        {
            var c = Cycle();
            var f = sun ? sunField : moonField;
            if (c == null || f == null) return null;
            try { var l = f.GetValue(c) as Light; return l ? l : null; }
            catch (Exception e) { Warn("lights", "the sun and moon: " + e.Message); return null; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool DayFlagGame(object cycle) => ((DayNightCycle)cycle).IsDayFast();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float TimeGame(object cycle) => ((DayNightCycle)cycle).GetTimeOfDay();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object CycleGame()
        {
            if (!DayNightCycle.InstanceExists) return null;
            var c = DayNightCycle.Instance;
            return c ? c : null;
        }

        private static void Warn(string key, string msg) => ModdingToolkitPlugin.LogSource?.LogOnce("time:" + key, "[time] " + msg);
    }
}
