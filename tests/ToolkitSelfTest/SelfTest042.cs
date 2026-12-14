// ToolkitSelfTest: checks for ModdingToolkit 0.4.1's graphics part: ModCameras, ModGraphics, ModPostFx, ModTime and ModPlayer.ShakeCamera
// (graphics.md section 4). The split-screen checks add a second local player the way LocalPlayerManager does when a pad presses
// join: the next free local id, the Rewired player of that id, a player profile, then ClientRequestLocalPlayerJoin (private on
// 0.9.6.5, so all of it goes through reflection). Then it drops that player out again.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        // ---- split-screen helpers ----

        private static List<PlayerController> LocalControllers() =>
            UnitySingleton<GameInstance>.Instance.GetPlayerControllers().Where(p => p && p.IsLocal()).ToList();

        private static List<GameplayCamera> GameplayCameras()
        {
            var m = UnitySingleton<GameplayCameraManager>.Instance;
            return m ? m.GetCameras().Where(c => c).ToList() : new List<GameplayCamera>();
        }

        private static string Rects() => string.Join(" ", GameplayCameras().Select(c => { var r = c.GetCamera().rect; return $"[{r.x:0.##},{r.y:0.##} {r.width:0.##}x{r.height:0.##}]"; }));

        private sealed class Outcome { public bool Ok; }

        private static PlayerController _joined;

        /// <summary>Adds a second local player; true when its controller and camera exist and the viewports split.</summary>
        private IEnumerator JoinSecondPlayer(Outcome result)
        {
            result.Ok = false;
            var lpmType = typeof(LocalPlayerManager);
            var lpm = UnitySingleton<LocalPlayerManager>.Instance;
            var getId = AccessTools.Method(lpmType, "GetAvaliableLocalId");
            var join = AccessTools.Method(lpmType, "ClientRequestLocalPlayerJoin");
            var select = AccessTools.Field(lpmType, "LocalPlayerPlayerSelect");
            if (!lpm || getId == null || join == null || select == null)
            {
                Check("split-screen: the game's join members exist", false, $"lpm {(bool)lpm}, id {getId != null}, join {join != null}, select {select != null}");
                yield break;
            }
            var pcs0 = LocalControllers();
            int cams0 = GameplayCameras().Count;
            int id = (int)getId.Invoke(lpm, null);
            var rp = Rewired.ReInput.players.GetPlayer(id);
            if (id <= 0 || rp == null) { Check("split-screen: a free local id and its Rewired player", false, $"id {id}"); yield break; }
            PlatformInstance.Instance.SetRewiredPlayerByLocalID(id, rp);
            int last = SaveGameManager.Instance.GetLastSelectedPlayerSlot();
            ((Dictionary<int, int>)select.GetValue(null))[id] = last == 0 ? 1 : 0;   // another profile than player 1's
            join.Invoke(lpm, new object[] { rp });
            yield return WaitFor(() => LocalControllers().Count > pcs0.Count && GameplayCameras().Count > cams0, 60f);
            _joined = LocalControllers().FirstOrDefault(p => !pcs0.Contains(p));
            if (_joined == null) { Check("split-screen: a second local player joins without a pad", false, $"{LocalControllers().Count} players, {GameplayCameras().Count} cameras"); yield break; }
            // The viewports split once the settings apply (0.9.6.5 waits on a loading screen first).
            yield return WaitFor(() => GameplayCameras().Select(c => c.GetCamera().rect).Distinct().Count() == GameplayCameras().Count, 30f);
            result.Ok = GameplayCameras().Select(c => c.GetCamera().rect).Distinct().Count() == GameplayCameras().Count;
            // A new camera shows a loading screen until it has focus, which switches every camera off: wait it out.
            float t0 = Time.realtimeSinceStartup;
            yield return WaitFor(() => !UnitySingleton<UILoadingCanvas>.Instance.IsShowingLoading() && GameplayCameras().All(c => c.GetCamera().enabled), 60f);
            Info($"split-screen: local id {_joined.GetLocalPlayerid()} joined; {Rects()}; cameras rendering after {Time.realtimeSinceStartup - t0:0.0} s");
        }

        private IEnumerator DropSecondPlayer(Outcome result)
        {
            result.Ok = false;
            var lpm = UnitySingleton<LocalPlayerManager>.Instance;
            var dropout = AccessTools.Method(typeof(LocalPlayerManager), "ClientRequestLocalPlayerDropout");
            if (_joined == null || dropout == null) yield break;
            int pcs = LocalControllers().Count, cams = GameplayCameras().Count;
            dropout.Invoke(lpm, new object[] { _joined });
            yield return WaitFor(() => LocalControllers().Count == pcs - 1 && GameplayCameras().Count == cams - 1, 60f);
            result.Ok = LocalControllers().Count == pcs - 1 && GameplayCameras().Count == cams - 1;
            _joined = null;
        }

        // ---- order stamps: the game's pre-cull writer, the toolkit's hook, the reflection probes ----

        private static readonly List<string> Stamps = new List<string>();
        private static bool _stamping;
        private static void Stamp(object gameCamera, string what)
        {
            if (_stamping && gameCamera is UnityEngine.Object o) Stamps.Add($"{Time.frameCount}:{o.GetInstanceID()}:{what}");
        }
        private static void WriterPostfix(object __0) => Stamp(__0, "writer");
        private static void ProbePrefix(object __0) => Stamp(__0, "probe");

        // ---- one player: A, B, D, E ----

        private IEnumerator Checks042()
        {
            Check("0.4.1 graphics: every facade is available", ModCameras.Available && ModGraphics.Available && ModPostFx.Available && ModTime.Available,
                $"cameras {ModCameras.Available}, graphics {ModGraphics.Available}, postfx {ModPostFx.Available}, time {ModTime.Available}");
            var all = ModCameras.All;
            Check("cameras: one camera for the one local player", all.Count == 1 && ModCameras.Count == 1, $"All {all.Count}, Count {ModCameras.Count}");
            if (all.Count == 0) yield break;
            var c0 = all[0];
            Check("cameras: its id, layer, Unity camera and player", c0.LocalPlayerId == 0 && c0.PlayerLayer == LayerMask.NameToLayer("Player1")
                && c0.Camera != null && c0.Camera.gameObject.layer == c0.PlayerLayer && c0.IsValid && c0.Player != null && c0.Player.IsLocal && c0.Player.LocalPlayerId == 0,
                $"id {c0.LocalPlayerId}, layer {LayerMask.LayerToName(c0.PlayerLayer)}, camera {(c0.Camera != null)}, player {c0.Player}");
            var triggers = UnityEngine.Object.FindObjectsOfType<AmbientTrigger>();
            Info($"cameras: InAmbientTrigger {c0.InAmbientTrigger}; {triggers.Length} ambient triggers loaded: " +
                 string.Join(", ", triggers.Select(t => t.gameObject.name).Distinct().Take(40)));

            // Order and once-per-frame, with a fog sentinel that a later onCameraPrePostCull subscriber must see.
            var stampHarmony = new Harmony("cwan.toolkitselftest.stamps");
            bool probesStamped = false;
            try
            {
                var writer = AccessTools.Method(typeof(DayNightCycle), "OnCameraPreCull", new[] { typeof(GameplayCamera) });
                if (writer != null) stampHarmony.Patch(writer, postfix: new HarmonyMethod(AccessTools.Method(typeof(SelfTest), nameof(WriterPostfix))));
                var probeType = AccessTools.TypeByName("WobblyPlanarReflectionProbe");
                var probe = probeType == null ? null : AccessTools.Method(probeType, "OnCameraPreRender", new[] { typeof(GameplayCamera) });
                if (probe != null) { stampHarmony.Patch(probe, prefix: new HarmonyMethod(AccessTools.Method(typeof(SelfTest), nameof(ProbePrefix)))); probesStamped = true; }
            }
            catch (Exception e) { Info("cameras: stamping failed: " + e.Message); }
            Stamps.Clear();
            int sentinelInSub = 0, sentinelAfter = 0, beforeCalls = 0;
            float savedFog = 0f;
            Action<GameplayCamera> sub = gc => { if (Mathf.Approximately(RenderSettings.fogEndDistance, 12345f)) sentinelInSub++; };
            UnitySingleton<GameplayCameraManager>.Instance.onCameraPrePostCull.AddCallback(sub);
            var hb = ModCameras.OnBeforeRender(this, "selftest stamp", c => { beforeCalls++; Stamp(c.GameCamera, "toolkit"); savedFog = RenderSettings.fogEndDistance; RenderSettings.fogEndDistance = 12345f; });
            var ha = ModCameras.OnAfterRender(this, "selftest stamp", c => { if (Mathf.Approximately(RenderSettings.fogEndDistance, 12345f)) sentinelAfter++; RenderSettings.fogEndDistance = savedFog; });
            _stamping = true;
            yield return Frames(30);
            _stamping = false;
            hb.Dispose(); ha.Dispose();
            UnitySingleton<GameplayCameraManager>.Instance.onCameraPrePostCull.RemoveCallback(sub);
            try { stampHarmony.UnpatchSelf(); } catch { }
            var toolkit = Stamps.Where(s => s.EndsWith(":toolkit")).ToList();
            var perFrame = toolkit.GroupBy(s => s.Substring(0, s.LastIndexOf(':'))).ToList();
            Check("cameras: OnBeforeRender runs once per camera per frame", toolkit.Count >= 20 && perFrame.All(g => g.Count() == 1), $"{toolkit.Count} calls in {perFrame.Count} frame-cameras");
            int writerFirst = 0, writerMissing = 0, probeAfter = 0, probeBefore = 0;
            foreach (var g in perFrame)
            {
                string key = g.Key;
                int iT = Stamps.IndexOf(key + ":toolkit");
                int iW = Stamps.FindIndex(s => s == key + ":writer");
                int iP = Stamps.FindIndex(s => s == key + ":probe");
                if (iW < 0) writerMissing++; else if (iW < iT) writerFirst++;
                if (iP >= 0) { if (iP > iT) probeAfter++; else probeBefore++; }
            }
            Check("cameras: OnBeforeRender runs after the day-night cycle's per-camera write", writerFirst > 0 && writerFirst + writerMissing == perFrame.Count, $"after {writerFirst}, writer missing {writerMissing} of {perFrame.Count}");
            if (probesStamped && probeAfter + probeBefore > 0)
                Check("cameras: OnBeforeRender runs before the reflection probes", probeBefore == 0, $"probes after {probeAfter}, before {probeBefore}");
            else Info($"cameras: no reflection probe rendered (stamped {probesStamped}); the probe order is checked where one renders");
            Check("cameras: a later onCameraPrePostCull subscriber sees what OnBeforeRender wrote", sentinelInSub > 0 && sentinelInSub >= beforeCalls - 1, $"{sentinelInSub} of {beforeCalls}");
            Check("cameras: OnAfterRender still sees it", sentinelAfter > 0 && sentinelAfter >= beforeCalls - 1, $"{sentinelAfter} of {beforeCalls}");

            // Handler order, and a throwing handler.
            var seq = new List<string>();
            var hooks = new List<ModCameraHook>
            {
                ModCameras.OnBeforeRender(this, "order 10", c => seq.Add("b10"), 10),
                ModCameras.OnBeforeRender(this, "order 0 first", c => seq.Add("b0a")),
                ModCameras.OnBeforeRender(this, "order 0 second", c => seq.Add("b0b")),
                ModCameras.OnAfterRender(this, "order 10", c => seq.Add("a10"), 10),
                ModCameras.OnAfterRender(this, "order 0 first", c => seq.Add("a0a")),
                ModCameras.OnAfterRender(this, "order 0 second", c => seq.Add("a0b")),
            };
            var thrower = ModCameras.OnBeforeRender(this, "throws", c => { seq.Add("throw"); throw new InvalidOperationException("selftest throw"); }, 5);
            yield return Frames(3);
            foreach (var h in hooks) h.Dispose();
            string first = string.Join(" ", seq.Take(7));
            Check("cameras: before-handlers run lowest order first, ties in order added; after-handlers the reverse", first == "b0a b0b throw b10 a10 a0b a0a", first);
            Check("cameras: a throwing handler stops once, logged, and the next handler still runs", !thrower.Active && thrower.Error != null && thrower.Error.Contains("selftest throw")
                && seq.Count(s => s == "throw") == 1 && ModSafe.FailureCount(this, "camera hook (before render) throws") == 1,
                $"active {thrower.Active}, error {thrower.Error}, throws {seq.Count(s => s == "throw")}");
            Check("cameras: disposed hooks stop", hooks.All(h => !h.Active));

            // A failing hook stops its pair (the mod's other hooks with the same name), and nothing else. A failed before-hook's
            // after-hook runs once more for that camera, to undo what it wrote before throwing.
            var pairSeq = new List<string>();
            var pairBefore = ModCameras.OnBeforeRender(this, "pair", c => { pairSeq.Add("b"); throw new InvalidOperationException("selftest pair"); });
            var pairAfter = ModCameras.OnAfterRender(this, "pair", c => pairSeq.Add("a"));
            var notPair = ModCameras.OnAfterRender(this, "not the pair", c => pairSeq.Add("o"));
            yield return Frames(3);
            notPair.Dispose();
            Check("cameras: a failing before-hook stops its pair (same mod and name) after one last restore, and nothing else",
                !pairBefore.Active && !pairAfter.Active && pairAfter.Error != null && pairAfter.Error.Contains("pair")
                && pairSeq.Count(x => x == "b") == 1 && pairSeq.Count(x => x == "a") == 1 && pairSeq.IndexOf("a") > pairSeq.IndexOf("b") && pairSeq.Contains("o"),
                $"before {pairBefore}; after {pairAfter}; ran {string.Join(" ", pairSeq.Take(8))}");

            // ModGraphics: QualityReset before the game's settings handlers, then Applied; Options read the game's data.
            var ev = new List<string>();
            float shadowSeen = -1f;
            Action onReset = () => { ev.Add("reset:" + ModCameras.Count); QualitySettings.shadowDistance = 77.7f; };
            Action onApplied = () => ev.Add("applied");
            Action gameSide = () => shadowSeen = QualitySettings.shadowDistance;
            ModGraphics.QualityReset += onReset;
            ModGraphics.Applied += onApplied;
            SaveGameManager.onApplySettings = gameSide + SaveGameManager.onApplySettings;   // first of the game's handlers
            var sgm = SaveGameManager.InstanceRaw;
            var data = sgm.GetGraphicsData();
            float distWas = data.renderDistance;
            float distNew = distWas > 0.7f ? 0.6f : 0.9f;
            data.renderDistance = distNew;
            sgm.ApplyAllSettings();
            SaveGameManager.onApplySettings -= gameSide;
            ModGraphics.QualityReset -= onReset;
            ModGraphics.Applied -= onApplied;
            Check("graphics: an apply raises QualityReset then Applied, once each", string.Join(" ", ev) == "reset:1 applied", string.Join(" ", ev));
            Check("graphics: a value set in QualityReset is there for the game's settings handlers", Mathf.Approximately(shadowSeen, 77.7f), shadowSeen.ToString("0.0"));
            var o = ModGraphics.Options;
            var reflField = typeof(SaveGraphicsData).GetField("bReflections", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            bool? reflGame = reflField == null ? (bool?)null : (bool)reflField.GetValue(data);
            Check("graphics: Options match the game's data after the apply", o != null && o.QualityLevel == data.qualityLevel && (int)o.Antialiasing == (int)data.antialiasingMode
                && o.Shadows == data.shadows && Mathf.Approximately(o.RenderDistance, distNew) && o.Hdr == data.bAllowHDR && o.Reflections == reflGame,
                $"{o}; game reflections {(reflGame.HasValue ? reflGame.ToString() : "n/a")}");
            Info($"graphics: Options {o}");
            data.renderDistance = distWas;
            sgm.ApplyAllSettings();
            Check("graphics: Options follow a change", ModGraphics.Options != null && Mathf.Approximately(ModGraphics.Options.RenderDistance, distWas), ModGraphics.Options?.ToString());

            // ModTime.
            Check("time: a cycle, the sun and the moon on the island", ModTime.HasCycle && ModTime.Sun != null && ModTime.Moon != null && ModTime.TimeOfDay >= 0f && ModTime.TimeOfDay < 360f,
                $"cycle {ModTime.HasCycle}, sun {ModTime.Sun != null}, moon {ModTime.Moon != null}, time {ModTime.TimeOfDay:0.00}");
            var cycle = DayNightCycle.Instance;
            float t0 = ModTime.TimeOfDay;
            yield return new WaitForSecondsRealtime(3f);
            float t1 = ModTime.TimeOfDay;
            Check("time: it advances", Mathf.Abs(Mathf.DeltaAngle(t0, t1)) > 0.05f, $"{t0:0.000} to {t1:0.000}");
            var days = new List<bool>();
            Action<bool> onDay = d => days.Add(d);
            ModTime.DayChanged += onDay;
            cycle.SetTimeOfDay(90f); yield return Frames(3); days.Clear();
            cycle.SetTimeOfDay(179.9f); yield return Frames(3);
            Check("time: 179.9 is still day", days.Count == 0 && ModTime.IsDay, string.Join(",", days));
            cycle.SetTimeOfDay(181f); yield return Frames(3);
            Check("time: 181 raises DayChanged(false) once", days.Count == 1 && !days[0] && !ModTime.IsDay, string.Join(",", days));
            days.Clear();
            cycle.SetTimeOfDay(359.9f); yield return Frames(2);
            cycle.SetTimeOfDay(0.1f); yield return Frames(3);
            Check("time: past midnight to 0.1 raises DayChanged(true) once", days.Count == 1 && days[0] && ModTime.IsDay, string.Join(",", days));
            ModTime.DayChanged -= onDay;

            // A handler that changes the time back gets no nested event; the new state follows once every handler saw the first.
            var rounds = new List<string>();
            Action<bool> flipBack = d => { rounds.Add("A:" + d); if (!d) cycle.SetTimeOfDay(0.2f); };
            Action<bool> second = d => rounds.Add("B:" + d);
            ModTime.DayChanged += flipBack; ModTime.DayChanged += second;
            try { cycle.SetTimeOfDay(181f); yield return Frames(3); }
            finally { ModTime.DayChanged -= flipBack; ModTime.DayChanged -= second; }
            Check("time: a handler that changes the time: every handler sees false, then every handler sees true", string.Join(" ", rounds) == "A:False B:False A:True B:True" && ModTime.IsDay,
                string.Join(" ", rounds));
            cycle.SetTimeOfDay(t0);

            // ModPlayer.ShakeCamera.
            var offField = AccessTools.Field(typeof(GameplayCamera), "shakeOffset");
            bool shook = c0.Player != null && c0.Player.ShakeCamera(1f, 0.3f, 0.1f);
            float maxOff = 0f;
            for (int i = 0; i < 40; i++)
            {
                yield return null;
                if (offField != null && c0.GameCamera != null) maxOff = Mathf.Max(maxOff, ((Vector3)offField.GetValue(c0.GameCamera)).magnitude);
            }
            Check("players: ShakeCamera shakes a local player's camera", shook && maxOff > 0.01f, $"returned {shook}, largest offset {maxOff:0.000} (field {(offField != null)})");
        }

        // ---- two players: A's join and leave, C ----

        private static Color MeanColor(Texture2D shot, Rect viewport)
        {
            // The middle 60% of the viewport, away from the minimap and prompts.
            float r = 0, g = 0, b = 0; int n = 0;
            for (int i = 0; i < 16; i++)
                for (int j = 0; j < 16; j++)
                {
                    float x = viewport.x + viewport.width * (0.2f + 0.6f * i / 15f);
                    float y = viewport.y + viewport.height * (0.2f + 0.6f * j / 15f);
                    var c = shot.GetPixel((int)(x * (shot.width - 1)), (int)(y * (shot.height - 1)));
                    r += c.r; g += c.g; b += c.b; n++;
                }
            return new Color(r / n, g / n, b / n);
        }

        private IEnumerator Capture(Action<Texture2D> got)
        {
            yield return new WaitForEndOfFrame();
            got(ScreenCapture.CaptureScreenshotAsTexture());
        }

        private IEnumerator SplitChecks042()
        {
            var c0 = ModCameras.All.FirstOrDefault();
            if (c0 == null) { Check("split-screen: a first camera", false); yield break; }
            var red = ScriptableObject.CreateInstance<PostProcessProfile>();
            var cg = red.AddSettings<ColorGrading>();
            cg.enabled.Override(true);
            cg.gradingMode.Override(GradingMode.LowDefinitionRange);
            cg.colorFilter.Override(new Color(1f, 0f, 0f));
            var plain = ScriptableObject.CreateInstance<PostProcessProfile>();
            var vol = ModPostFx.AddVolume(this, "selftest tint", 5000f, c => c.LocalPlayerId == 1 ? red : plain);
            var v0 = vol.For(c0);
            Check("postfx: AddVolume puts a volume on the existing camera, on its layer", vol.Active && v0 != null && v0.gameObject.layer == c0.PlayerLayer && v0 is PostProcessVolume pv0 && pv0.isGlobal,
                $"active {vol.Active}, volume {(v0 != null)}");

            var ev = new List<string>();
            Action onReset = () => ev.Add("reset:" + ModCameras.Count);
            Action onApplied = () => ev.Add("applied");
            Action<ModCamera> onAdded = c => ev.Add($"added:{c.LocalPlayerId}:{c.Player != null}:{c.Camera != null && c.Camera.gameObject.layer == c.PlayerLayer}:{c.PlayerLayer == LayerMask.NameToLayer("Player" + (c.LocalPlayerId + 1))}:{ModCameras.Count}:{vol.For(c) != null}");
            Action<ModCamera> onRemoved = c => ev.Add("removed:" + c.LocalPlayerId);
            Action<ModCamera> onChanged = c => ev.Add("changed:" + c.LocalPlayerId);
            ModGraphics.QualityReset += onReset; ModGraphics.Applied += onApplied;
            ModCameras.Added += onAdded; ModCameras.Removed += onRemoved; ModCameras.Changed += onChanged;
            try
            {
                var joined = new Outcome();
                yield return JoinSecondPlayer(joined);
                Check("split-screen: a second local player joins without a pad, with its own viewport", joined.Ok, Rects());
                if (!joined.Ok) yield break;
                Info("split-screen: events on the join: " + string.Join(" ", ev));
                int ia = ev.FindIndex(s => s.StartsWith("added:"));
                Check("cameras: a join raises QualityReset (with the new count), Applied, then Added", ia >= 2 && ev[ia - 2] == "reset:2" && ev[ia - 1] == "applied" && ev.Count(s => s.StartsWith("added:")) == 1,
                    string.Join(" ", ev));
                Check("cameras: in Added the camera has its final id, its player, its layer and the count", ia >= 0 && ev[ia] == "added:1:True:True:True:2:True" && !ev.Any(e => e.StartsWith("changed:")),
                    string.Join(" ", ev));
                var c1 = ModCameras.All.FirstOrDefault(c => c.LocalPlayerId == 1);
                Check("cameras: All has both cameras, by id", ModCameras.All.Count == 2 && ModCameras.All[0].LocalPlayerId == 0 && c1 != null, string.Join(", ", ModCameras.All));
                if (c1 == null) yield break;
                var v1 = vol.For(c1);
                Check("postfx: the joiner got a volume, on its own layer", v1 != null && v1.gameObject.layer == c1.PlayerLayer && v1.gameObject.layer != v0.gameObject.layer,
                    v1 == null ? "none" : LayerMask.LayerToName(v1.gameObject.layer));

                // Once per camera per frame with two cameras.
                var calls = new List<string>();
                var h = ModCameras.OnBeforeRender(this, "two cameras", c => calls.Add(Time.frameCount + ":" + c.LocalPlayerId));
                yield return Frames(20);
                h.Dispose();
                var frames = calls.GroupBy(s => s.Substring(0, s.IndexOf(':'))).ToList();
                Check("cameras: with two cameras, OnBeforeRender runs once for each per frame", frames.Count >= 15 && frames.All(g => g.Count() == 2 && g.Distinct().Count() == 2),
                    $"{calls.Count} calls in {frames.Count} frames");

                // The tint shows on the joiner's view only.
                yield return new WaitForSecondsRealtime(1.5f);
                Texture2D shot = null;
                yield return Capture(t => shot = t);
                var m0 = MeanColor(shot, c0.Camera.rect);
                var m1 = MeanColor(shot, c1.Camera.rect);
                UnityEngine.Object.Destroy(shot);
                Check("postfx: the red volume tints the joiner's view only", m1.g < 0.05f && m1.b < 0.05f && m1.r > 0.05f && (m0.g > 0.1f || m0.b > 0.1f),
                    $"player 1 view {m0}, player 2 view {m1}");
                yield return Shot("42-tint-player-2");
                vol.SetWeight(c1, 0f);
                yield return Frames(5);
                yield return Capture(t => shot = t);
                var m1b = MeanColor(shot, c1.Camera.rect);
                UnityEngine.Object.Destroy(shot);
                Check("postfx: SetWeight 0 on that camera removes the tint there", ((PostProcessVolume)v1).weight == 0f && (m1b.g > 0.1f || m1b.b > 0.1f), $"player 2 view {m1b}");

                // The leave.
                ev.Clear();
                var dropped = new Outcome();
                yield return DropSecondPlayer(dropped);
                yield return Frames(2);   // the camera object goes at the end of the frame
                Info("split-screen: events on the leave: " + string.Join(" ", ev));
                int ir = ev.FindIndex(s => s.StartsWith("removed:"));
                Check("cameras: a leave raises QualityReset (with the new count), Applied, then Removed", dropped.Ok && ir >= 2 && ev[ir - 2] == "reset:1" && ev[ir - 1] == "applied" && ev[ir] == "removed:1",
                    string.Join(" ", ev));
                Check("cameras: All is back to one camera, and the joiner's volume is gone", ModCameras.All.Count == 1 && vol.For(c1) == null && !c1.IsValid,
                    $"{string.Join(", ", ModCameras.All)}; volume {(vol.For(c1) != null)}, camera valid {c1.IsValid}");
            }
            finally
            {
                ModGraphics.QualityReset -= onReset; ModGraphics.Applied -= onApplied;
                ModCameras.Added -= onAdded; ModCameras.Removed -= onRemoved; ModCameras.Changed -= onChanged;
                vol.Dispose();
            }
            yield return Frames(2);
            Check("postfx: Dispose leaves no volume objects", !UnityEngine.Object.FindObjectsOfType<PostProcessVolume>().Any(v => v.gameObject.name == "ModPostFx selftest tint") && !vol.Active);
            if (_joined != null) { var again = new Outcome(); yield return DropSecondPlayer(again); }
        }
    
        // ================================================================== time on a world load
        // Last: it leaves the world. A night is saved (the run script puts the copy's saves back), the world loads again, and
        // nothing may fire from the leave until after Loaded, while IsDay already reads night in Loaded. If the time doesn't
        // come back near 250 the save didn't keep it, and the check says so instead of passing on a day load.
        private IEnumerator TimeReloadChecks041()
        {
            var cycle = DayNightCycle.InstanceExists ? DayNightCycle.Instance : null;
            if (!ModTime.HasCycle || cycle == null) { Skip("time on a reload: no cycle on the island"); yield break; }
            cycle.SetTimeOfDay(250f);
            yield return Frames(3);
            int calls = 0; bool savedOk = false;
            ModSaves.SaveNow(this, ok => { calls++; savedOk = ok; });
            float t0 = Time.realtimeSinceStartup;
            while (calls == 0 && Time.realtimeSinceStartup - t0 < 40f) yield return null;
            if (!savedOk) { Check("time on a reload: the night saves", false, calls == 0 ? "no callback in 40 s" : "SaveNow reported false"); yield break; }

            var events = new List<string>();
            bool? dayAtLoaded = null; float timeAtLoaded = -1f;
            Action<bool> onDay = d => events.Add($"{d} (kind {ModWorld.Kind}, time {ModTime.TimeOfDay:0.0})");
            Action<WorldKind> onLoaded = k => { if (k == WorldKind.Island) { dayAtLoaded = ModTime.IsDay; timeAtLoaded = ModTime.TimeOfDay; } };
            ModTime.DayChanged += onDay; ModWorld.Loaded += onLoaded;
            try
            {
                Info("time on a reload: leaving for the main menu");
                WobblyNetworkManager.Instance?.Disconnect();
                UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu);
                t0 = Time.realtimeSinceStartup;
                while (ModWorld.Kind != WorldKind.MainMenu && Time.realtimeSinceStartup - t0 < 120f) yield return null;
                if (ModWorld.Kind != WorldKind.MainMenu) { Check("time on a reload: the main menu loads", false, "120 s"); yield break; }
                Info($"time on a reload: main menu, cycle {ModTime.HasCycle}, time {ModTime.TimeOfDay:0.0}, day {ModTime.IsDay}");
                yield return new WaitForSecondsRealtime(3f);
                SaveGameManager.Instance.SetActiveSlot(slot => UnitySingleton<GameInstance>.Instance.Play(false, LoadScene.WobblyIsland, WobblyNetworkFilter.Game), _slot.Value);
                t0 = Time.realtimeSinceStartup;
                while (dayAtLoaded == null && Time.realtimeSinceStartup - t0 < 180f) yield return null;
                if (dayAtLoaded == null) { Check("time on a reload: the island loads again", false, "no ModWorld.Loaded(Island) in 180 s"); yield break; }
                yield return new WaitForSecondsRealtime(5f);
            }
            finally { ModTime.DayChanged -= onDay; ModWorld.Loaded -= onLoaded; }
            Info($"time on a reload: in Loaded time {timeAtLoaded:0.0}, day {dayAtLoaded}; 5 s later time {ModTime.TimeOfDay:0.0}; events: {(events.Count == 0 ? "none" : string.Join("; ", events))}");
            Check("time on a reload: the saved night comes back (else the next checks test nothing)", Mathf.Abs(Mathf.DeltaAngle(ModTime.TimeOfDay, 250f)) < 30f, $"time {ModTime.TimeOfDay:0.0}");
            Check("time on a reload: in ModWorld.Loaded, IsDay already reads the loaded night", dayAtLoaded == false, $"day {dayAtLoaded}, time {timeAtLoaded:0.0}");
            Check("time on a reload: no DayChanged from leaving the world until 5 s after it loaded", events.Count == 0, string.Join("; ", events));
        }
    }
}
