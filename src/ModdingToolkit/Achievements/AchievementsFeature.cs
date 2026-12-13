using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using HarmonyLib;

namespace ModdingToolkit
{
    /// <summary>
    /// Achievements switch-off. Every achievement goes through AchievementManager.UnlockAchievement, which queues a token that
    /// SteamAchievementManager.UpdateAchievementToken hands to Steam. Both are patched on every machine (each machine grants its
    /// own local players' achievements), with a prefix that says no while the loaded world is marked.
    /// The mark is the string setting Achievements.OffBy in the toolkit's own per-world file: "guid: reason; guid: reason".
    /// </summary>
    internal static class AchievementsFeature
    {
        private static WorldSetting<string> offBy;
        private static bool available;
        private static bool clientWarned;
        private static readonly HashSet<string> Warned = new HashSet<string>();

        internal static bool Available => available;
        internal static bool Off => offBy != null && !string.IsNullOrEmpty(offBy.Value);
        internal static string Reason => Off ? offBy.Value : "";

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[achievements] " + s);
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[achievements] " + s);

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!NetFeature.Ready) throw new InvalidOperationException("the network feature is off, so the per-world file can't load");
            var file = WorldConfig.For(plugin);
            offBy = file.Bind("Achievements", "OffBy", "", "Mods that switched achievements off in this world, and why. Once set, this world never earns achievements again. Backed up with the world.");
            offBy.ReadOnly = true;   // config shows it, never writes it: clearing it would give a cheated world its achievements back
            offBy.Changed += v => Achievements.RaiseChanged();
            file.WorldChanged += () => { clientWarned = false; Achievements.RaiseChanged(); };
            DebugScreen.AddSection(plugin, "Achievements", () => new[] { "achievements: " + (!available ? "CAN'T be blocked (game code not found)" : Off ? "off in this world (" + Reason + ")" : "on") });

            try { Patch(); }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogError("[achievements] Achievements CAN'T be blocked: " + e.GetType().Name + ": " + e.Message);
                return;
            }
            available = true;
            Log("on: achievements can be switched off per world");
        }

        private static void Patch()
        {
            var unlock = AccessTools.Method(typeof(AchievementManager), "UnlockAchievement", new[] { typeof(WobblyAchievement), typeof(PlayerController) })
                         ?? throw new MissingMethodException("AchievementManager", "UnlockAchievement");
            var lockM = AccessTools.Method(typeof(AchievementManager), "LockAchievement", new[] { typeof(WobblyAchievement), typeof(PlayerController) })
                        ?? throw new MissingMethodException("AchievementManager", "LockAchievement");
            var token = AccessTools.DeclaredMethod(typeof(SteamAchievementManager), "UpdateAchievementToken", new[] { typeof(WobblyAchievementToken) })
                        ?? throw new MissingMethodException("SteamAchievementManager", "UpdateAchievementToken");
            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".achievements");
            try
            {
                harmony.Patch(unlock, prefix: new HarmonyMethod(typeof(AchievementsFeature), nameof(UnlockPrefix)));
                harmony.Patch(lockM, prefix: new HarmonyMethod(typeof(AchievementsFeature), nameof(UnlockPrefix)));
                harmony.Patch(token, prefix: new HarmonyMethod(typeof(AchievementsFeature), nameof(TokenPrefix)));
            }
            catch { try { harmony.UnpatchSelf(); } catch { } throw; }
        }

        // Harmony prefixes: false skips the game's method. Public types only.
        private static bool UnlockPrefix(WobblyAchievement achievement) => Allow(achievement.ToString());
        private static bool TokenPrefix(WobblyAchievementToken token) => Allow(token.achievement.ToString());

        /// <summary>The decision behind the patches: true lets the achievement through. Logs each suppressed one.</summary>
        internal static bool Allow(string name)
        {
            try
            {
                // The game grants some achievements while a world loads (pets, missions already completed), possibly before the
                // toolkit's once-a-second load has read the world's mark. On the authority, load now; a client waits for the host.
                if (!NetFeature.IsOnlineClient()) WorldFeature.LoadNow();
                else if (WorldFeature.WaitingForHost())
                {
                    Log($"held back {name}: the host's world settings haven't arrived yet (the game grants these again on the next load)");
                    return false;
                }
                if (!Off) return true;
                Log($"suppressed {name}: {Reason}");
                return false;
            }
            catch (Exception e)
            {
                if (Warned.Add("allow")) Warn("the achievement check failed, letting the achievement through: " + e.Message);
                return true;
            }
        }

        internal static void SwitchOff(BaseUnityPlugin mod, string reason)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (!available) { if (Warned.Add("unavailable")) Warn("achievements can't be blocked on this game; " + Id(mod) + " asked to switch them off"); return; }
            if (NetFeature.IsOnlineClient())
            {
                if (!clientWarned) { clientWarned = true; Log(Id(mod) + " asked to switch achievements off on a client; only the host can, and a client follows the host's world"); }
                return;
            }
            var file = offBy.File;
            if (!file.CanEdit) { Warn(Id(mod) + " asked to switch achievements off with no world loaded; nothing was marked"); return; }

            var id = Id(mod);
            var current = offBy.Value ?? "";
            if (HasEntry(current, id)) return;
            if (current.Length == 0) Backup(file.Slot);
            var entry = id + ": " + Clean(reason);
            offBy.Value = current.Length == 0 ? entry : current + "; " + entry;
            Log("achievements are off in this world for good: " + entry);
        }

        private static string Id(BaseUnityPlugin mod) => Clean(mod.Info.Metadata.GUID);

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

        /// <summary>
        /// Copies GameSaves/SaveSlot_N to CWAN-backups/SaveSlot_N-yyyyMMdd-HHmmss, in the folder that holds the save root (the game's own
        /// backups copy the save root, so the copy sits beside it, not inside). A slot is a few small files; copied on the main thread.
        /// Failure is logged and the world is marked anyway.
        /// </summary>
        private static void Backup(int slot)
        {
            try
            {
                var root = GameWorld.SaveRoot();
                if (root == null || slot < 1) throw new IOException("save root or slot unknown");
                var src = root + "GameSaves/SaveSlot_" + slot;
                if (!Directory.Exists(src)) throw new DirectoryNotFoundException(src);
                var parent = Path.GetDirectoryName(root.TrimEnd('/', '\\')) ?? throw new IOException("no folder beside the save root");
                var stem = Path.Combine(parent, "CWAN-backups", "SaveSlot_" + slot + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                var dest = stem;
                for (int i = 2; Directory.Exists(dest) || Directory.Exists(dest + ".partial"); i++) dest = stem + "-" + i;
                // Copy under a temporary name, so a copy that fails half way never looks like a complete backup.
                var tmp = dest + ".partial";
                try { CopyDir(src, tmp); }
                catch { try { Directory.Delete(tmp, true); } catch { } throw; }
                Directory.Move(tmp, dest);
                Log("backed up the world before marking it: " + dest);
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[achievements] the world backup failed (the world is marked anyway): " + e.GetType().Name + ": " + e.Message); }
        }

        private static void CopyDir(string src, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dest, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dest, Path.GetFileName(d)));
        }
    }
}
