using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The direct-IP console commands (owner, 2026-12-19): <c>connect &lt;hostname or IP&gt;[:port] [slot]</c> joins a game
    /// hosted with <c>host [port] [slot]</c>, over direct IP (LiteNetLib, UDP). They switch the toolkit's network manager
    /// (<see cref="TransportProxy"/>, D97) to direct mode on the main menu (<see cref="DirectIpGame"/>), and back to Steam
    /// lobbies once the player is on the main menu again after that game. <c>transport</c> shows or switches it by hand.
    /// The Steam exe only for now: on the Crossplay exe and Game Pass, and with [Network] TransportProxy off, the commands
    /// say why and do nothing.
    /// </summary>
    internal static class DirectIpFeature
    {
        internal enum Spot { Menu, OfflineWorld, Online, Busy }

        /// <summary>Why the commands do nothing here, or null when they work.</summary>
        internal static string Off { get; private set; } = "Direct IP isn't set up (the toolkit's console or network feature is off).";
        /// <summary>Seconds a join waits for the host's answer. The self-test shortens it.</summary>
        internal static float ConnectSeconds = 20f;
        /// <summary>The last switch's summary, for the log and the self-test.</summary>
        internal static string LastSwap { get; private set; }
        internal static string BusyWith { get; private set; }
        /// <summary>True when this feature switched to direct IP for a game and switches back once the player is on the main menu.</summary>
        internal static bool AutoRevert { get; private set; }

        private static ModdingToolkitPlugin plugin;
        private static string notice;          // shown in the feed once a local player is in the world
        private static bool revertFailed;

        internal static void Init(ModdingToolkitPlugin p)
        {
            plugin = p;
            ConsoleFeature.Add(p, "connect", "connect <hostname or IP>[:port] [save slot]: joins a game hosted with the host command, over direct IP (UDP, port 27015 when left out); Steam exe only", Connect);
            ConsoleFeature.Add(p, "host", "host [port] [save slot]: hosts your current save over direct IP on that UDP port (27015) for others to connect to; Steam exe only", Host);
            ConsoleFeature.Add(p, "transport", "transport [steam|directip]: shows the game's network transport, or switches it (main menu only)", Transport);
            try { Off = InstallGame(p); }
            catch (Exception e) { Off = "Direct IP is off on this game version: " + e.Message; }
            if (Off == null) TransportProxy.InviteSwitch += OnInviteSwitch;
            if (Off == null) p.StartCoroutine(Watch());
            else ModdingToolkitPlugin.LogSource?.LogInfo("Direct IP commands: " + Off);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string InstallGame(ModdingToolkitPlugin p) => DirectIpGame.Install(p);

        // ================================================================== commands

        private static void Connect(ConsoleCall c)
        {
            if (!Ready(c)) return;
            string err = DirectIpArgs.ParseConnect(c.Args, out string host, out bool isIp, out int port, out int? slot);
            if (err != null) { c.Error(err + "\n" + DirectIpArgs.ConnectUsage); return; }
            if (!Startable(c, out Spot spot)) return;
            Begin($"connect {host}:{port}", ConnectFlow(host, isIp, port, slot, spot == Spot.OfflineWorld));
        }

        private static void Host(ConsoleCall c)
        {
            if (!Ready(c)) return;
            string err = DirectIpArgs.ParseHost(c.Args, out int port, out int? slot);
            if (err != null) { c.Error(err + "\n" + DirectIpArgs.HostUsage); return; }
            if (!Startable(c, out Spot spot)) return;
            Begin($"host on port {port}", HostFlow(port, slot, spot == Spot.OfflineWorld));
        }

        private static void Transport(ConsoleCall c)
        {
            string err = DirectIpArgs.ParseTransport(c.Args, out var wish);
            if (err != null) { c.Error(err + "\n" + DirectIpArgs.TransportUsage); return; }
            if (wish == DirectIpArgs.TransportWish.Show)
            {
                if (Off != null) { c.Reply(Off); return; }
                c.Reply(Safe(DirectIpGame.Describe) ?? "Transport: unknown");
                if (BusyWith != null) c.Reply("Running: " + BusyWith);
                else if (AutoRevert && IsDirect()) c.Reply("It goes back to Steam lobbies once you're on the main menu again.");
                return;
            }
            if (!Ready(c)) return;
            bool direct = wish == DirectIpArgs.TransportWish.Direct;
            if (IsDirect() == direct) { c.Reply(direct ? "Already on direct IP." : "Already on Steam lobbies."); return; }
            string why = Safe(DirectIpGame.Settled);
            if (why != null) { c.Error("Only on the main menu, outside a game: " + why + "."); return; }
            if (!SwitchNow(direct, "by the transport command", c.Error)) return;
            AutoRevert = false;
            revertFailed = false;
            c.Reply(direct
                ? $"Switched to direct IP. The game's own Host button now hosts over direct IP (UDP {DirectIpArgs.DefaultPort}) and the lobby list stays empty; 'transport steam' switches back."
                : "Switched to Steam lobbies.");
        }

        private static bool Ready(ConsoleCall c)
        {
            if (Off != null) { c.Error(Off); return false; }
            if (BusyWith != null) { c.Error("Already running: " + BusyWith + ". Wait for it to finish."); return false; }
            string not = Safe(DirectIpGame.NotOurs);
            if (not != null) { c.Error("Direct IP isn't available: " + not + "."); return false; }
            return true;
        }

        private static bool Startable(ConsoleCall c, out Spot spot)
        {
            string why = null;
            spot = Spot.Busy;
            try { spot = DirectIpGame.Where(out why); }
            catch (Exception e) { why = e.Message; }
            switch (spot)
            {
                case Spot.Menu: case Spot.OfflineWorld: return true;
                case Spot.Online: c.Error($"Not now: {why}. Leave it first (pause menu, Quit), then type the command again."); return false;
                default: c.Error($"Not now: {why}. Try again in a moment."); return false;
            }
        }

        private static void Begin(string what, IEnumerator flow)
        {
            BusyWith = what;
            plugin.StartCoroutine(Run(flow));
        }

        /// <summary>Runs a flow; whatever happens, the command is free again afterwards.</summary>
        private static IEnumerator Run(IEnumerator flow)
        {
            try
            {
                while (true)
                {
                    bool more;
                    try { more = flow.MoveNext(); }
                    catch (Exception e)
                    {
                        Error($"{BusyWith} stopped: {e.GetType().Name}: {e.Message}");
                        ModdingToolkitPlugin.LogSource?.LogError("Direct IP: " + BusyWith + " threw: " + e);
                        break;
                    }
                    if (!more) break;
                    yield return flow.Current;
                }
            }
            finally { BusyWith = null; }
        }

        // ================================================================== flows

        private static IEnumerator ConnectFlow(string host, bool isIp, int port, int? slot, bool leave)
        {
            string ip = host;
            if (!isIp)
            {
                Print($"Looking up {host}...");
                var lookup = Lookup(host);
                float t0 = Time.realtimeSinceStartup;
                while (!lookup.IsCompleted && Time.realtimeSinceStartup - t0 < 10f) yield return null;
                if (!lookup.IsCompleted) { Error($"Couldn't look up {host}: no answer in 10 s. Check the name, or use the host's IP address."); yield break; }
                if (lookup.IsFaulted || lookup.Result == null)
                {
                    var e = lookup.Exception?.InnerException ?? lookup.Exception;
                    Error($"Couldn't find {host}: {(e is SocketException se ? se.SocketErrorCode.ToString() : e?.Message ?? "no answer")}. Check the name, or use the host's IP address.");
                    yield break;
                }
                ip = null;
                foreach (var a in lookup.Result) if (a.AddressFamily == AddressFamily.InterNetwork) { ip = a.ToString(); break; }
                if (ip == null) { Error($"{host} has no IPv4 address (only IPv6), and direct IP needs one."); yield break; }
                string bad = DirectIpArgs.UnusableIPv4(ip);
                if (bad != null) { Error($"{host} is {ip}: {bad}"); yield break; }
                Print($"{host} is {ip}.");
            }
            var ok = new Box();
            yield return ToMenu(leave, ok);
            if (!ok.Value) yield break;
            int s = slot ?? DirectIpGame.CurrentSlot();
            yield return ActiveSlot(s, ok);
            if (!ok.Value) yield break;
            var tutorial = new Box();
            yield return Tutorial(tutorial, ok);
            if (!ok.Value) yield break;
            if (tutorial.Value)
            {
                Print("This save slot hasn't done the tutorial and you picked Yes: playing it now, offline, as the game's own join does. Pick No to join.");
                DirectIpGame.PlayTutorialOffline();
                yield break;
            }
            if (!SwitchNow(true, $"to join {host}:{port}", Error)) yield break;
            AutoRevert = true;
            Print($"Joining {(isIp ? ip : host + " (" + ip + ")")}:{port} with save slot {s}...");
            DirectIpGame.Join(ip, port);
            float start = Time.realtimeSinceStartup;
            while (!DirectIpGame.Accepted && Time.realtimeSinceStartup - start < ConnectSeconds)
            {
                // The game gave up by itself (a refusal or an error it shows its own prompt for).
                if (Time.realtimeSinceStartup - start > 1f && !DirectIpGame.InGame()) { Error($"Couldn't join {ip}:{port}: the game ended the attempt (see its message)."); yield break; }
                yield return null;
            }
            if (!DirectIpGame.Accepted)
            {
                string msg = $"No answer from {ip}:{port} in {ConnectSeconds:F0} s. Check that the other PC typed 'host' and is in its world, and that UDP port {port} is open in its firewall (and forwarded on its router, over the internet).";
                Error(msg);
                try { DirectIpGame.Disconnect(); } catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Direct IP: stopping the join failed: " + e.Message); }
                float t1 = Time.realtimeSinceStartup;
                while (Safe(DirectIpGame.Settled) != null && Time.realtimeSinceStartup - t1 < 60f) yield return null;
                try { DirectIpGame.Prompt("Couldn't connect", msg); } catch { }
                yield break;
            }
            Print($"Connected to {ip}:{port}. Loading the host's world...");
            notice = $"Joined {host}:{port} over direct IP";
        }

        private static IEnumerator HostFlow(int port, int? slot, bool leave)
        {
            var ok = new Box();
            yield return ToMenu(leave, ok);
            if (!ok.Value) yield break;
            string busy = PortInUse(port);
            if (busy != null) { Error(busy); yield break; }
            int s = slot ?? DirectIpGame.CurrentSlot();
            yield return ActiveSlot(s, ok);
            if (!ok.Value) yield break;
            var tutorial = new Box();
            yield return Tutorial(tutorial, ok);
            if (!ok.Value) yield break;
            if (!SwitchNow(true, $"to host on port {port}", Error)) yield break;
            AutoRevert = true;
            Print($"Hosting save slot {s} over direct IP on UDP port {port}{(tutorial.Value ? " (the tutorial)" : "")}...");
            int binds = DirectIpGame.BindFailures();
            DirectIpGame.Host(port, tutorial.Value);
            float start = Time.realtimeSinceStartup;
            while (!DirectIpGame.Hosting() && Time.realtimeSinceStartup - start < 60f)
            {
                if (DirectIpGame.BindFailures() > binds) { Error($"UDP port {port} couldn't be opened (another program has it?). Try another port: host <port>."); yield break; }
                if (Time.realtimeSinceStartup - start > 2f && !DirectIpGame.InGame()) { Error("Hosting didn't start (see the game's message)."); yield break; }
                yield return null;
            }
            if (!DirectIpGame.Hosting()) { Error("Hosting didn't start within 60 s."); yield break; }
            var addresses = LocalAddresses();
            Print($"Hosting on UDP port {port}. Others type: connect <this PC's address>:{port}");
            Print(addresses.Count > 0
                ? "This PC's addresses: " + string.Join(", ", addresses.ToArray()) + ". Over the internet they need your public address, and UDP " + port + " forwarded to this PC."
                : "Over the internet others need your public address, and UDP " + port + " forwarded to this PC.");
            notice = $"Hosting over direct IP on UDP port {port}";
        }

        /// <summary>Back to a settled main menu, leaving an offline world first when asked.</summary>
        private static IEnumerator ToMenu(bool leave, Box ok)
        {
            ok.Value = false;
            if (leave)
            {
                Print("Leaving this world for the main menu first (the game saves it)...");
                DirectIpGame.LeaveToMenu();
                yield return new WaitForSecondsRealtime(1f);
            }
            float t0 = Time.realtimeSinceStartup;
            string why;
            while ((why = Safe(DirectIpGame.Settled)) != null)
            {
                if (Time.realtimeSinceStartup - t0 > (leave ? 120f : 10f)) { Error("The main menu isn't ready: " + why + "."); yield break; }
                yield return null;
            }
            ok.Value = true;
        }

        private static IEnumerator ActiveSlot(int slot, Box ok)
        {
            ok.Value = false;
            bool done = false;
            DirectIpGame.SetActiveSlot(slot, () => done = true);
            float t0 = Time.realtimeSinceStartup;
            while (!done && Time.realtimeSinceStartup - t0 < 30f) yield return null;
            if (!done) { Error($"Save slot {slot} didn't load within 30 s."); yield break; }
            ok.Value = true;
        }

        /// <summary>The game's tutorial question (only for a slot that hasn't done it). yes.Value: the player picked Yes.</summary>
        private static IEnumerator Tutorial(Box yes, Box ok)
        {
            ok.Value = false;
            int answer = 0;
            DirectIpGame.CheckTutorial(() => answer = 1, () => answer = 2);
            float t0 = Time.realtimeSinceStartup;
            while (answer == 0)
            {
                if (Time.realtimeSinceStartup - t0 > 600f) { Error("No answer to the tutorial question in 10 minutes."); yield break; }
                if (Safe(DirectIpGame.Settled) != null && Time.realtimeSinceStartup - t0 > 1f) { Error("The game left the main menu before the tutorial question was answered."); yield break; }
                yield return null;
            }
            yes.Value = answer == 1;
            ok.Value = true;
        }

        private sealed class Box { internal bool Value; }

        // ================================================================== the watcher

        /// <summary>
        /// Switches back to Steam lobbies once a game this feature started has ended and the main menu has settled (a second
        /// with nothing loading), and puts a line in the feed when that game's world is in.
        /// </summary>
        private static IEnumerator Watch()
        {
            float settledSince = -1f, waitingSince = -1f;
            string waitLogged = null;
            while (true)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                try
                {
                    if (notice != null && Net.LocalPlayers.Count > 0)
                    {
                        NotifyFeature.Show(plugin, Net.LocalPlayers[0], ModNotifyPlace.Feed, notice, new ModNotifyOptions { Seconds = 8f });
                        notice = null;
                    }
                    if (AutoRevert && !IsDirect() && BusyWith == null) AutoRevert = false;   // back already (a Steam invite, or by hand)
                    if (!AutoRevert || revertFailed || !IsDirect()) { settledSince = -1f; waitingSince = -1f; continue; }
                    string wait = BusyWith != null ? "busy with " + BusyWith : DirectIpGame.Settled();
                    if (wait != null)
                    {
                        // Logged once a wait has lasted 10 s, and again when its reason changes: a revert that never comes says why.
                        if (waitingSince < 0f) waitingSince = Time.realtimeSinceStartup;
                        else if (Time.realtimeSinceStartup - waitingSince > 10f && wait != waitLogged)
                        {
                            waitLogged = wait;
                            ModdingToolkitPlugin.LogSource?.LogInfo("Direct IP: back to Steam lobbies when the main menu is free; waiting: " + wait);
                        }
                        settledSince = -1f; continue;
                    }
                    waitingSince = -1f; waitLogged = null;
                    if (settledSince < 0f) { settledSince = Time.realtimeSinceStartup; continue; }
                    if (Time.realtimeSinceStartup - settledSince < 1f) continue;
                    settledSince = -1f;
                    notice = null;
                    if (SwitchNow(false, "after the direct-IP game", Error)) { AutoRevert = false; Print("Direct IP is over: back on Steam lobbies."); }
                    else revertFailed = true;   // logged; 'transport steam' can try again
                }
                catch (Exception e)
                {
                    revertFailed = true;
                    ModdingToolkitPlugin.LogSource?.LogError("Direct IP: the watcher failed: " + e);
                }
            }
        }

        // ================================================================== helpers

        private static bool SwitchNow(bool direct, string why, Action<string> error)
        {
            string err;
            string report = null;
            try { err = DirectIpGame.Switch(direct, why, out report); }
            catch (Exception e) { err = e.GetType().Name + ": " + e.Message; ModdingToolkitPlugin.LogSource?.LogError("Direct IP: the switch threw: " + e); }
            if (err != null) { error($"Couldn't switch to {(direct ? "direct IP" : "Steam lobbies")}: {err}"); return false; }
            LastSwap = report;
            ModdingToolkitPlugin.LogSource?.LogInfo("Direct IP: " + report);
            return true;
        }

        /// <summary>True when the toolkit's network manager is in direct mode.</summary>
        internal static bool IsDirect()
        {
            if (Off != null) return false;
            try { return DirectIpGame.IsDirect(); }
            catch { return false; }
        }

        /// <summary>A Steam invite took the game back to Steam lobbies (TransportProxy): say so in the console.</summary>
        private static void OnInviteSwitch(string message)
        {
            AutoRevert = false;
            notice = null;
            Print(message);
        }

        /// <summary>Null when this PC can open the UDP port, else why not.</summary>
        internal static string PortInUse(int port)
        {
            try
            {
                using (var u = new UdpClient(port)) { }
                return null;
            }
            catch (SocketException e) { return $"UDP port {port} is in use on this PC ({e.SocketErrorCode}). Try another port: host <port>."; }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogInfo($"Direct IP: couldn't test UDP port {port}: {e.Message}"); return null; }
        }

        private static Task<IPAddress[]> Lookup(string host)
        {
            try { return Dns.GetHostAddressesAsync(host); }
            catch (Exception e) { var t = new TaskCompletionSource<IPAddress[]>(); t.SetException(e); return t.Task; }
        }

        /// <summary>This PC's IPv4 addresses on the networks that are up (LAN first), for the host's message.</summary>
        internal static List<string> LocalAddresses()
        {
            var list = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var a in ni.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address) && !list.Contains(a.Address.ToString()))
                            list.Add(a.Address.ToString());
                }
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogInfo("Direct IP: listing this PC's addresses failed: " + e.Message); }
            if (list.Count == 0)
            {
                try
                {
                    foreach (var a in Dns.GetHostAddresses(Dns.GetHostName()))
                        if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !list.Contains(a.ToString())) list.Add(a.ToString());
                }
                catch { }
            }
            list.Sort((x, y) => Private(y).CompareTo(Private(x)));
            return list;
        }

        private static bool Private(string ip) => ip.StartsWith("192.168.", StringComparison.Ordinal) || ip.StartsWith("10.", StringComparison.Ordinal)
            || (ip.StartsWith("172.", StringComparison.Ordinal) && int.TryParse(ip.Split('.')[1], out int b) && b >= 16 && b <= 31);

        private static string Safe(Func<string> f)
        {
            try { return f(); }
            catch (Exception e) { return e.GetType().Name + ": " + e.Message; }
        }

        private static void Print(string text) => ConsoleFeature.Print("[direct IP] " + text);
        private static void Error(string text) => ConsoleFeature.PrintError("[direct IP] " + text);
    }
}
