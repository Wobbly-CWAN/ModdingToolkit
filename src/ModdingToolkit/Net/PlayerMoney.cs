using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;

namespace ModdingToolkit
{
    /// <summary>
    /// The game side of <see cref="ModPlayer.Money"/>, AddMoney and SetMoney. A player's money is in their own save, so this
    /// toolkit changes this PC's players only.
    /// </summary>
    internal static class PlayerMoney
    {
        private static bool available, readWarned, remoteWarned, nullModWarned;

        internal static bool Available => available;

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[money] " + s);
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[money] " + s);

        internal static void Init(ModdingToolkitPlugin plugin) => Probe();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Probe()
        {
            if (AccessTools.Method(typeof(PlayerControllerEmployment), "UpdateMoney", new[] { typeof(int) }) == null)
                throw new MissingMethodException("PlayerControllerEmployment", "UpdateMoney");
            if (AccessTools.Method(typeof(PlayerControllerEmployment), "GetLocalMoney") == null)
                throw new MissingMethodException("PlayerControllerEmployment", "GetLocalMoney");
            available = true;
        }

        internal static int? Read(ModPlayer p)
        {
            try
            {
                if (!available || !NetFeature.OnMain || p == null || !p.IsValid || !ModWorld.IsFreeRoam) return null;
                if (!p.IsLocal && !Net.IsAuthority) return null;
                return GameRead(p.GameController);
            }
            catch (Exception e)
            {
                if (!readWarned) { readWarned = true; Warn("money couldn't be read (later failures aren't logged): " + e); }
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int? GameRead(object controller)
        {
            var pc = (PlayerController)controller;
            var emp = pc.GetPlayerControllerEmployment();
            if (emp == null || !pc.HasRecievedSave()) return null;
            // By the world, not the employment's type: on Game Pass the interop wrapper's type is the base class.
            if (ModWorld.Kind == WorldKind.Space) return emp.GetLocalMoney();
            var misc = pc.GetPlayerPersistentData()?.MiscData;
            return misc != null ? misc.money : emp.GetLocalMoney();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void GameUpdate(object controller, int delta) => ((PlayerController)controller).GetPlayerControllerEmployment().UpdateMoney(delta);

        /// <summary>The change that reaches the asked balance, kept within 0..int.MaxValue (Space has no cap of its own).</summary>
        internal static int Delta(bool set, int amount, int before)
        {
            long target = set ? amount : (long)before + amount;
            target = Math.Max(0L, Math.Min(int.MaxValue, target));
            return (int)(target - before);
        }

        internal static void Change(ModPlayer p, PluginBase mod, bool set, int amount, Action<ModMoneyResult> done)
        {
            ModMoneyResult result;
            try { result = Apply(p, mod, set, amount); }
            catch (Exception e)
            {
                Warn("changing money failed: " + e);
                result = Result(p, ModMoneyStatus.Failed);
            }
            if (done != null) Callbacks.Guard(mod, "money result", () => done(result));
        }

        internal static void ExchangeMoney(ModPlayer p, PluginBase mod, bool set, int amount, Action<ModMoneyResult> done)
        {
            Warn("ExchangeMoney isn't built yet");
            if (done != null) Callbacks.Guard(mod, "money result", () => done(Result(p, ModMoneyStatus.Failed)));
        }

        private static ModMoneyResult Apply(ModPlayer p, PluginBase mod, bool set, int amount)
        {
            if (!available) return Result(p, ModMoneyStatus.Unavailable);
            if (mod == null || (set && amount < 0))
            {
                if (mod == null && !nullModWarned) { nullModWarned = true; Warn("AddMoney or SetMoney was called without a mod"); }
                return Result(p, ModMoneyStatus.Failed);
            }
            if (!NetFeature.OnMain || p == null || !p.IsValid) return Result(p, ModMoneyStatus.Failed);
            if (!Net.InSession || !ModWorld.IsFreeRoam) return Result(p, ModMoneyStatus.NotInWorld);
            if (!p.IsLocal)
            {
                if (!Net.IsAuthority) return Result(p, ModMoneyStatus.NotAuthority);
                if (!remoteWarned) { remoteWarned = true; Log("changing another machine's player's money comes with a later toolkit"); }
                return Result(p, ModMoneyStatus.Unavailable);
            }
            return ApplyHere(p, mod, set, amount, out _);
        }

        /// <summary>
        /// Changes the money of one of this PC's players in a free-roam world. Never throws. An increase switches achievements
        /// off first; <paramref name="markFailed"/> says a client's own world couldn't be marked, so nothing changed.
        /// </summary>
        internal static ModMoneyResult ApplyHere(ModPlayer p, PluginBase mod, bool set, int amount, out bool markFailed)
        {
            markFailed = false;
            try
            {
                var read = GameRead(p.GameController);
                if (read == null) return Result(p, ModMoneyStatus.NoSave);
                int before = read.Value;
                int delta = Delta(set, amount, before);
                if (delta == 0) return new ModMoneyResult(p, ModMoneyStatus.Unchanged, before, before);
                if (delta > 0)
                {
                    // Before UpdateMoney, so the block is on when the game checks the bank achievements.
                    var reason = "money added (" + Callbacks.Name(mod) + ")";
                    if (!Net.IsOnlineClient) Achievements.SwitchOffInThisWorld(mod, reason);
                    else if (Achievements.Available && !Achievements.SwitchOffInMyWorld(mod, reason))
                    {
                        markFailed = true;
                        return Result(p, ModMoneyStatus.Failed);
                    }
                }
                GameUpdate(p.GameController, delta);
                var after = GameRead(p.GameController);
                LogChange(p, mod, set, delta, before, after);
                return new ModMoneyResult(p, after == before ? ModMoneyStatus.Unchanged : ModMoneyStatus.Done, before, after);
            }
            catch (Exception e)
            {
                Warn("changing money failed: " + e);
                return Result(p, ModMoneyStatus.Failed);
            }
        }

        private static void LogChange(ModPlayer p, PluginBase mod, bool set, int delta, int before, int? after)
        {
            var inv = CultureInfo.InvariantCulture;
            var moved = after.HasValue ? (long)after.Value - before : delta;
            Log(string.Format(inv, "{0} {1} money, {2} ({3}): {4:N0} -> {5:N0} ({6:+#,0;-#,0;0}){7}",
                mod.Info.Metadata.GUID, set ? "set" : delta > 0 ? "added" : "took", p.Name, p.Id, before, after, moved,
                ModWorld.Kind == WorldKind.Space ? ", Space" : ""));
        }

        private static ModMoneyResult Result(ModPlayer p, ModMoneyStatus status) => new ModMoneyResult(p, status, null, null);
    }
}
