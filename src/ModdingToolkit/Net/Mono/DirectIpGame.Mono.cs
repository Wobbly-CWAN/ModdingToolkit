// Steam build: the game half of the direct-IP commands (DirectIpFeature), on the toolkit's network manager (D97,
// CwanNetworkManager): a command switches it to direct mode, and the game's own Host and Join paths then reach its overrides.
// Net/Il2Cpp/DirectIpGame.Il2Cpp.cs has the same members and refuses. Evidence: docs/knowledge/multiplayer.md, "Direct IP
// from the console".
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;
using UnityEngine;
using UnityEngine.SceneManagement;

// Steam-only file (the Game Pass build compiles Net/Il2Cpp/DirectIpGame.Il2Cpp.cs instead): the private game fields here are
// real fields, so looking them up by name works.
#pragma warning disable CWAN006

namespace ModdingToolkit
{
    /// <summary>
    /// The commands' game calls: where the player is, the switch between Steam lobbies and direct IP (the toolkit's network
    /// manager's mode, <see cref="TransportProxy"/>), and hosting or joining through the game's own paths. The manager carries
    /// the Steam-layer patches a direct-IP game needs (the invite, rich presence, the lobby-data handler).
    /// </summary>
    internal static class DirectIpGame
    {
        private static FieldInfo wobblyPort, wobblyIp;
        private static FieldInfo clientPendScenes, serverLoadingHandles;
        private static FieldInfo disconnectOnceConnected;   // WobblyNetworkManager.bDisconnectOnceConnected
        private static Action<WobblyNetworkManager> baseJoin;
        private static string switchedBy;

        /// <summary>Set by the game's onClientConnected (this machine joined a host and was accepted).</summary>
        internal static bool Accepted;

        // ================================================================== setup

        /// <summary>Null when direct IP works here, else why not.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Install(ModdingToolkitPlugin plugin)
        {
            if (TransportProxy.Off != null)
                return GameInfo.Flavour == BuildFlavour.Steam
                    ? "Direct IP needs the toolkit's network manager, which is off: " + TransportProxy.Off + "."
                    : "Direct IP works on the Steam exe (Wobbly Life.exe) only for now (" + TransportProxy.Off + ").";
            var hawk = typeof(HawkNetworkManager);
            wobblyPort = Need(AccessTools.Field(typeof(WobblyNetworkManager), "port"), "WobblyNetworkManager.port");
            wobblyIp = Need(AccessTools.Field(typeof(WobblyNetworkManager), "ipAddress"), "WobblyNetworkManager.ipAddress");
            // Disconnect() while not connected sets it, and the next game that connects is dropped at once.
            disconnectOnceConnected = AccessTools.Field(typeof(WobblyNetworkManager), "bDisconnectOnceConnected");
            // Read when there; a build without one skips that check.
            clientPendScenes = AccessTools.Field(hawk, "clientPendScenes");
            serverLoadingHandles = AccessTools.Field(hawk, "serverLoadingHandles");
            var join = Need(AccessTools.DeclaredMethod(typeof(WobblyNetworkManager), "JoinServer", Type.EmptyTypes), "WobblyNetworkManager.JoinServer");
            // The base method, called without virtual dispatch: the Steam subclass's override is empty. It calls the
            // manager's JoinServer, which joins over direct IP in direct mode.
            baseJoin = AccessTools.MethodDelegate<Action<WobblyNetworkManager>>(join, null, false);
            WobblyNetworkManager.onClientConnected += OnClientConnected;
            return null;
        }

        private static T Need<T>(T member, string what) where T : class
            => member ?? throw new MissingMemberException("this game has no " + what);

        /// <summary>Null when the game's manager is the toolkit's (the commands can switch it), else why not.</summary>
        internal static string NotOurs()
        {
            if (!HawkNetworkManager.InstanceExists) return "the game's network isn't up yet";
            return TransportProxy.Active ? null : "the game's network manager is " + HawkNetworkManager.DefaultInstance.GetType().Name + ", not the toolkit's (another mod changed it?)";
        }

        // ================================================================== where the game is

        /// <summary>True when the manager is in direct mode (direct IP).</summary>
        internal static bool IsDirect() => TransportProxy.Current == TransportProxy.Mode.Direct;

        /// <summary>Where the player is, for the commands. Never creates the network manager.</summary>
        internal static DirectIpFeature.Spot Where(out string why)
        {
            why = null;
            if (!HawkNetworkManager.InstanceExists || !WobblyNetworkManager.InstanceExists || !UnitySingleton<GameInstance>.InstanceExists)
            { why = "the game's network isn't up yet"; return DirectIpFeature.Spot.Busy; }
            var m = HawkNetworkManager.DefaultInstance;
            if (m.IsOffline()) return DirectIpFeature.Spot.OfflineWorld;
            if (m.IsConnected())
            {
                why = IsDirect() ? (m.IsServer() ? "you're hosting a direct-IP game" : "you're in (or joining) a direct-IP game") : "you're in an online game";
                return DirectIpFeature.Spot.Online;
            }
            // WorldEvents.ActiveLoadScene: 1.0.0.3 and 0.9.6.5 report the main menu they boot into as Invaild.
            if (WorldEvents.ActiveLoadScene() != LoadScene.MainMenu || SceneManager.GetActiveScene().name != "MainMenu") { why = "the game is loading"; return DirectIpFeature.Spot.Busy; }
            if (Loading()) { why = "the game is loading"; return DirectIpFeature.Spot.Busy; }
            if (WobblyNetworkManager.Instance.GetServerType() != WobblyNetworkManager.ServerType.None) { why = "the game is starting a game"; return DirectIpFeature.Spot.Busy; }
            return DirectIpFeature.Spot.Menu;
        }

        private static bool Loading()
        {
            try { return UnitySingleton<UILoadingCanvas>.InstanceExists && UnitySingleton<UILoadingCanvas>.Instance.IsShowingLoading(); }
            catch { return false; }
        }

        /// <summary>Null when the transport can be switched now (the main menu, no game, nothing loading), else why not.</summary>
        internal static string Settled()
        {
            var spot = Where(out string why);
            if (spot == DirectIpFeature.Spot.OfflineWorld) return "you're in a world";
            if (spot != DirectIpFeature.Spot.Menu) return why;
            var m = HawkNetworkManager.DefaultInstance;
            if (Count(clientPendScenes, m) > 0 && !DropStalePendScenes(m)) return "the transport is still loading scenes";
            // The manager's own handle doesn't count here: its ServerLoading coroutine starts again on the way back to the main
            // menu and, offline, waits for a flush that never comes, so the handle stays (vanilla behaviour, harmless there).
            // Other handles (a mod scene, an arcade game) do.
            if (OtherHandles(m) > 0) return "the transport is still loading a world";
            return null;
        }

        private static int Count(FieldInfo f, object o) => f != null && f.GetValue(o) is ICollection c ? c.Count : 0;

        /// <summary>
        /// Scene loads a client queued from the server, left after the game ended: on the main menu with no connection nothing
        /// will process them (the list drains only while connected). 1.1 and later clear the list at the disconnect; 0.9.6.5
        /// keeps what arrived around it, which held the switch back forever. Cleared as the newer game's disconnect does; true
        /// when the list is empty now.
        /// </summary>
        private static bool DropStalePendScenes(HawkNetworkManager m)
        {
            if (m.IsConnected() || !(clientPendScenes?.GetValue(m) is IList l)) return false;
            var what = new List<string>();
            foreach (var x in l)
            {
                string s = "?";
                try
                {
                    var t = x.GetType();
                    bool load = t.GetField("bLoad", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(x) is bool b && b;
                    var data = t.GetField("sceneData", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(x);
                    var path = data?.GetType().GetMethod("GetPathRaw", Type.EmptyTypes)?.Invoke(data, null) as string;
                    s = (load ? "load " : "unload ") + (path ?? "?");
                }
                catch { }
                what.Add(s);
            }
            l.Clear();
            ModdingToolkitPlugin.LogSource?.LogInfo("Direct IP: dropped " + what.Count + " scene change(s) the game left queued after the game ended: " + string.Join(", ", what));
            return true;
        }

        private static int OtherHandles(HawkNetworkManager m)
        {
            if (serverLoadingHandles == null || !(serverLoadingHandles.GetValue(m) is List<object> l)) return 0;
            int n = 0;
            foreach (var h in l) if (!(h is HawkNetworkManager)) n++;
            return n;
        }

        // ================================================================== the switch

        /// <summary>
        /// Switches to direct IP (true) or back to Steam lobbies. Null when done (or nothing to do), else why not. Only when
        /// <see cref="Settled"/> is null: the manager stays, only its mode changes.
        /// </summary>
        internal static string Switch(bool direct, string by, out string report)
        {
            report = null;
            string not = NotOurs();
            if (not != null) return not;
            var want = direct ? TransportProxy.Mode.Direct : TransportProxy.Mode.Native;
            if (TransportProxy.Current == want) { report = "already " + want; return null; }
            string notNow = Settled();
            if (notNow != null) return "not now: " + notNow;
            string err = TransportProxy.SetMode(want, by);
            if (err != null) return err;
            if (direct) SetPort(DirectIpArgs.DefaultPort);
            switchedBy = by;
            report = (direct ? "Steam lobbies -> direct IP" : "direct IP -> Steam lobbies") + " (" + by + ")";
            return null;
        }

        /// <summary>How many direct-IP hosts couldn't open their port so far (a host command compares before and after).</summary>
        internal static int BindFailures() => HawkNetworkManager.InstanceExists && HawkNetworkManager.DefaultInstance is CwanNetworkManager c ? c.DirectBindFailures : 0;

        // ================================================================== game calls

        /// <summary>What the pause menu's Quit does: leave the game (the game saves) and load the main menu.</summary>
        internal static void LeaveToMenu()
        {
            Disconnect();
            UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu);
        }

        /// <summary>Ends a game or a join. Only while connected: the game's Disconnect otherwise arms a flag that drops the next
        /// game the moment it connects.</summary>
        internal static void Disconnect()
        {
            if (!WobblyNetworkManager.InstanceExists || !HawkNetworkManager.InstanceExists) return;
            if (HawkNetworkManager.DefaultInstance.IsConnected()) WobblyNetworkManager.Instance.Disconnect();
        }

        /// <summary>The save slot the game has active, else the one it played last (1 on a new install).</summary>
        internal static int CurrentSlot()
        {
            if (!SaveGameManager.InstanceExists) return 1;
            var sgm = SaveGameManager.InstanceRaw;
            var active = sgm.GetActiveSlotData();
            if (active != null) { int s = active.GetSaveSlot(); if (s >= 1 && s <= DirectIpArgs.MaxSlot) return s; }
            var info = sgm.GetSaveInfoData();
            return info != null && info.lastLoadedSlot >= 1 && info.lastLoadedSlot <= DirectIpArgs.MaxSlot ? info.lastLoadedSlot : 1;
        }

        internal static void SetActiveSlot(int slot, Action done) => SaveGameManager.Instance.SetActiveSlot(_ => done(), slot);

        /// <summary>The game's own question (only asked when the slot hasn't done the tutorial).</summary>
        internal static void CheckTutorial(Action yes, Action no) => UnitySingleton<GameInstance>.Instance.CheckTutorial(yes, no);

        /// <summary>What the game's own join does on Yes: the tutorial, offline.</summary>
        internal static void PlayTutorialOffline() => UnitySingleton<GameInstance>.Instance.Play(false, LoadScene.WobblyIsland, WobblyNetworkFilter.Game, true);

        internal static void SetPort(int port)
        {
            if (WobblyNetworkManager.InstanceExists) WobblyNetworkManager.Instance.SetPort((ushort)port);
        }

        /// <summary>Hosts the active slot's last world online on the port (the manager is in direct mode by now): the game's own
        /// Host path, whose Steam layer calls the manager's HostServer.</summary>
        internal static void Host(int port, bool tutorial)
        {
            SetPort(port);
            if (WobblyNetworkManager.InstanceExists) disconnectOnceConnected?.SetValue(WobblyNetworkManager.Instance, false);   // the Steam layer's HostServer doesn't clear it
            UnitySingleton<GameInstance>.Instance.Play(true, LastScene(), WobblyNetworkFilter.Game, tutorial);
        }

        private static LoadScene LastScene()
        {
            try { return LastSceneGame(); }
            catch (Exception) { return LoadScene.WobblyIsland; }   // 0.9.6.5 has no such call; its Host button hosts the island
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static LoadScene LastSceneGame() => SaveGameManager.InstanceRaw.GetLastLoadedScene();

        internal static void Join(string ip, int port)
        {
            Accepted = false;
            var w = WobblyNetworkManager.Instance;
            disconnectOnceConnected?.SetValue(w, false);   // HostServer clears it, JoinServer doesn't
            w.SetIpAddress(ip);
            w.SetPort((ushort)port);
            baseJoin(w);
        }

        /// <summary>True once this machine hosts a direct-IP game (the server is up, not offline play).</summary>
        internal static bool Hosting()
        {
            if (!HawkNetworkManager.InstanceExists || !IsDirect()) return false;
            var m = HawkNetworkManager.DefaultInstance;
            return m.IsConnected() && m.IsServer() && !m.IsOffline();
        }

        /// <summary>True while the game is starting or in a game (any transport).</summary>
        internal static bool InGame()
        {
            if (HawkNetworkManager.InstanceExists && HawkNetworkManager.DefaultInstance.IsConnected()) return true;
            return WobblyNetworkManager.InstanceExists && WobblyNetworkManager.Instance.GetServerType() != WobblyNetworkManager.ServerType.None;
        }

        internal static void Prompt(string title, string text)
        {
            if (!UnitySingleton<UIPromptsCanvas>.InstanceExists) return;
            UnitySingleton<UIPromptsCanvas>.Instance.ShowGenericPrompt(title, text, new PromptButtonAction("OK", null));
        }

        /// <summary>One line for the transport command.</summary>
        internal static string Describe()
        {
            if (!HawkNetworkManager.InstanceExists) return "Transport: none yet (the game's network isn't up)";
            var m = HawkNetworkManager.DefaultInstance;
            if (!IsDirect()) return $"Transport: Steam lobbies ({m.GetType().Name}, native mode)";
            string state;
            int port = 0; string ip = null;
            try { port = Convert.ToInt32(wobblyPort.GetValue(WobblyNetworkManager.Instance)); ip = wobblyIp.GetValue(WobblyNetworkManager.Instance) as string; } catch { }
            if (m.IsConnected() && m.IsServer() && !m.IsOffline()) state = "hosting on UDP port " + port;
            else if (m.IsConnected() && !m.IsOffline()) state = $"in {ip}:{port}'s game";
            else if (m.IsOffline()) state = "playing offline";
            else state = "not in a game";
            return $"Transport: direct IP ({m.GetType().Name}, direct mode, switched {switchedBy ?? "at start"}), {state}";
        }

        private static void OnClientConnected() => Accepted = true;

        // ================================================================== tests (KitProbe)

        /// <summary>For the self-test: the manager, its mode, its registered prefabs and event subscribers, and who holds it,
        /// so a switch can be checked to have left the game's wiring alone.</summary>
        internal static string Fingerprint()
        {
            if (!HawkNetworkManager.InstanceExists) return "none";
            var m = HawkNetworkManager.DefaultInstance;
            int prefabs = 0, raw = 0, subs = 0;
            var f1 = AccessTools.Field(typeof(HawkNetworkManager), "registeredNetworkBehavioursDic");
            var f2 = AccessTools.Field(typeof(HawkNetworkManager), "registeredNetworkBehavioursDicRaw");
            if (f1?.GetValue(m) is ICollection c1) prefabs = c1.Count;
            if (f2?.GetValue(m) is ICollection c2) raw = c2.Count;
            foreach (var f in typeof(HawkNetworkManager).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (typeof(Delegate).IsAssignableFrom(f.FieldType) && f.GetValue(m) is Delegate d) subs += d.GetInvocationList().Length;
            bool wobbly = WobblyNetworkManager.InstanceExists && ReferenceEquals(AccessTools.Field(typeof(WobblyNetworkManager), "networkManager").GetValue(WobblyNetworkManager.Instance), m);
            bool game = UnitySingleton<GameInstance>.InstanceExists && ReferenceEquals(AccessTools.Field(typeof(GameInstance), "networkManager").GetValue(UnitySingleton<GameInstance>.Instance), m);
            int managers = Resources.FindObjectsOfTypeAll(typeof(HawkNetworkManager)).Length;
            return $"{m.GetType().Name} mode={TransportProxy.Current} prefabs={prefabs}+{raw} subscribers={subs} wobbly={wobbly} gameinstance={game} managers={managers} wobblytype={(WobblyNetworkManager.InstanceExists ? WobblyNetworkManager.Instance.GetType().Name : "none")}";
        }
    }
}
