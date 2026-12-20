// Steam build: the game half of the direct-IP commands (DirectIpFeature). Net/Il2Cpp/DirectIpGame.Il2Cpp.cs has the same
// members and refuses. Evidence and design: docs/knowledge/multiplayer.md, "Direct IP from the console".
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
    /// Swaps the game's network transport while it runs, on the main menu, outside a game: Steam lobbies
    /// (SteamP2PNetworkManager) to direct IP (LiteNetworkManager, LiteNetLib over UDP) and back.
    /// <para>
    /// HawkNetworkManager is one MonoBehaviour singleton, and its type is the transport. The game made it once, at start, and
    /// wired it up: WobblyNetworkManager subscribed to its events and set its authenticator, PersistentContentManager
    /// registered every network prefab, RichPresenceManager and ModManagerHandler subscribed, and GameInstance,
    /// WobblyNetworkManager, HawkMasterTransformSync and HawkNetworkBehaviour (a static) keep a reference. So the swap
    /// carries the base class's state over instead of building it again: every instance field HawkNetworkManager declares
    /// (the events, the prefab registry, the scene lists, the authenticator...) is copied from the old component to the new
    /// one, except the worker thread and its lock, which belong to the new one's Awake. Then every field that pointed at
    /// the old component is pointed at the new one. WobblyNetworkManagerSteam stays: destroying it would also destroy its
    /// HawkMasterTransformSync, which HawkTransformSync caches in a static once a world has loaded.
    /// </para>
    /// <para>
    /// Under direct IP the Steam layer needs three patches: its HostServer override hard-casts to the Steam transport (it
    /// runs the base method instead), its Steam-invite handler would too (refused with a prompt), and RichPresenceManager's
    /// connect handler casts (skipped). LiteNetworkManager calls every player "Developer": it gets the Steam name instead.
    /// </para>
    /// </summary>
    internal static class DirectIpGame
    {
        private const string HarmonyId = ModdingToolkitPlugin.PluginGuid + ".directip";

        private static FieldInfo mInstance, mShuttingDown;
        private static FieldInfo wobblyPort, wobblyIp;
        private static FieldInfo liteSocket, liteIsServer;
        private static FieldInfo registering, clientPendScenes, serverLoadingHandles, serverSceneLoadingFlag;
        private static FieldInfo objectManager;   // HawkNetworkObject.networkManager
        private static FieldInfo disconnectOnceConnected;   // WobblyNetworkManager.bDisconnectOnceConnected
        private static MethodInfo registerBatch;  // HawkNetworkManager.RegisterSceneNetworkBehavioursBatch
        private static Action<WobblyNetworkManager, LoadScene?, int> baseHost;
        private static Action<WobblyNetworkManager> baseJoin;
        private static readonly HashSet<string> NotCopied = new HashSet<string>
        {
            // the new component's own worker thread (started in its Awake), the lock it waits on and its queue
            "sortNetworkBehavioursThread", "threadSortNetworkBehavioursLock", "threadSortDatas",
            // per-connection send queues, empty outside a game; the new Awake made fresh ones
            "queuedPackets",
            // a coroutine handle of the old component (only set while a server loads a scene)
            "serverActiveSceneFinishedCoroutine",
        };
        private static List<FieldInfo> copied, delegates;
        private static List<KeyValuePair<FieldInfo, Type>> refFields;   // fields of type HawkNetworkManager anywhere
        private static string steamName;
        private static string swappedBy;

        /// <summary>Set by the game's onClientConnected (this machine joined a host and was accepted).</summary>
        internal static bool Accepted;

        // ================================================================== setup

        /// <summary>Null when direct IP works here (patches in place), else why not.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Install(ModdingToolkitPlugin plugin)
        {
            var flavour = GameInfo.Flavour;
            if (flavour == BuildFlavour.Eos)
                return "Direct IP works on the Steam exe (Wobbly Life.exe) only for now; this is the Crossplay exe (Wobbly Life_EOS.exe).";
            if (flavour != BuildFlavour.Steam) return "Direct IP works on the Steam exe (Wobbly Life.exe) only for now; this game wasn't recognised as it.";
            var steamWobbly = AccessTools.TypeByName("WobblyNetworkManagerSteam");
            if (steamWobbly == null || !typeof(WobblyNetworkManager).IsAssignableFrom(steamWobbly)) return "this game has no WobblyNetworkManagerSteam.";
            if (typeof(SteamP2PNetworkManager).BaseType != typeof(HawkNetworkManager))
                return "this game's Steam transport isn't the Steam exe's (it sits on another transport).";

            var hawk = typeof(HawkNetworkManager);
            mInstance = Need(AccessTools.Field(hawk, "m_Instance"), "HawkNetworkManager.m_Instance");
            mShuttingDown = Need(AccessTools.Field(hawk, "m_ShuttingDown"), "HawkNetworkManager.m_ShuttingDown");
            wobblyPort = Need(AccessTools.Field(typeof(WobblyNetworkManager), "port"), "WobblyNetworkManager.port");
            wobblyIp = Need(AccessTools.Field(typeof(WobblyNetworkManager), "ipAddress"), "WobblyNetworkManager.ipAddress");
            liteSocket = Need(AccessTools.Field(typeof(LiteNetworkManager), "socket"), "LiteNetworkManager.socket");
            liteIsServer = Need(AccessTools.Field(typeof(LiteNetworkManager), "bIsServer"), "LiteNetworkManager.bIsServer");
            objectManager = Need(AccessTools.Field(typeof(HawkNetworkObject), "networkManager"), "HawkNetworkObject.networkManager");
            // Disconnect() while not connected sets it, and the next game that connects is dropped at once; a join clears it.
            disconnectOnceConnected = AccessTools.Field(typeof(WobblyNetworkManager), "bDisconnectOnceConnected");
            // Read when there; a build without one skips that check (logged).
            registering = AccessTools.Field(hawk, "registeringSceneBehavioursInstances");
            clientPendScenes = AccessTools.Field(hawk, "clientPendScenes");
            serverLoadingHandles = AccessTools.Field(hawk, "serverLoadingHandles");
            serverSceneLoadingFlag = AccessTools.Field(hawk, "bIsServerActiveSceneLoading");
            registerBatch = AccessTools.DeclaredMethod(hawk, "RegisterSceneNetworkBehavioursBatch",
                new[] { typeof(List<HawkNetworkBehaviour>), typeof(int), typeof(int?), typeof(HawkProcessSceneNetworkBehaviours) });
            if (registering == null || registerBatch == null)
                ModdingToolkitPlugin.LogSource?.LogInfo("Direct IP: this game has no scene-registration list to carry over; that check is skipped.");

            var host = Need(AccessTools.DeclaredMethod(typeof(WobblyNetworkManager), "HostServer", new[] { typeof(LoadScene?), typeof(int) }), "WobblyNetworkManager.HostServer");
            var join = Need(AccessTools.DeclaredMethod(typeof(WobblyNetworkManager), "JoinServer", Type.EmptyTypes), "WobblyNetworkManager.JoinServer");
            // The base methods, called without virtual dispatch: the Steam subclass overrides both (HostServer casts to the
            // Steam transport, JoinServer is empty). Another mod's patch on the base (HostTools' cap) still runs.
            baseHost = AccessTools.MethodDelegate<Action<WobblyNetworkManager, LoadScene?, int>>(host, null, false);
            baseJoin = AccessTools.MethodDelegate<Action<WobblyNetworkManager>>(join, null, false);

            var steamHost = Need(AccessTools.DeclaredMethod(steamWobbly, "HostServer", new[] { typeof(LoadScene?), typeof(int) }), "WobblyNetworkManagerSteam.HostServer");
            var invite = Need(AccessTools.DeclaredMethod(steamWobbly, "OnSteamJoinRequested"), "WobblyNetworkManagerSteam.OnSteamJoinRequested");
            var presence = Need(AccessTools.DeclaredMethod(typeof(RichPresenceManager), "OnConnectToServer"), "RichPresenceManager.OnConnectToServer");
            var name = Need(AccessTools.DeclaredMethod(typeof(LiteNetworkManager), "GetMyPlayerName"), "LiteNetworkManager.GetMyPlayerName");
            var bindFailed = Need(AccessTools.DeclaredMethod(hawk, "OnServerBindFailed"), "HawkNetworkManager.OnServerBindFailed");

            ScanFields();
            var h = new Harmony(HarmonyId);
            h.Patch(steamHost, prefix: new HarmonyMethod(typeof(DirectIpGame), nameof(SteamHostPrefix)));
            h.Patch(invite, prefix: new HarmonyMethod(typeof(DirectIpGame), nameof(SteamInvitePrefix)));
            h.Patch(presence, prefix: new HarmonyMethod(typeof(DirectIpGame), nameof(RichPresencePrefix)));
            h.Patch(name, postfix: new HarmonyMethod(typeof(DirectIpGame), nameof(PlayerNamePostfix)));
            h.Patch(bindFailed, postfix: new HarmonyMethod(typeof(DirectIpGame), nameof(BindFailedPostfix)));
            WobblyNetworkManager.onClientConnected += OnClientConnected;
            return null;
        }

        private static T Need<T>(T member, string what) where T : class
            => member ?? throw new MissingMemberException("this game has no " + what);

        /// <summary>The fields the swap copies, the delegate fields it clears on the old component, and every field anywhere
        /// that can hold a HawkNetworkManager (scanned once: the assemblies don't change while the game runs).</summary>
        private static void ScanFields()
        {
            copied = new List<FieldInfo>();
            delegates = new List<FieldInfo>();
            foreach (var f in typeof(HawkNetworkManager).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (typeof(Delegate).IsAssignableFrom(f.FieldType)) delegates.Add(f);
                if (!NotCopied.Contains(f.Name)) copied.Add(f);
            }
            refFields = new List<KeyValuePair<FieldInfo, Type>>();
            var hawkAsm = typeof(HawkNetworkManager).Assembly;
            var hawkName = hawkAsm.GetName().Name;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (asm.IsDynamic) continue;
                    bool uses = asm == hawkAsm;
                    if (!uses) foreach (var r in asm.GetReferencedAssemblies()) if (r.Name == hawkName) { uses = true; break; }
                    if (!uses) continue;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException e) { types = e.Types; }
                    foreach (var t in types)
                    {
                        if (t == null || t.ContainsGenericParameters) continue;
                        FieldInfo[] fs;
                        try { fs = t.GetFields(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                        catch { continue; }
                        foreach (var f in fs)
                        {
                            if (f.IsLiteral || !typeof(HawkNetworkManager).IsAssignableFrom(f.FieldType)) continue;
                            if (f.DeclaringType == typeof(HawkNetworkManager) && f.Name == "m_Instance") continue;   // the swap sets it
                            if (!f.IsStatic && !typeof(UnityEngine.Object).IsAssignableFrom(t) && t != typeof(HawkNetworkObject)) continue;
                            refFields.Add(new KeyValuePair<FieldInfo, Type>(f, t));
                        }
                    }
                }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogInfo($"Direct IP: skipped scanning {asm.GetName().Name}: {e.Message}"); }
            }
            var names = new List<string>();
            foreach (var kv in refFields) names.Add(kv.Value.Name + "." + kv.Key.Name + (kv.Key.IsStatic ? " (static)" : ""));
            ModdingToolkitPlugin.LogSource?.LogInfo($"Direct IP: ready. Copies {copied.Count} transport fields; watches {refFields.Count} fields that hold the transport: {string.Join(", ", names.ToArray())}");
        }

        // ================================================================== where the game is

        internal static bool IsLite() => HawkNetworkManager.InstanceExists && HawkNetworkManager.DefaultInstance is LiteNetworkManager;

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
                why = m is LiteNetworkManager ? (m.IsServer() ? "you're hosting a direct-IP game" : "you're in (or joining) a direct-IP game") : "you're in an online game";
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

        /// <summary>Null when the transport can be swapped now (the main menu, no game, nothing loading), else why not.</summary>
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
        /// keeps what arrived around it, which held the swap back forever. Cleared as the newer game's disconnect does; true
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

        /// <summary>The old manager's own loading handles came over with the list; its coroutine is gone, so they'd never be
        /// removed, and the next hosted game would start counting at 2 (its "server is loading" message never sent).</summary>
        private static void DropOldHandles(HawkNetworkManager neu)
        {
            if (serverLoadingHandles == null || !(serverLoadingHandles.GetValue(neu) is List<object> l)) return;
            int n = l.RemoveAll(h => h is HawkNetworkManager);
            if (n > 0 && l.Count == 0 && serverSceneLoadingFlag != null) serverSceneLoadingFlag.SetValue(neu, false);
        }

        // ================================================================== the swap

        /// <summary>
        /// Swaps to direct IP (true) or back to Steam lobbies. Null when done (or nothing to do), else why not; the report
        /// says what moved. Only when <see cref="Settled"/> is null.
        /// </summary>
        internal static string Swap(bool toLite, string by, out string report)
        {
            report = null;
            var target = toLite ? typeof(LiteNetworkManager) : typeof(SteamP2PNetworkManager);
            if (!HawkNetworkManager.InstanceExists) return "the game's network manager doesn't exist yet";
            var old = HawkNetworkManager.DefaultInstance;
            if (old.GetType() == target) { report = "already " + target.Name; return null; }
            string notNow = Settled();
            if (notNow != null) return "not now: " + notNow;
            var oldType = old.GetType();
            if (toLite) { try { steamName = old.GetMyPlayerName(); } catch { steamName = null; } }

            var values = new object[copied.Count];
            for (int i = 0; i < copied.Count; i++) values[i] = copied[i].GetValue(old);
            // Its OnDestroy calls Disconnect, which raises onDisconnect (the game would reload the main menu and save) and
            // onActiveSceneChangingFinished: the subscribers move to the new component, so the old one raises nothing.
            foreach (var f in delegates) f.SetValue(old, null);
            // In-flight scene registrations are coroutines on the old component; they restart on the new one below.
            var pending = registering != null && registering.GetValue(old) is List<KeyValuePair<int, int>> reg ? new List<KeyValuePair<int, int>>(reg) : new List<KeyValuePair<int, int>>();

            string warning = null;
            // The game makes it on a GameObject of its own (DefaultInstance); if it ever shares one, only the component goes.
            var go = old.gameObject;
            bool own = go.GetComponents<Component>().Length <= 2;
            try { if (own) UnityEngine.Object.DestroyImmediate(go); else UnityEngine.Object.DestroyImmediate(old); }
            catch (Exception e) { warning = $"destroying the {oldType.Name} threw {e.GetType().Name}: {e.Message}"; }

            var neu = Create(target, values, out string err);
            if (neu == null)
            {
                // Never leave the game without a network manager: put the old type back with the same state.
                var back = Create(oldType, values, out string err2);
                Rewire(old, back, pending);
                return $"making the {target.Name} failed ({err}); {(back != null ? "kept " + oldType.Name : "and putting the " + oldType.Name + " back failed too: " + err2)}";
            }
            DropOldHandles(neu);
            string moved = Rewire(old, neu, pending);
            if (toLite) SetPort(DirectIpArgs.DefaultPort);
            swappedBy = by;
            report = $"{oldType.Name} -> {target.Name}: {copied.Count} fields carried over; {moved}";
            ModdingToolkitPlugin.LogSource?.LogInfo("Direct IP: swapped the transport (" + by + "): " + report + (warning != null ? "; " + warning : ""));
            return null;
        }

        private static HawkNetworkManager Create(Type t, object[] values, out string err)
        {
            err = null;
            try
            {
                mShuttingDown.SetValue(null, false);   // the old one's OnDestroy set it, which stops DefaultInstance making one
                mInstance.SetValue(null, null);
                HawkNetworkManager.HawkNetworkManagerType = t;
                var neu = HawkNetworkManager.DefaultInstance;   // Awake (fresh thread, send queues), OnEnable (scene events)
                if (neu == null || neu.GetType() != t) { err = "the game made " + (neu == null ? "nothing" : neu.GetType().Name); return null; }
                for (int i = 0; i < copied.Count; i++) copied[i].SetValue(neu, values[i]);
                return neu;
            }
            catch (Exception e) { err = e.GetType().Name + ": " + e.Message; return null; }
        }

        /// <summary>Points every field that held <paramref name="old"/> at <paramref name="neu"/> and restarts the old
        /// component's scene registrations. Returns a summary.</summary>
        private static string Rewire(HawkNetworkManager old, HawkNetworkManager neu, List<KeyValuePair<int, int>> pending)
        {
            if (neu == null) return "nothing rewired";
            var counts = new Dictionary<string, int>();
            void Moved(string what) { counts.TryGetValue(what, out int n); counts[what] = n + 1; }
            foreach (var kv in refFields)
            {
                var f = kv.Key; var t = kv.Value;
                try
                {
                    if (!f.FieldType.IsInstanceOfType(neu)) continue;
                    if (f.IsStatic)
                    {
                        if (ReferenceEquals(f.GetValue(null), old)) { f.SetValue(null, neu); Moved(t.Name + "." + f.Name); }
                        continue;
                    }
                    if (t == typeof(HawkNetworkObject)) continue;   // below
                    foreach (var o in Resources.FindObjectsOfTypeAll(t))
                        if (ReferenceEquals(f.GetValue(o), old)) { f.SetValue(o, neu); Moved(t.Name + "." + f.Name); }
                }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning($"Direct IP: moving {t.Name}.{f.Name} failed: {e.Message}"); }
            }
            // Network objects aren't Unity objects: reach them through the manager's lists and the behaviours that own them.
            try
            {
                var seen = new HashSet<HawkNetworkObject>();
                foreach (var o in neu.GetNetworkObjects()) seen.Add(o);
                foreach (var o in neu.GetPendNetworkObjects()) seen.Add(o);
                foreach (HawkNetworkBehaviour b in Resources.FindObjectsOfTypeAll(typeof(HawkNetworkBehaviour)))
                    if (b != null && b.networkObject != null) seen.Add(b.networkObject);
                foreach (var o in seen)
                    if (o != null && ReferenceEquals(objectManager.GetValue(o), old)) { objectManager.SetValue(o, neu); Moved("HawkNetworkObject.networkManager"); }
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Direct IP: moving the network objects' manager failed: " + e.Message); }

            int restarted = 0, dropped = 0;
            if (pending.Count > 0 && registering != null && registering.GetValue(neu) is List<KeyValuePair<int, int>> list)
            {
                foreach (var kv in pending)
                {
                    var process = SceneProcess(kv.Key);
                    if (process != null && registerBatch != null)
                    {
                        try
                        {
                            neu.StartCoroutine((IEnumerator)registerBatch.Invoke(neu, new object[] { process.GetBehaviours(), kv.Key, (int?)kv.Value, process }));
                            restarted++;
                            continue;
                        }
                        catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Direct IP: restarting a scene registration failed: " + e.Message); }
                    }
                    list.Remove(kv);
                    dropped++;
                }
            }
            var parts = new List<string>();
            int total = 0;
            foreach (var kv in counts) { parts.Add(kv.Key + (kv.Value > 1 ? " x" + kv.Value : "")); total += kv.Value; }
            string s = $"{total} references moved ({(parts.Count > 0 ? string.Join(", ", parts.ToArray()) : "none")})";
            if (restarted + dropped > 0) s += $"; scene registrations: {restarted} restarted, {dropped} dropped";
            return s;
        }

        private static HawkProcessSceneNetworkBehaviours SceneProcess(int sceneHash)
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || scene.path.GetHashCode() != sceneHash) continue;
                foreach (var root in scene.GetRootGameObjects())
                    if (root.TryGetComponent<HawkProcessSceneNetworkBehaviours>(out var p)) return p;
            }
            return null;
        }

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

        /// <summary>Hosts the active slot's last world online on the port (the transport is direct IP by now).</summary>
        internal static void Host(int port, bool tutorial)
        {
            SetPort(port);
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
            if (!HawkNetworkManager.InstanceExists) return false;
            var m = HawkNetworkManager.DefaultInstance;
            return m is LiteNetworkManager && m.IsConnected() && m.IsServer() && !m.IsOffline();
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
            if (!(m is LiteNetworkManager)) return $"Transport: Steam lobbies ({m.GetType().Name})";
            string state;
            int port = 0; string ip = null;
            try { port = Convert.ToInt32(wobblyPort.GetValue(WobblyNetworkManager.Instance)); ip = wobblyIp.GetValue(WobblyNetworkManager.Instance) as string; } catch { }
            if (m.IsConnected() && m.IsServer() && !m.IsOffline()) state = "hosting on UDP port " + port;
            else if (m.IsConnected() && !m.IsOffline()) state = $"in {ip}:{port}'s game";
            else if (m.IsOffline()) state = "playing offline";
            else state = "not in a game";
            return $"Transport: direct IP (LiteNetworkManager, switched {swappedBy ?? "at start"}), {state}";
        }

        // ================================================================== patches

        /// <summary>WobblyNetworkManagerSteam.HostServer casts the transport to SteamP2PNetworkManager: over direct IP the base
        /// method runs instead, which hosts on WobblyNetworkManager's port.</summary>
        private static bool SteamHostPrefix(WobblyNetworkManager __instance, LoadScene? scene, int maxPlayers)
        {
            try
            {
                if (!IsLite()) return true;
                baseHost(__instance, scene, maxPlayers);
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("Direct IP: hosting failed: " + e); }
            return false;
        }

        /// <summary>A Steam invite needs the Steam transport (JoinLobby casts to it): refused while direct IP is on.</summary>
        private static bool SteamInvitePrefix()
        {
            try
            {
                if (!IsLite()) return true;
                DirectIpFeature.SteamInviteRefused();
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("Direct IP: the invite handler failed: " + e); }
            return false;
        }

        /// <summary>RichPresenceManager's connect handler casts the transport to SteamP2PNetworkManager; a throw there would
        /// stop the connect handlers after it.</summary>
        private static bool RichPresencePrefix() => !IsLite();

        /// <summary>LiteNetworkManager names every player "Developer": the Steam name read before the swap instead.</summary>
        private static void PlayerNamePostfix(ref string __result)
        {
            if (!string.IsNullOrEmpty(steamName)) __result = steamName;
        }

        /// <summary>
        /// LiteNetworkManager.HostServer keeps its socket when the port can't be bound, so the game would think it's still
        /// connected and never host again. Close it (the game's own OnServerBindFailed has already reset the rest).
        /// </summary>
        private static void BindFailedPostfix(HawkNetworkManager __instance)
        {
            try
            {
                if (!(__instance is LiteNetworkManager lite)) return;
                (liteSocket.GetValue(lite) as LiteNetLib.NetManager)?.Stop();
                liteSocket.SetValue(lite, null);
                liteIsServer.SetValue(lite, false);
                DirectIpFeature.BindFailed();
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("Direct IP: cleaning up after the failed bind failed: " + e); }
        }

        private static void OnClientConnected() => Accepted = true;

        // ================================================================== tests (KitProbe)

        /// <summary>For the self-test: how many prefabs the transport has registered, and its event subscribers, so a swap can be
        /// checked to have carried them over.</summary>
        internal static string Fingerprint()
        {
            if (!HawkNetworkManager.InstanceExists) return "none";
            var m = HawkNetworkManager.DefaultInstance;
            int prefabs = 0, raw = 0, subs = 0;
            var f1 = AccessTools.Field(typeof(HawkNetworkManager), "registeredNetworkBehavioursDic");
            var f2 = AccessTools.Field(typeof(HawkNetworkManager), "registeredNetworkBehavioursDicRaw");
            if (f1?.GetValue(m) is ICollection c1) prefabs = c1.Count;
            if (f2?.GetValue(m) is ICollection c2) raw = c2.Count;
            foreach (var f in delegates) if (f.GetValue(m) is Delegate d) subs += d.GetInvocationList().Length;
            bool wobbly = WobblyNetworkManager.InstanceExists && ReferenceEquals(AccessTools.Field(typeof(WobblyNetworkManager), "networkManager").GetValue(WobblyNetworkManager.Instance), m);
            bool game = UnitySingleton<GameInstance>.InstanceExists && ReferenceEquals(AccessTools.Field(typeof(GameInstance), "networkManager").GetValue(UnitySingleton<GameInstance>.Instance), m);
            int managers = Resources.FindObjectsOfTypeAll(typeof(HawkNetworkManager)).Length;
            return $"{m.GetType().Name} prefabs={prefabs}+{raw} subscribers={subs} wobbly={wobbly} gameinstance={game} managers={managers} wobblytype={(WobblyNetworkManager.InstanceExists ? WobblyNetworkManager.Instance.GetType().Name : "none")}";
        }
    }
}
