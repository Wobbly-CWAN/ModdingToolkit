using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// What's behind <see cref="ModTime"/>. A prefix and postfix on the public DayNightCycle.UpdateTimeOfDay (0.9.6.5 to 1.2)
    /// compare IsDayFast before and after: the host's cycle calls it every other frame, and DayNightCycleNetwork calls it on
    /// clients, so no per-cycle subscription is needed. The first update of each cycle only sets the baseline: its day flag
    /// starts false, so the game's own OnDay fires on every load. Reads go through DayNightCycle.InstanceExists, never
    /// Instance (which runs FindObjectOfType while there's none).
    /// </summary>
    internal static class TimeFeature
    {
        internal static bool Ready;
        internal static Action<bool> DayHandlers;
        private static object baselineFor;
        private static FieldInfo sunField, moonField;
        private static bool warned;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            Patch();
            Ready = true;
            try { Fields(); } catch (Exception e) { Warn("the sun and moon read null: " + e.Message); }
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
            try { __state = DayFlag(__instance); } catch { }
        }

        private static void UpdatePostfix(object __instance, bool __state)
        {
            bool now;
            try { now = DayFlag(__instance); }
            catch (Exception e) { Warn("the day flag: " + e.Message); return; }
            if (!ReferenceEquals(baselineFor, __instance) || !(baselineFor is UnityEngine.Object o) || o == null)
            {
                baselineFor = __instance;   // a new cycle: this update only sets the baseline
                return;
            }
            if (now == __state) return;
            if (DayHandlers == null) return;
            foreach (var d in DayHandlers.GetInvocationList())
            {
                try { ((Action<bool>)d)(now); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError($"[{WorldEvents.Owner(d)}] ModTime.DayChanged handler failed: {e}"); }
            }
        }

        // ---- reads ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool DayFlag(object cycle) => ((DayNightCycle)cycle).IsDayFast();

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object Cycle()
        {
            if (!Ready) return null;
            try { return DayNightCycle.InstanceExists ? DayNightCycle.Instance : null; }
            catch (Exception e) { Warn("finding the cycle: " + e.Message); return null; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float TimeOfDay()
        {
            var c = Cycle() as DayNightCycle;
            if (c == null) return 90f;
            float t = c.GetTimeOfDay() % 360f;
            return t < 0f ? t + 360f : t;
        }

        internal static bool IsDay()
        {
            var c = Cycle();
            if (c == null) return true;
            try { return DayFlag(c); } catch (Exception e) { Warn("the day flag: " + e.Message); return true; }
        }

        internal static Light Light(bool sun)
        {
            var c = Cycle();
            var f = sun ? sunField : moonField;
            if (c == null || f == null) return null;
            try { return f.GetValue(c) as Light; } catch (Exception e) { Warn("the sun and moon: " + e.Message); return null; }
        }

        private static void Warn(string msg)
        {
            if (warned) return;
            warned = true;
            ModdingToolkitPlugin.LogSource?.LogWarning("[time] " + msg + " (later problems here aren't logged)");
        }
    }
}
