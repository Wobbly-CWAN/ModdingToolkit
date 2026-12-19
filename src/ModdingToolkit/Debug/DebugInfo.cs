using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using HawkNetworking;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// Reads of game state for the debug screen and the console commands. Every read is its own non-inlined method run through
    /// <see cref="Safe"/>, so a game type or method that an older game lacks drops only that line.
    /// Private game members used: PlayerControllerWaypoint.waypointIconLocal (AccessTools, optional).
    /// </summary>
    internal static class DebugInfo
    {
        private static readonly HashSet<string> Off = new HashSet<string>();
        private static readonly HashSet<string> Logged = new HashSet<string>();
        private static readonly Dictionary<string, KeyValuePair<float, string>> Slow = new Dictionary<string, KeyValuePair<float, string>>();
        private static readonly RaycastHit[] Hits = new RaycastHit[48];

        /// <summary>Runs one read. Null means "no line": the read is off for good (missing member) or failed this time.</summary>
        internal static string Safe(string key, Func<string> f)
        {
            if (Off.Contains(key)) return null;
            try { return f(); }
            catch (Exception e)
            {
                bool permanent = e is MissingMemberException || e is TypeLoadException || e is FileNotFoundException
                                 || e is FileLoadException || e is MethodAccessException || e is FieldAccessException;
                if (permanent) Off.Add(key);
                if (Logged.Add(key))
                {
                    var msg = $"Debug info '{key}' {(permanent ? "is off" : "failed")}: {e.GetType().Name}: {e.Message}";
                    if (permanent) ModdingToolkitPlugin.LogSource?.LogWarning(msg); else ModdingToolkitPlugin.LogSource?.LogDebug(msg);
                }
                return null;
            }
        }

        /// <summary>Like Safe, but the value is reused for <paramref name="ttl"/> seconds (real time).</summary>
        internal static string SafeSlow(string key, float ttl, Func<string> f)
        {
            float now = Time.realtimeSinceStartup;
            if (Slow.TryGetValue(key, out var c) && now - c.Key < ttl) return c.Value;
            var v = Safe(key, f);
            Slow[key] = new KeyValuePair<float, string>(now, v);
            return v;
        }

        internal static void Add(List<string> l, string s) { if (s != null) l.Add(s); }

        /// <summary>Throws when the game types the screen is built on are missing (older game); the feature then stays off.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RequireGameTypes()
        {
            var t = new[] { typeof(GameInstance), typeof(PlayerController), typeof(PlayerCharacter), typeof(UnitySingleton<GameInstance>) };
            if (t[0] == null) throw new InvalidOperationException();
        }

        // ---- game / session / world ----

        internal static List<string> HeaderLines()
        {
            var l = new List<string>();
            l.Add("-- game --");
            var v = GameInfo.Version;
            l.Add($"Wobbly Life {(v != null ? v.ToString() : "?")}  build {GameInfo.BuildHash ?? "?"}  {GameInfo.Flavour}");
            l.Add("CWAN copy: " + (GameInfo.InstanceId ?? "none"));
            l.Add($"ModdingToolkit {MyPluginInfo.PLUGIN_VERSION}  ToolkitMods: {ToolkitModList()}");
            Add(l, Safe("fps", Fps));
            l.Add("-- session --");
            Add(l, Safe("session", SessionText));
            Add(l, Safe("loadscene", LoadSceneText));
            Add(l, Safe("gamemode", () => GamemodeText()));
            Add(l, Safe("slot", SaveSlotText));
            l.Add("-- world --");
            Add(l, Safe("time", TimeText));
            Add(l, Safe("weather", WeatherText));
            return l;
        }

        internal static string ToolkitModList()
        {
            var sb = new StringBuilder();
            foreach (var m in ToolkitMod.Snapshot())
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(m.Info.Metadata.Name).Append(' ').Append(m.Info.Metadata.Version);
            }
            return sb.Length == 0 ? "none" : sb.ToString();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string Fps() => "FPS " + UnitySingleton<GameInstance>.Instance.GetFPS();

        internal static string SessionText()
        {
            string mode = !Net.InSession ? "no session" : Net.IsOffline ? "offline" : Net.IsAuthority ? "host" : Net.IsOnlineClient ? "client" : "unknown";
            return $"{mode}, players {Net.Players.Count} ({Net.LocalPlayers.Count} local)";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string LoadSceneText() => "LoadScene " + UnitySingleton<GameInstance>.Instance.GetActiveLoadScene() + ", Unity scene " + SceneManager.GetActiveScene().name;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string GamemodeText()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return null;
            var gm = SafeSlow("gamemode-obj", 2f, GamemodeName);
            var st = Safe("servertype", ServerTypeText);
            return $"gamemode {gm ?? "none"}, {st ?? "server type ?"}";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string GamemodeName() { var g = UnitySingleton<GameInstance>.Instance.GetGamemode(); return g != null ? g.GetType().Name : "none"; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ServerTypeText()
        {
            var t = GameInstanceMode.GetServerTypeGame();
            bool arcade = t == ServerTypeGame.ArcadeLobby || t == ServerTypeGame.Gamemode;
            return $"server type {t}, arcade {(arcade ? "yes" : "no")}";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string SaveSlotText()
        {
            if (!SaveGameManager.InstanceExists) return "save slot none";
            var d = SaveGameManager.InstanceRaw.GetActiveSlotData();
            return d == null ? "save slot none" : "save slot " + d.GetSaveSlot();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string TimeText() => DayNightCycle.InstanceExists ? "time " + DayNightCycle.Instance.GetTimeString() : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string WeatherText()
        {
            if (!UnitySingleton<WeatherSystem>.InstanceExists) return null;
            var wd = UnitySingleton<WeatherSystem>.Instance.GetCurrentWeatherData();
            return "weather " + (wd?.data != null ? wd.data.title : "unknown");
        }

        // ---- players ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<object> LocalControllers()
        {
            var res = new List<object>();
            if (!UnitySingleton<GameInstance>.InstanceExists) return res;
            foreach (var pc in UnitySingleton<GameInstance>.Instance.GetLocalPlayerControllers())
                if (pc != null) res.Add(pc);
            return res;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object FirstController() => UnitySingleton<GameInstance>.InstanceExists ? UnitySingleton<GameInstance>.Instance.GetFirstLocalPlayerController() : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Camera CameraOf(object c) => (c as PlayerController)?.GetGameplayCamera()?.GetCamera();

        internal static List<string> PlayerLines(object c, int index, ModPlayer mp)
        {
            var l = new List<string>();
            string head = Safe("p-head", () => Head(c, index));
            l.Add(head ?? "[P" + (index + 1) + "]");
            if (!Character(c)) { l.Add("no player character"); return l; }
            Add(l, Safe("p-pos", () => PosLine(c)));
            Add(l, Safe("p-facing", () => FacingLine(c)));
            Add(l, Safe("p-chunk", () => ChunkLine(c)));
            Add(l, Safe("p-ground", () => GroundLine(c)));
            Add(l, Safe("p-speed", () => SpeedLine(c)));
            Add(l, Safe("p-state", () => StateLine(c)));
            Add(l, SafeSlow("p-vehicle" + index, 1f, () => VehicleLine(c)));
            Add(l, Safe("p-marker", () => MarkerLine(c)));
            Add(l, Safe("p-looking", () => LookingAt(c)));
            return l;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Character(object c) => (c as PlayerController)?.GetPlayerCharacter() != null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string Head(object c, int index)
        {
            var pc = (PlayerController)c;
            string rw = "?";
            var rp = UnitySingleton<GameInstance>.Instance.GetRewiredPlayer(pc);
            if (rp != null) rw = rp.id.ToString();
            return $"[P{index + 1}] {pc.GetPlayerName()}  local id {pc.GetLocalPlayerid()}  Rewired player {rw}";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string PosLine(object c) => "pos " + V(((PlayerController)c).GetPlayerCharacter().GetPlayerPosition());

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string FacingLine(object c)
        {
            var fwd = ((PlayerController)c).GetPlayerCharacter().GetPlayerForward();
            float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            if (yaw < 0) yaw += 360f;
            return string.Format(CultureInfo.InvariantCulture, "facing {0} yaw {1:F0} deg", V(fwd), yaw);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ChunkLine(object c)
        {
            var ch = WorldManager.WorldToChunkSpace(((PlayerController)c).GetPlayerCharacter().GetPlayerPosition());
            return "map chunk " + ch.x + "," + ch.y;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string GroundLine(object c)
        {
            var character = ((PlayerController)c).GetPlayerCharacter();
            var pos = character.GetPlayerPosition();
            if (!NearestHit(new Ray(pos + Vector3.up * 0.5f, Vector3.down), 1000f, character.transform.root, out var h))
                return "ground none within 1000";
            return string.Format(CultureInfo.InvariantCulture, "ground y {0:F1} ({1}), {2:F1} above it, altitude y {3:F1}",
                h.point.y, h.collider.name, pos.y - h.point.y, pos.y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string SpeedLine(object c)
        {
            var mv = ((PlayerController)c).GetPlayerCharacter().GetPlayerCharacterMovement();
            return mv == null ? null : string.Format(CultureInfo.InvariantCulture, "speed {0:F1} m/s", mv.GetVelocity().magnitude);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string StateLine(object c)
        {
            var ch = ((PlayerController)c).GetPlayerCharacter();
            var mv = ch.GetPlayerCharacterMovement();
            var rag = ch.GetRagdollController();
            return $"in water {(mv != null && mv.IsInWater() ? "yes" : "no")}   knocked out {(rag != null && rag.IsKnockedout() ? "yes" : "no")}";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string VehicleLine(object c)
        {
            var pc = (PlayerController)c;
            foreach (var a in UnityEngine.Object.FindObjectsOfType<ActionEnterExitInteract>())
            {
                var vi = a.GetVehicleInfo();
                if (vi != null && vi.IsPlayerInVehicle(pc)) return "vehicle " + PathOf(a.transform);
            }
            return "vehicle none";
        }

        private static System.Reflection.FieldInfo _waypointIcon;
        private static bool _waypointLooked;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string MarkerLine(object c)
        {
            var wp = ((PlayerController)c).GetPlayerControllerWaypoint();
            if (wp == null || !wp.IsWaypointCreated()) return "map marker none";
            if (!_waypointLooked) { _waypointLooked = true; _waypointIcon = GameMembers.Field(typeof(PlayerControllerWaypoint), "waypointIconLocal"); }
            var comp = _waypointIcon?.GetValue(wp) as Component;
            return comp != null ? "map marker " + V(comp.transform.position) : "map marker set";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string LookingAt(object c)
        {
            var pc = (PlayerController)c;
            var cam = pc.GetGameplayCamera()?.GetCamera();
            if (cam == null) return "looking at: no camera";
            var self = pc.GetPlayerCharacter()?.transform.root;
            if (!NearestHit(new Ray(cam.transform.position, cam.transform.forward), 500f, self, out var h)) return "looking at: nothing within 500";
            string net = "none";
            var hb = h.collider.GetComponentInParent<HawkNetworkBehaviour>();
            if (hb != null && hb.networkObject != null) net = hb.networkObject.GetNetworkID().ToString();
            int layer = h.collider.gameObject.layer;
            return string.Format(CultureInfo.InvariantCulture, "looking at: {0}, layer {1} ({2}), {3:F1} m, net id {4}",
                PathOf(h.collider.transform), layer, LayerMask.LayerToName(layer), h.distance, net);
        }

        // Nearest non-trigger hit that is not the player itself and not on Ignore Raycast (world bounds boxes).
        private static bool NearestHit(Ray ray, float dist, Transform selfRoot, out RaycastHit best)
        {
            best = default;
            int n = GameArrays.RaycastNonAlloc(ray, Hits, dist, ~(1 << 2), QueryTriggerInteraction.Ignore);
            float bd = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (selfRoot != null && h.transform.root == selfRoot) continue;
                if (h.distance < bd) { bd = h.distance; best = h; }
            }
            return bd < float.MaxValue;
        }

        /// <summary>"tp x y z" for a controller, invariant culture; null when it has no character.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string TpLine(object c)
        {
            var ch = (c as PlayerController)?.GetPlayerCharacter();
            if (ch == null) return null;
            var p = ch.GetPlayerPosition();
            return string.Format(CultureInfo.InvariantCulture, "tp {0:F1} {1:F1} {2:F1}", p.x, p.y, p.z);
        }

        internal static string V(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "({0:F1}, {1:F1}, {2:F1})", v.x, v.y, v.z);

        internal static string PathOf(Transform t)
        {
            var sb = new StringBuilder(t.name);
            for (var p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }
    }
}
