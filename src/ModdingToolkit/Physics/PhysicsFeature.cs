// The Unity side of claims: the per-step destroyed/left check, world unload, events, the player's hip body.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using Book = ModdingToolkit.ClaimBook<UnityEngine.Rigidbody>;

namespace ModdingToolkit
{
    internal static class PhysicsFeature
    {
        internal static readonly Book Claims = new Book();
        internal static Action<ModClaimEvent> Claimed, Released;
        private static readonly ConcurrentQueue<ModClaim> Disposals = new ConcurrentQueue<ModClaim>();
        private static long stepTicks, steps;

        internal static bool Started;

        internal static double StepMeanMs => steps == 0 ? 0 : stepTicks * 1000.0 / Stopwatch.Frequency / steps;

        /// <summary>For the self-test: a mean over the steps from here on.</summary>
        internal static void ResetStepStats() => stepTicks = steps = 0;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            PushMeter.Plugin = plugin;
            ModWorld.Loaded += _ => PipelinePage.Scan();
            Started = true;
        }

        internal static void LogOnce(string key, string message) => ModdingToolkitPlugin.LogSource?.LogOnce(key, "[physics] " + message, LogLevel.Warning);

        private static T Safe<T>(string member, Func<T> f, T fallback)
        {
            try { return f(); }
            catch (Exception e) { LogOnce("physics-api:" + member, member + " failed: " + e); return fallback; }
        }

        private static ModClaim Closed(PluginBase mod, string reason) => new ModClaim(null, Callbacks.Name(mod), reason ?? "", "nothing");

        private static bool Refused(PluginBase mod, string reason)
        {
            if (NetFeature.OnMain) return false;
            LogOnce("physics-thread", $"ModPhysics.Claim off the main thread ({Callbacks.Name(mod)} '{reason}'): nothing claimed");
            return true;
        }

        internal static ModClaim Claim(PluginBase mod, Rigidbody body, string reason) => Safe("Claim", () =>
        {
            if (Refused(mod, reason)) return Closed(mod, reason);
            if (body == null)
            {
                LogOnce("physics-nobody:" + mod.Info.Metadata.GUID, $"{Callbacks.Name(mod)} claimed no body ('{reason}'): nothing claimed");
                return Closed(mod, reason);
            }
            return Open(mod, body, null, reason);
        }, Closed(mod, reason));

        internal static ModClaim Claim(PluginBase mod, ModPlayer player, string reason) => Safe("Claim(player)", () =>
        {
            if (Refused(mod, reason) || player == null || !player.IsValid) return Closed(mod, reason);
            var body = Hip(player);
            return body == null ? Closed(mod, reason) : Open(mod, body, player, reason);
        }, Closed(mod, reason));

        private static ModClaim Open(PluginBase mod, Rigidbody body, ModPlayer player, string reason)
        {
            var c = Claims.Open(body.GetInstanceID(), body, player, mod, reason ?? "", PoseOf(body), out bool first);
            var claim = new ModClaim(c, Callbacks.Name(mod), c.Reason, body.name);
            if (!first) return claim;
            c.Entry.OpenedAt = Time.time;
            Raise(Claimed, "Claimed", Event(body, c.Entry, c, c.Entry.Last));
            return claim;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Rigidbody Hip(ModPlayer player)
        {
            var pc = ModInterop.As<PlayerController>(player.GameController);
            var ch = pc != null ? pc.GetPlayerCharacter() : null;
            return ch ? ch.GetHipRigidbody() : null;
        }

        internal static bool IsClaimed(Rigidbody body, out PluginBase byMod, out string reason)
        {
            byMod = null;
            reason = null;
            try
            {
                if (!NetFeature.OnMain) { LogOnce("physics-thread-isclaimed", "ModPhysics.IsClaimed off the main thread answers false"); return false; }
                var c = body != null ? Claims.Oldest(body.GetInstanceID()) : null;
                if (c == null) return false;
                byMod = (PluginBase)c.Mod;
                reason = c.Reason;
                return true;
            }
            catch (Exception e) { LogOnce("physics-api:IsClaimed", "IsClaimed failed: " + e); return false; }
        }

        internal static bool IsClaimed(ModPlayer player) => Safe("IsClaimed(player)", () =>
        {
            if (!NetFeature.OnMain) { LogOnce("physics-thread-isclaimed", "ModPhysics.IsClaimed off the main thread answers false"); return false; }
            return player != null && player.IsValid && IsClaimed(Hip(player), out _, out _);
        }, false);

        // Called per step from Read handlers: no closure.
        internal static ModMotion Since(Rigidbody body)
        {
            try
            {
                if (!NetFeature.OnMain) { LogOnce("physics-thread-since", "ModPhysics.Since off the main thread answers nothing"); return default; }
                if (body == null) return default;
                var w = PushMeter.Since(body);
                return new ModMotion { Outside = w.Outside, Teleported = w.Teleported, Dt = w.Dt, At = w.At };
            }
            catch (Exception e) { LogOnce("physics-api:Since", "Since failed: " + e); return default; }
        }

        internal static void Dispose(ModClaim claim)
        {
            try
            {
                if (claim.Inner == null) return;
                if (!NetFeature.OnMain)
                {
                    LogOnce("physics-thread-dispose", "a claim disposed off the main thread closes at the next physics step");
                    Disposals.Enqueue(claim);
                    return;
                }
                Close(claim.Inner);
            }
            catch (Exception e) { LogOnce("physics-api:Dispose", "Dispose failed: " + e); }
        }

        private static void Close(Book.Claim c)
        {
            if (!Claims.Close(c, out var emptied) || emptied == null) return;
            Raise(Released, "Released", Ended(emptied, c));
        }

        private static ModClaimEvent Ended(Book.Entry e, Book.Claim last)
        {
            var body = e.Body != null ? e.Body : null;
            return Event(body, e, last, body != null ? PoseOf(body) : e.Last);
        }

        private static ModClaimEvent Event(Rigidbody body, Book.Entry e, Book.Claim c, Book.Pose p) => new ModClaimEvent
        {
            Body = body, Player = (ModPlayer)e.Player, Mod = (PluginBase)c.Mod, Reason = c.Reason,
            Position = new Vector3(p.px, p.py, p.pz), Rotation = new Quaternion(p.qx, p.qy, p.qz, p.qw),
            Velocity = new Vector3(p.vx, p.vy, p.vz), AngularVelocity = new Vector3(p.ax, p.ay, p.az)
        };

        private static Book.Pose PoseOf(Rigidbody body)
        {
            Vector3 p = body.position, v = body.velocity, a = body.angularVelocity;
            Quaternion q = body.rotation;
            return new Book.Pose { px = p.x, py = p.y, pz = p.z, qx = q.x, qy = q.y, qz = q.z, qw = q.w, vx = v.x, vy = v.y, vz = v.z, ax = a.x, ay = a.y, az = a.z };
        }

        private static void Drain()
        {
            while (Disposals.TryDequeue(out var queued)) Close(queued.Inner);
        }

        private static readonly List<Book.Entry> gone = new List<Book.Entry>();

        /// <summary>Once per physics step, from PhysicsTick.</summary>
        internal static void Step()
        {
            Drain();
            if (Claims.BodyCount == 0) return;
            long start = Stopwatch.GetTimestamp();
            foreach (var e in Claims.Values)
            {
                try
                {
                    var player = (ModPlayer)e.Player;
                    bool isGone = e.Body == null || player != null && (!player.IsValid || Hip(player) != e.Body);
                    if (isGone) gone.Add(e); else e.Last = PoseOf(e.Body);
                }
                catch (Exception ex) { LogOnce("physics-step", "checking a claimed body failed: " + ex); }
            }
            stepTicks += Stopwatch.GetTimestamp() - start;
            steps++;
            if (gone.Count == 0) return;
            var ended = new List<Book.Entry>(gone);   // rare path; handlers may claim or dispose, so copy out first
            gone.Clear();
            if (ended.Count > 1) ended.Sort((a, b) => a.Open[0].Seq.CompareTo(b.Open[0].Seq));   // oldest first, as before
            foreach (var e in ended) Claims.End(e.Key);
            foreach (var e in ended) RaiseEnded(e);
        }

        private static void RaiseEnded(Book.Entry e)
        {
            try { Raise(Released, "Released", Ended(e, e.Open[e.Open.Count - 1])); }
            catch (Exception ex) { LogOnce("physics-step", "releasing a claim failed: " + ex); }
        }

        /// <summary>After the mods' Unloading handlers and every scope's undos: what's left is ended here, oldest first.</summary>
        internal static void EndAllForUnload()
        {
            Drain();
            foreach (var e in Claims.EndAll()) RaiseEnded(e);
        }

        // The book's state is final before any handler runs; a handler may claim or dispose (nested events are raised nested).
        private static void Raise(Action<ModClaimEvent> handlers, string name, ModClaimEvent e)
        {
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList())
            {
                try { ((Action<ModClaimEvent>)d)(e); }
                catch (Exception ex)
                {
                    LogOnce("physics-handler:" + d.Method.DeclaringType?.FullName + "." + d.Method.Name, "[" + WorldEvents.Owner(d) + "] ModPhysics." + name + " handler failed: " + ex);
                }
            }
        }
    }
}
