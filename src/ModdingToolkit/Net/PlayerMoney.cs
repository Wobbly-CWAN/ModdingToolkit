using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;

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

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            Probe();
            MoneyNet.Init(plugin);
            NetFeature.SessionChanged += UploadDue.Clear;
            try { ProbeSpace(); }
            catch (Exception e) { Log("Space money is read as shown on this game version: " + e.GetType().Name + ": " + e.Message); }
        }

        // The type is named here only: 0.9.6.5 has no Space.dll, and a reference in Probe or GameRead would fail the whole method.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Type SpaceEmploymentType() => typeof(SpacePlayerControllerEmployment);

        // In Space the balance is read through GetLocalMoney, which a mod may change (Cheats Menu's Infinite money floors it).
        // A postfix that runs first keeps the game's own value.
        private static void ProbeSpace()
        {
            var get = AccessTools.DeclaredMethod(SpaceEmploymentType(), "GetLocalMoney", Type.EmptyTypes);
            if (get == null) { Log("Space money is read as shown on this game version"); return; }
            var postfix = new HarmonyMethod(AccessTools.Method(typeof(PlayerMoney), nameof(SpaceMoneyPostfix))) { priority = Priority.First };
            new Harmony(ModdingToolkitPlugin.PluginGuid + ".money").Patch(get, postfix: postfix);
        }

        // Set only around GameRead's own call. Main thread.
        private static bool capturing, got;
        private static int captured;

        private static void SpaceMoneyPostfix(int __result)
        {
            if (!capturing) return;
            captured = __result;
            got = true;
        }

        // A client's own changes reach the host's copy when it sends its save: once, a second after the last change.
        private const float UploadDelay = 1f;
        private static readonly Dictionary<int, KeyValuePair<float, ModPlayer>> UploadDue = new Dictionary<int, KeyValuePair<float, ModPlayer>>();   // by LocalPlayerId
        private static bool uploadWarned;
        internal static int UploadsSent;

        internal static void Tick()
        {
            if (UploadDue.Count == 0) return;
            float now = Time.unscaledTime;
            foreach (var kv in new List<KeyValuePair<int, KeyValuePair<float, ModPlayer>>>(UploadDue))
            {
                if (now < kv.Value.Key) continue;
                UploadDue.Remove(kv.Key);
                var p = kv.Value.Value;
                if (!p.IsValid) continue;
                try
                {
                    GameReupload(p.GameController);
                    UploadsSent++;
                    Log("sent " + p.Name + "'s save to the host");
                }
                catch (Exception e)
                {
                    if (!uploadWarned) { uploadWarned = true; Warn("a save couldn't be sent to the host (later failures aren't logged): " + e); }
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void GameReupload(object controller) => ((PlayerController)controller).ClientSendPersistentData();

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
            if (ModWorld.Kind == WorldKind.Space)
            {
                int shown;
                capturing = true;
                got = false;
                try { shown = emp.GetLocalMoney(); }
                finally { capturing = false; }
                return got ? captured : shown;
            }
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
            try
            {
                // Whoever typed the command that's running, else the mod.
                var actor = ConsoleFeature.CurrentCall?.Player?.Name ?? Callbacks.Name(mod);
                Exchange(p, mod, set, amount, actor, done);
            }
            catch (Exception e)
            {
                Warn("changing money failed: " + e);
                Answer(mod, done, Outcome(p, ModMoneyStatus.Failed, ModMoneyOutcome.Failed, Broke));
            }
        }

        private const string Broke = "That didn't work (see the log).";

        // ---- all or nothing ----

        internal static void TakeMoney(ModPlayer p, PluginBase mod, int amount, Action<ModMoneyResult> done)
        {
            // (object): Unity's == off the main thread can crash Game Pass.
            if ((object)mod == null) throw new ArgumentNullException(nameof(mod));
            if (done == null) throw new ArgumentNullException(nameof(done));
            if (amount < 1) throw new ArgumentOutOfRangeException(nameof(amount), amount, "must be at least 1");
            if (!NetFeature.OnMain)
            {
                var off = Outcome(p, ModMoneyStatus.Failed, ModMoneyOutcome.Failed, Broke);
                Callbacks.Guard(mod, "money result", () => done(off));
                return;
            }
            try
            {
                var actor = ConsoleFeature.CurrentCall?.Player?.Name ?? Callbacks.Name(mod);
                Take(p, mod, amount, actor, done);
            }
            catch (Exception e)
            {
                Warn("taking money failed: " + e);
                Answer(mod, done, Outcome(p, ModMoneyStatus.Failed, ModMoneyOutcome.Failed, Broke));
            }
        }

        private static void Take(ModPlayer p, PluginBase mod, int amount, string actor, Action<ModMoneyResult> done)
        {
            ModMoneyStatus? bad = null;
            if (!available) bad = ModMoneyStatus.Unavailable;
            else if (p == null || !p.IsValid) bad = ModMoneyStatus.Failed;
            else if (!Net.InSession || !ModWorld.IsFreeRoam) bad = ModMoneyStatus.NotInWorld;
            if (bad != null)
            {
                Answer(mod, done, Outcome(p, bad.Value, ModMoneyOutcome.Failed, bad == ModMoneyStatus.NotInWorld ? "Not in a world." : Broke));
                return;
            }

            if (p.IsLocal)
            {
                var r = TakeHere(p, mod, amount, null);
                if (r.Status == ModMoneyStatus.Done) Told(p, actor, r);
                bool ok = r.Status == ModMoneyStatus.Done;
                string why = ok ? null
                    : r.Status == ModMoneyStatus.NotEnough ? NotEnough(p.Name)
                    : r.Status == ModMoneyStatus.Unchanged ? Held(p.Name)
                    : r.Status == ModMoneyStatus.NoSave ? p.Name + "'s save hasn't loaded yet." : Broke;
                Answer(mod, done, new ModMoneyResult(p, r.Status, r.Before, r.After, ok ? ModMoneyOutcome.Applied : ModMoneyOutcome.Failed, false, why));
                return;
            }

            if (!Net.IsAuthority)
            {
                Answer(mod, done, Outcome(p, ModMoneyStatus.NotAuthority, ModMoneyOutcome.Failed, "Only the host can change money for another PC's player."));
                return;
            }

            // Never the host's copy: that's an estimate, and an older toolkit would take a part.
            if (!CanTake(p))
                Answer(mod, done, Outcome(p, ModMoneyStatus.Unavailable, ModMoneyOutcome.NoToolkit,
                    p.Name + " needs ModdingToolkit 0.8.0 or later to pay, so nothing was taken."));
            else MoneyNet.SendTake(p, mod, amount, actor, done);
        }

        /// <summary>Whether a take can reach the PC that keeps this player's money: <see cref="ModPlayer.CanTakeMoney"/>, and TakeMoney itself.</summary>
        internal static bool CanTake(ModPlayer p)
        {
            // Main thread first: the rest touches Unity objects.
            if (!NetFeature.OnMain || !available || p == null || !p.IsValid) return false;
            if (p.IsLocal) return true;
            return Net.IsAuthority && !MoneyNet.ForceNoTake && p.Peer?.HasChannel(MoneyNet.TakeChannelName) == true;
        }

        /// <summary>All of <paramref name="amount"/> from one of this PC's players, or nothing. Never throws.</summary>
        internal static ModMoneyResult TakeHere(ModPlayer p, PluginBase mod, int amount, string modLabel)
        {
            try
            {
                var read = GameRead(p.GameController);
                if (read == null) return Result(p, ModMoneyStatus.NoSave);
                int before = read.Value;
                if (!MoneyRules.Enough(before, amount)) return new ModMoneyResult(p, ModMoneyStatus.NotEnough, before, before);
                var r = ApplyHere(p, mod, false, -amount, out _, modLabel);
                bool applied = r.Status == ModMoneyStatus.Done || r.Status == ModMoneyStatus.Unchanged;
                if (applied && MoneyRules.TookAll(before, r.After, amount)) return r;

                // Not all of it, or not known: never Done. Whatever did move is put back, once. Not through ApplyHere: it's their own money.
                int? first = r.After, after = first;
                try
                {
                    if (!after.HasValue) after = GameRead(p.GameController);
                    var back = MoneyRules.PutBack(before, after);
                    if (back.HasValue)
                    {
                        GameUpdate(p.GameController, back.Value);
                        after = GameRead(p.GameController);
                    }
                }
                catch (Exception e) { Warn("putting money back failed: " + e); }
                bool asBefore = MoneyRules.AsBefore(before, after);
                Warn("taking " + amount.ToString(CultureInfo.InvariantCulture) + " from " + p.Name + " didn't take that amount (another mod may hold the balance): "
                    + "the balance was " + before.ToString(CultureInfo.InvariantCulture) + ", then " + (first?.ToString(CultureInfo.InvariantCulture) ?? "?")
                    + ", and is now " + (after?.ToString(CultureInfo.InvariantCulture) ?? "?") + (asBefore ? "" : "; not all of it could be put back"));
                return new ModMoneyResult(p, asBefore && r.Status != ModMoneyStatus.Failed ? ModMoneyStatus.Unchanged : ModMoneyStatus.Failed, before, after);
            }
            catch (Exception e)
            {
                Warn("taking money failed: " + e);
                return Result(p, ModMoneyStatus.Failed);
            }
        }

        internal static string NotEnough(string name) => name + " doesn't have enough money.";

        internal static string Held(string name) => name + "'s balance didn't change (another mod may hold it).";

        /// <summary>The line the player sees about money that was taken.</summary>
        internal static void Told(ModPlayer p, string actor, ModMoneyResult r)
        {
            if (r.Before == null || r.After == null || r.After.Value >= r.Before.Value) return;
            var text = actor + " took " + ((long)r.Before.Value - r.After.Value).ToString("N0", CultureInfo.InvariantCulture) + " from you";
            if (ModWorld.Kind == WorldKind.Space) text += " (Space money)";
            ModNotify.Show(MoneyNet.Toolkit, p, ModNotifyPlace.Feed, text);
        }

        private static void Exchange(ModPlayer p, PluginBase mod, bool set, int amount, string actor, Action<ModMoneyResult> done)
        {
            ModMoneyStatus? bad = null;
            if (!available) bad = ModMoneyStatus.Unavailable;
            else if (mod == null || (set && amount < 0) || !NetFeature.OnMain || p == null || !p.IsValid) bad = ModMoneyStatus.Failed;
            else if (!Net.InSession || !ModWorld.IsFreeRoam) bad = ModMoneyStatus.NotInWorld;
            if (bad != null)
            {
                Answer(mod, done, Outcome(p, bad.Value, ModMoneyOutcome.Failed, bad == ModMoneyStatus.NotInWorld ? "Not in a world." : Broke));
                return;
            }

            if (p.IsLocal)
            {
                var r = ApplyHere(p, mod, set, amount, out var markFailed);
                bool ok = r.Status == ModMoneyStatus.Done || r.Status == ModMoneyStatus.Unchanged;
                string why = ok ? null
                    : markFailed ? "Your own world couldn't be marked (see the log), so no money was added."
                    : r.Status == ModMoneyStatus.NoSave ? p.Name + "'s save hasn't loaded yet." : Broke;
                Answer(mod, done, new ModMoneyResult(p, r.Status, r.Before, r.After, ok ? ModMoneyOutcome.Applied : ModMoneyOutcome.Failed, false, why));
                return;
            }

            if (!Net.IsAuthority)
            {
                Answer(mod, done, Outcome(p, ModMoneyStatus.NotAuthority, ModMoneyOutcome.Failed, "Only the host can change money for another PC's player."));
                return;
            }

            var peer = p.Peer;
            if (MoneyNet.ForceGamePath || peer == null) GamePath(p, mod, set, amount, done, p.Name + " can't accept gifts without ModdingToolkit.");
            else if (!peer.HasChannel(MoneyNet.ChannelName)) GamePath(p, mod, set, amount, done, p.Name + "'s ModdingToolkit is too old to accept gifts (it needs 0.4.10).");
            else MoneyNet.SendApply(p, mod, set, amount, actor, done);
        }

        // A player who can't be asked: a take goes through the game (the host sends her PC the change), a raise doesn't happen.
        private static void GamePath(ModPlayer p, PluginBase mod, bool set, int amount, Action<ModMoneyResult> done, string cantAsk)
        {
            var read = GameRead(p.GameController);
            if (read == null) { Answer(mod, done, Outcome(p, ModMoneyStatus.NoSave, ModMoneyOutcome.Failed, p.Name + "'s save hasn't loaded yet.")); return; }
            int before = read.Value;
            int delta = Delta(set, amount, before);
            if (delta > 0)
            {
                Answer(mod, done, new ModMoneyResult(p, ModMoneyStatus.Unchanged, before, before, ModMoneyOutcome.NoToolkit, true, cantAsk));
                return;
            }
            int? after = before;
            if (delta < 0)
            {
                GameUpdate(p.GameController, delta);
                after = GameRead(p.GameController);
                LogChange(p, mod, set, delta, before, after);
            }
            var status = after == before ? ModMoneyStatus.Unchanged : ModMoneyStatus.Done;
            Answer(mod, done, new ModMoneyResult(p, status, before, after, ModMoneyOutcome.Applied, true, null));
        }

        private static ModMoneyResult Outcome(ModPlayer p, ModMoneyStatus status, ModMoneyOutcome outcome, string reason) =>
            new ModMoneyResult(p, status, null, null, outcome, false, reason);

        // An answer known at once: done before ExchangeMoney returns, and Ran gets the outcome.
        private static void Answer(PluginBase mod, Action<ModMoneyResult> done, ModMoneyResult result)
        {
            var release = ConsoleFeature.HoldCurrent(0f);
            if (done != null) Callbacks.Guard(mod, "money result", () => done(result));
            release?.Invoke(KindOf(result), result.Reason);
        }

        /// <summary>What a command that waited on this result reports.</summary>
        internal static ModCommandResult KindOf(ModMoneyResult r)
        {
            if (r.Status == ModMoneyStatus.NotEnough) return ModCommandResult.Refused;
            if (r.Outcome == ModMoneyOutcome.Applied || r.Outcome == ModMoneyOutcome.Accepted) return ModCommandResult.Ran;
            // No answer at all: the money may still change, so it isn't a refusal she gave.
            if (r.Outcome == ModMoneyOutcome.Failed || (r.Outcome == ModMoneyOutcome.TimedOut && r.Status == ModMoneyStatus.Failed)) return ModCommandResult.Failed;
            return ModCommandResult.Refused;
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
        internal static ModMoneyResult ApplyHere(ModPlayer p, PluginBase mod, bool set, int amount, out bool markFailed, string modLabel = null)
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
                    var reason = "money added (" + (modLabel ?? Callbacks.Name(mod)) + ")";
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
                if (after != before && Net.IsOnlineClient) UploadDue[p.LocalPlayerId] = new KeyValuePair<float, ModPlayer>(Time.unscaledTime + UploadDelay, p);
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
