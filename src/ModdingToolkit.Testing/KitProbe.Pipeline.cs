using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace ModdingToolkit.Testing
{
    /// <summary>A copy of the push meter's last window.</summary>
    public struct KitMotion
    {
        /// <summary>The velocity change nobody explained, m/s.</summary>
        public Vector3 Outside;
        /// <summary>Flags of the window.</summary>
        public bool Teleported, Kinematic, FromVehiclePass;
        /// <summary>Its length (0: no complete window) and its step's Time.fixedTime.</summary>
        public float Dt, At;
    }

    // The game fixes, the push meter and the Pipelines page (0.5.0).
    public static partial class KitProbe
    {
        /// <summary>CameraFocusVehicle.timeSinceMoved of a vehicle's camera focus.</summary>
        public static float CameraTimer(Component focus) => VehicleCameraFix.Timer(focus);

        /// <summary>"on", "off (setting)", "off: reason" or "not needed: reason".</summary>
        public static string GameFixState(string id) => GameFixes.Find(id)?.State ?? "unknown";

        // The test helpers below are the camera fix's own.
        private static bool IsCamera(string id) => GameFixes.Camera != null && GameFixes.Find(id) == GameFixes.Camera;

        /// <summary>The fix's row label on the toolkit's settings page.</summary>
        public static string GameFixLabel(string id) => SettingsFeature.ToolkitLabels[GameFixes.Find(id).LabelKey];

        /// <summary>The next <paramref name="frames"/> camera updates count as disagreements.</summary>
        public static void GameFixTestDisagree(string id, int frames) { if (IsCamera(id)) VehicleCameraFix.TestDisagreeFrames = frames; }

        /// <summary>The next moving frames write a too-short step, so the game reads standing; the self-off is held off until a reset.</summary>
        public static void GameFixTestShort(string id, int frames)
        {
            if (!IsCamera(id)) return;
            VehicleCameraFix.TestShortFrames = frames;
            VehicleCameraFix.TestNoSelfOff = true;
        }

        /// <summary>Disagreements this session.</summary>
        public static int GameFixDisagreements(string id) => !IsCamera(id) ? 0 : VehicleCameraFix.Disagreements;

        /// <summary>Back on after a test's self-off.</summary>
        public static void GameFixResetForTest(string id) { if (IsCamera(id)) VehicleCameraFix.ResetForTest(); }

        /// <summary>Starts a new mean for <see cref="GameFixMeanMs"/>.</summary>
        public static void GameFixCostReset(string id) { if (IsCamera(id)) VehicleCameraFix.ResetCost(); }

        /// <summary>Mean cost per camera update, ms.</summary>
        public static double GameFixMeanMs(string id) => !IsCamera(id) ? 0 : VehicleCameraFix.MeanMs;

        /// <summary>Starts (or keeps, for 1 s) the push meter's tracking of the body.</summary>
        public static bool MeterTrack(Rigidbody body)
        {
            if (body == null) return false;
            PushMeter.Since(body);
            return true;
        }

        /// <summary>The body's last window. Also keeps it tracked.</summary>
        public static KitMotion MeterLast(Rigidbody body)
        {
            var w = PushMeter.Since(body);
            return new KitMotion { Outside = w.Outside, Teleported = w.Teleported, Kinematic = w.Kinematic, FromVehiclePass = w.FromVehiclePass, Dt = w.Dt, At = w.At };
        }

        /// <summary>Vehicle-pass calls seen for this body in the last step.</summary>
        public static int MeterPrefixCallsLastStep(Rigidbody body) => PushMeter.PrefixCallsLastStep(body);

        /// <summary>Vehicle-pass calls in the last step, matched or not.</summary>
        public static int MeterRawCallsLastStep() => PushMeter.RawCallsLastStep;

        /// <summary>The prefix's cost with nothing tracked, ms a call.</summary>
        public static double MeterEmptyPrefixMs()
        {
            const int n = 100000;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < n; i++) PushMeter.VehiclePassPrefix(null);
            return sw.Elapsed.TotalMilliseconds / n;
        }

        /// <summary>Takes the toolkit's "before the physics" sample now (once per step anyway).</summary>
        public static void PhysicsTickNow() => PhysicsTick.Before();

        /// <summary>Which debug page F3 shows.</summary>
        public static void DebugPipelinesPage(bool on) => DebugFeature.Page = on ? DebugPage.Pipelines : DebugPage.Main;

        /// <summary>Mean cost of the meter's vehicle-pass prefix, ms a call.</summary>
        public static double MeterPrefixMeanMs() => PushMeter.PrefixMeanMs;
        /// <summary>Mean cost of the meter's per-step work, ms a step.</summary>
        public static double MeterTickMeanMs() => PushMeter.TickMeanMs;
        /// <summary>Starts a new mean for <see cref="ClaimsStepMeanMs"/>.</summary>
        public static void ClaimsStepReset() => PhysicsFeature.ResetStepStats();
        /// <summary>Mean cost of the claims' per-step check, ms a step with claims.</summary>
        public static double ClaimsStepMeanMs() => PhysicsFeature.StepMeanMs;

        /// <summary>The Pipelines page as drawn.</summary>
        public static IReadOnlyList<string> PipelinePageLines() => PipelinePage.Lines();

        /// <summary>The patches on the watched methods, the toolkit's included.</summary>
        public static IReadOnlyList<string> OutsidePatchLines() => PipelinePage.PatchLines();
    }
}
