using System;
using System.Collections.Generic;
using System.Text;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>The toolkit's per-frame work for console commands and cheats.</summary>
    internal static class CommandsTick
    {
        private static bool cheatsWarned, permissionsWarned, holdsWarned, commandsWarned, moneyWarned, uploadWarned, exitWarned, bindsWarned, movesWarned, vehiclesWarned;

        internal static void Run()
        {
            try { CheatsSwitch.Tick(); }
            catch (Exception e) { if (!cheatsWarned) { cheatsWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[cheats] update failed (later failures aren't logged): " + e); } }
            try { PermissionsFeature.Tick(); }
            catch (Exception e) { if (!permissionsWarned) { permissionsWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[permissions] update failed (later failures aren't logged): " + e); } }
            try { ConsoleFeature.HoldsTick(); }
            catch (Exception e) { if (!holdsWarned) { holdsWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[console] update failed (later failures aren't logged): " + e); } }
            try { CommandNet.Tick(); }
            catch (Exception e) { if (!commandsWarned) { commandsWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[cmd] update failed (later failures aren't logged): " + e); } }
            try { MoneyNet.Tick(); }
            catch (Exception e) { if (!moneyWarned) { moneyWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[money] update failed (later failures aren't logged): " + e); } }
            try { PlayerMoney.Tick(); }
            catch (Exception e) { if (!uploadWarned) { uploadWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[money] sending saves failed (later failures aren't logged): " + e); } }
            try { SessionExit.Tick(); }
            catch (Exception e) { if (!exitWarned) { exitWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[session] update failed (later failures aren't logged): " + e); } }
            try { PlayerMoves.Tick(); }
            catch (Exception e) { if (!movesWarned) { movesWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[players] update failed (later failures aren't logged): " + e); } }
            try { VehicleMoves.Tick(); }
            catch (Exception e) { if (!vehiclesWarned) { vehiclesWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[players] vehicle update failed (later failures aren't logged): " + e); } }
            try { BindsFeature.Tick(); }
            catch (Exception e) { if (!bindsWarned) { bindsWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[binds] update failed (later failures aren't logged): " + e); } }
        }
    }

    internal sealed class Capability { internal string Name; internal bool NeedsCheats; internal ModAudience Audience; internal string Label; }

    /// <summary>
    /// The capability registry and the answers behind <see cref="ModPermissions"/>. The host (or offline play) evaluates
    /// its policies; an online client waits for the host.
    /// </summary>
    internal static class PermissionsFeature
    {
        // Why a client can't know or use anything yet, as far as its host goes.
        internal const string WaitingForHost = "Waiting for the host.";
        internal const string HostWithoutToolkit = "This host doesn't have ModdingToolkit, so cheats are off.";
        internal const string HostTooOld = "The host's ModdingToolkit is too old for console cheats (it needs 0.4.9).";
        internal const string WaitingForSettings = "Waiting for the host's world settings.";

        internal static bool IsHostReason(string r) => r == WaitingForHost || r == HostWithoutToolkit || r == HostTooOld || r == WaitingForSettings;

        private const int MaxName = 64, MaxReason = 200, MaxDepth = 2;
        private const float Interval = 2f;

        private sealed class Policy { internal PluginBase Owner; internal Func<ModPermissionAsk, ModVerdict> Run; internal bool Warned; }

        private static readonly Dictionary<string, Capability> Capabilities = new Dictionary<string, Capability>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Capability> Ordered = new List<Capability>();
        private static readonly List<Policy> Policies = new List<Policy>();
        private static readonly HashSet<string> UnknownWarned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly ModPlayer[] NoTargets = new ModPlayer[0];

        private static bool ready, dirty, checkWarned, nestWarned;
        private static float nextCheck;
        private static int depth;
        private static string lastKey = "";
        private static ModdingToolkitPlugin toolkit;

        internal static bool Available => ready;
        /// <summary>The declared capabilities, in the order they were declared.</summary>
        internal static IReadOnlyList<Capability> Declared => Ordered;

        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[permissions] " + s);

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!NetFeature.Ready) throw new InvalidOperationException("the network feature is off, so the host can't be known");
            Declare("moddingtoolkit.money", true, ModAudience.Everyone, "changing your money");
            Declare("moddingtoolkit.money.take", true, ModAudience.Everyone, "taking money");
            Declare("moddingtoolkit.cheats", false, ModAudience.HostOnly, "switching cheats");
            toolkit = plugin;
            GrantsNet.Init(plugin);
            CommandNet.Init(plugin);
            WorldConfig.For(plugin).WorldChanged += MarkDirty;
            NetFeature.PeerReady += _ => MarkDirty();
            NetFeature.SessionChanged += MarkDirty;
            ready = true;
        }

        internal static void Declare(string name, bool needsCheats, ModAudience audience, string label)
        {
            if (!ValidName(name))
                throw new ArgumentException("a capability name is 1 to 64 characters without spaces", nameof(name));
            if (Capabilities.ContainsKey(name)) return;
            var c = new Capability { Name = name, NeedsCheats = needsCheats, Audience = audience, Label = label };
            Capabilities[name] = c;
            Ordered.Add(c);
            MarkDirty();
        }

        private static readonly HashSet<string> Redeclared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal static bool DeclarePublic(PluginBase mod, string name, bool needsCheats, ModAudience audience, string label)
        {
            if (mod == null || !ValidName(name) || (NetFeature.Ready && !NetFeature.OnMain)) return false;
            if (Capabilities.TryGetValue(name, out var have))
            {
                if ((have.NeedsCheats != needsCheats || have.Audience != audience || have.Label != (label ?? name)) && Redeclared.Add(name))
                    Warn($"[{Callbacks.Name(mod)}] declared {name} again with other settings; the first declaration's stay");
                return true;
            }
            Declare(name, needsCheats, audience, label ?? name);
            return true;
        }

        internal static bool ValidName(string name) => !string.IsNullOrEmpty(name) && name.Length <= MaxName && name.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) < 0;

        internal static void Refresh()
        {
            if (NetFeature.Ready && Net.IsOnlineClient) return;
            MarkDirty();
        }

        internal static void MarkDirty() => dirty = true;

        internal static void AddPolicy(PluginBase mod, Func<ModPermissionAsk, ModVerdict> policy)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            Policies.Add(new Policy { Owner = mod, Run = policy });
            MarkDirty();
        }

        internal static ModPermission Can(ModPlayer player, string capability)
        {
            try
            {
                if (!ready) return No("Permissions are off on this game version (see the log).");
                if (player == null) return No("No player.");
                if (string.IsNullOrEmpty(capability)) return No("No capability.");
                if (!NetFeature.OnMain) return Unknown("Ask from the main thread.");
                if (!Net.InSession) return No("Not in a world.");
                if (Net.IsAuthority) return Evaluate(player, capability, NoTargets);
                if (!player.IsLocal) return Unknown("Only the host knows about other machines' players.");
                return HostsAnswer(player, capability);
            }
            catch (Exception e)
            {
                if (!checkWarned) { checkWarned = true; Warn("a permission couldn't be checked (later failures aren't logged): " + e); }
                return Unknown("That couldn't be checked (see the log).");
            }
        }

        /// <summary>
        /// May this player do it to these players? On the authority every policy is asked with the targets, and each target on
        /// this machine that isn't the asker needs the capability too. A client can aim at its own PC's players only.
        /// </summary>
        internal static ModPermission CanAimed(ModPlayer player, string capability, IReadOnlyList<ModPlayer> targets)
        {
            try
            {
                var basic = Can(player, capability);   // the guards, and the answer for no targets on a client
                if (!ready || player == null || !Net.InSession || !NetFeature.OnMain) return basic;
                if (Net.IsAuthority)
                {
                    var a = Evaluate(player, capability, targets);
                    if (a.State != ModPermissionState.Yes) return a;
                    foreach (var t in targets)
                    {
                        if (t == null || !t.IsLocal || t.Equals(player)) continue;
                        a = Evaluate(t, capability, NoTargets);
                        if (a.State != ModPermissionState.Yes) return a;
                    }
                    return Yes();
                }
                foreach (var t in targets)
                    if (t == null || !t.IsLocal) return No("Only the host can aim at other PCs' players.");
                if (basic.State != ModPermissionState.Yes) return basic;
                foreach (var t in targets)
                {
                    var a = Can(t, capability);
                    if (a.State != ModPermissionState.Yes) return a;
                }
                return Yes();
            }
            catch (Exception e)
            {
                if (!checkWarned) { checkWarned = true; Warn("a permission couldn't be checked (later failures aren't logged): " + e); }
                return Unknown("That couldn't be checked (see the log).");
            }
        }

        // An online client: what the host said about one of this PC's players.
        private static ModPermission HostsAnswer(ModPlayer player, string capability)
        {
            var host = Net.HostToolkit;
            if (host == PeerState.Unknown) return Unknown(WaitingForHost);
            if (host == PeerState.Absent) return No(HostWithoutToolkit);
            var channel = GrantsNet.HostHasChannel;
            if (channel == PeerState.Absent) return No(HostTooOld);
            if (channel == PeerState.Unknown) return Unknown(WaitingForHost);
            if (!Capabilities.TryGetValue(capability, out var c)) return No("No such capability: " + capability + ".");
            // A mode first: the host sends "cheats off" during every mode, so this PC can't tell the two apart.
            var mode = ModeReason(c);
            if (mode != null) return No(mode);
            if (!WorldConfig.For(toolkit).IsLoaded) return Unknown(WaitingForSettings);
            // Before the list: one from before cheats off can't say yes.
            if (c.NeedsCheats && !CheatsOn) return No(CheatsOffReason);
            var row = GrantsNet.Inbox.Row(player.NetworkId);
            if (row == null) return Unknown(WaitingForHost);
            return row.TryGetValue(c.Name, out var answer) ? answer : No(HostLacksMod);
        }

        /// <summary>The host's answer. On the authority, main thread.</summary>
        internal static ModPermission Evaluate(ModPlayer p, string cap, IReadOnlyList<ModPlayer> targets)
        {
            if (!Capabilities.TryGetValue(cap, out var c))
            {
                if (UnknownWarned.Add(cap)) Warn("no such capability: " + cap);
                return No("No such capability: " + cap + ".");
            }
            if (c.NeedsCheats && !CheatsOn) return No(CheatsOffReason);
            // No policy gets past a game mode.
            var mode = ModeReason(c);
            if (mode != null) return No(mode);
            if (!c.NeedsCheats && c.Audience == ModAudience.HostOnly && p.CanChangeHostRules) return Yes();
            if (depth >= MaxDepth)
            {
                if (!nestWarned) { nestWarned = true; Warn("a policy asked about itself (" + cap + ")"); }
                return Unknown("A policy asked about itself.");
            }
            bool allowed = false;
            depth++;
            try
            {
                for (int i = 0; i < Policies.Count; i++)
                {
                    var policy = Policies[i];
                    ModVerdict v;
                    try { v = policy.Run(new ModPermissionAsk(p, c.Name, c.NeedsCheats, c.Audience, targets)); }
                    catch (Exception e)
                    {
                        if (!policy.Warned) { policy.Warned = true; Warn($"[{Callbacks.Name(policy.Owner)}] permission policy failed (counts as no opinion; later failures aren't logged): {e}"); }
                        continue;
                    }
                    if (v.Kind == 2) return No(CleanReason(v.Reason));
                    if (v.Kind == 1) allowed = true;
                }
            }
            finally { depth--; }
            if (c.Audience == ModAudience.Everyone || p.CanChangeHostRules || allowed) return Yes();
            return No(HostOnlyReason);
        }

        internal const string HostOnlyReason = "Only the host's player 1 can do that.";
        internal const string HostLacksMod = "The host doesn't have the mod that adds this command.";

        internal const string CheatsOffReason = "Cheats are off in this world. The host turns them on with cheats on.";

        private static bool CheatsOn => CheatsSwitch.On;

        // Why a capability that needs cheats is off during a game mode; null otherwise.
        private static string ModeReason(Capability c)
        {
            var mode = c.NeedsCheats ? GameModeFeature.State : null;
            return mode == null ? null : GameModeTexts.CheatsOff(mode.Name);
        }

        private static string CleanReason(string reason)
        {
            var s = (reason ?? "").Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (s.Length > MaxReason) s = s.Substring(0, MaxReason);
            return s.Length == 0 ? "Not allowed here." : s;
        }

        private static ModPermission Yes() => new ModPermission(ModPermissionState.Yes, "");
        private static ModPermission No(string reason) => new ModPermission(ModPermissionState.No, reason);
        private static ModPermission Unknown(string reason) => new ModPermission(ModPermissionState.Unknown, reason);

        /// <summary>Every frame: raises <see cref="ModPermissions.Changed"/> when an answer for this PC's players differs.</summary>
        internal static void Tick()
        {
            if (!ready) return;
            if (!dirty && Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + Interval;
            if (Net.IsAuthority && !Net.IsOffline && Net.InSession) GrantsNet.HostPass();
            var sb = new StringBuilder();
            foreach (var player in Net.LocalPlayers)
                foreach (var c in Ordered)
                {
                    var a = Can(player, c.Name);
                    sb.Append(player.NetworkId).Append('|').Append(a.State).Append('|').Append(a.Reason).Append('\n');
                }
            dirty = false;
            var key = sb.ToString();
            if (key == lastKey) return;
            lastKey = key;
            ModPermissions.RaiseChanged();
        }
    }
}
