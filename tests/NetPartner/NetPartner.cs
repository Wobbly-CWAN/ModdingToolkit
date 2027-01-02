// NetPartner: the other machine of a network self-test, for a machine that doesn't run the test (vanilla, toolkit only,
// or no toolkit at all). It references neither ModdingToolkit nor the testing kit. With [SelfTest] Auto = true and
// NetRole set (the runners write both), it:
//   1. switches the game to its hidden direct-IP transport in its constructor, as the kit's network mode does;
//   2. without the toolkit, gives the CWAN copy its own save folder, as the toolkit does, and logs the same "saves go to"
//      line the runners wait for (no CWAN/instance.json: it refuses to run, since the game would write the real saves);
//   3. host: hosts [SelfTest] SaveSlot online on NetPort, logs the kit's ready line, waits for a client (NetWaitSeconds)
//      and for it to leave again (NetIdleSeconds);
//      client: joins NetHostIp:NetPort and stays until the host ends the session (NetIdleSeconds);
//   4. logs "[selftest] RESULT PASS|FAIL: ..." and quits, so tools/selftest/run.sh and the laptop runner read it like a
//      self-test.
// Two optional parts give evidence from a vanilla machine without adding any network traffic of their own:
//   [Stage]   (host only) moves each remote player to fixed spots from the config once it has a character; the host
//             simulates every character, so a vanilla client stands where a case needs it.
//   [Observe] every EverySeconds logs, when they change, facts a case can grep from this machine's log ("[selftest]
//             observe: ..."): the local player's money and houses, the weather, the time of day, the island border, every
//             TouchButtonSet's state, each TouchInteractButton.ButtonPressed call, the local player's position, and its feet,
//             seat and vehicle with the time.
//   [Markers] (client only, Markers.cs) the host puts up a light column and a race ring: this PC has to see both, and see
//             them go (0.10.0).
//   [Trip]    (client only, Trip.cs) the host takes the session to the empty world and back (0.9.0): joins there, rejoins
//             when the host puts it on the rejoin spot, and checks what it saw and its own save.
// Test only, never released. Publicized game types are fine here; nothing of it ships.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using HawkNetworking;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NetPartner
{
    [BepInPlugin(Guid, "Net Partner", "0.0.1")]
    [BepInDependency(ToolkitGuid, BepInDependency.DependencyFlags.SoftDependency)]   // after the toolkit, when there is one
    public partial class NetPartnerPlugin : BaseUnityPlugin
    {
        public const string Guid = "cwan.netpartner";
        private const string ToolkitGuid = "cwan.moddingtoolkit";
        private const string P = "[selftest] ";
        /// <summary>The same text as ModdingToolkit.Testing.SelfTestPlugin.ReadyLine (this plugin can't reference the kit).</summary>
        public const string ReadyLine = "TWOPC READY";

        private readonly ConfigEntry<bool> _auto, _quit;
        private readonly ConfigEntry<int> _slot, _port, _wait, _idle;
        private readonly ConfigEntry<string> _role, _ip, _spots;
        private readonly ConfigEntry<float> _hold, _every;
        private readonly ConfigEntry<bool> _observe;
        private readonly bool _on;
        private string _liteWhy;
        private bool _started, _island, _menuAgain;
        private int _pass, _fail;
        private static ManualLogSource _log;

        private bool IsHost => _role.Value.Trim().Equals("host", StringComparison.OrdinalIgnoreCase);

        public NetPartnerPlugin()
        {
            _log = Logger;
            _auto = Config.Bind("SelfTest", "Auto", false, "Host or join by itself (NetRole), then quit when the session ends. Loads a save slot: use a copy.");
            _quit = Config.Bind("SelfTest", "QuitWhenDone", true, "Quit the game after the RESULT line.");
            _slot = Config.Bind("SelfTest", "SaveSlot", 5, new ConfigDescription("Save slot to host (or to join with).", new AcceptableValueRange<int>(1, 5)));
            _role = Config.Bind("SelfTest", "NetRole", "", new ConfigDescription("host or client; empty does nothing.", new AcceptableValueList<string>("", "host", "client")));
            _ip = Config.Bind("SelfTest", "NetHostIp", "127.0.0.1", "The host's address (client only).");
            _port = Config.Bind("SelfTest", "NetPort", 27015, new ConfigDescription("UDP port the host listens on.", new AcceptableValueRange<int>(1025, 65535)));
            _wait = Config.Bind("SelfTest", "NetWaitSeconds", 900, new ConfigDescription("Host: how long to wait for a client (seconds).", new AcceptableValueRange<int>(30, 7200)));
            _idle = Config.Bind("SelfTest", "NetIdleSeconds", 3600, new ConfigDescription("How long to stay in the session waiting for the other machine to end it (seconds).", new AcceptableValueRange<int>(60, 14400)));
            _spots = Config.Bind("Stage", "Spots", "", "Host only: spots to move each remote player to, 'x,y,z[,yaw]' separated by ';'. Empty: no staging.");
            _hold = Config.Bind("Stage", "HoldSeconds", 0f, "0: each remote player stays at the first spot; more: it moves on to the next spot every this many seconds (and stays at the last).");
            _observe = Config.Bind("Observe", "Enabled", false, "Log the observed facts (money, houses, weather, time, border, buttons, position) when they change.");
            BindTrip();
            BindGameMode();
            BindMarkers();
            _every = Config.Bind("Observe", "EverySeconds", 0.5f, new ConfigDescription("How often to look.", new AcceptableValueRange<float>(0.1f, 60f)));
            _on = _auto.Value && (IsHost || _role.Value.Trim().Equals("client", StringComparison.OrdinalIgnoreCase));
            if (_on) SwitchToLite();   // as early as possible: both network singletons read their type field when first touched
        }

        private void Awake()
        {
            if (!_on) { Logger.LogInfo(P + "net partner: off (needs [SelfTest] Auto = true and NetRole host or client)"); return; }
            gameObject.hideFlags |= HideFlags.HideAndDontSave;
            bool toolkit = Chainloader.PluginInfos.ContainsKey(ToolkitGuid);
            if (!toolkit && !RedirectSaves()) { Logger.LogError(P + "net partner: the saves aren't redirected, so it won't touch the network or the saves"); return; }
            Logger.LogInfo(P + $"net partner: role {_role.Value}, port {_port.Value}{(IsHost ? "" : ", host " + _ip.Value)}, slot {_slot.Value}, toolkit {(toolkit ? "present" : "absent")}");
            SceneManager.sceneLoaded += OnScene;
            // Without the toolkit, this plugin can load after the main menu scene is already in, so sceneLoaded never
            // reports it: look at the active scene too.
            StartCoroutine(StartWhenMenu());
        }

        private IEnumerator StartWhenMenu()
        {
            while (!_started)
            {
                if (SceneManager.GetActiveScene().name == "MainMenu") { _started = true; StartCoroutine(Run()); yield break; }
                yield return null;
            }
        }

        private void OnScene(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "WobblyIsland") { _island = true; _islandNow = true; }
            if (scene.name == "MainMenu") _islandNow = false;
            if (scene.name == "MainMenu" && _island) _menuAgain = true;
            if (scene.name == "MainMenu" && !_started) { _started = true; StartCoroutine(Run()); }
        }

        // ================================================================== the run

        private IEnumerator Run()
        {
            yield return Wait(3f);
            CloseEarlyAccess();
            Check("net partner: the direct-IP switch applied before the network started", _liteWhy == null && HawkNetworkManager.DefaultInstance is LiteNetworkManager, _liteWhy ?? "");
            if (!(HawkNetworkManager.DefaultInstance is LiteNetworkManager)) { Finish(); yield break; }
            float t0 = Time.realtimeSinceStartup;
            while (SaveGameManager.Instance == null || SaveGameManager.Instance.GetSaveInfoData() == null)
            {
                if (Time.realtimeSinceStartup - t0 > 60f) { Check("net partner: the save list loads", false, "60 s"); Finish(); yield break; }
                yield return null;
            }
            int slot = _slot.Value, port = _port.Value;
            if (IsHost)
            {
                Say($"hosting save slot {slot} online on UDP port {port}");
                WobblyNetworkManager.Instance.SetPort((ushort)port);
                SaveGameManager.Instance.SetActiveSlot(s => UnitySingleton<GameInstance>.Instance.Play(true, LoadScene.WobblyIsland, WobblyNetworkFilter.Game), slot);
            }
            else
            {
                if (_trip.Value) TripBaseline();
                Join();
            }
            t0 = Time.realtimeSinceStartup;
            float limit = IsHost ? 180f : 300f;
            // A joined client's host may be in the empty world: no island loads then.
            while (!((_island || !IsHost && InEmpty()) && LocalCharacterIn()) && Time.realtimeSinceStartup - t0 < limit) yield return null;
            bool inWorld = (_island || !IsHost && InEmpty()) && LocalCharacterIn();
            Check(IsHost ? "net partner: hosting, the island and a local character load" : "net partner: joins the host, the island and a local character load", inWorld, $"{Time.realtimeSinceStartup - t0:F0} s");
            if (!inWorld) { Finish(); yield break; }
            yield return Wait(10f);
            if (_observe.Value) { PatchButtonPresses(); StartCoroutine(Observe()); }
            if (IsHost && Spots().Count > 0) StartCoroutine(Stage());
            bool friend = !IsHost && _markers.Value && _hidden.Value;
            if (!IsHost && _markers.Value && !friend) StartCoroutine(WatchMarkers());
            if (IsHost) yield return HostWait(); else if (friend) { yield return HiddenMarkersRun(); yield return ClientWait(); } else if (_gameMode.Value) yield return GameModeRun(); else if (_trip.Value) yield return TripRun(); else yield return ClientWait();
            if (!IsHost && _markers.Value && !friend) CheckMarkers();
            Finish();
        }

        private void Join()
        {
            int slot = _slot.Value, port = _port.Value;
            string ip = _ip.Value;
            Say($"joining {ip}:{port} with save slot {slot}");
            SaveGameManager.Instance.SetActiveSlot(s =>
            {
                var wnm = WobblyNetworkManager.Instance;
                wnm.SetIpAddress(ip);
                wnm.SetPort((ushort)port);
                wnm.JoinServer();
            }, slot);
        }

        private IEnumerator HostWait()
        {
            Say($"{ReadyLine}: hosting on UDP {_port.Value}; waiting up to {_wait.Value} s for the client");
            float t0 = Time.realtimeSinceStartup;
            while (RemotePlayers() == 0 && Time.realtimeSinceStartup - t0 < _wait.Value) yield return null;
            Check("net partner: a client joins", RemotePlayers() > 0, $"{Time.realtimeSinceStartup - t0:F0} s");
            if (RemotePlayers() == 0) yield break;
            Say("a client is in; staying until it leaves");
            t0 = Time.realtimeSinceStartup;
            while (RemotePlayers() > 0 && Time.realtimeSinceStartup - t0 < _idle.Value) yield return null;
            Check("net partner: the client leaves again", RemotePlayers() == 0, $"after {Time.realtimeSinceStartup - t0:F0} s");
        }

        private IEnumerator ClientWait()
        {
            Say("in the host's world; staying until the host ends the session");
            float t0 = Time.realtimeSinceStartup;
            while (!_menuAgain && Connected() && Time.realtimeSinceStartup - t0 < _idle.Value) yield return null;
            bool ended = _menuAgain || !Connected();
            Check("net partner: the host ends the session", ended, $"after {Time.realtimeSinceStartup - t0:F0} s; main menu {_menuAgain}, connected {Connected()}");
            if (ended && !_menuAgain)
            {
                // The host is gone but the game stayed in the world (a "disconnected" prompt): go to the menu ourselves.
                try { UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu); } catch (Exception e) { Say("loading the main menu failed: " + e.Message); }
                t0 = Time.realtimeSinceStartup;
                while (!_menuAgain && Time.realtimeSinceStartup - t0 < 60f) yield return null;
            }
        }

        private void Finish()
        {
            Logger.LogInfo($"{P}RESULT {(_fail == 0 ? "PASS" : "FAIL")}: {_pass} passed, {_fail} failed, 0 skipped");
            if (_quit.Value) StartCoroutine(QuitSoon());
        }

        private static IEnumerator QuitSoon() { yield return Wait(3f); Application.Quit(); }

        // ================================================================== stage (host)

        private List<(Vector3 pos, float yaw)> Spots()
        {
            var list = new List<(Vector3, float)>();
            foreach (var part in (_spots.Value ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var n = part.Split(',').Select(x => float.TryParse(x.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : float.NaN).ToArray();
                if (n.Length < 3 || n.Take(3).Any(float.IsNaN)) { Say($"stage: '{part.Trim()}' isn't x,y,z[,yaw]; left out"); continue; }
                list.Add((new Vector3(n[0], n[1], n[2]), n.Length > 3 && !float.IsNaN(n[3]) ? n[3] : 0f));
            }
            return list;
        }

        /// <summary>Moves each remote player (k-th in join order, 1.5 m apart) through the spots.</summary>
        private IEnumerator Stage()
        {
            var spots = Spots();
            var since = new Dictionary<PlayerController, float>();
            var at = new Dictionary<PlayerController, int>();
            while (true)
            {
                var remotes = RemoteControllers();
                foreach (var pc in since.Keys.Where(k => !k || !remotes.Contains(k)).ToList()) { since.Remove(pc); at.Remove(pc); }
                for (int k = 0; k < remotes.Count; k++)
                {
                    var pc = remotes[k];
                    var ch = pc.GetPlayerCharacter();
                    if (!ch) continue;
                    if (!since.ContainsKey(pc)) { since[pc] = Time.realtimeSinceStartup; at[pc] = -1; }
                    int want = _hold.Value > 0f ? Math.Min(spots.Count - 1, (int)((Time.realtimeSinceStartup - since[pc]) / _hold.Value)) : 0;
                    if (want == at[pc]) continue;
                    at[pc] = want;
                    var (pos, yaw) = spots[want];
                    pos += new Vector3(1.5f * k, 0f, 0f);
                    try
                    {
                        ch.SetPlayerPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f), true);
                        Say($"stage: moved {pc.GetPlayerName()} to spot {want + 1} {pos}");
                    }
                    catch (Exception e) { Say($"stage: moving {pc.GetPlayerName()} failed: {e.Message}"); }
                }
                yield return Wait(1f);
            }
        }

        // ================================================================== observe

        private static readonly Dictionary<string, int> _presses = new Dictionary<string, int>();

        private IEnumerator Observe()
        {
            var last = new Dictionary<string, string>();
            Vector3 lastPos = new Vector3(float.NaN, 0f, 0f);
            Say("observe: on");
            while (true)
            {
                List<KeyValuePair<string, string>> facts;
                try { facts = Facts().ToList(); }
                catch (Exception e) { facts = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("error", e.GetType().Name + ": " + e.Message) }; }
                foreach (var kv in facts)
                {
                    if (last.TryGetValue(kv.Key, out var v) && v == kv.Value) continue;
                    last[kv.Key] = kv.Value;
                    Say($"observe: {kv.Key} {kv.Value}");
                }
                try
                {
                    var pc = LocalController();
                    var ch = pc ? pc.GetPlayerCharacter() : null;
                    if (ch)
                    {
                        SayBody(pc, ch, last);
                        var p = ch.GetPlayerPosition();
                        if (float.IsNaN(lastPos.x) || Vector3.Distance(p, lastPos) > 5f) { lastPos = p; Say($"observe: position {Round(p)}"); }
                    }
                }
                catch { }
                yield return Wait(_every.Value);
            }
        }

        // Where this PC sees its own feet, whether it sits (and in which vehicle) and stands, with the time: for the host's rows.
        private static void SayBody(PlayerController pc, PlayerCharacter ch, Dictionary<string, string> last)
        {
            var interactor = pc.GetPlayerControllerInteractor();
            var action = interactor != null && interactor.HasEnteredAction() ? interactor.GetEnteredAction() as Component : null;
            var vehicle = action ? action.GetComponentInParent<PlayerVehicle>() : null;
            var feet = ch.GetPlayerCharacterMovement().GetCenterFeetPosition();
            var ragdoll = ch.GetRagdollController();
            string now = string.Format(CultureInfo.InvariantCulture, "feet=({0:F2}, {1:F2}, {2:F2}) seated={3} awake={4} vehicle={5} follows={6}",
                feet.x, feet.y, feet.z, action != null, ragdoll && ragdoll.IsActiveRagdoll(),
                vehicle && vehicle.networkObject != null ? vehicle.networkObject.GetNetworkID().ToString() : "none", Follows(pc, ch));
            if (last.TryGetValue("body", out var was) && was == now) return;
            last["body"] = now;
            Say($"observe: body {now} utc={DateTime.UtcNow.ToString("HHmmss.fff", CultureInfo.InvariantCulture)}");
        }

        // What this PC thinks the controller follows: a vehicle's network ID, "body" or "none".
        private static string Follows(PlayerController pc, PlayerCharacter ch)
        {
            var t = pc.GetPlayerTransform();
            if (!t) return "none";
            if (t == ch.GetPlayerTransform()) return "body";
            var nb = t.GetComponentInParent<HawkNetworkBehaviour>();
            return nb && nb.networkObject != null ? nb.networkObject.GetNetworkID().ToString() : "none";
        }

        /// <summary>Each fact by its own key, so one failing read doesn't hide the rest.</summary>
        private static IEnumerable<KeyValuePair<string, string>> Facts()
        {
            var pc = LocalController();
            yield return Fact("money", () => pc ? pc.GetPlayerControllerEmployment()?.GetLocalMoney().ToString() : null);
            yield return Fact("houses", () =>
            {
                var h = pc ? pc.GetPlayerPersistentData()?.HousesData?.GetHouses(UnityEngine.SceneManagement.SceneManager.GetActiveScene()) : null;
                return h == null ? "none" : $"{h.Count} [{string.Join(", ", h.Select(g => g.ToString().Substring(0, 8)).OrderBy(x => x))}]";
            });
            yield return Fact("weather", () =>
            {
                if (!UnitySingleton<WeatherSystem>.InstanceExists) return null;
                var ws = UnitySingleton<WeatherSystem>.Instance;
                var cur = ws.GetCurrentWeatherData();
                return cur == null ? null : $"{Array.IndexOf(ws.GetAllWeatherData(), cur)} ({cur.data?.title})";
            });
            yield return Fact("time", () => DayNightCycle.InstanceExists && DayNightCycle.Instance ? $"{Math.Round(DayNightCycle.Instance.GetTimeOfDay() / 5f) * 5f:F0} deg" : null);
            yield return Fact("border", Border);
            foreach (var b in UnityEngine.Object.FindObjectsOfType<TouchButtonSet>())
            {
                string id = ButtonId(b);
                yield return Fact("button " + id, () => b.IsOn() ? "on" : "off");
            }
        }

        private static KeyValuePair<string, string> Fact(string key, Func<string> read)
        {
            string v;
            try { v = read() ?? "n/a"; } catch (Exception e) { v = "error " + e.GetType().Name; }
            return new KeyValuePair<string, string>(key, v);
        }

        /// <summary>The island's WorldBounds walls and ceiling, as the centre of each box along its axis.</summary>
        private static string Border()
        {
            var root = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(r => r.name == "WorldBounds");
            if (!root) return null;
            var sb = new StringBuilder();
            foreach (var (name, axis) in new[] { ("Left", 0), ("Right", 0), ("Back", 2), ("Forward", 2), ("Top", 1) })
            {
                var box = root.transform.Find(name)?.GetComponent<BoxCollider>();
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(name).Append('=').Append(box ? Math.Round(box.transform.TransformPoint(box.center)[axis]).ToString(CultureInfo.InvariantCulture) : "?");
            }
            return sb.ToString();
        }

        private static string ButtonId(TouchInteractButton b)
        {
            try { if (b.networkObject != null) return "#" + b.networkObject.GetNetworkID(); } catch { }
            return $"{b.name}@{Round(b.transform.position)}";
        }

        private static string Round(Vector3 p) => $"({p.x:F0}, {p.y:F0}, {p.z:F0})";

        /// <summary>Counts and logs every ButtonPressed, on the base class and every override.</summary>
        private void PatchButtonPresses()
        {
            try
            {
                var h = new Harmony(Guid + ".observe");
                var post = new HarmonyMethod(typeof(NetPartnerPlugin), nameof(PressedPostfix));
                int n = 0;
                foreach (var t in typeof(TouchInteractButton).Assembly.GetTypes().Where(t => typeof(TouchInteractButton).IsAssignableFrom(t)))
                {
                    var m = t.GetMethod("ButtonPressed", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    if (m == null || m.IsAbstract) continue;
                    h.Patch(m, postfix: post); n++;
                }
                Say($"observe: counting ButtonPressed on {n} types");
            }
            catch (Exception e) { Say("observe: the ButtonPressed counter failed: " + e.Message); }
        }

        private static void PressedPostfix(TouchInteractButton __instance, MethodBase __originalMethod)
        {
            try
            {
                // An override that calls base runs both patches: count the call once, at the outermost type.
                if (__originalMethod.DeclaringType != __instance.GetType() && __instance.GetType().GetMethod("ButtonPressed", Type.EmptyTypes)?.DeclaringType != __originalMethod.DeclaringType) return;
                string id = ButtonId(__instance);
                _presses.TryGetValue(id, out int c);
                _presses[id] = ++c;
                Say($"observe: ButtonPressed {id} ({__instance.GetType().Name}) #{c}");
            }
            catch { }
        }

        // ================================================================== the game

        private static PlayerController LocalController()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return null;
            var l = UnitySingleton<GameInstance>.Instance.GetLocalPlayerControllers();
            return l != null && l.Count > 0 ? l[0] : null;
        }

        private static List<PlayerController> RemoteControllers()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return new List<PlayerController>();
            var all = UnitySingleton<GameInstance>.Instance.GetPlayerControllers();
            return all == null ? new List<PlayerController>() : all.Where(p => p && !p.IsLocal()).ToList();
        }

        private static bool LocalCharacterIn()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return false;
            var l = UnitySingleton<GameInstance>.Instance.GetLocalPlayerControllers();
            return l != null && l.Count > 0 && l[0] && l[0].GetPlayerCharacter() != null;
        }

        private static int RemotePlayers()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return 0;
            var all = UnitySingleton<GameInstance>.Instance.GetPlayerControllers();
            return all == null ? 0 : all.Count(p => p && !p.IsLocal());
        }

        private static bool Connected() => WobblyNetworkManager.InstanceExists && WobblyNetworkManager.Instance.IsConnected();

        private void SwitchToLite()
        {
            try
            {
                if (HawkNetworkManager.InstanceExists || WobblyNetworkManager.InstanceExists) { _liteWhy = "too late: the network singletons already exist"; return; }
                HawkNetworkManager.HawkNetworkManagerType = typeof(LiteNetworkManager);
                WobblyNetworkManager.HawkNetworkManagerType = typeof(WobblyNetworkManager);
                // Both exes: RichPresenceManager casts the transport to SteamP2PNetworkManager on every connect.
                var rp = AccessTools.Method(typeof(RichPresenceManager), "OnConnectToServer");
                if (rp != null) new Harmony(Guid + ".lite").Patch(rp, prefix: new HarmonyMethod(typeof(NetPartnerPlugin), nameof(SkipUnlessSteam)));
                _liteWhy = null;
            }
            catch (Exception e) { _liteWhy = e.ToString(); }
        }

        private static bool SkipUnlessSteam() => !(HawkNetworkManager.DefaultInstance is LiteNetworkManager);

        private static void CloseEarlyAccess()
        {
            try
            {
                var prompts = UnitySingleton<UIPromptsCanvas>.GetRawInstance();
                var showing = typeof(UIPromptsCanvas).GetMethod("IsShowingEarlyAccessPrompt", Type.EmptyTypes);
                var hide = typeof(UIPromptsCanvas).GetMethod("HideEarlyAccessPrompt", new[] { typeof(bool) });
                if (prompts && showing != null && hide != null && (bool)showing.Invoke(prompts, null)) { hide.Invoke(prompts, new object[] { true }); Say("closed the game's Early Access notice (0.9)"); }
            }
            catch (Exception e) { _log.LogWarning(P + "closing the Early Access notice failed: " + e.Message); }
        }

        // ================================================================== the copy's own saves, without the toolkit

        private static string _saveRoot;

        /// <summary>The toolkit's SaveIsolation, for a run without it: persistentDataPath/CWAN/&lt;id&gt;/Save/.</summary>
        private bool RedirectSaves()
        {
            try
            {
                string file = Path.Combine(Path.Combine(Paths.GameRootPath, "CWAN"), "instance.json");
                if (!File.Exists(file)) { Logger.LogError(P + "net partner: not a CWAN copy (no CWAN/instance.json)"); return false; }
                var m = Regex.Match(File.ReadAllText(file), "\"id\"\\s*:\\s*\"(?<id>[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\"");
                if (!m.Success) { Logger.LogError(P + "net partner: CWAN/instance.json has no valid id"); return false; }
                string id = m.Groups["id"].Value.ToLowerInvariant();
                string root = Application.persistentDataPath + "/CWAN/" + id + "/Save/";
                Directory.CreateDirectory(root);
                var target = AccessTools.Method("SaveGameManager:GetPersistentSavePath");
                if (target == null) { Logger.LogError(P + "net partner: SaveGameManager.GetPersistentSavePath not found"); return false; }
                _saveRoot = root;
                new Harmony(Guid + ".saves").Patch(target, postfix: new HarmonyMethod(typeof(NetPartnerPlugin), nameof(SavePathPostfix)));
                var info = Harmony.GetPatchInfo(target);
                if (info == null || info.Postfixes.Count == 0) { _saveRoot = null; Logger.LogError(P + "net partner: the save redirect patch did not register"); return false; }
                Logger.LogInfo("CWAN copy " + id + ": saves go to " + root + " (redirected by the net partner; no toolkit)");
                return true;
            }
            catch (Exception e) { _saveRoot = null; Logger.LogError(P + "net partner: could not redirect saves: " + e); return false; }
        }

        private static void SavePathPostfix(ref string __result) { if (_saveRoot != null) __result = _saveRoot; }

        // ================================================================== log lines

        private void Check(string what, bool ok, string detail = "")
        {
            if (ok) _pass++; else _fail++;
            Logger.Log(ok ? LogLevel.Info : LogLevel.Error, $"{P}{(ok ? "PASS" : "FAIL")} {what}{(string.IsNullOrEmpty(detail) ? "" : ": " + detail)}");
        }

        private static void Say(string msg) => _log.LogInfo(P + msg);

        private static IEnumerator Wait(float seconds)
        {
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < seconds) yield return null;
        }
    }
}
