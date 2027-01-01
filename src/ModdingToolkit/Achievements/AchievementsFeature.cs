using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Achievements switch-off. Every achievement goes through AchievementManager.UnlockAchievement, which queues a token that
    /// SteamAchievementManager.UpdateAchievementToken hands to Steam. Both are patched on every machine (each machine grants its
    /// own local players' achievements), with a prefix that says no while the loaded world is marked.
    /// The mark is the string setting Achievements.OffBy in the toolkit's own per-world file: "guid: reason; guid: reason".
    /// </summary>
    internal static partial class AchievementsFeature
    {
        private static WorldSetting<string> offBy;
        private static bool available;
        private static bool clientWarned;
        private static readonly HashSet<string> Warned = new HashSet<string>();
        private static bool loadPending, quitting;
        internal static int ErrorBlocks, PendingBlocks, QuitBlocks, Allowed, Suppressed;
        internal static bool TestThrow;   // self-test: makes the check throw

        internal static bool Available => available;
        internal static bool Off => offBy != null && !string.IsNullOrEmpty(offBy.Value);
        internal static string Reason => Off ? offBy.Value : "";

        // From the start of a Single scene load until that scene has loaded, the scene state still names the old one.
        internal static bool LoadPending => loadPending;
        internal static void LoadStarted() => loadPending = true;
        internal static void LoadFinished() => loadPending = false;

        /// <summary>Never cleared: Application.quitting fires only once the quit is certain.</summary>
        internal static void QuitStarted()
        {
            if (quitting) return;
            quitting = true;
            Log("the game is closing: achievements are held back until it exits");
        }

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo(LogPaths.Short("[achievements] " + s));
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning(LogPaths.Short("[achievements] " + s));

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!NetFeature.Ready) throw new InvalidOperationException("the network feature is off, so the per-world file can't load");
            var file = WorldConfig.For(plugin);
            offBy = file.Bind("Achievements", "OffBy", "", "Mods that switched achievements off in this world, and why. Once set, this world never earns achievements again. Backed up with the world.");
            offBy.ReadOnly = true;   // config shows it, never writes it: clearing it would give a cheated world its achievements back
            offBy.Changed += v => Achievements.RaiseChanged();
            file.WorldChanged += () => { clientWarned = false; Achievements.RaiseChanged(); };
            DebugScreen.AddSection(plugin, "Achievements", () => new[] { "achievements: " + (!available ? "CAN'T be blocked (game code not found)" : Off ? "off in this world (" + Reason + ")" : "on") + (ErrorBlocks > 0 ? ", " + ErrorBlocks + " blocked by a failed check" : "") });

            NetFeature.SessionChanged += ForgetMine;

            try { Patch(); }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short("[achievements] Achievements CAN'T be blocked: " + e.GetType().Name + ": " + e.Message));
                return;
            }
            available = true;
            Application.quitting += GameDelegate.Of<GameAction>((Action)QuitStarted);   // also when WorldEvents is off
            Log("on: achievements can be switched off per world");
        }

        private static void Patch()
        {
            var unlock = AccessTools.Method(typeof(AchievementManager), "UnlockAchievement", new[] { typeof(WobblyAchievement), typeof(PlayerController) })
                         ?? throw new MissingMethodException("AchievementManager", "UnlockAchievement");
            var lockM = AccessTools.Method(typeof(AchievementManager), "LockAchievement", new[] { typeof(WobblyAchievement), typeof(PlayerController) })
                        ?? throw new MissingMethodException("AchievementManager", "LockAchievement");
            // The platform managers that hand tokens on, by name: Steam has SteamAchievementManager, Game Pass GameCore's and Lite's.
            var tokens = new List<System.Reflection.MethodInfo>();
            foreach (var name in Edition.TokenAchievementManagers)
            {
                var type = GameTypes.ByName(name);
                var m = type == null ? null : AccessTools.DeclaredMethod(type, "UpdateAchievementToken", new[] { typeof(WobblyAchievementToken) });
                if (m == null) continue;
                // Game Pass: an empty override (Lite's) hands nothing on, and its code is shared with every empty method.
                if (GameCalls.NativeBodyEmpty(m)) { Log($"{name}.UpdateAchievementToken is empty here; not patched"); continue; }
                tokens.Add(m);
            }
            if (tokens.Count == 0) throw new MissingMethodException(Edition.TokenAchievementManagers[0], "UpdateAchievementToken");
            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".achievements");
            try
            {
                harmony.Patch(unlock, prefix: new HarmonyMethod(typeof(AchievementsFeature), nameof(UnlockPrefix)));
                harmony.Patch(lockM, prefix: new HarmonyMethod(typeof(AchievementsFeature), nameof(UnlockPrefix)));
                foreach (var token in tokens) harmony.Patch(token, prefix: new HarmonyMethod(typeof(AchievementsFeature), nameof(TokenPrefix)));
            }
            catch { try { harmony.UnpatchSelf(); } catch { } throw; }
        }

        // Harmony prefixes: false skips the game's method. Public types only.
        private static bool UnlockPrefix(WobblyAchievement achievement) => Allow(achievement);
        private static bool TokenPrefix(WobblyAchievementToken token) => Allow(token.achievement);

        private static bool Allow(WobblyAchievement a)
        {
            string name;
            try { name = a.ToString(); }
            catch { name = "achievement " + (int)a; }
            return Allow(name);
        }

        /// <summary>The decision behind the patches: true lets the achievement through. Logs each suppressed one.</summary>
        internal static bool Allow(string name)
        {
            try
            {
                if (TestThrow) throw new InvalidOperationException("self-test fault");
                if (quitting)
                {
                    QuitBlocks++; Suppressed++;
                    Log($"held back {name}: the game is closing");
                    return false;
                }
                if (loadPending)
                {
                    PendingBlocks++; Suppressed++;
                    Log($"held back {name}: a scene is loading, so this world's mark isn't known yet");
                    return false;
                }
                // Before the world's mark is read: nothing done in the empty world counts, marked world or not.
                if (EmptyWorld.Protected())
                {
                    Suppressed++;
                    Log($"held back {name}: no achievements in the empty world");
                    return false;
                }
                // The game grants some achievements while a world loads (pets, missions already completed), possibly before the
                // toolkit's once-a-second load has read the world's mark. On the authority, load now; a client waits for the host.
                if (!NetFeature.IsOnlineClient())
                {
                    WorldFeature.LoadNow();
                    if (offBy != null && WorldFeature.ReadFailed(offBy.File))
                    {
                        if (Warned.Add("unreadable")) Warn("this world's toolkit file can't be read, so achievements are blocked in it this session");
                        Suppressed++;
                        return false;
                    }
                }
                else
                {
                    if (WorldFeature.WaitingForHost())
                    {
                        Suppressed++;
                        Log($"held back {name}: the host's world settings haven't arrived yet (the game grants these again on the next load)");
                        return false;
                    }
                    if (!OwnMarkAllows(MineMarkedCached(), name)) return false;
                }
                if (!Off) { Allowed++; return true; }
                Suppressed++;
                Log($"suppressed {name}: {Reason}");
                return false;
            }
            catch (Exception e)
            {
                ErrorBlocks++;
                if (Warned.Add("allow")) Warn($"the achievement check failed, so {name} was blocked (later failures are only counted, on the debug screen): {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        internal static void SwitchOff(PluginBase mod, string reason)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (!available) { if (Warned.Add("unavailable")) Warn("achievements can't be blocked on this game; " + Id(mod) + " asked to switch them off"); return; }
            if (NetFeature.IsOnlineClient())
            {
                if (!clientWarned) { clientWarned = true; Log(Id(mod) + " asked to switch achievements off on a client; only the host can, and a client follows the host's world"); }
                return;
            }
            var file = offBy.File;
            if (!file.CanEdit)
            {
                Warn(Id(mod) + " asked to switch achievements off " + (EmptyWorld.Protected() ? "in the empty world" : "with no world loaded") + "; nothing was marked");
                return;
            }

            var id = Id(mod);
            var current = offBy.Value ?? "";
            if (HasEntry(current, id)) return;
            if (current.Length == 0) SlotBackup.Make(file.Slot, "achievements", "backed up the world before marking it", "the world backup failed (the world is marked anyway)");
            var entry = id + ": " + Clean(reason);
            offBy.Value = current.Length == 0 ? entry : current + "; " + entry;
            Log("achievements are off in this world for good: " + entry);
        }

        private static string Id(PluginBase mod) => Clean(mod.Info.Metadata.GUID);

        private static bool HasEntry(string value, string id)
        {
            foreach (var part in value.Split(';'))
                if (part.Trim().StartsWith(id + ":", StringComparison.Ordinal)) return true;
            return false;
        }

        private static string Clean(string s)
        {
            s = (s ?? "").Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Replace('\\', '/').Trim();
            return s.Length > 200 ? s.Substring(0, 200) : s;
        }
    }
}
