// TwoPcTest: the toolkit's network checks between two machines, on the testing kit's network mode. One hosts
// ([SelfTest] NetRole = host), the other joins it by IP (NetRole = client). The kit switches the game to its hidden
// direct-IP transport (HawkNetworking.LiteNetworkManager, UDP, reliable but unordered), so no Steam lobby is involved and
// one Steam account can drive both PCs. That covers the toolkit's own half of the two-PC list (order, recovery, big
// messages, receive caps, typed sends, ModNotify to a remote player, world values, player reads, leaving); how Steam's
// and EOS's own transports behave under load needs two accounts and is not tested here. Test only, never released. Notes: docs/knowledge/toolkit-0.4.md, "Two-PC test".
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace TwoPcTest
{
    [BepInPlugin(Guid, "Toolkit TwoPcTest", "0.0.1")]
    [BepInDependency("cwan.moddingtoolkit")]
    [ModNetwork(NetworkSide.Everyone)]
    public partial class TwoPc : SelfTestPlugin
    {
        internal const string Guid = "cwan.twopctest";
        internal const string ToolkitGuid = "cwan.moddingtoolkit";

        private readonly ConfigEntry<string> _only, _ordered, _peerMode;
        private readonly ConfigEntry<string> _htRefusal;
        private readonly ConfigEntry<bool> _slowKick;

        protected override bool AutoPatch => false;
        protected override float SectionLimit => 600f;
        protected override float WorldLimit => 3600f;

#if OLDCLIENT
        private bool OldPeer => true;
#else
        private bool OldPeer => _peerMode.Value == "old";
#endif

        // The role, host address, port and wait are the kit's: [SelfTest] NetRole, NetHostIp, NetPort, NetWaitSeconds.
        public TwoPc()
        {
            _ordered = BindConfig("TwoPc", "Ordered", "", "on or off: sets the toolkit's hidden Network/OrderedDelivery before the session (the runner puts the config back afterwards); empty leaves it.");
            _peerMode = BindConfig("TwoPc", "PeerMode", "", "old: the client uses only the API toolkit 0.4.4 has (raw channel bytes), so it can run on the released 0.4.4; the host runs the old-peer cases. oldhost or vanillahost: the client checks money against a host with toolkit 0.4.8, 0.4.9 or none (tests/NetPartner). oldclient (host side): the client is tests/NetPartner with toolkit 0.4.9. plain (host side): the client is tests/NetPartner without a toolkit, with [Observe] on; the 0.8.0 rows for a player without mods. oldmode (host side): the client is tests/NetPartner with [GameMode] Enabled, an older toolkit and Cheats Menu. oldhud (host side): the client is tests/NetPartner with a toolkit from before ModHud. nomods (host side): the client is tests/NetPartner without a toolkit, with [Markers] on; the race marker rows for a friend without mods.");
            _htRefusal = BindConfig("TwoPc", "HostToolsRefusal", "", "Host only: what HostTools says when a client aims money at the host; empty skips that exact-text check.");
            _slowKick = BindConfig("TwoPc", "SlowKick", false, "Host only, the leaving case: sleep 300 ms every frame from the kick until the client is gone, so the kick delay is checked on a slow host.");
            _only = BindConfig("TwoPc", "Only", "", "Run only the cases whose names contain one of these comma-separated words (empty: all).");
        }

        // ================================================================== the kit's network-mode hooks

        protected override string PartnerJoinCheck => OldPeer
            ? "old peer: the 0.4.4 client joins and its raw hello reaches the host's typed handler"
            : "host: the client joins and its toolkit says hello";

        /// <summary>Before the session: ordered delivery, then the test's channels (the same list on both machines).</summary>
        protected override void BeforeWorld()
        {
            if (_ordered.Value == "on" || _ordered.Value == "off")
            {
                Ordered = _ordered.Value == "on";
                Check($"the toolkit's ordered delivery is set {_ordered.Value} for this run", Ordered == (_ordered.Value == "on"));
            }
            Info($"role {NetRole.Value}, ordered delivery {(Ordered ? "on" : "off")}, drop rate {DropRate?.Value ?? 0f:F2}, toolkit {ToolkitVersion}, game {GameInfo.Version} ({GameInfo.Flavour})");
#if OLDCLIENT
            OldClientSetUp();
#else
            if (OldPeer && !IsNetHost) OldClientSetUp();
            else
            {
                SetUp();
                if (!OldPeer) SetUpCheats();
                if (!OldPeer) SetUpCommands();
            }
#endif
        }

        protected override IEnumerator HostCases()
        {
#if OLDCLIENT
            Check("the old-client build only joins (NetRole = client)", false);
            yield break;
#else
            yield return OldPeer ? HostRunOld() : SquaresOnly ? EmSquares() : EmptyWanted ? HostEmpty() : _peerMode.Value == "oldclient" ? HostOldClient() : _peerMode.Value == "plain" ? HostPlain() : _peerMode.Value == "oldmode" ? HostGameModeOld() : _peerMode.Value == "oldhud" ? HostOldHud() : _peerMode.Value == "nomods" ? HostNoMods() : HostRun();
#endif
        }

        protected override IEnumerator ClientStep(string name, string arg, Action<string> detail)
        {
#if OLDCLIENT
            return OldClientStep(name, arg);
#else
            // The game mode case's trips leave the host's prompt answerer on here. Any other case, the leave step included,
            // starts without it: it would answer that case's prompts.
            if (!name.StartsWith("gm-", StringComparison.Ordinal)) StopClientAnswerers();
            return OldPeer ? OldClientStep(name, arg) : ClientCase(name, arg, detail);
#endif
        }

        protected override IEnumerator ClientLeave()
        {
            StopClientAnswerers();
            if (OldPeer) return ClientLeaveOld();
#if !OLDCLIENT
            if (_expectKick) return ClientKicked();
            if (_expectHostQuit) return ClientHostQuit();
            if (_expectHudQuit) return ClientHudQuit();
#endif
            return base.ClientLeave();
        }

        protected override IEnumerator WorldChecks() { yield break; }

        private bool Want(string name)
        {
            var w = _only.Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            return w.Count == 0 || w.Any(x => name.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // ================================================================== toolkit settings read through its own config

        private static ConfigFile ToolkitConfig => Chainloader.PluginInfos.TryGetValue(ToolkitGuid, out var p) ? p.Instance.Config : null;
        private static string ToolkitVersion => Chainloader.PluginInfos.TryGetValue(ToolkitGuid, out var p) ? p.Metadata.Version.ToString() : "?";

        private static ConfigEntry<bool> _orderedEntry;
        private static ConfigEntry<float> _dropEntry;

        internal static bool Ordered
        {
            get
            {
                if (_orderedEntry == null) ToolkitConfig?.TryGetEntry("Network", "OrderedDelivery", out _orderedEntry);
                return _orderedEntry?.Value ?? false;
            }
            set
            {
                if (_orderedEntry == null) ToolkitConfig?.TryGetEntry("Network", "OrderedDelivery", out _orderedEntry);
                if (_orderedEntry != null) _orderedEntry.Value = value;
            }
        }

        internal static ConfigEntry<float> DropRate
        {
            get
            {
                if (_dropEntry == null) ToolkitConfig?.TryGetEntry("Network", "DebugDropRate", out _dropEntry);
                return _dropEntry;
            }
        }

        internal static int Dropped => (int)(AccessTools.Field(AccessTools.TypeByName("ModdingToolkit.NetFeature"), "DebugDropped")?.GetValue(null) ?? -1);
    }
}
