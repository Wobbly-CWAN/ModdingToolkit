// ToolkitSelfTest: the toolkit's own network manager (D97, [Network] TransportProxy, on by default; the net-proxy design's
// "first proof run"). With the proxy on:
//   1. on the main menu the game's manager is CwanNetworkManager, in native mode;
//   2. an offline world and back, with the network object count of a vanilla run ([SelfTest] NetProxyObjects, from a run
//      with the proxy off, which logs it);
//   3. a Steam lobby host: the game's own path through the overrides;
//   4. direct mode and a host over direct IP: a bare LiteNetLib client gets the server information (16) and the join check
//      (0), answers it wrongly and gets the reject (1) and a disconnect, with no Steam code on the Lite connection;
//   5. back to native mode and a second Steam host.
// With the proxy off (--guest-cfg 'cwan.moddingtoolkit|[Network]\nTransportProxy = false') the same section checks that
// the game keeps its own SteamP2PNetworkManager; with
// [SelfTest] NetProxyVanilla = true it also runs steps 2 and 3 on the game's own manager and logs the baseline count. The Crossplay exe and Game Pass only check that the proxy stays off and says why.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private readonly List<string> _npLog = new List<string>();
        private bool _npLobbyBad;   // a hosted Steam lobby wasn't friends-only from its creation: host no other

        private string NpSince(int mark) { lock (_npLog) return string.Join("\n", _npLog.Skip(mark)); }
        private int NpMark { get { lock (_npLog) return _npLog.Count; } }

        /// <summary>KitProbe.NetProxy("state") as a dictionary.</summary>
        private static Dictionary<string, string> NpState()
        {
            var d = new Dictionary<string, string>();
            foreach (var p in KitProbe.NetProxy("state").Split(' ')) { int i = p.IndexOf('='); if (i > 0) d[p.Substring(0, i)] = p.Substring(i + 1); }
            return d;
        }

        private static int NpInt(string key) => int.TryParse(Get(NpState(), key), out int n) ? n : -1;

        private IEnumerator NetProxyChecks050()
        {
            var grab = StGame.HookUnityLog((msg, st, type) => { lock (_npLog) _npLog.Add(type == LogType.Exception ? msg + "\n" + st : msg); });
            try
            {
                var e = NetProxyBody050();
                while (true)
                {
                    bool more;
                    try { more = e.MoveNext(); }
                    catch (Exception ex) { Check("net proxy: the section runs without exceptions", false, ex.ToString()); break; }
                    if (!more) break;
                    yield return e.Current;
                }
            }
            finally { StGame.UnhookUnityLog(grab); }
        }

        private IEnumerator NetProxyBody050()
        {
            string off = KitProbe.NetProxy("off");
            bool on = off.Length == 0;
            bool steamExe = !StGame.GamePass && GameInfo.Flavour == BuildFlavour.Steam;
            Info($"net proxy: {(on ? "on" : "off (" + off + ")")}; {KitProbe.NetProxy("state")}");
            if (!steamExe)
            {
                Check("net proxy: off on the Crossplay exe and Game Pass, saying why (or off by the setting)", !on && (off.Contains("Steam exe") || off.Contains("TransportProxy = false")), off);
                yield break;
            }
            var baseline = BindConfig("SelfTest", "NetProxyObjects", -1, "Net proxy: the network object count of the offline world in a run with the proxy off and the same Only setting (the earlier sections of a full run change the save, so a full run's count differs; -1: not checked).");
            var vanilla = BindConfig("SelfTest", "NetProxyVanilla", false, "Net proxy: with the proxy off, also load the offline world and host over Steam, for the vanilla numbers (a full run skips it).");
            if (on)
            {
                var s = NpState();
                Check("net proxy 1: the game's network manager is the toolkit's CwanNetworkManager", Get(s, "type") == "CwanNetworkManager", KitProbe.NetProxy("state"));
                Check("net proxy 1: it starts in native mode (Steam lobbies)", KitProbe.NetProxy("mode") == "Native", KitProbe.NetProxy("mode"));
                string dip = KitProbe.DirectIp("off");
                Check("net proxy 1: the direct-IP commands run on it", dip.Length == 0, dip);
            }
            else
            {
                Check("net proxy: off by the setting, saying so", off.Contains("TransportProxy = false"), off);
                Check("net proxy: off leaves the game's own SteamP2PNetworkManager", Get(NpState(), "type") == "SteamP2PNetworkManager", KitProbe.NetProxy("state"));
                if (!vanilla.Value) yield break;
            }
            string steamName = StDirectIp.MyName();
            yield return Until(() => OnMainMenu && KitProbe.DirectIp("settled").Length == 0, 60f);

            // ---- 2. an offline world and back ----
            {
                var world = new Outcome();
                yield return EnterWorld(SaveSlot.Value, world);
                Check("net proxy 2: the offline world loads with a local character", world.Ok);
                var s = NpState();
                int objects = NpInt("objects");
                Info($"net proxy 2: network objects in the offline world: {objects} (proxy {(on ? "on" : "off")})");
                Check("net proxy 2: offline: connected, server and offline", Get(s, "connected") == "True" && Get(s, "server") == "True" && Get(s, "offline") == "True", KitProbe.NetProxy("state"));
                if (on)
                {
                    Check("net proxy 2: still native mode in the offline world", Get(s, "mode") == "Native", KitProbe.NetProxy("state"));
                    string why = KitProbe.NetProxyDirect(true);
                    Check("net proxy 2: switching to direct mode in a world is refused", why != null && why.Contains("offline world") && KitProbe.NetProxy("mode") == "Native", why ?? "switched");
                    if (baseline.Value > 0)
                        Check($"net proxy 2: the network object count matches the vanilla run's ({baseline.Value})", Math.Abs(objects - baseline.Value) <= Math.Max(2, baseline.Value / 50), objects.ToString());
                    else Info("net proxy 2: no vanilla count given ([SelfTest] NetProxyObjects), so it isn't compared");
                }
                LeaveToMainMenu();
                var back = new Outcome();
                yield return Until(() => OnMainMenu && KitProbe.DirectIp("settled").Length == 0 && Get(NpState(), "connected") == "False", 120f, back);
                Check("net proxy 2: back on the main menu, not connected", back.Ok, $"{KitProbe.NetProxy("state")}; settled '{KitProbe.DirectIp("settled")}'");
            }

            // ---- 3. a Steam lobby host ----
            yield return NpSteamHost("3", on);

            if (!on)
            {
                NpNoExceptions();
                yield break;
            }

            // ---- 4. direct mode: a direct-IP host and the join check ----
            {
                string why = KitProbe.NetProxyDirect(true);
                Check("net proxy 4: on the main menu it switches to direct mode", why == null && KitProbe.NetProxy("mode") == "Direct", why ?? KitProbe.NetProxy("mode"));
                if (why != null) yield break;
                int servers0 = NpInt("servers");
                int port = StDirectIp.FreePort();
                Info($"net proxy 4: hosting over direct IP on UDP {port}");
                StNetProxy.Host(SaveSlot.Value, port);
                var hosting = new Outcome();
                yield return UntilAnsweringTutorial(() => { var st = NpState(); return Get(st, "port") == port.ToString() && Get(st, "server") == "True" && Get(st, "offline") == "False"; }, 120f, hosting);
                var s = NpState();
                Check("net proxy 4: the game's Host button path hosts over direct IP on the port", hosting.Ok && StDirectIp.PortTaken(port), $"{KitProbe.NetProxy("state")} after {hosting.Seconds:F0} s");
                Check("net proxy 4: the server was created once (onServerCreated)", NpInt("servers") == servers0 + 1, KitProbe.NetProxy("state"));
                var world = new Outcome();
                yield return UntilInWorld(180f, world);
                Check("net proxy 4: the direct-IP world loads with the host's character", world.Ok, world.Detail ?? $"{world.Seconds:F0} s");
                Check("net proxy 4: the player's name over direct IP is the Steam name", StDirectIp.MyName() == steamName && steamName != "Developer", $"{StDirectIp.MyName()} (Steam: {steamName})");
                int conns0 = StDirectIp.Connections();
                {
                    int max = StNetProxy.MaxPlayers(), probe = max + 3;
                    int got = StNetProxy.CapThroughSteamField(probe);
                    Check("net proxy 4: a cap written to the Steam transport's maxPlayers applies over direct IP (HostTools' live cap)", max > 0 && got == probe && StNetProxy.MaxPlayers() == max, $"cap {max}, wrote {probe}, read {got}, after {StNetProxy.MaxPlayers()}");
                }

                if (hosting.Ok)
                {
                    StNetProxy.AuthKnock knock = null;
                    try { knock = new StNetProxy.AuthKnock(port); } catch (Exception ex) { Check("net proxy 4: a bare LiteNetLib client starts", false, ex.Message); }
                    if (knock != null)
                    {
                        using (knock)
                        {
                            float t0 = Time.realtimeSinceStartup;
                            while (Time.realtimeSinceStartup - t0 < 10f && !(knock.Saw(16) && knock.Saw(0)) && knock.Disconnected == 0) { knock.Poll(); yield return null; }
                            Check("net proxy 4: a LiteNetLib client with the game's key connects", knock.Connected > 0, $"connected {knock.Connected}, disconnected {knock.Disconnected} ({knock.Reason})");
                            Check("net proxy 4: the host counts the connection", StDirectIp.Connections() == conns0 + 1, $"{conns0} -> {StDirectIp.Connections()}");
                            string ids = string.Join(",", knock.Ids);
                            Check("net proxy 4: the host sends the server information (message 16)", knock.Saw(16), ids + (knock.Error != null ? " | " + knock.Error : ""));
                            Check("net proxy 4: the host sends the join check (message 0)", knock.Saw(0), ids);
                            Check("net proxy 4: no accept (message 2) before the join check is answered", !knock.Saw(2), ids);
                            if (knock.Connected > 0)
                            {
                                knock.AnswerWrongly("CWAN-SELFTEST-WRONG-VERSION");
                                t0 = Time.realtimeSinceStartup;
                                while (Time.realtimeSinceStartup - t0 < 10f && knock.Disconnected == 0) { knock.Poll(); yield return null; }
                                ids = string.Join(",", knock.Ids);
                                Check("net proxy 4: a wrong answer gets the reject (message 1) with the host's version", knock.Saw(1) && (knock.RejectVersion ?? "").Length > 0, $"{ids}; version '{knock.RejectVersion}'");
                                Check("net proxy 4: and then a disconnect from the host", knock.Disconnected > 0, $"{ids}; {knock.Reason}");
                                Check("net proxy 4: the rejected client was never accepted (no message 2 or 14)", !knock.Saw(2) && !knock.Saw(14), ids);
                                Info($"net proxy 4: the bare client got {knock.Packets} packet(s): {ids}; reject says '{knock.RejectVersion}', disconnect: {knock.Reason}");
                            }
                        }
                    }
                    var gone = new Outcome();
                    yield return Until(() => StDirectIp.Connections() == conns0, 5f, gone);
                    Check("net proxy 4: the host dropped the rejected connection", gone.Ok, $"{StDirectIp.Connections()} (was {conns0})");
                    s = NpState();
                    Check("net proxy 4: still hosting, still direct mode", Get(s, "server") == "True" && Get(s, "connected") == "True" && Get(s, "mode") == "Direct", KitProbe.NetProxy("state"));
                    Check("net proxy 4: no send went to a non-Lite connection", Get(s, "wrongsends") == "0", KitProbe.NetProxy("state"));
                    string cast;
                    lock (_npLog) cast = string.Join("\n", _npLog.Where(l => l.Contains("InvalidCastException")).Take(3));
                    Check("net proxy 4: no Steam code ran on the Lite connection (no cast exception)", cast.Length == 0, cast);
                }
                yield return SkipDialogs();
                yield return Shot("net-proxy-direct-host");
                LeaveToMainMenu();
                var back = new Outcome();
                yield return Until(() => OnMainMenu && KitProbe.DirectIp("settled").Length == 0 && Get(NpState(), "connected") == "False", 180f, back);
                Check("net proxy 4: after leaving, the main menu settles and nothing is connected", back.Ok, $"{KitProbe.NetProxy("state")} after {back.Seconds:F0} s");
                Check("net proxy 4: the UDP port is free again", !StDirectIp.PortTaken(port));
            }

            // ---- 5. back to native mode, and a second Steam host ----
            {
                string why = KitProbe.NetProxyDirect(false);
                Check("net proxy 5: back to native mode on the main menu", why == null && KitProbe.NetProxy("mode") == "Native", why ?? KitProbe.NetProxy("mode"));
                yield return NpSteamHost("5", on);
            }
            NpNoExceptions();
        }

        /// <summary>What the Steam client says, past the game's and the toolkit's managers: null when it isn't there to ask.</summary>
        private static bool? NpSteamLoggedOn()
        {
            var client = AccessTools.TypeByName("Steamworks.SteamClient");
            var valid = client == null ? null : AccessTools.Property(client, "IsValid");
            var on = client == null ? null : AccessTools.Property(client, "IsLoggedOn");
            if (valid == null || on == null || !(bool)valid.GetValue(null, null)) return null;
            return (bool)on.GetValue(null, null);
        }

        /// <summary>Hosts the slot through the game's own Host path over Steam lobbies, checks it, and leaves again.</summary>
        private IEnumerator NpSteamHost(string step, bool on)
        {
            if (!StNetProxy.SteamOnline())
            {
                // Skipped only when the Steam client itself says it isn't logged on (offline mode). Logged on, or no answer: a fault.
                if (NpSteamLoggedOn() == false)
                {
                    Skip($"net proxy {step}: hosting a Steam lobby", "Steam is offline (a lobby host needs it logged on)");
                    yield break;
                }
                Check($"net proxy {step}: Steam is logged on (a lobby host needs it)", false, "the Steam transport says it's offline: is the Steam client running and logged on?");
                yield break;
            }
            if (_npLobbyBad)
            {
                Check($"net proxy {step}: not hosting: an earlier lobby wasn't friends-only from its creation", false);
                yield break;
            }
            int mark = NpMark, lobbies0 = FriendsOnlyLobbies, own0 = A070ToolkitLobbies();
            // Step 3 is the game's own bug: only the saved option says friends-only, so the toolkit's fix has to close it.
            bool optionOnly = step == "3";
            string open = optionOnly ? PrepareOptionOnlyHost() : PrepareFriendsOnlyHost();
            Check(optionOnly ? $"net proxy {step}: only the saved option says friends-only, and a public host would be refused" : $"net proxy {step}: the lobby will be friends-only", open == null, open ?? "");
            if (open != null) yield break;
            if (optionOnly) mark = NpMark;   // the kit's own "Public" is before the host call
            int created = 0;
            Action<bool> watch = ok => { if (ok) created++; };
            int servers0 = NpInt("servers");
            StNetProxy.WatchServerCreated(watch);
            var log = new A070Log();
            try
            {
                Info($"net proxy {step}: hosting over Steam lobbies");
                _npLobbyBad = true;   // until shown good, so a throw or a section timeout counts as bad
                StNetProxy.Host(SaveSlot.Value, 0);
                var hosting = new Outcome();
                yield return UntilAnsweringTutorial(() => (optionOnly && OptionOnlyHostRefused) || (created > 0 && Get(NpState(), "server") == "True"), 120f, hosting);
                if (optionOnly)
                {
                    Check($"net proxy {step}: the manager said friends-only when the game started hosting", !OptionOnlyHostRefused);
                    Check($"net proxy {step}: the toolkit's fix says the lobby starts friends-only", log.Has(A070FriendsLine));
                }
                Check($"net proxy {step}: the Steam lobby is created and onServerCreated fires", hosting.Ok && StNetProxy.LobbyValid(), $"created {created}, lobby {StNetProxy.LobbyValid()}; {KitProbe.NetProxy("state")} after {hosting.Seconds:F0} s");
                int made = FriendsOnlyLobbies - lobbies0;
                // The kit closes any lobby the toolkit's fix leaves public and counts it too, so the toolkit's own count is checked apart.
                if (optionOnly) Check($"net proxy {step}: the toolkit's own fix closed the Steam lobby, not the kit", A070ToolkitLobbies() - own0 == 1, $"{A070ToolkitLobbies() - own0} by the toolkit, {made} in all");
                int wentPublic = NpSince(mark).Split('\n').Count(l => l.Contains("PublicType changed: Public"));
                Check($"net proxy {step}: the lobby was made friends-only at creation and nothing set it public", made == 1 && wentPublic == 0,
                    $"{made} lobby made friends-only at creation, {wentPublic} 'PublicType changed: Public' line(s)");
                _npLobbyBad = made != 1 || wentPublic != 0;
                if (!_npLobbyBad)
                {
                    var world = new Outcome();
                    yield return UntilInWorld(180f, world);
                    Check($"net proxy {step}: the hosted world loads with the host's character", world.Ok, world.Detail ?? $"{world.Seconds:F0} s");
                    var s = NpState();
                    Check($"net proxy {step}: hosting online (connected, server, not offline)", Get(s, "connected") == "True" && Get(s, "server") == "True" && Get(s, "offline") == "False", KitProbe.NetProxy("state"));
                    if (on)
                    {
                        Check($"net proxy {step}: native mode, and the server came through the toolkit's override", Get(s, "mode") == "Native" && NpInt("servers") == servers0 + 1, KitProbe.NetProxy("state"));
                        Check($"net proxy {step}: no direct-IP socket", Get(s, "port") == "0", KitProbe.NetProxy("state"));
                    }
                    yield return SkipDialogs();
                    yield return Shot("net-proxy-steam-host-" + step);
                    if (NpSince(mark).Contains("PublicType changed: Public"))
                    {
                        _npLobbyBad = true;
                        Check($"net proxy {step}: nothing set the lobby public while it was hosted", false);
                    }
                }
            }
            finally { StNetProxy.UnwatchServerCreated(watch); log.Dispose(); }
            LeaveToMainMenu();
            var back = new Outcome();
            yield return Until(() => OnMainMenu && KitProbe.DirectIp("settled").Length == 0 && Get(NpState(), "connected") == "False", 180f, back);
            Check($"net proxy {step}: after leaving, the main menu settles and nothing is connected", back.Ok, $"{KitProbe.NetProxy("state")} after {back.Seconds:F0} s; settled '{KitProbe.DirectIp("settled")}'");
        }

        private void NpNoExceptions()
        {
            string errors;
            lock (_npLog) errors = string.Join("\n", _npLog.Where(l => l.Contains("Exception") && !l.Contains("ThreadAbortException")).Take(5));
            Check("net proxy: no exceptions in the log during the section", errors.Length == 0, errors);
        }
    }
}
