// The "Pipelines" debug page (F3+P) and the pipeline console command: claims, push meter, game fixes, planes, helicopters,
// other mods' patches.
using System;
using System.Collections.Generic;
using System.Diagnostics;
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
            ("claims", ClaimLines), ("push meter", MeterLines), ("game fixes", FixLines), ("planes", PlaneLines), ("helicopters", HeliLines), ("outside patches", PatchPart), ("cost", CostLines)
        };

        private static readonly (string Type, string Method)[] Watched =
        {
            ("CameraFocusVehicle", "UpdateCamera"), ("PlayerVehicleMovement", "FixedUpdate_Special"), ("GameplayCamera", "UpdateCamera"),
            ("PlayerPlaneMovement", "SimulateVehicleInput"), ("PlayerHelicopterMovement", "SimulateVehicleInput"),
            ("PlayerVehicleRoadMovement", "SimulateVehicleInput"), ("PlayerVehicleRoadMovement", "UpdateWheels"),
            ("PlayerPlaneMovement", "FixedUpdate_Special"), ("PlayerHelicopterMovement", "FixedUpdate_Special"),
            ("PlayerHelicopterMovement", "SimulateHelicopter"),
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
            var lines = GameFixes.All.Where(f => f != GameFixes.Camera).Select(f => "game fixes: " + f.Name + " " + f.State).ToList();
            var camera = GameFixes.Camera;
            if (camera != null) lines.Insert(0, CameraLine(camera));
            return lines.Count > 0 ? lines : new List<string> { "game fixes: none on this game version" };
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string CameraLine(GameFix fix)
        {
            string text = "game fixes: " + fix.Name + " " + fix.State;
            if (!fix.On) return text;
            var seen = VehicleCameraFix.States.Values.Where(s => Time.unscaledTime - s.SeenAt < 1f)
                .Select(s => F($"{PlayerOf(s.CameraId)} {(s.Moving ? "moving" : "standing")}, {s.Speed:0.0} m/s")).ToList();
            if (seen.Count > 0) text += " (" + string.Join("; ", seen) + ")";
            if (VehicleCameraFix.Disagreements > 0) text += ", disagreements " + VehicleCameraFix.Disagreements;
            return text;
        }

        private static string PlayerOf(int cameraId)
        {
            foreach (var c in ModCameras.All)
                if (c.Game is Component g && g.GetInstanceID() == cameraId && c.Player != null) return "P" + (c.Player.LocalIndex + 1);
            return "camera";
        }

        // ---- planes and helicopters ----

        private static string Hooks(ModVehicleKind kind) =>
            PipelineEngine.KindOff[(int)kind] ? "off: " + PipelineEngine.Error(kind)
            : PipelineEngine.IsInstalled(kind) ? "hooks on" : "not installed (no mod uses them)";

        private static string V(Vector3 v) => F($"({v.x:0.0}, {v.y:0.0}, {v.z:0.0})");

        private static string Hook(PipelineReg r) => Callbacks.Name(r.Mod) + " '" + r.Hook.Name + "'";

        private static string Micro(PipelineReg r) =>
            F($"{(r.Calls == 0 ? 0 : r.Ticks * 1e6 / Stopwatch.Frequency / r.Calls):0.0} µs");

        private static string Stage(string title, PipelineReg[] regs) =>
            regs.Length == 0 ? null : title + ": " + string.Join(", ", regs.Select(r => Hook(r) + " " + Micro(r)));

        // The local player driving it, "" if none.
        private static string DrivenBy(Rigidbody body)
        {
            foreach (var p in Net.LocalPlayers)
                if (p.IsValid && DrivenBody(p) == body) return " P" + (p.LocalIndex + 1);
            return "";
        }

        // Driven by local players first, then the most recently pushed.
        private static List<KeyValuePair<T, string>> Shown<T>(IEnumerable<T> entries, Func<T, Rigidbody> body, int count) where T : VehicleEntry =>
            entries.Where(e => body(e)).Select(e => new KeyValuePair<T, string>(e, DrivenBy(body(e))))
                .OrderBy(x => x.Value.Length == 0 ? 1 : 0).ThenBy(x => x.Value, StringComparer.Ordinal)
                .ThenByDescending(x => x.Key.PushStep).Take(count).ToList();

        private static string NameOf(Rigidbody body, ModVehicle v)
        {
            var root = v.GameObject;
            return root ? root.name + "#" + root.GetInstanceID() : body.name;
        }

        private static string OwnerRole()
        {
            if (PipelineEngine.PlaneUnknown) return "outside patch (may not fly): " + PipelineEngine.PlaneUnknownBy;
            var role = PipelineEngine.PlaneRole;
            if (role != null) return Hook(role) + " (" + PipelineEngine.PlaneRoleWhy + ")";
            return PipelineEngine.PlaneRoleWhy != null ? "the normal game (picked)" : "the normal game";
        }

        private static string Flown(PlaneEntry e)
        {
            if (e.Vehicle.Held())
            {
                foreach (var claim in PhysicsFeature.Claims.Entries)
                    if (claim.Body == e.Body)
                        return "held (claimed by " + Callbacks.Name((PluginBase)claim.Open[0].Mod) + " '" + claim.Open[0].Reason + "')";
                return "held (controls off)";
            }
            if (e.Locked) return "locked";
            if (e.Owner != null) return "flown by " + Callbacks.Name(e.Owner.Mod);
            return PipelineEngine.PlaneUnknown ? "outside mod" : "the game";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IEnumerable<string> PlaneLines()
        {
            var lines = new List<string> { "planes: " + Hooks(ModVehicleKind.Plane) + "; owner role: " + OwnerRole() };
            foreach (var shown in Shown(PlanePipeline.ByKey.Values, x => x.Body, 4))
            {
                var e = shown.Key;
                if (PlanePipeline.Dead(e)) continue;
                lines.Add("  " + NameOf(e.Body, e.Vehicle) + shown.Value + ": " + Flown(e));
                var stages = StageText(e);
                if (stages.Length > 0) lines.Add("    " + stages);
                var pushes = PushText(e);
                if (pushes != null) lines.Add("    " + pushes);
                if (e.Failed != null)
                    foreach (var r in e.Failed) lines.Add("    failed here: " + Hook(r) + ": " + r.LastError);
            }
            foreach (var r in PipelineEngine.PlaneOwners)
                if (r.Hook.LostTo != null) lines.Add("  lost: " + Hook(r) + " to " + r.Hook.LostTo);
            foreach (var mark in PipelineEngine.Marks) lines.Add("  marks: " + mark);
            return lines;
        }

        private static string StageText(PlaneEntry e)
        {
            var parts = new List<string>();
            var read = Stage("read", PipelineEngine.PlaneRead);
            if (read != null) parts.Add(read);
            var host = Stage("host controls", PipelineEngine.PlaneHostControls);
            if (host != null)
            {
                if (e.InputChanged)
                {
                    var was = e.InputOriginal;
                    var now = e.InputModified;
                    var changed = new List<string>();
                    if (was.acceleration != now.acceleration) changed.Add(F($"throttle {was.acceleration:0.0} -> {now.acceleration:0.0}"));
                    if (was.xRotationAngle != now.xRotationAngle) changed.Add(F($"pitch {was.xRotationAngle:0.0} -> {now.xRotationAngle:0.0}"));
                    if (was.yRotationAngle != now.yRotationAngle) changed.Add(F($"yaw {was.yRotationAngle:0.0} -> {now.yRotationAngle:0.0}"));
                    host += " (" + string.Join(", ", changed) + ")";
                }
                parts.Add(host);
            }
            var regs = PipelineEngine.PlaneValues;
            if (regs.Length > 0)
            {
                var values = new List<string>();
                for (int i = 0; i < ValueKeeper.Count; i++)
                {
                    if (e.Acc[i].Touched == 0) continue;
                    var by = regs.Where((r, rank) => rank < 32 && (e.ModifiedBy[i] & (1u << rank)) != 0 && (e.Failed == null || !e.Failed.Contains(r)));
                    float was = e.Keeper.Base[i];
                    values.Add(PlanePipeline.ValueNames[i] + F($" {was:0.##} -> {e.Acc[i].Result(was):0.##}") + " (" + string.Join(", ", by.Select(Hook)) + ")");
                }
                parts.Add(values.Count > 0 ? "values: " + string.Join(", ", values) : Stage("values", regs));
            }
            if (e.Owner != null) parts.Add("owner " + Micro(e.Owner));
            return string.Join("; ", parts);
        }

        private static string PushText(VehicleEntry e)
        {
            var mods = new List<string>();
            var slots = e.Sums.Slots;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].Last <= 0f || Time.fixedTime - slots[i].Last > 1f) continue;
                var one = new List<string>();
                if (slots[i].Lasting != Vector3.zero) one.Add(V(slots[i].Lasting) + " m/s lasting");
                if (slots[i].OneStep != Vector3.zero) one.Add(V(slots[i].OneStep) + (one.Count > 0 ? " one-step" : " m/s one-step"));
                mods.Add((slots[i].Mod != null ? Callbacks.Name(slots[i].Mod) : "others") + " " + string.Join(", ", one));
            }
            var parts = new List<string>();
            if (mods.Count > 0) parts.Add("pushes, last 1 s: " + string.Join("; ", mods));
            if (e.Sums.HandedLast > 0f && Time.fixedTime - e.Sums.HandedLast <= 1f)
                parts.Add("handed " + V(e.Sums.Handed) + ", used " + (e.Sums.Used == Vector3.zero ? "not reported" : V(e.Sums.Used)));
            if (e is PlaneEntry p)
            {
                var residual = p.Residual + (p.ForwardResidual != 0f ? p.Movement.transform.forward * p.ForwardResidual : Vector3.zero);
                if (residual != Vector3.zero) parts.Add("residual " + V(residual));
            }
            return parts.Count > 0 ? string.Join("; ", parts) : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IEnumerable<string> HeliLines()
        {
            var lines = new List<string> { "helicopters: " + Hooks(ModVehicleKind.Helicopter) };
            foreach (var shown in Shown(HeliPipeline.ByKey.Values, x => x.Body, 2))
            {
                var e = shown.Key;
                if (HeliPipeline.Dead(e)) continue;
                var parts = new List<string>();
                var read = Stage("read", PipelineEngine.HeliRead);
                if (read != null) parts.Add(read);
                if (e.Raised != 0f || e.VerticalResidual != 0f)
                    parts.Add(F($"hover target {e.Raised:+0.0;-0.0;0.0} m from lasting pushes, residual {e.VerticalResidual:0.0} m/s"));
                lines.Add("  " + NameOf(e.Body, e.Vehicle) + shown.Value + ": " + string.Join("; ", parts));
                var pushes = PushText(e);
                if (pushes != null) lines.Add("    " + pushes);
                if (e.Failed != null)
                    foreach (var r in e.Failed) lines.Add("    failed here: " + Hook(r) + ": " + r.LastError);
            }
            return lines;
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
            ConsoleFeature.Add(p, "pipeline", "Prints the Pipelines debug page (pipeline planes, pipeline hooks on|off, pipeline meter on|off, pipeline patches)", Command);

        private static void Command(ConsoleCall c)
        {
            var a = c.Args.Select(x => x.ToLowerInvariant()).ToList();
            if (a.Count == 0) foreach (var line in Lines()) c.Reply(line);
            else if (a.Count == 1 && a[0] == "patches")
            {
                PipelineEngine.OutsideScan();
                foreach (var line in PatchLines()) c.Reply(line);
            }
            else if (a.Count == 1 && a[0] == "planes") foreach (var line in PlaneLines().Concat(HeliLines())) c.Reply(line);
            else if (a.Count == 2 && a[0] == "hooks" && (a[1] == "on" || a[1] == "off"))
            {
                PipelineEngine.Hooks(a[1] == "on");
                c.Reply("pipeline hooks " + a[1]);
            }
            else if (a.Count == 2 && a[0] == "meter" && (a[1] == "on" || a[1] == "off"))
            {
                PushMeter.LogOn = a[1] == "on";
                c.Reply("push meter log " + a[1]);
            }
            else c.Error("Use: pipeline, pipeline planes, pipeline hooks on|off, pipeline meter on|off or pipeline patches");
        }
    }
}
