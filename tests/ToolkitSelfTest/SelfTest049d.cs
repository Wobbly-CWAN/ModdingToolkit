// ToolkitSelfTest: the direct-IP console commands (toolkit 0.4.9, on the toolkit's network manager since 0.5.0): connect,
// host and transport. What one PC can check: the commands are there, their refusals, the switch of the toolkit's network
// manager on the main menu (Steam lobbies to direct mode and back; the same manager, the game's wiring untouched), a Steam
// invite taking it back to Steam lobbies, a join that gets no answer, and a host on a free UDP port that a bare LiteNetLib
// client can connect to. Joining a real host is the two-PC run (tools/selftest/run
// tests/TwoPcTest --transport console). The Crossplay exe and Game Pass only check that the commands refuse.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using IngameDebugConsole;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private readonly List<string> _dipLog = new List<string>();

        private int DipMark => _dipLog.Count;
        private string DipSince(int mark) { lock (_dipLog) return string.Join("\n", _dipLog.Skip(mark)); }

        private void DipRun(string line)
        {
            Info("direct IP: typing " + line);
            DebugLogConsole.ExecuteCommand(line);
        }

        /// <summary>"CwanNetworkManager mode=Native prefabs=12+12 subscribers=30 ..." as a dictionary (the type under "type").</summary>
        private static Dictionary<string, string> DipState()
        {
            var d = new Dictionary<string, string>();
            var parts = KitProbe.DirectIp("state").Split(' ');
            d["type"] = parts.Length > 0 ? parts[0] : "";
            foreach (var p in parts.Skip(1)) { int i = p.IndexOf('='); if (i > 0) d[p.Substring(0, i)] = p.Substring(i + 1); }
            return d;
        }

        private static string Get(Dictionary<string, string> d, string k) => d.TryGetValue(k, out var v) ? v : "?";

        private IEnumerator DirectIpChecks049()
        {
            var grab = StGame.HookUnityLog((msg, st, type) => { lock (_dipLog) _dipLog.Add(msg); });
            try
            {
                var e = DirectIpBody049();
                while (true)
                {
                    bool more;
                    try { more = e.MoveNext(); }
                    catch (Exception ex) { Check("direct IP: the section runs without exceptions", false, ex.ToString()); break; }
                    if (!more) break;
                    yield return e.Current;
                }
            }
            finally
            {
                StGame.UnhookUnityLog(grab);
                KitProbe.DirectIpConnectSeconds = 20f;
            }
        }

        private IEnumerator DirectIpBody049()
        {
            foreach (var name in new[] { "connect", "host", "transport" })
                Check($"direct IP: the toolkit registered '{name}' (a mod's Add of the same name is refused)", !ModConsole.Add(this, name, "dup", c => { }));

            string off = KitProbe.DirectIp("off");
            bool steamExe = !StGame.GamePass && GameInfo.Flavour == BuildFlavour.Steam;
            if (!steamExe)
            {
                Check("direct IP: refused on the Crossplay exe and Game Pass, naming the Steam exe", off.Contains("Steam exe"), off);
                int m0 = DipMark;
                DipRun("connect 10.0.0.1:27015");
                DipRun("host 27015");
                yield return Frames(3);
                string said = DipSince(m0);
                Check("direct IP: connect and host say why they do nothing here", said.Contains("Steam exe"), said);
                Check("direct IP: nothing started", KitProbe.DirectIp("busy").Length == 0 && KitProbe.DirectIp("lite") == "false");
                yield break;
            }
            string proxyOff = KitProbe.NetProxy("off");
            if (proxyOff.Length > 0)
            {
                // [Network] TransportProxy = false: no toolkit network manager, so no direct IP.
                Check("direct IP: with the toolkit's network manager off, the commands are off and say why", off.Contains("network manager") && off.Contains(proxyOff), off);
                yield break;
            }
            Check("direct IP: on the Steam exe the commands work", off.Length == 0, off);
            if (off.Length > 0) yield break;
            yield return WaitFor(() => KitProbe.DirectIp("settled").Length == 0, 30f);
            Check("direct IP: the main menu is settled (nothing loading, no game)", KitProbe.DirectIp("settled").Length == 0, KitProbe.DirectIp("settled"));
            var s0 = DipState();
            Info("direct IP: at start " + KitProbe.DirectIp("state"));
            Check("direct IP: the game starts on Steam lobbies (the toolkit's manager, native mode)", Get(s0, "type") == "CwanNetworkManager" && Get(s0, "mode") == "Native" && KitProbe.DirectIp("lite") == "false", KitProbe.DirectIp("state"));
            string steamName = StDirectIp.MyName();

            // ---- refusals: nothing swaps, nothing starts ----
            var refusals = new[]
            {
                ("connect", "Use: connect"),
                ("connect [::1]:27015", "IPv6"),
                ("connect 10.0.0.256", "Use: connect"),
                ("connect 10.0.0.45:70000", "Use: connect"),
                ("connect 10.0.0.45:27015 9", "Use: connect"),
                ("host 80", "Use: host"),
                ("host 27015 2 3", "Use: host"),
                ("transport eos", "Use: transport"),
            };
            foreach (var (line, expect) in refusals)
            {
                int m = DipMark;
                DipRun(line);
                yield return Frames(2);
                string said = DipSince(m);
                Check($"direct IP: '{line}' is refused with a reason and its use line", said.Contains("ERROR:") && said.Contains(expect), said);
            }
            Check("direct IP: after the refusals nothing runs and the manager is still on Steam lobbies", KitProbe.DirectIp("busy").Length == 0 && KitProbe.DirectIp("lite") == "false");
            {
                int m = DipMark;
                DipRun("connect nosuchhost.invalid:27015");
                yield return WaitFor(() => KitProbe.DirectIp("busy").Length == 0, 15f);
                string said = DipSince(m);
                Check("direct IP: a name that doesn't resolve is refused after the lookup, without a switch", said.Contains("Couldn't find nosuchhost.invalid") && KitProbe.DirectIp("lite") == "false", said);
            }

            // ---- the switch, by hand ----
            var mgr = StDirectIp.Transport();
            {
                int m = DipMark;
                DipRun("transport directip");
                yield return Frames(3);
                Info("direct IP: switch: " + KitProbe.DirectIp("swap"));
                var s1 = DipState();
                Check("direct IP: 'transport directip' puts the toolkit's manager in direct mode", Get(s1, "type") == "CwanNetworkManager" && Get(s1, "mode") == "Direct" && KitProbe.DirectIp("lite") == "true", KitProbe.DirectIp("state") + " | " + DipSince(m));
                Check("direct IP: the same manager object, still the only one", ReferenceEquals(StDirectIp.Transport(), mgr) && Get(s1, "managers") == "1", Get(s1, "managers"));
                Check("direct IP: the registered network prefabs and event subscribers are untouched", Get(s1, "prefabs") == Get(s0, "prefabs") && Get(s1, "subscribers") == Get(s0, "subscribers"), $"{KitProbe.DirectIp("state")} (at start {Get(s0, "prefabs")}, {Get(s0, "subscribers")})");
                Check("direct IP: WobblyNetworkManager and GameInstance hold the manager", Get(s1, "wobbly") == "True" && Get(s1, "gameinstance") == "True", KitProbe.DirectIp("state"));
                Check("direct IP: the game's manager is still WobblyNetworkManagerSteam", Get(s1, "wobblytype") == "WobblyNetworkManagerSteam", Get(s1, "wobblytype"));
                Check("direct IP: the player's name in direct mode is the Steam name, not \"Developer\"", StDirectIp.MyName() == steamName && steamName != "Developer", $"{StDirectIp.MyName()} (Steam: {steamName})");
                Check("direct IP: a manual switch doesn't switch back by itself", KitProbe.DirectIp("autorevert") == "false");
                int m2 = DipMark;
                DipRun("transport");
                yield return Frames(2);
                Check("direct IP: 'transport' says direct IP", DipSince(m2).Contains("Transport: direct IP"), DipSince(m2));
                int m3 = DipMark;
                DipRun("transport directip");
                yield return Frames(2);
                Check("direct IP: switching to what's on already says so", DipSince(m3).Contains("Already on direct IP"), DipSince(m3));
            }

            {
                int m = DipMark;
                DipRun("transport steam");
                yield return Frames(3);
                var s2 = DipState();
                Check("direct IP: 'transport steam' puts it back in native mode (Steam lobbies)", Get(s2, "mode") == "Native" && KitProbe.DirectIp("lite") == "false", KitProbe.DirectIp("state") + " | " + DipSince(m));
                Check("direct IP: the same manager, prefabs and subscribers as at the start", ReferenceEquals(StDirectIp.Transport(), mgr) && Get(s2, "managers") == "1" && Get(s2, "prefabs") == Get(s0, "prefabs") && Get(s2, "subscribers") == Get(s0, "subscribers"), KitProbe.DirectIp("state"));
            }

            // ---- a Steam invite while on direct IP goes back to Steam lobbies (the invite's join needs them) ----
            {
                Check("direct IP: the Steam invite's join carries the toolkit's prefix", KitProbe.NetProxyInvitePatched);
                DipRun("transport directip");
                yield return Frames(3);
                int m = DipMark;
                string why = KitProbe.NetProxyInvite();   // what the prefix does; the invite itself would load menus and join a lobby
                yield return Frames(3);
                string said = DipSince(m);
                Check("direct IP: a Steam invite on the main menu switches back to Steam lobbies at once, and says so", why == null && KitProbe.DirectIp("lite") == "false" && said.Contains("Steam invite"), (why ?? "") + " | " + KitProbe.DirectIp("state") + " | " + said);
                Check("direct IP: no prompt (nothing was refused)", MenuPromptText() == null, MenuPromptText());
            }

            // ---- connect to a port nobody hosts on: a clean failure, then back to Steam ----
            {
                int port = StDirectIp.FreePort();
                KitProbe.DirectIpConnectSeconds = 6f;
                int m = DipMark;
                float t0 = Time.realtimeSinceStartup;
                DipRun($"connect localhost:{port} {SaveSlot.Value}");
                yield return UntilAnsweringTutorial(() => Time.realtimeSinceStartup - t0 > 1f && KitProbe.DirectIp("busy").Length == 0, 90f);
                string said = DipSince(m);
                Check("direct IP: connect looks up localhost (127.0.0.1)", said.Contains("localhost is 127.0.0.1"), said);
                Check("direct IP: a join nobody answers ends with a message naming the address and the firewall", said.Contains($"No answer from 127.0.0.1:{port}") && said.Contains("firewall")
                    || said.Contains("the game ended the attempt"), said);
                var back = new Outcome();
                yield return Until(() => KitProbe.DirectIp("lite") == "false" && KitProbe.DirectIp("settled").Length == 0, 90f, back);
                Check("direct IP: after the failed join the main menu settles and the transport goes back to Steam lobbies", back.Ok, $"{KitProbe.DirectIp("state")}, settled: {KitProbe.DirectIp("settled")}, {back.Seconds:F0} s");
                string prompt = MenuPromptText();
                Info("direct IP: the prompt after the failed join: " + (prompt ?? "none"));
                if (prompt != null) { ClickMenuPrompt(0); yield return Wait(0.5f); }
                KitProbe.DirectIpConnectSeconds = 20f;
            }

            // ---- host on a free port: the game listens, a bare LiteNetLib client gets in ----
            {
                int port = StDirectIp.FreePort();
                int m = DipMark;
                DipRun($"host {port} {SaveSlot.Value}");
                var hosting = new Outcome();
                yield return UntilAnsweringTutorial(() => StDirectIp.Hosting() && KitProbe.DirectIp("busy").Length == 0, 180f, hosting);
                string said = DipSince(m);
                Check("direct IP: 'host' hosts the save slot over direct IP", hosting.Ok && KitProbe.DirectIp("lite") == "true", $"{KitProbe.DirectIp("state")} after {hosting.Seconds:F0} s | {said}");
                Check("direct IP: host says the port and the connect line, with this PC's addresses", said.Contains($"Hosting on UDP port {port}") && said.Contains($"connect <this PC's address>:{port}"), said);
                Check("direct IP: the UDP port is taken by the game", StDirectIp.PortTaken(port));
                Check("direct IP: a host switch goes back to Steam by itself later", KitProbe.DirectIp("autorevert") == "true");
                var world = new Outcome();
                yield return UntilInWorld(180f, world);
                Check("direct IP: the hosted world loads with a local character", world.Ok, world.Detail ?? $"{world.Seconds:F0} s");
                if (hosting.Ok)
                {
                    StDirectIp.Knock knock = null;
                    try { knock = new StDirectIp.Knock(port); } catch (Exception ex) { Check("direct IP: a bare LiteNetLib client starts", false, ex.Message); }
                    if (knock != null)
                    {
                        using (knock)
                        {
                            float t0 = Time.realtimeSinceStartup;
                            while (Time.realtimeSinceStartup - t0 < 10f && knock.Connected == 0 && knock.Disconnected == 0) { knock.Poll(); yield return null; }
                            Check("direct IP: a LiteNetLib client with the game's key connects to the host", knock.Connected > 0, $"connected {knock.Connected}, disconnected {knock.Disconnected} ({knock.Reason})");
                            Check("direct IP: the host counts the connection", StDirectIp.Connections() >= 1, StDirectIp.Connections().ToString());
                            t0 = Time.realtimeSinceStartup;
                            while (Time.realtimeSinceStartup - t0 < 5f && knock.Packets == 0) { knock.Poll(); yield return null; }
                            Info($"direct IP: the bare client got {knock.Packets} packet(s) from the host");
                        }
                    }
                    yield return Wait(2f);
                    Check("direct IP: the host is still hosting after the bare client left", StDirectIp.Hosting());
                    // A Steam invite now: the game keeps going on direct IP; the switch back waits for it to end.
                    int mi = DipMark;
                    string why = KitProbe.NetProxyInvite();
                    yield return Frames(3);
                    Check("direct IP: a Steam invite while hosting leaves this game on direct IP and says it ends first", why == null && KitProbe.DirectIp("lite") == "true"
                        && KitProbe.NetProxy("state").Contains("pending=True") && DipSince(mi).Contains("Steam invite"), (why ?? "") + " | " + KitProbe.NetProxy("state") + " | " + DipSince(mi));
                }
                yield return SkipDialogs();
                yield return Shot("direct-ip-host");
                LeaveToMainMenu();
                var back = new Outcome();
                yield return Until(() => OnMainMenu && KitProbe.DirectIp("lite") == "false" && KitProbe.DirectIp("settled").Length == 0, 180f, back);
                var s3 = DipState();
                Check("direct IP: after leaving the hosted game the manager is back on Steam lobbies", back.Ok && Get(s3, "mode") == "Native" && !KitProbe.NetProxy("state").Contains("pending=True"), $"{KitProbe.DirectIp("state")} after {back.Seconds:F0} s; busy '{KitProbe.DirectIp("busy")}', autorevert {KitProbe.DirectIp("autorevert")}, settled '{KitProbe.DirectIp("settled")}', main menu {OnMainMenu}");
                Check("direct IP: back on Steam: prefabs, subscribers and holders as at the start", ReferenceEquals(StDirectIp.Transport(), mgr) && Get(s3, "prefabs") == Get(s0, "prefabs") && Get(s3, "subscribers") == Get(s0, "subscribers")
                    && Get(s3, "wobbly") == "True" && Get(s3, "gameinstance") == "True" && Get(s3, "managers") == "1", KitProbe.DirectIp("state"));
                Check("direct IP: the port is free again", !StDirectIp.PortTaken(port));
                Check("direct IP: the player's name is the Steam name again", StDirectIp.MyName() == steamName, StDirectIp.MyName());
            }
            string errors = string.Join("\n", _dipLog.Where(l => l.Contains("Exception") && !l.Contains("ThreadAbortException")).Take(5));
            Check("direct IP: no exceptions in the log during the section", errors.Length == 0, errors);
        }
    }
}
