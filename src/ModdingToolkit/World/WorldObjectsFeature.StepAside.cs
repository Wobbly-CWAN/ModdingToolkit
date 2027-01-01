using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Moving a player who stands where a held piece goes: to the nearest free spot on the same floor, in the same room. The
    /// check that protects players (MakeRoom) runs after it, unchanged, and has the last word.
    /// </summary>
    internal static partial class WorldObjectsFeature
    {
        private const float Farthest = 4f, Nearest = 0.5f, BodyRadius = 0.5f;   // the head is nearly 1 m wide

        private struct Moved
        {
            internal ModPlayer Player;
            internal PlayerCharacter Character;
            internal Vector3 Feet;
            internal Quaternion Rotation;
        }

        /// <summary>
        /// The piece is at its place with its colliders on. Moves all the players in it, or nobody: when one may not be moved,
        /// is dead, seated or lying down, or has no free spot, everyone stays. A player lying down is told to get up, so the
        /// next try can work.
        /// </summary>
        private static List<Moved> StepAside(GameObject piece, Handle handle, Func<ModPlayer, bool> may)
        {
            var moved = new List<Moved>();
            if (may == null) return moved;
            try
            {
                Physics.SyncTransforms();
                var own = Solid(piece);
                if (own.Count == 0) return moved;
                var box = own[0].bounds;
                foreach (var c in own) box.Encapsulate(c.bounds);
                var inside = new List<PlayerCharacter>();
                foreach (var c in Physics.OverlapBox(box.center, box.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                {
                    var character = c == null ? null : c.GetComponentInParent<PlayerCharacter>();
                    if (character == null || inside.Any(x => x == character) || !own.Any(o => Depth(o, c, 0f) > Touching)) continue;
                    inside.Add(character);
                }
                var spots = new List<Vector3>();
                var players = new List<ModPlayer>();   // beside inside
                foreach (var character in inside)
                {
                    var player = Players.For(character.GetPlayerController());
                    if (player == null || !player.IsLocal || player.IsDead == true || player.IsSeated == true || PhysicsFeature.IsClaimed(player) || !may(player)) return moved;
                    var ragdoll = character.GetRagdollController();
                    if (ragdoll != null && !ragdoll.IsActiveRagdoll()) { ragdoll.Wakeup(true); Stays(piece, "lying down"); return moved; }
                    if (!FreeSpot(character, own, spots, out var spot)) { Stays(piece, "no free spot"); return moved; }
                    spots.Add(spot);
                    players.Add(player);
                }
                for (int i = 0; i < inside.Count; i++)
                {
                    var character = inside[i];
                    var rotation = character.GetPlayerRotation();
                    var feet = character.GetCenterFeetPosition();
                    moved.Add(new Moved { Player = players[i], Character = character, Feet = feet, Rotation = rotation });
                    character.SetPlayerPositionAndRotation(spots[i] + Vector3.up * 0.1f, Quaternion.Euler(0f, rotation.eulerAngles.y, 0f), true);
                    PlayerMoves.Shifted(players[i], feet, spots[i]);
                }
                Physics.SyncTransforms();
            }
            catch (Exception e) { Error("moving a player aside failed: " + e); }
            return moved;
        }

        private const float UpTo = 2.5f, UpStep = 0.05f, HighStep = 0.5f, NearPlayer = 6f, Highest = 100f;

        /// <summary>
        /// Pieces came back with their colliders on. Every local character that's in one is moved clear in this call: up onto
        /// it, else aside, else on top of it all. Nobody is asked, it's this or a wall through them.
        /// </summary>
        private static void ClearPlayers(List<Collider> pieces)
        {
            if (pieces.Count == 0) return;
            var spots = new List<Vector3>();
            foreach (var player in Net.LocalPlayers)
            {
                try
                {
                    if (player.IsDead == true || player.IsSeated == true) continue;
                    var controller = player.GameController as PlayerController ?? ModInterop.As<PlayerController>(player.GameController);
                    var character = controller == null ? null : controller.GetPlayerCharacter();
                    if (!character) continue;
                    var hips = character.GetPlayerPosition();
                    var near = pieces.Where(p => p != null && p.enabled && p.bounds.SqrDistance(hips) <= NearPlayer * NearPlayer).ToList();
                    var body = Solid(character.gameObject);
                    if (!near.Any(p => body.Any(b => Depth(p, b, 0f) > Touching))) continue;
                    // A claim says another mod holds them (ModPhysics): they stay where it has them.
                    if (PhysicsFeature.IsClaimed(PhysicsFeature.Hip(player), out var holder, out var reason))
                    {
                        ModdingToolkitPlugin.LogSource?.LogInfo($"{Log}a player in what came back stays: {Callbacks.Name(holder)} holds them ('{reason}')");
                        continue;
                    }
                    var ragdoll = character.GetRagdollController();
                    if (ragdoll != null && !ragdoll.IsActiveRagdoll()) ragdoll.Wakeup(true);
                    var stood = character.GetCenterFeetPosition();
                    if (!Above(character, body, near, UpStep, UpTo, UpStep, out var spot) && !FreeSpot(character, near, spots, out spot, UpTo)
                        && !Above(character, body, near, UpTo + UpStep, Highest, HighStep, out spot))
                    {
                        ModdingToolkitPlugin.LogSource?.LogInfo($"{Log}no free spot for a player at {stood.ToString("F2")}");
                        continue;
                    }
                    spots.Add(spot);
                    var rotation = character.GetPlayerRotation();
                    character.SetPlayerPositionAndRotation(spot + Vector3.up * 0.1f, Quaternion.Euler(0f, rotation.eulerAngles.y, 0f), true);
                    PlayerMoves.Shifted(player, stood, spot);
                    Physics.SyncTransforms();
                    ModdingToolkitPlugin.LogSource?.LogInfo($"{Log}moved a player clear of what came back: {stood.ToString("F2")} to {spot.ToString("F2")}");
                }
                catch (Exception e) { Error("moving a player clear failed: " + e); }
            }
        }

        /// <summary>The lowest free spot straight above the character, between the two heights (<see cref="RiseSearch"/>).</summary>
        private static bool Above(PlayerCharacter character, List<Collider> body, List<Collider> piece, float from, float to, float coarse, out Vector3 spot)
        {
            var stood = character.GetCenterFeetPosition();
            int mask = PlayerMask();
            // The capsule first: it's one test, and Reaches is every body collider against every piece collider.
            bool found = RiseSearch.Lowest(from, to, UpStep, coarse, up =>
            {
                var at = stood + Vector3.up * up;
                return Room(character, at, mask) && !Reaches(body, at + Vector3.up * 0.1f - stood, piece);
            }, out float rise);
            spot = found ? stood + Vector3.up * rise : default;
            return found;
        }

        private static int PlayerMask()
        {
            ReadScanMask();
            // Other players count, so their ragdoll layers do. Layer 2 holds the world's outer walls.
            return (scanMask | LayerMask.GetMask("Ragdoll", "OnlyRagdoll")) & ~(1 << 2);
        }

        /// <summary>A standing player's capsule at these feet touches nothing but the player.</summary>
        private static bool Room(PlayerCharacter character, Vector3 feet, int mask) =>
            !Physics.OverlapCapsule(feet + Vector3.up * (BodyRadius + 0.1f), feet + Vector3.up * 1.65f, BodyRadius, mask, QueryTriggerInteraction.Ignore)
                .Any(c => c != null && c.GetComponentInParent<PlayerCharacter>() != character);

        /// <summary>Nothing stands where a player's capsule would at these feet.</summary>
        internal static bool StandingRoom(Vector3 feet) =>
            !Physics.OverlapCapsule(feet + Vector3.up * (BodyRadius + 0.1f), feet + Vector3.up * 1.65f, BodyRadius, PlayerMask(), QueryTriggerInteraction.Ignore)
                .Any(c => c != null);

        /// <summary>Something fixed is between the two points: players and loose things don't count.</summary>
        internal static bool WallBetween(Vector3 from, Vector3 to)
        {
            var way = to - from;
            return Physics.RaycastAll(from, way.normalized, way.magnitude, PointMask(), QueryTriggerInteraction.Ignore)
                .Any(h => h.collider != null && h.collider.attachedRigidbody == null && h.collider.GetComponentInParent<PlayerCharacter>() == null);
        }

        private static void Stays(GameObject piece, string why) =>
            ModdingToolkitPlugin.LogSource?.LogInfo($"{Log}nobody steps aside for {piece.name}: {why}");

        private static void StepBack(List<Moved> moved)
        {
            foreach (var m in moved)
            {
                if (m.Character == null) continue;
                var stood = m.Character.GetCenterFeetPosition();
                m.Character.SetPlayerPositionAndRotation(m.Feet, m.Rotation, true);
                PlayerMoves.Shifted(m.Player, stood, m.Feet);
            }
            if (moved.Count > 0) Physics.SyncTransforms();
        }

        private static bool FreeSpot(PlayerCharacter character, List<Collider> piece, List<Vector3> taken, out Vector3 spot, float rise = 0.3f)
        {
            spot = default;
            int mask = PlayerMask();
            var hips = character.GetPlayerPosition();
            var stood = character.GetCenterFeetPosition();
            float floor = stood.y;
            var body = Solid(character.gameObject);
            for (float r = Nearest; r <= Farthest; r += 0.25f)
                for (int i = 0; i < 16; i++)
                {
                    float a = i * Mathf.PI / 8f;
                    var at = new Vector3(hips.x + Mathf.Sin(a) * r, hips.y, hips.z + Mathf.Cos(a) * r);
                    if (taken.Any(t => new Vector2(t.x - at.x, t.z - at.z).magnitude < 2f * BodyRadius)) continue;
                    if (!Cast(new Ray(at, Vector3.down), 2.5f, out var down) || down.normal.y < 0.7f) continue;
                    if (down.point.y > floor + rise || down.point.y < floor - 1.2f) continue;   // off a table is fine, down the stairs isn't
                    var feet = new Vector3(at.x, down.point.y, at.z);
                    if (!Room(character, feet, mask)) continue;
                    if (Walled(hips, at, piece, mask)) continue;
                    // The arms reach further out than the capsule, and MakeRoom counts them.
                    if (Reaches(body, feet + Vector3.up * 0.1f - stood, piece)) continue;
                    spot = feet;
                    return true;
                }
            return false;
        }

        /// <summary>Whether the body, moved by this much, would be in the piece.</summary>
        private static bool Reaches(List<Collider> body, Vector3 by, List<Collider> piece) =>
            piece.Any(p => body.Any(b => Physics.ComputePenetration(p, p.transform.position, p.transform.rotation,
                b, b.transform.position + by, b.transform.rotation, out _, out _)));

        /// <summary>Something other than players and movable furniture is between: the spot may be in another room, or outside.</summary>
        private static bool Walled(Vector3 from, Vector3 to, List<Collider> piece, int mask)
        {
            var way = to - from;
            int n = GameArrays.RaycastNonAlloc(new Ray(from, way.normalized), Hits, way.magnitude, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = Hits[i].collider;
                if (c == null || piece.Any(p => p == c) || c.GetComponentInParent<PlayerCharacter>() != null) continue;
                var body = c.attachedRigidbody;
                if (body == null || !CanLift(body) && !IsFixedPiece(body)) return true;
            }
            return false;
        }
    }
}
