using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// What's behind <see cref="ModGraphics"/>. Hooks (the same on 0.9.6.5 to 1.2):
    /// <list type="bullet">
    /// <item>SaveGameManager.ApplyAllSettings: a prefix marks that an apply is running; a finalizer raises Applied, also when
    /// one of the game's onApplySettings handlers threw (it's a plain multicast Action, which would skip a postfix).</item>
    /// <item>SaveGraphicsData.PostLoad: a postfix, raised as QualityReset only inside an apply. PostLoad ends with
    /// SetQualityLevel, and ApplyAllSettings runs it before the options and onApplySettings (where the 40 m shadow switch reads
    /// shadowDistance). 1.0.0.3 also runs PostLoad from SaveGameManager.Awake just before an apply; that one is skipped.</item>
    /// </list>
    /// There's no fallback: a polling one would miss camera joins and remaps, fire too late, and couldn't be tested.
    /// </summary>
    internal static class GraphicsFeature
    {
        internal static bool Ready;
        internal static Action ResetHandlers, AppliedHandlers;
        private static ModGraphicsOptions options;
        private static int applying;
        private static bool warned, triedInitial;
        private static FieldInfo reflectionsField;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            Patch();
            Ready = true;
            try { reflectionsField = ReflectionsField(); } catch { reflectionsField = null; }
            ModdingToolkitPlugin.LogSource?.LogInfo("[graphics] on: graphics options and their apply events");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Patch()
        {
            var apply = AccessTools.Method(typeof(SaveGameManager), "ApplyAllSettings", Type.EmptyTypes)
                        ?? throw new MissingMethodException("SaveGameManager", "ApplyAllSettings");
            var postLoad = AccessTools.Method(typeof(SaveGraphicsData), "PostLoad", Type.EmptyTypes)
                           ?? throw new MissingMethodException("SaveGraphicsData", "PostLoad");
            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".graphics");
            try
            {
                harmony.Patch(apply, prefix: Hook(nameof(ApplyPrefix)), finalizer: Hook(nameof(ApplyFinalizer)));
                harmony.Patch(postLoad, postfix: Hook(nameof(PostLoadPostfix)));
            }
            catch { try { harmony.UnpatchSelf(); } catch { } throw; }
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(AccessTools.Method(typeof(GraphicsFeature), name));

        [MethodImpl(MethodImplOptions.NoInlining)]
        // Plain reflection, not AccessTools: that logs a warning when the field is missing, which is expected on 0.9.6.5.
        private static FieldInfo ReflectionsField() => GameMembers.Field(typeof(SaveGraphicsData), "bReflections", BindingFlags.Public | BindingFlags.Instance);

        // ---- the patches ----

        private static void ApplyPrefix() => applying++;

        private static Exception ApplyFinalizer(Exception __exception)
        {
            if (applying > 0) applying--;
            Raise(AppliedHandlers, "ModGraphics.Applied");
            return PassOn.Keep(__exception);
        }

        private static void PostLoadPostfix(object __instance)
        {
            if (applying == 0) return;
            try { options = Read(__instance) ?? options; }
            catch (Exception e) { Warn("reading the options: " + e.Message); }
            Raise(ResetHandlers, "ModGraphics.QualityReset");
        }

        private static void Raise(Action handlers, string what)
        {
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList())
            {
                try { ((Action)d)(); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError($"[{WorldEvents.Owner(d)}] {what} handler failed: {e}"); }
            }
        }

        // ---- the options ----

        internal static ModGraphicsOptions CurrentOptions()
        {
            if (options != null || !Ready || triedInitial) return options;
            triedInitial = true;   // before the game's first apply: read its data once
            try { options = Read(GameData()); }
            catch (Exception e) { Warn("reading the options: " + e.Message); }
            return options;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object GameData() => SaveGameManager.InstanceExists ? SaveGameManager.InstanceRaw.GetGraphicsData() : null;

        // Each field in its own NoInlining method, so a missing one fails this read (and Options keeps the last good one), not the
        // patch that calls it. All five are on every build; reflections is the one that isn't, and reads null there.
        private static ModGraphicsOptions Read(object data)
        {
            if (data == null) return null;
            bool? refl = null;
            try { if (reflectionsField != null) refl = (bool)reflectionsField.GetValue(data); } catch { refl = null; }
            return new ModGraphicsOptions(Quality(data), (ModAntialiasing)Aa(data), Shadows(data), Distance(data), Hdr(data), refl);
        }

        [MethodImpl(MethodImplOptions.NoInlining)] private static int Quality(object d) => ((SaveGraphicsData)d).qualityLevel;
        [MethodImpl(MethodImplOptions.NoInlining)] private static int Aa(object d) => (int)((SaveGraphicsData)d).antialiasingMode;
        [MethodImpl(MethodImplOptions.NoInlining)] private static ShadowQuality Shadows(object d) => ((SaveGraphicsData)d).shadows;
        [MethodImpl(MethodImplOptions.NoInlining)] private static float Distance(object d) => ((SaveGraphicsData)d).renderDistance;
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool Hdr(object d) => ((SaveGraphicsData)d).bAllowHDR;

        private static void Warn(string msg)
        {
            if (warned) return;
            warned = true;
            ModdingToolkitPlugin.LogSource?.LogWarning("[graphics] " + msg + " (later problems here aren't logged)");
        }
    }
}
