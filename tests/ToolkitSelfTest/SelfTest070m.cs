// 0.7.0: a Teleport and a piece put back at the same moment (--only movemeetspiece). One source for both editions; this PC is
// the host. The unit tests prove the rule; this is that the game's own move still answers Done.
using System.Collections;
using System.Linq;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private IEnumerator MoveMeetsPieceChecks070m()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !Net.IsAuthority || !p.Position.HasValue) { Check("movemeetspiece: a local player on the authority", false); yield break; }
            yield return Pm6Ready(p);
            var start = p.Position.Value;
            Vector3? s0 = Pm6Spot(start, 0f), s12 = Pm6Spot(start, 12f);
            if (!s0.HasValue || !s12.HasValue) yield break;
            var spot = s12.Value;

            var size = new Vector3(5f, 6f, 5f);
            var cube = new GameObject("selftest move meets piece");
            cube.transform.position = spot + Vector3.up * 2.7f;   // it stands on the ground
            cube.AddComponent<BoxCollider>().size = size;
            ModWorldObject piece = null;
            Pm6Move back = null;
            try
            {
                piece = ModWorldObjects.Adopt(this, "selftest.movemeetspiece", cube, new Bounds(Vector3.zero, size));
                if (piece == null) { Check("movemeetspiece: the cube is adopted", false); yield break; }
                if (!piece.Fix()) { Check("movemeetspiece: the cube is fixed at its place", false); yield break; }   // else PutBackAll leaves it held
                if (!piece.Hold() || !piece.MoveHeld(cube.transform.position + Vector3.up * 30f, Quaternion.identity))
                {
                    Check("movemeetspiece: the cube is held 30 m up", false);
                    yield break;
                }
                var move = Pm6Teleport(p, spot);
                var there = new Outcome();
                yield return Until(() => p.Position.HasValue && Pm7Across(p.Position.Value, spot) < 1f, 15f, there);
                if (!there.Ok) { Check("movemeetspiece: the player reaches the spot", false, move.Show); yield break; }
                ModWorldObjects.PutBackAll(new[] { piece });   // in the frame they got there, before the move has checked itself
                Check("movemeetspiece: the cube is back", Vector3.Distance(cube.transform.position, spot + Vector3.up * 2.7f) < 0.05f, cube.transform.position.ToString("F2"));
                yield return Pm6Answer(move, 15f);
                Check("movemeetspiece: the Teleport answers Done", move.Is(ModMoveStatus.Done), move.Show);
                bool known = p.Position.HasValue;
                float across = known ? Pm7Across(p.Position.Value, spot) : -1f, up = known ? p.Position.Value.y - spot.y : 0f;
                Check("movemeetspiece: the player was moved clear of the cube", known && (across > 2f || up > 5f), $"{across:F2} m across, {up:F2} m up");
            }
            finally
            {
                if (piece != null) piece.Delete();   // deleting an adopted object destroys it
                else UnityEngine.Object.Destroy(cube);
                if (p.IsValid) back = Pm6Teleport(p, s0.Value);
            }
            if (back != null) yield return Pm6Answer(back, 15f);
        }

        private static float Pm7Across(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
    }
}
