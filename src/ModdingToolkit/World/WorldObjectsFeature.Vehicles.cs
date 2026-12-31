using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HawkNetworking;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Standing things that drive (<see cref="ModStandingOptions.Drives"/>), and the game's vehicle paint on any standing
    /// thing that has it. In the hand a vehicle is the same copy as any standing thing, with a box at each wheel.
    /// </summary>
    internal static partial class WorldObjectsFeature
    {
        private const float StillSpeed = 0.3f, StillFor = 1f, SettleAtMost = 8f, WheelWidth = 0.3f;

        private static readonly HashSet<Handle> Settling = new HashSet<Handle>();
        private static int paintId;

        /// <summary>For the self-test: how many vehicles are settling.</summary>
        internal static int SettlingCount => Settling.Count;

        // ------------------------------------------------------------------ the copy's wheels

        /// <summary>A wheel of the copy before its scripts and colliders go: where it sits in the hierarchy, and its size.</summary>
        private struct Wheel
        {
            internal int[] Path;   // child numbers from the root: an object Strip replaces keeps its own
            internal Vector3 Center;
            internal float Radius;
        }

        private static List<Wheel> NoteWheels(GameObject copy)
        {
            var found = new List<Wheel>();
            foreach (var w in copy.GetComponentsInChildren<WheelCollider>(true))
            {
                if (w == null) continue;
                var path = new List<int>();
                for (var t = w.transform; t != null && t != copy.transform; t = t.parent) path.Add(t.GetSiblingIndex());
                path.Reverse();
                found.Add(new Wheel { Path = path.ToArray(), Center = w.center, Radius = w.radius });
            }
            return found;
        }

        // The copy has no wheel colliders: without these its box would end at the floor of the car. Unrotated, so they're tight.
        private static void WheelBoxes(GameObject copy, List<Wheel> wheels)
        {
            var root = copy.transform;
            var scale = root.lossyScale;
            foreach (var w in wheels)
            {
                var t = root;
                foreach (int i in w.Path) t = t.GetChild(i);
                Bounds? all = null;
                foreach (var r in t.GetComponentsInChildren<Renderer>())
                {
                    if (r == null || !r.enabled || r.bounds.size == Vector3.zero) continue;
                    if (all == null) { all = r.bounds; continue; }
                    var box = all.Value;
                    box.Encapsulate(r.bounds);
                    all = box;
                }
                float high = 2f * w.Radius * Mathf.Abs(t.lossyScale.y);
                var seen = all ?? new Bounds(t.TransformPoint(w.Center), new Vector3(WheelWidth, high, high));
                var added = copy.AddComponent<BoxCollider>();
                added.center = root.InverseTransformPoint(seen.center);
                added.size = new Vector3(seen.size.x / Mathf.Max(Mathf.Abs(scale.x), 1e-4f),
                    seen.size.y / Mathf.Max(Mathf.Abs(scale.y), 1e-4f), seen.size.z / Mathf.Max(Mathf.Abs(scale.z), 1e-4f));
            }
        }

        // ------------------------------------------------------------------ paint

        /// <summary>A copy of the prefab for this standing thing, in its colour.</summary>
        private static GameObject CopyFor(Standing s, GameObject prefab, Vector3 position, Quaternion rotation)
        {
            var copy = MakeCopy(prefab, position, rotation, s.Works, s.Drives);
            PaintCopy(s, copy);
            return copy;
        }

        // As the game's SetPrimaryColour takes a colour: each part between 0 and 1, the see-through part its own.
        private static Color Paintable(Color c, float alpha) =>
            new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), alpha);

        private static Color? ReadOwnTint(GameObject prefab)
        {
            var paint = prefab.GetComponentInChildren<PlayerVehicleCustomizeColour>(true);
            if (paint == null) return null;
            var own = paint.GetPrimaryColour();
            return Paintable(own, Mathf.Clamp01(own.a));
        }

        // The game sets a vehicle's colour in Awake, which never runs on a copy.
        private static void PaintCopy(Standing s, GameObject copy)
        {
            if (s.OwnTint == null) return;
            if (paintId == 0) paintId = Shader.PropertyToID("_ReplaceColor");
            var block = new MaterialPropertyBlock();
            block.SetColor(paintId, s.Tint ?? s.OwnTint.Value);
            foreach (var r in copy.GetComponentsInChildren<Renderer>(true))
                if (r != null) r.SetPropertyBlock(block);
        }

        private static void PaintReal(Standing s, GameObject real, Color colour)
        {
            var paint = real.GetComponentInChildren<PlayerVehicleCustomizeColour>(true);
            if (paint != null) paint.SetPrimaryColour(colour);
        }

        internal static bool SetTint(ModWorldObject o, Color? tint)
        {
            if (!OwnStand(o)) return false;
            var s = o.H.Stand;
            if (s.OwnTint == null) return false;
            s.Tint = tint == null ? (Color?)null : Paintable(tint.Value, s.OwnTint.Value.a);
            if (s.Copy != null) PaintCopy(s, s.Copy);
            else if (s.Real != null) PaintReal(s, s.Real.gameObject, s.Tint ?? s.OwnTint.Value);
            return true;
        }

        // ------------------------------------------------------------------ the real one

        /// <summary>The game's object was just made, before its components' Start.</summary>
        private static void DressReal(Standing s, GameObject real)
        {
            if (s.Drives)
            {
                s.Seats = real.GetComponentsInChildren<PlayerSeat>(true);
                s.Balloon = BalloonOf(real);
            }
            if (s.OwnTint == null) return;
            // Some cars take a random colour in Start. A placed one keeps the colour of its picture and of what was in the hand.
            var random = real.GetComponentInChildren<PlayerVehicleCustomizeColourRnd>(true);
            if (random != null) random.enabled = false;
            if (s.Tint != null) PaintReal(s, real, s.Tint.Value);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Component BalloonOf(GameObject real) => real.GetComponentInChildren<PlayerHotAirBalloon>(true);

        // Nobody sits in a balloon: whoever holds its lever flies it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LeverHeld(Component balloon)
        {
            var b = ModInterop.As<PlayerHotAirBalloon>(balloon);
            return b != null && b.GetHotAirDriverController() != null;
        }

        // Without the lever too: picking it up, or taking it away, would let them fall. Every player, guests too.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool InBasket(Component balloon)
        {
            if (balloon == null || !UnitySingleton<GameInstance>.InstanceExists) return false;
            var players = UnitySingleton<GameInstance>.Instance.GetPlayerControllers();
            var basket = balloon.transform;
            for (int i = 0; i < players.Count; i++)
            {
                var character = players[i] == null ? null : players[i].GetPlayerCharacter();
                if (character == null) continue;
                var at = basket.InverseTransformPoint(character.GetPlayerPosition());
                if (BalloonBasket.Holds(at.x, at.y, at.z)) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ settling

        // A vehicle that was just made hangs where it was put: the game pins it until a player comes. Let go, it settles.
        private static bool LoosenStand(ModWorldObject o)
        {
            var h = o.H;
            var s = h.Stand;
            if (!s.Drives || s.Real == null || h.Held || !h.Fixed || !OwnStand(o)) return false;
            if (Settling.Contains(h)) return true;
            if (s.Real.GetComponent<PlayerVehicle>() == null) return false;
            s.Settling = null;
            s.SettleFrame = Time.frameCount;
            s.SettleBy = Time.realtimeSinceStartup + SettleAtMost;
            s.StillSince = -1f;
            Settling.Add(h);
            return true;
        }

        private static void PumpSettling()
        {
            if (Settling.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            foreach (var h in Settling.ToList())
            {
                var s = h.Stand;
                if (s.Real == null) { StopSettling(h); continue; }
                if (s.Settling == null)
                {
                    // Not in the frame of the call, and not before the network has taken it in.
                    if (Time.frameCount <= s.SettleFrame || s.Real.networkObject == null)
                    {
                        if (now >= s.SettleBy) StopSettling(h);
                        continue;
                    }
                    var vehicle = s.Real.GetComponent<PlayerVehicle>();
                    if (vehicle == null) { StopSettling(h); continue; }
                    vehicle.AddNotAllowedOptimizationHandle(vehicle);
                    s.Settling = vehicle;
                    s.SettleBy = now + SettleAtMost;
                    continue;
                }
                var body = s.Real.GetComponent<Rigidbody>();
                bool still = body != null && body.velocity.magnitude < StillSpeed && body.angularVelocity.magnitude < StillSpeed;
                if (!still) s.StillSince = -1f;
                else if (s.StillSince < 0f) s.StillSince = now;
                if (now >= s.SettleBy || still && now - s.StillSince >= StillFor) StopSettling(h);
            }
        }

        private static void StopSettling(Handle h)
        {
            if (!Settling.Remove(h)) return;
            var vehicle = h.Stand.Settling;
            h.Stand.Settling = null;
            if (vehicle != null) vehicle.RemoveNotAllowedOptimizationHandle(vehicle);
        }

        // ------------------------------------------------------------------ hitched trailers

        /// <summary>Both ways, before a real one goes: the other vehicle would hang on a joint to nothing.</summary>
        internal static void Unhitch(GameObject real)
        {
            try
            {
                foreach (var part in real.GetComponentsInChildren<PlayerVehicleTrailerConnectorPart>(true))
                    if (part != null) part.Disconnect();
                foreach (var connector in real.GetComponentsInChildren<PlayerVehicleTrailerConnector>(true))
                {
                    var other = connector == null ? null : connector.GetConnectedVehicle();
                    if (other == null) continue;
                    foreach (var part in other.gameObject.GetComponentsInChildren<PlayerVehicleTrailerConnectorPart>(true))
                        if (part != null) part.Disconnect();
                }
            }
            catch (Exception e) { Error($"unhitching {real.name} failed: {e}"); }
        }
    }
}
