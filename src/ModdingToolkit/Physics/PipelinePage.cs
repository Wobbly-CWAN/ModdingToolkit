// The "Pipelines" debug page (F3+P) and the pipeline console command: claims, push meter, game fixes, other mods' patches.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    internal static class PipelinePage
    {
        // One part per pipeline; later pipelines add theirs.
        private static readonly List<(string Title, Func<IEnumerable<string>> Lines)> Parts = new List<(string, Func<IEnumerable<string>>)>
        {
            ("claims", ClaimLines), ("push meter", MeterLines), ("game fixes", FixLines), ("outside patches", PatchPart), ("cost", CostLines)
        };

        private static readonly (string Type, string Method)[] Watched =
        {
            ("CameraFocusVehicle", "UpdateCamera"), ("PlayerVehicleMovement", "FixedUpdate_Special"), ("GameplayCamera", "UpdateCamera"),
            ("PlayerPlaneMovement", "SimulateVehicleInput"), ("PlayerHelicopterMovement", "SimulateVehicleInput"),
            ("PlayerVehicleRoadMovement", "SimulateVehicleInput"), ("PlayerVehicleRoadMovement", "UpdateWheels"),
            ("PlayerPlaneInput", "HandleInput"), ("PlayerHelicopterInput", "HandleInput"), ("GameplayCamera", "GetButton")
        };

        private static readonly string[] Kinds = { "prefix", "postfix", "transpiler", "finalizer" };
        private static List<string> patchLines;
        private static readonly HashSet<string> Seen = new HashSet<string>();
        private static readonly Dictionary<uint, KeyValuePair<float, Rigidbody>> Driven = new Dictionary<uint, KeyValuePair<float, Rigidbody>>();

        internal static List<string> Lines()
        {
            var l = new List<string> { "-- Pipelines (F3+P: back) --" };
            foreach (var part in Parts)
            {
                try { l.AddRange(part.Lines().ToList()); }
                catch (Exception e) { l.Add(part.Title + ": (error: " + e.GetType().Name + ": " + e.Message + ")"); }
            }
            return l;
        }

        private static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

        private static IEnumerable<string> ClaimLines()
        {
            var book = PhysicsFeature.Claims;
            yield return F($"claims: {book.Count} open on {book.BodyCount} bodies");
            foreach (var e in book.Entries.Take(8).ToList())
            {
                var c = e.Open[0];
                string name = e.Body != null ? e.Body.name : "(destroyed)";
                string more = e.Open.Count > 1 ? $" (+{e.Open.Count - 1} more)" : "";
                yield return F($"  {name}: {Callbacks.Name((PluginBase)c.Mod)} '{c.Reason}' {Time.time - e.OpenedAt:0.0} s{more}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Rigidbody DrivenBody(ModPlayer p)
        {
            if (Driven.TryGetValue(p.NetworkId, out var cached) && Time.unscaledTime - cached.Key < 1f) return cached.Value;
            var pc = ModInterop.As<PlayerController>(p.GameController);
            var follows = pc != null ? pc.GetPlayerTransform() : null;   // the seat while seated
            var vehicle = follows ? follows.GetComponentInParent<PlayerVehicle>() : null;
            var movement = vehicle ? vehicle.GetComponent<PlayerVehicleMovement>() : null;
            var body = movement ? movement.GetRigidbody() : null;
            Driven[p.NetworkId] = new KeyValuePair<float, Rigidbody>(Time.unscaledTime, body);
            return body;
        }

        /// <summary>What the push meter watches for the page and the log: driven vehicles, then the first 8 claimed bodies.</summary>
        internal static IEnumerable<Rigidbody> WatchedBodies()
        {
            foreach (var p in Net.LocalPlayers)
            {
                var body = p.IsValid ? DrivenBody(p) : null;
                if (body != null) yield return body;
            }
            foreach (var e in PhysicsFeature.Claims.Entries.Take(8).ToList())
                if (e.Body != null) yield return e.Body;
        }

        private static string MeterText(Rigidbody body)
        {
            var w = PushMeter.Since(body);
            if (w.Kinematic) return body.name + ": not simulated on this PC";
            if (w.Dt <= 0f || !PushMeter.LastSecond(body, out var sum, out float largest, out int teleported)) return body.name + ": Dt 0: starting";
            string tp = teleported > 0 ? F($", teleported {teleported}") : "";
            return F($"{body.name}: outside ({sum.x:0.0}, {sum.y:+0.0;-0.0;0.0}, {sum.z:0.0}) m/s in the last 1 s, largest step {largest:0.0}{tp}; vehicle pass {PushMeter.PrefixCallsLastStep(body)} call/step");
        }

        private static IEnumerable<string> MeterLines()
        {
            var lines = new List<string>();
            var driven = new HashSet<int>();
            foreach (var p in Net.LocalPlayers)
            {
                var body = p.IsValid ? DrivenBody(p) : null;
                if (body == null) { lines.Add($"push meter: P{p.LocalIndex + 1} not driving"); continue; }
                driven.Add(body.GetInstanceID());
                lines.Add($"push meter: P{p.LocalIndex + 1} " + MeterText(body));
            }
            foreach (var e in PhysicsFeature.Claims.Entries.Take(8).ToList())
                if (e.Body != null && !driven.Contains(e.Body.GetInstanceID())) lines.Add("push meter: " + MeterText(e.Body));
            if (lines.Count == 0) lines.Add("push meter: nothing to watch");
            lines.Add("  outside changes are what nobody explained: not a Harmony patch, source unknown (contacts count too)");
            return lines;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IEnumerable<string> FixLines()
        {
            var fix = GameFixes.Camera;
            if (fix == null) return new[] { "game fixes: none on this game version" };
            string text = "game fixes: " + fix.Name + " " + fix.State;
            if (!fix.On) return new[] { text };
            var seen = VehicleCameraFix.States.Values.Where(s => Time.unscaledTime - s.SeenAt < 1f)
                .Select(s => F($"{PlayerOf(s.CameraId)} {(s.Moving ? "moving" : "standing")}, {s.Speed:0.0} m/s")).ToList();
            if (seen.Count > 0) text += " (" + string.Join("; ", seen) + ")";
            if (VehicleCameraFix.Disagreements > 0) text += ", disagreements " + VehicleCameraFix.Disagreements;
            return new[] { text };
        }

        private static string PlayerOf(int cameraId)
        {
            foreach (var c in ModCameras.All)
                if (c.Game is Component g && g.GetInstanceID() == cameraId && c.Player != null) return "P" + (c.Player.LocalIndex + 1);
            return "camera";
        }

        private static IEnumerable<string> CostLines()
        {
            yield return F($"cost: meter {PushMeter.TickMeanMs:0.0000} ms/step, prefix {PushMeter.PrefixMeanMs:0.0000} ms/call; claims {PhysicsFeature.StepMeanMs:0.0000} ms/step; camera fix {VehicleCameraFix.MeanMs:0.0000} ms/frame");
        }

        private static IEnumerable<string> PatchPart()
        {
            if (patchLines == null) Scan();
            yield return "outside patches:" + (patchLines.Count == 0 ? " none" : "");
            foreach (var line in patchLines) yield return "  " + line;
        }

        /// <summary>The page's patch lines (toolkit included), as `pipeline patches` prints them.</summary>
        internal static List<string> PatchLines()
        {
            Scan();
            return patchLines;
        }

        /// <summary>Looks for patches on the methods the pipelines use; logs each (method, other mod) pair once a session.</summary>
        internal static void Scan()
        {
            var all = new List<string>();
            foreach (var (typeName, methodName) in Watched)
            {
                try
                {
                    var type = GameTypes.ByName(typeName);
                    if (type == null) continue;
                    var byOwner = new Dictionary<string, List<(int Kind, int Priority)>>();
                    var toolkitNotes = new HashSet<string>();
                    foreach (var method in AccessTools.GetDeclaredMethods(type).Where(m => m.Name == methodName))
                    {
                        var info = Harmony.GetPatchInfo(method);
                        if (info == null) continue;
                        var kinds = new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers };
                        for (int k = 0; k < kinds.Length; k++)
                            foreach (var patch in kinds[k])
                            {
                                string owner = OwnerName(patch.owner);
                                if (owner == "toolkit") toolkitNotes.Add(patch.owner.Contains("game-fix") ? "game fix" : patch.owner.Contains("push-meter") ? "push meter" : "toolkit feature");
                                if (!byOwner.TryGetValue(owner, out var list)) byOwner[owner] = list = new List<(int, int)>();
                                list.Add((k, patch.priority));
                            }
                    }
                    if (byOwner.Count == 0) continue;
                    string name = typeName + "." + methodName;
                    var every = new List<string>();
                    foreach (var kv in byOwner.OrderBy(x => x.Key == "toolkit" ? 1 : 0).ThenBy(x => x.Key, StringComparer.Ordinal))
                    {
                        var by = kv.Value.GroupBy(x => x.Kind).OrderBy(x => x.Key).ToList();
                        string page = kv.Key + " " + string.Join(", ", by.Select(x => Kinds[x.Key] + " " +
                            (x.Count() > 1 && x.Select(y => y.Priority).Distinct().Count() == 1 ? x.First().Priority + " x" + x.Count() : string.Join(", ", x.Select(y => y.Priority)))));
                        if (kv.Key == "toolkit") { every.Add(page + " (" + string.Join(", ", toolkitNotes) + ")"); continue; }
                        every.Add(page);
                        if (!Seen.Add(name + "|" + kv.Key)) continue;
                        ModdingToolkitPlugin.LogSource?.LogInfo($"[pipeline] {kv.Key} patches {name} ("
                            + string.Join("; ", by.Select(x => Kinds[x.Key] + " " + string.Join(", ", x.Select(y => y.Priority))))
                            + ") outside the toolkit's pipeline");
                    }
                    all.Add(name + ": " + string.Join("; ", every));
                }
                catch (Exception e) { PhysicsFeature.LogOnce("patch-scan:" + typeName + "." + methodName, "couldn't read the patches of " + typeName + "." + methodName + ": " + e.Message); }
            }
            patchLines = all;
        }

        // The loaded plugin whose GUID is the Harmony id, or its longest "guid." prefix; else the id itself.
        internal static string OwnerName(string id)
        {
            string name = null;
            int best = -1;
            foreach (var kv in PluginTable.ByGuid)
            {
                if (kv.Key.Length <= best || !(id == kv.Key || id.StartsWith(kv.Key + ".", StringComparison.Ordinal))) continue;
                best = kv.Key.Length;
                name = kv.Key == ModdingToolkitPlugin.PluginGuid ? "toolkit" : kv.Value.Metadata.Name;
            }
            return name ?? id;
        }

        internal static void RegisterCommand(ModdingToolkitPlugin p) =>
            ConsoleFeature.Add(p, "pipeline", "Prints the Pipelines debug page (pipeline meter on|off, pipeline patches)", Command);

        private static void Command(ConsoleCall c)
        {
            var a = c.Args.Select(x => x.ToLowerInvariant()).ToList();
            if (a.Count == 0) foreach (var line in Lines()) c.Reply(line);
            else if (a.Count == 1 && a[0] == "patches") foreach (var line in PatchLines()) c.Reply(line);
            else if (a.Count == 2 && a[0] == "meter" && (a[1] == "on" || a[1] == "off"))
            {
                PushMeter.LogOn = a[1] == "on";
                c.Reply("push meter log " + a[1]);
            }
            else c.Error("Use: pipeline, pipeline meter on|off or pipeline patches");
        }
    }
}
