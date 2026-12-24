// Registrations per (kind, stage), running a stage over a context, failures, the outside scan and the hooks' install.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using BepInEx.Logging;

namespace ModdingToolkit
{
    internal sealed class PipelineReg
    {
        internal ModPipelineHook Hook;
        internal PluginBase Mod;
        internal string Guid;
        internal ModVehicleKind Kind;
        internal int Stage, Id;
        internal long Seq;
        internal ModOrder Order;
        internal ModVehicleHandler Handler;
        internal Func<ModVehicle, bool> Wants;
        internal bool Disposed, NoVelocityLogged;
        internal long Ticks;
        internal int Calls;
        internal string LastError;
    }

    /// <summary>What the plane and helicopter entries share.</summary>
    internal abstract class VehicleEntry
    {
        internal ModVehicle Vehicle;
        internal ModVehicleContext Ctx;
        internal List<PipelineReg> Failed;
        internal readonly ValueAcc[] Acc = new ValueAcc[ValueKeeper.Count], AccSave = new ValueAcc[ValueKeeper.Count];
        internal readonly PushSums Sums = new PushSums();
        internal int LastPassStep = -10, DriverId, PushStep;
        internal bool InActive;
    }

    internal static class PipelineEngine
    {
        private const int Kinds = 8;
        private static readonly string[] StageNames = { "?", "Read", "HostControls", "ValuesBefore", "OwnMovement" };

        private static ModdingToolkitPlugin plugin;
        private static readonly List<PipelineReg> Regs = new List<PipelineReg>();
        private static long seq;
        private static int nextId;

        // What the per-step path reads: replaced whole at each rebuild, never null.
        internal static PipelineReg[] PlaneRead = new PipelineReg[0], PlaneHostControls = new PipelineReg[0],
            PlaneValues = new PipelineReg[0], PlaneOwners = new PipelineReg[0], HeliRead = new PipelineReg[0];
        internal static PipelineReg PlaneRole;
        internal static string PlaneRoleWhy;

        internal static readonly bool[] KindOff = new bool[Kinds];
        private static readonly string[] KindError = new string[Kinds];
        private static readonly bool[] Tried = new bool[Kinds], Installed = new bool[Kinds];
        private static readonly bool[] Pushed = new bool[Kinds];

        internal static bool PlaneUnknown;
        internal static string PlaneUnknownBy, PlaneUnknownName;
        internal static readonly List<string> Marks = new List<string>();

        internal static bool HooksOn;                 // `pipeline hooks on`: the toolkit's own probe is registered
        internal static bool TestTiming;
        internal static bool LogOrder;                // KitProbe: the run order, without allocations in the test's handlers
        internal static readonly int[] OrderLog = new int[1024];
        internal static int OrderCount;
        private static ModPipelineHook planeProbe, heliProbe;

        internal static bool Timing => HooksOn || TestTiming || DebugFeature.PipelinesVisible;

        internal static void LogOnce(string key, string message) => ModdingToolkitPlugin.LogSource?.LogOnce(key, "[pipeline] " + message, LogLevel.Warning);
        private static void Info(string message) => ModdingToolkitPlugin.LogSource?.LogInfo("[pipeline] " + message);
        private static void Warn(string message) => ModdingToolkitPlugin.LogSource?.LogWarning("[pipeline] " + message);

        internal static void Init(ModdingToolkitPlugin p)
        {
            plugin = p;
            PlaneFlightPick.Bind(p);
            ModWorld.Loaded += _ =>
            {
                try { OutsideScan(); WarmUp(); PlaneFlightPick.WorldLoaded(); }
                catch (Exception e) { LogOnce("pipeline-loaded", "the pipeline's world start failed: " + e); }
            };
        }

        internal static ModdingToolkitPlugin Plugin => plugin;

        internal static TR Safe<T, TR>(string member, T arg, Func<T, TR> f, TR fallback)
        {
            try
            {
                if (!NetFeature.OnMain) { LogOnce("pipeline-thread:" + member, member + " off the main thread answers nothing"); return fallback; }
                return f(arg);
            }
            catch (Exception e) { LogOnce("pipeline-api:" + member, member + " failed: " + e); return fallback; }
        }

        internal static bool Available(ModVehicleKind kind) =>
            Safe("Available", kind, k => (k == ModVehicleKind.Plane || k == ModVehicleKind.Helicopter) && !KindOff[(int)k], false);

        internal static bool IsInstalled(ModVehicleKind kind) => Installed[(int)kind];
        internal static string Error(ModVehicleKind kind) => KindError[(int)kind];

        // ---- registration ----

        internal static ModPipelineHook Register(PluginBase mod, string name, ModVehicleKind kind, int stage,
                                                 ModVehicleHandler handler, Func<ModVehicle, bool> wants, ModOrder order)
        {
            try
            {
                if (!NetFeature.OnMain)
                {
                    LogOnce("pipeline-thread-register", $"a pipeline registration off the main thread ({Callbacks.Name(mod)} '{name}') is refused");
                    return new ModPipelineHook(mod, name, "main thread only");
                }
                if (string.IsNullOrEmpty(name)) return new ModPipelineHook(mod, name, "a pipeline hook needs a name");
                if (handler == null || (stage == ModVehicleContext.OwnerStage && wants == null)) return new ModPipelineHook(mod, name, "no handler");
                bool offered = kind == ModVehicleKind.Plane ? stage >= 1 && stage <= 4 : kind == ModVehicleKind.Helicopter && stage == ModVehicleContext.ReadStage;
                string stageName = stage >= 1 && stage <= 4 ? StageNames[stage] : ((ModVehicleStage)stage).ToString();
                if (!offered) return new ModPipelineHook(mod, name, $"{stageName} isn't available for {kind} in this toolkit version");
                if (stage == ModVehicleContext.OwnerStage)
                {
                    var same = Regs.FirstOrDefault(r => r.Kind == kind && r.Stage == stage && r.Mod == mod);
                    if (same != null) return new ModPipelineHook(mod, name, $"{Callbacks.Name(mod)} already owns {kind} movement as '{same.Hook.Name}'");
                }

                Install(kind, scan: false);   // Rebuild scans, with the new registration counted
                if (KindOff[(int)kind]) return new ModPipelineHook(mod, name, KindError[(int)kind]);
                if (kind == ModVehicleKind.Plane && stage == ModVehicleContext.HostStage && !PlanePipeline.InputReachable)
                    return new ModPipelineHook(mod, name, "the game's plane input isn't reachable on this build");

                var hook = new ModPipelineHook(mod, name, null);
                var reg = new PipelineReg
                {
                    Hook = hook, Mod = mod, Guid = mod.Info.Metadata.GUID, Kind = kind, Stage = stage, Handler = handler, Wants = wants,
                    Order = order, Seq = ++seq, Id = ++nextId
                };
                hook.Reg = reg;
                Regs.Add(reg);
                Rebuild();
                return hook;
            }
            catch (Exception e)
            {
                LogOnce("pipeline-api:register", "a pipeline registration failed: " + e);
                return new ModPipelineHook(mod, name, "registration failed: " + e.GetType().Name);
            }
        }

        internal static void Dispose(ModPipelineHook hook)
        {
            try
            {
                if (!NetFeature.OnMain) { LogOnce("pipeline-thread-dispose", "a pipeline hook disposed off the main thread stays registered"); return; }
                var reg = hook.Reg;
                if (reg == null || reg.Disposed) return;
                reg.Disposed = true;
                hook.Active = false;
                hook.Error = "disposed";
                hook.LostTo = null;
                Regs.Remove(reg);
                Rebuild();
            }
            catch (Exception e) { LogOnce("pipeline-api:dispose", "disposing a pipeline hook failed: " + e); }
        }

        internal static void Rebuild()
        {
            var installed = PluginTable.Guids.ToList();
            PlaneRead = Sorted(ModVehicleKind.Plane, ModVehicleContext.ReadStage, installed);
            PlaneHostControls = Sorted(ModVehicleKind.Plane, ModVehicleContext.HostStage, installed);
            PlaneValues = Sorted(ModVehicleKind.Plane, ModVehicleContext.ValuesStage, installed);
            HeliRead = Sorted(ModVehicleKind.Helicopter, ModVehicleContext.ReadStage, installed);
            PlaneOwners = Regs.Where(r => r.Kind == ModVehicleKind.Plane && r.Stage == ModVehicleContext.OwnerStage).ToArray();
            var candidates = PlaneOwners.Select(r =>
            {
                int index = installed.FindIndex(g => string.Equals(g, r.Guid, StringComparison.OrdinalIgnoreCase));
                return new OwnerCandidate { Hook = r, Guid = r.Guid, LoadIndex = index < 0 ? int.MaxValue : index, Seq = r.Seq };
            }).ToList();
            PlaneRole = (PipelineReg)OwnerPick.Role(candidates, PlaneFlightPick.Setting, out PlaneRoleWhy);
            OutsideScan();
            RefreshLostTo();
            PlaneFlightPick.Changed();
            PlanePipeline.RecomputeLive();
            HeliPipeline.RecomputeLive();
        }

        private static PipelineReg[] Sorted(ModVehicleKind kind, int stage, List<string> installed)
        {
            var regs = Regs.Where(r => r.Kind == kind && r.Stage == stage).ToList();
            if (regs.Count == 0) return new PipelineReg[0];
            var entries = regs.Select(r => new StageEntry
            {
                Hook = r, Guid = r.Guid, Before = r.Order.Before, After = r.Order.After, Order = r.Order.Order, Seq = r.Seq
            }).ToList();
            var sorted = StageList.Sort(entries, installed, out var cycle);
            if (cycle.Length > 0)
                Warn($"{Label(kind)} {StageNames[stage]}: Before/After make a loop between {string.Join(", ", cycle)}; using their Order instead");
            return sorted.Select(e => (PipelineReg)e.Hook).ToArray();
        }

        private static string Label(ModVehicleKind kind) => kind == ModVehicleKind.Plane ? "planes" : "helicopters";

        private static bool HasRegs(ModVehicleKind kind) => Regs.Any(r => r.Kind == kind);

        internal static int Count(ModVehicleKind kind)
        {
            if (kind == ModVehicleKind.Plane) return PlaneRead.Length + PlaneHostControls.Length + PlaneValues.Length + PlaneOwners.Length;
            return HeliRead.Length;
        }

        private static void RefreshLostTo()
        {
            foreach (var r in PlaneOwners)
                r.Hook.LostTo = PlaneUnknown ? PlaneUnknownName
                    : r == PlaneRole ? null
                    : PlaneRole != null ? Callbacks.Name(PlaneRole.Mod) : "the normal game";
        }

        // ---- install ----

        internal static void Install(ModVehicleKind kind, bool scan = true)
        {
            int k = (int)kind;
            if (Tried[k]) return;
            Tried[k] = true;   // once: a second patch group of the same name throws
            var group = ModPatches.Group(plugin, kind == ModVehicleKind.Plane ? "plane pipeline" : "helicopter pipeline",
                g => { if (kind == ModVehicleKind.Plane) PipelinePatches.Plane(g); else PipelinePatches.Helicopter(g); });
            if (group.Active) Installed[k] = true;
            else
            {
                KindOff[k] = true;
                KindError[k] = group.Error ?? "the patch group is off";
            }
            PlanePipeline.RecomputeLive();
            HeliPipeline.RecomputeLive();
            if (scan) OutsideScan();
        }

        internal static void NotePush(ModVehicleKind kind) => Pushed[(int)kind] = true;

        private static void WarmUp()
        {
            var methods = new List<MethodInfo>();
            foreach (var kind in new[] { ModVehicleKind.Plane, ModVehicleKind.Helicopter })
            {
                if (!HasRegs(kind) && !Pushed[(int)kind]) continue;
                Install(kind);
                if (!Installed[(int)kind]) continue;
                if (kind == ModVehicleKind.Plane)
                {
                    methods.Add(AccessTools.Method(typeof(PlanePipeline), nameof(PlanePipeline.Prefix)));
                    methods.Add(AccessTools.Method(typeof(PlanePipeline), nameof(PlanePipeline.Postfix)));
                }
                else methods.Add(AccessTools.Method(typeof(HeliPipeline), nameof(HeliPipeline.Prefix)));
            }
            if (methods.Count == 0) return;
            methods.AddRange(Regs.Where(r => r.Handler != null).Select(r => r.Handler.Method));
            PipelinePatches.WarmUp(methods);
        }

        // ---- the toolkit's own probe (`pipeline hooks on|off`) ----

        internal static void Hooks(bool on)
        {
            HooksOn = on;
            planeProbe?.Dispose();
            heliProbe?.Dispose();
            planeProbe = heliProbe = null;
            if (!on) return;
            planeProbe = Register(plugin, "probe", ModVehicleKind.Plane, ModVehicleContext.ReadStage, Probe, null, default);
            heliProbe = Register(plugin, "probe", ModVehicleKind.Helicopter, ModVehicleContext.ReadStage, Probe, null, default);
        }

        private static void Probe(ref ModVehicleContext s) { }

        // ---- running ----

        internal static void Note(int stage, int rank)
        {
            if (OrderCount < OrderLog.Length) OrderLog[OrderCount++] = stage * 100 + rank;
        }

        /// <summary>Runs one stage's handlers in order. No LINQ, closures or boxing: once per vehicle per step.</summary>
        internal static void Run(PipelineReg[] regs, VehicleEntry e, int stage, bool readOnly)
        {
            bool timing = Timing;
            for (int i = 0; i < regs.Length; i++)
            {
                var reg = regs[i];
                if (reg.Disposed || (e.Failed != null && e.Failed.Contains(reg))) continue;
                e.Ctx.stage = stage;
                e.Ctx.rank = i;
                e.Ctx.hookId = reg.Id;
                if (LogOrder) Note(stage, i);
                long start = timing ? Stopwatch.GetTimestamp() : 0;
                if (stage == ModVehicleContext.ValuesStage)
                    for (int v = 0; v < ValueKeeper.Count; v++) e.AccSave[v] = e.Acc[v];
                try
                {
                    var work = e.Ctx;
                    reg.Handler(ref work);
                    if (!readOnly) e.Ctx = work;
                }
                catch (Exception ex)
                {
                    if (stage == ModVehicleContext.ValuesStage)
                        for (int v = 0; v < ValueKeeper.Count; v++) e.Acc[v] = e.AccSave[v];
                    Fail(reg, e, ex);
                }
                if (timing) { reg.Ticks += Stopwatch.GetTimestamp() - start; reg.Calls++; }
            }
        }

        /// <summary>A mod's code threw: skipped for that vehicle until it's boarded or enabled again.</summary>
        internal static void Fail(PipelineReg reg, VehicleEntry e, Exception ex)
        {
            (e.Failed ?? (e.Failed = new List<PipelineReg>())).Add(reg);
            reg.LastError = ex.GetType().Name;
            ModdingToolkitPlugin.LogSource?.LogOnce("pipeline-fail:" + reg.Id + ":" + ex.GetType().Name,
                $"[pipeline] {Callbacks.Name(reg.Mod)} '{reg.Hook.Name}' failed on {e.Vehicle}: {ex}; skipped for that vehicle until it's boarded or enabled again",
                LogLevel.Error);
        }

        /// <summary>The toolkit's own code threw inside a patch: the game flies that kind for the rest of the session.</summary>
        internal static void KindFailed(ModVehicleKind kind, VehicleEntry entry, Exception ex)
        {
            try
            {
                if (kind == ModVehicleKind.Plane && entry != null) PlanePipeline.Abandon((PlaneEntry)entry);
                int k = (int)kind;
                if (KindOff[k]) return;
                KindOff[k] = true;
                KindError[k] = "the toolkit's " + Label(kind).TrimEnd('s') + " hooks failed: " + ex.GetType().Name;
                foreach (var r in Regs)
                    if (r.Kind == kind) { r.Hook.Active = false; r.Hook.Error = KindError[k]; }
                PlanePipeline.RecomputeLive();
                HeliPipeline.RecomputeLive();
                if (kind == ModVehicleKind.Plane) PushRouter.FlushPlanes();
                ModdingToolkitPlugin.LogSource?.LogError($"[pipeline] {KindError[k]}; the game flies every {Label(kind).TrimEnd('s')} from here on: {ex}");
            }
            catch (Exception e) { LogOnce("pipeline-kindfailed", "turning a kind off failed: " + e); }
        }

        /// <summary>Two hooks that can't both have their way on one value: one log line, and a mark on the page.</summary>
        internal static void Mark(int value, int first, int second, bool sets)
        {
            // Comes on every pass while the two persist: nothing is searched or built the second time.
            if (!Marked.Add((long)first << 32 | (long)second << 4 | (long)(value << 1) | (sets ? 1L : 0L))) return;
            var a = Regs.FirstOrDefault(r => r.Id == first);
            var b = Regs.FirstOrDefault(r => r.Id == second);
            if (a == null || b == null) return;
            var name = ((ModVehicleValue)value).ToString();
            var text = $"two {(sets ? "Sets" : "limits that cross")} on {name}: {Callbacks.Name(a.Mod)} '{a.Hook.Name}' and {Callbacks.Name(b.Mod)} '{b.Hook.Name}'";
            text += $" ({Callbacks.Name(b.Mod)} wins)";
            Marks.Add(text);
            Warn($"planes: two {(sets ? "Sets" : "limits that cross")} on {name}, {Callbacks.Name(a.Mod)} '{a.Hook.Name}' and {Callbacks.Name(b.Mod)} '{b.Hook.Name}': {Callbacks.Name(b.Mod)} wins (it runs later)");
        }

        private static readonly HashSet<long> Marked = new HashSet<long>();

        // ---- mods outside the pipeline ----

        private static readonly string[] OutsideWatched = { "SimulateVehicleInput", "FixedUpdate_Special" };

        internal static void OutsideScan()
        {
            try { Scan(); }
            catch (Exception e) { LogOnce("pipeline-outside", "couldn't read other mods' plane patches: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Scan()
        {
            var found = new List<(string Name, string Method)>();
            var exempt = Regs.Where(r => r.Kind == ModVehicleKind.Plane).Select(r => r.Guid).Distinct().ToList();
            foreach (var methodName in OutsideWatched)
                foreach (var method in AccessTools.GetDeclaredMethods(typeof(PlayerPlaneMovement)).Where(m => m.Name == methodName))
                {
                    var info = Harmony.GetPatchInfo(method);
                    if (info == null) continue;
                    foreach (var patch in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers))
                    {
                        var id = patch.owner;
                        if (IsOf(id, ModdingToolkitPlugin.PluginGuid) || exempt.Any(g => IsOf(id, g))) continue;
                        var name = PipelinePage.OwnerName(id);
                        if (!found.Any(f => f.Name == name)) found.Add((name, methodName));
                    }
                }
            bool unknown = found.Count > 0;
            string by = unknown ? found[0].Name + " patches " + found[0].Method + (found.Count > 1 ? $" +{found.Count - 1} more" : "") : null;
            if (unknown == PlaneUnknown && by == PlaneUnknownBy) return;
            PlaneUnknown = unknown;
            PlaneUnknownBy = by;
            PlaneUnknownName = unknown ? found[0].Name : null;
            RefreshLostTo();
            if (unknown) Info($"planes: flown by an outside mod ({by}); pipeline owners wait, lasting pushes are re-fed (eased) after it");
            else Info("planes: no outside mod flies them any more");
        }

        private static bool IsOf(string harmonyId, string guid) =>
            harmonyId == guid || harmonyId.StartsWith(guid + ".", StringComparison.Ordinal);
    }
}
