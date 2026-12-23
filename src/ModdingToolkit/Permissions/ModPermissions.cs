using System;
using System.Collections.Generic;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>Who may do what (the first part of D80's permission service). The host decides; clients get the host's answers for their own players.</summary>
    public static class ModPermissions
    {
        /// <summary>
        /// Adds a policy. It runs on the host only (and offline), on the main thread, for every question about a capability: return
        /// <see cref="ModVerdict.Deny"/> with a reason players see, <see cref="ModVerdict.Allow"/> to let a player do a host-only thing,
        /// or <see cref="ModVerdict.Abstain"/> for no opinion. The first Deny wins. Two things no policy changes: a capability that needs
        /// cheats is No while cheats are off, and the host's player 1 is never denied a host-only capability that doesn't need cheats.
        /// Keep it cheap: it is asked every 2 seconds for every player. An exception counts as Abstain (logged once).
        /// </summary>
        public static void AddPolicy(PluginBase mod, Func<ModPermissionAsk, ModVerdict> policy) => PermissionsFeature.AddPolicy(mod, policy);

        /// <summary>
        /// May this player use the capability now? On the host and offline, for any player, answered at once. On a client, for this
        /// PC's own players, from the host's latest list: Unknown until it arrives. Never throws.
        /// </summary>
        public static ModPermission Can(ModPlayer player, string capability) => PermissionsFeature.Can(player, capability);

        /// <summary>
        /// Declares a capability for Can, Require and the lists the host sends. False for a null mod or a bad name (1 to 64
        /// characters, no spaces). Declaring a name again is harmless (the first declaration's settings stay; a different one is
        /// logged once). Main thread.
        /// </summary>
        public static bool Declare(PluginBase mod, string capability, bool needsCheats, ModAudience audience, string label) =>
            PermissionsFeature.DeclarePublic(mod, capability, needsCheats, audience, label);

        /// <summary>
        /// Asks the host to recompute every player's answers and send the lists on the next frame (it also does every 2 s and on
        /// every switch the toolkit knows of). Call it when something a policy reads changes. Does nothing on a client.
        /// </summary>
        public static void Refresh() => PermissionsFeature.Refresh();

        /// <summary>The answers for this PC's players may have changed (a new list from the host, the cheats switch, a rule). Main thread.</summary>
        public static event Action Changed;
        internal static void RaiseChanged() => Callbacks.Guard(null, "ModPermissions.Changed", () => Changed?.Invoke());
    }

    /// <summary>Who may use a capability when no policy says otherwise. May gain values.</summary>
    public enum ModAudience { Everyone = 0, HostOnly }

    /// <summary>One question to the policies. Sealed: members may be added.</summary>
    public sealed class ModPermissionAsk
    {
        internal ModPermissionAsk(ModPlayer player, string capability, bool needsCheats, ModAudience audience, IReadOnlyList<ModPlayer> targets)
        { Player = player; Capability = capability; NeedsCheats = needsCheats; Audience = audience; Targets = targets; }

        /// <summary>Who wants to do it.</summary>
        public ModPlayer Player { get; }
        /// <summary>For example "moddingtoolkit.money".</summary>
        public string Capability { get; }
        public bool NeedsCheats { get; }
        public ModAudience Audience { get; }
        /// <summary>The players it is aimed at; empty when it is aimed at the asker's own things.</summary>
        public IReadOnlyList<ModPlayer> Targets { get; }
    }

    /// <summary>A policy's answer.</summary>
    public readonly struct ModVerdict
    {
        public static ModVerdict Abstain => default;
        public static ModVerdict Allow => new ModVerdict(1, null);
        /// <summary>No, with a reason players see ("Infinite money is on in this world, so money can't go down."). Null or empty gives "Not allowed here."</summary>
        public static ModVerdict Deny(string reason) => new ModVerdict(2, reason);
        private ModVerdict(byte kind, string reason) { Kind = kind; Reason = reason; }
        internal byte Kind { get; }       // 0 abstain, 1 allow, 2 deny
        internal string Reason { get; }
    }

    /// <summary>May gain values.</summary>
    public enum ModPermissionState { Unknown = 0, Yes, No }

    /// <summary>An answer from <see cref="ModPermissions.Can"/>.</summary>
    public readonly struct ModPermission
    {
        internal ModPermission(ModPermissionState state, string reason) { State = state; Reason = reason ?? ""; }
        public ModPermissionState State { get; }
        /// <summary>Why not (No), or what it waits for (Unknown); empty for Yes.</summary>
        public string Reason { get; }
        public override string ToString() => State == ModPermissionState.Yes ? "Yes" : State + ": " + Reason;
    }
}
