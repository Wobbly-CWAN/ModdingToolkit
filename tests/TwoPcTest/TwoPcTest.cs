// TwoPcTest: the toolkit's network checks between two machines. One hosts (Role = host), the other joins it by IP
// (Role = client). Both switch the game to its hidden direct-IP transport (HawkNetworking.LiteNetworkManager, UDP,
// reliable but unordered), so no Steam lobby is involved and one Steam account can drive both PCs. That covers the
// toolkit's own half of the two-PC list (order, recovery, big messages, receive caps, typed sends, ModNotify to a
// remote player, world values, player reads, leaving); how Steam's and EOS's own transports behave under load needs
// two accounts and is not tested here. Test only, never released. Notes: docs/knowledge/toolkit-0.4.md, "Two-PC test".
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using HawkNetworking;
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

        private readonly ConfigEntry<string> _role, _hostIp, _only, _ordered, _peerMode;
        private readonly ConfigEntry<int> _port, _waitClient;
        private bool _liteOk;
        private string _liteWhy = "";

        protected override bool AutoPatch => false;
        protected override float SectionLimit => 600f;
        protected override float WorldLimit => 3600f;

        private bool OldPeer => _peerMode.Value == "old";
        private bool IsHost => string.Equals(_role.Value, "host", StringComparison.OrdinalIgnoreCase);

        public TwoPc()
        {
            _role = BindConfig("TwoPc", "Role", "host", "host: load the save slot and host it online over direct IP; client: join HostIp:Port.", new AcceptableValueList<string>("host", "client"));
            _hostIp = BindConfig("TwoPc", "HostIp", "127.0.0.1", "The host's address (client only).");
            _port = BindConfig("TwoPc", "Port", 27015, "UDP port the host listens on.", new AcceptableValueRange<int>(1025, 65535));
            _waitClient = BindConfig("TwoPc", "WaitClientSeconds", 900, "How long the host waits for the client (seconds).", new AcceptableValueRange<int>(30, 7200));
            _ordered = BindConfig("TwoPc", "Ordered", "", "on or off: sets the toolkit's hidden Network/OrderedDelivery before the session (the runner puts the config back afterwards); empty leaves it.");
            _peerMode = BindConfig("TwoPc", "PeerMode", "", "old: the client uses only the API toolkit 0.4.4 has (raw channel bytes), so it can run on the released 0.4.4; the host runs the old-peer cases.");
            _only = BindConfig("TwoPc", "Only", "", "Run only the cases whose names contain one of these comma-separated words (empty: all).");
            // As early as possible: both singletons read their type fields the first time they're touched.
            try { SwitchToLite(); }
            catch (Exception e) { _liteOk = false; _liteWhy = e.ToString(); }
        }

        // ================================================================== the direct-IP switch

        private void SwitchToLite()
        {
            bool hawkMade = HawkNetworkManager.InstanceExists;
            bool wobblyMade = AccessTools.Field(typeof(WobblyNetworkManager), "m_Instance").GetValue(null) != null;
            if (hawkMade || wobblyMade) { _liteWhy = $"too late: the network singletons already exist (hawk {hawkMade}, wobbly {wobblyMade})"; return; }
            HawkNetworkManager.HawkNetworkManagerType = typeof(LiteNetworkManager);
            WobblyNetworkManager.HawkNetworkManagerType = typeof(WobblyNetworkManager);
            var h = new Harmony(Guid + ".lite");
            // Both exes: RichPresenceManager casts the transport to SteamP2PNetworkManager on every connect.
            var rp = AccessTools.Method(typeof(RichPresenceManager), "OnConnectToServer");
            if (rp != null) h.Patch(rp, prefix: new HarmonyMethod(typeof(TwoPc), nameof(SkipUnlessSteam)));
            _liteOk = true;
        }

        private static bool SkipUnlessSteam() => !(HawkNetworkManager.DefaultInstance is LiteNetworkManager);

        // ================================================================== flow

        protected override IEnumerator Run()
        {
            yield return Wait(3f);
            yield return CloseEarlyAccessNotice();
            Check("direct IP: the transport switch applied before the network started", _liteOk, _liteWhy);
            var hawk = HawkNetworkManager.DefaultInstance;
            Check("direct IP: the game's transport is LiteNetworkManager", hawk is LiteNetworkManager, hawk ? hawk.GetType().FullName : "none");
            Check("direct IP: the game's manager is the base WobblyNetworkManager", WobblyNetworkManager.Instance && WobblyNetworkManager.Instance.GetType() == typeof(WobblyNetworkManager),
                WobblyNetworkManager.Instance ? WobblyNetworkManager.Instance.GetType().FullName : "none");
            if (!(hawk is LiteNetworkManager)) { Finish(); yield break; }
            if (_ordered.Value == "on" || _ordered.Value == "off")
            {
                Ordered = _ordered.Value == "on";
                Check($"the toolkit's ordered delivery is set {_ordered.Value} for this run", Ordered == (_ordered.Value == "on"));
            }
            Info($"role {_role.Value}, ordered delivery {(Ordered ? "on" : "off")}, drop rate {DropRate?.Value ?? 0f:F2}, toolkit {ToolkitVersion}, game {GameInfo.Version} ({GameInfo.Flavour})");
#if OLDCLIENT
            OldClientSetUp();
#else
            if (OldPeer && !IsHost) OldClientSetUp(); else SetUp();
#endif
            var o = new Outcome();
            yield return Until(() => SaveGameManager.Instance != null && SaveGameManager.Instance.GetSaveInfoData() != null, 60f, o);
            if (!o.Ok) { Check("the save list loads", false, "60 s"); Finish(); yield break; }
#if OLDCLIENT
            if (IsHost) Check("the old-client build only joins (Role = client)", false);
            else yield return Guard("old client", OldClientRun(), WorldLimit);
#else
            if (IsHost) yield return Guard("host", OldPeer ? HostRunOld() : HostRun(), WorldLimit);
            else yield return Guard("client", OldPeer ? OldClientRun() : ClientRun(), WorldLimit);
#endif
            Finish();
        }

        protected override IEnumerator WorldChecks() { yield break; }

        private IEnumerator EnterOnline(bool host)
        {
            int slot = SaveSlot.Value;
            if (host)
            {
                Info($"hosting save slot {slot} online on UDP port {_port.Value}");
                var wnm = WobblyNetworkManager.Instance;
                wnm.SetPort((ushort)_port.Value);
                SaveGameManager.Instance.SetActiveSlot(s => UnitySingleton<GameInstance>.Instance.Play(true, LoadScene.WobblyIsland, WobblyNetworkFilter.Game), slot);
            }
            else
            {
                Info($"joining {_hostIp.Value}:{_port.Value} with save slot {slot}");
                SaveGameManager.Instance.SetActiveSlot(s =>
                {
                    var wnm = WobblyNetworkManager.Instance;
                    wnm.SetIpAddress(_hostIp.Value);
                    wnm.SetPort((ushort)_port.Value);
                    wnm.JoinServer();
                }, slot);
            }
            var o = new Outcome();
            yield return Until(() => IslandLoaded && LocalPc(0) != null && LocalPc(0).GetPlayerCharacter() != null, host ? 180f : 300f, o);
            Check(host ? "host: the island and a local character load, online" : "client: joins the host and the island and a local character load", o.Ok, $"{o.Seconds:F0} s");
            if (!o.Ok) yield break;
            yield return Until(() => DocksLoaded, 30f);
            yield return Wait(10f);
            yield return SkipDialogs();
            Check(host ? "host: this machine is the authority in an online session" : "client: this machine is an online client",
                host ? Net.IsAuthority && !Net.IsOffline && Net.InSession : Net.IsOnlineClient, $"authority {Net.IsAuthority}, offline {Net.IsOffline}, client {Net.IsOnlineClient}");
        }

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
