// The game releases the lobby update's handle in a callback that Epic calls again while it retries, so a host whose
// connection to Epic drops frees the same handle several times and can crash. SessionModification.Release is patched, not
// the callbacks (their compiler-made names can change with any build): the first release runs and leaves the object's
// handle zero, and a release of a zero handle is skipped.
using System;
using HarmonyLib;

namespace ModdingToolkit
{
    internal static class EpicHostingFix
    {
        private const string Name = "Epic hosting crash";

        /// <summary>Releases let through, and releases of an already released handle skipped, while the fix was on.</summary>
        internal static int Released, Skipped;
        private static bool skipLogged;

        internal static void Init(ModdingToolkitPlugin p)
        {
            var fix = new GameFix { Id = "epiccrash", Name = Name, LabelKey = "Game fixes/EpicHostingCrash", Label = "Fix the crash when the internet drops while hosting",
                OwnText = "The game's own code runs until the game restarts." };
            fix.Setting = p.Config.Bind("Game fixes", "EpicHostingCrash", true,
                "Fixes a crash in the game: when your connection to Epic drops while you host an online game (Crossplay or Game Pass), the game can close by itself. On by default. Switch it off to get the game's own behaviour.");
            GameFixes.EpicCrash = fix;
            // Both Steam exes share one config file, so the row's label stays as it is.
            if (GameInfo.Flavour == BuildFlavour.Steam) { fix.NotNeeded = "the Steam exe doesn't host through Epic"; return; }
            NetFeature.SessionChanged += () => skipLogged = false;
            var group = ModPatches.Group(p, "game fix: " + Name, Install);
            fix.Installed = group.Active;
            if (group.Active) { ModdingToolkitPlugin.LogSource?.LogInfo($"[game fixes] {Name}: {fix.State}"); return; }
            fix.OffReason = group.Error;
            SettingsFeature.ToolkitLabels[fix.LabelKey] = fix.Label + " (off: not on this game version)";
            ModdingToolkitPlugin.LogSource?.LogWarning($"[game fixes] {Name}: off, {group.Error}. The game's own code is used.");
        }

        internal static void Install(PatchGroup g)
        {
            var target = EpicHandle.Target(g);
            var why = EpicHandle.Check(target);
            if (why != null) throw new InvalidOperationException(why);
            g.Patch(target, prefix: new HarmonyMethod(typeof(EpicHostingFix), nameof(Prefix)),
                            postfix: new HarmonyMethod(typeof(EpicHostingFix), nameof(Postfix)));
        }

        private static bool Prefix(object __instance)
        {
            var fix = GameFixes.EpicCrash;
            if (fix == null || !fix.On) return true;
            try
            {
                if (EpicHandle.Get(__instance) != IntPtr.Zero) { Released++; return true; }
                Skipped++;
                if (!skipLogged)
                {
                    skipLogged = true;
                    ModdingToolkitPlugin.LogSource?.LogInfo($"[game fixes] {Name}: Epic retried a lobby update and the game released it again; skipped (without this the game could crash)");
                }
                return false;
            }
            catch (Exception e) { Fail(e); return true; }
        }

        private static void Postfix(object __instance)
        {
            var fix = GameFixes.EpicCrash;
            if (fix == null || !fix.On) return;
            try { EpicHandle.Zero(__instance); }
            catch (Exception e) { Fail(e); }
        }

        private static void Fail(Exception e)
        {
            var fix = GameFixes.EpicCrash;
            if (fix.SelfOff) return;
            ModdingToolkitPlugin.LogSource?.LogError($"[game fixes] {Name}: {e}");
            fix.SwitchOff($"internal error: {e.GetType().Name}: {e.Message}", "an error, see the log");
        }
    }
}
