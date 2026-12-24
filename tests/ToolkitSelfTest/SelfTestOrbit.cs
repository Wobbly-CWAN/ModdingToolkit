// The fly camera's orbit and new inputs, the two new hints and ModWorldObjects.Ground (--only orbit). Input goes through
// KitProbe: what is fed shows in the toolkit's next update, so each feed is followed by one frame.
using System.Collections;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private IEnumerator OrbitChecks()
        {
            var player = Net.LocalPlayers.FirstOrDefault();
            if (player == null) { Check("orbit: a local player", false); yield break; }
            var hips = LocalPc().GetPlayerTransform().position;

            float ground;
            Check("orbit: Ground finds the ground under the player", ModWorldObjects.Ground(hips + Vector3.up * 10f, 30f, out ground) && ground < hips.y + 0.5f,
                $"ground {ground:F2}, hips {hips.y:F2}");

            var camera = ModFlyCamera.Start(this, player);
            if (!camera.Active) { Check("orbit: the fly camera starts", false, camera.Error); yield break; }
            try
            {
                for (int i = 0; i < 3; i++) yield return null;
                KitProbe.FlyPress(player, ModFlyButton.Undo);
                yield return null;
                Check("orbit: D-pad left is still Undo while flying", camera.Pressed(ModFlyButton.Undo));

                var centre = hips + camera.Aim.direction * 2f + Vector3.up;
                var from = camera.Aim.origin;
                float away = Vector3.Distance(from, centre);
                camera.Orbit(() => centre);
                yield return null;
                yield return null;
                float kept = Vector3.Distance(camera.Aim.origin, centre);
                Check("orbit: entering keeps the camera where it is, looking at the thing",
                    camera.Orbiting && Vector3.Angle(camera.Aim.direction, centre - camera.Aim.origin) < 2f
                    && (away < 2.5f || away > 14f || Vector3.Distance(from, camera.Aim.origin) < 0.1f), $"{away:F2} m, then {kept:F2} m");

                var before = camera.Aim.origin;
                for (int i = 0; i < 20; i++) { KitProbe.FlyMove(player, Vector3.zero, new Vector2(0.4f, 0f)); yield return null; }
                Check("orbit: looking goes round at the same distance", Vector3.Distance(before, camera.Aim.origin) > 0.5f
                    && Vector3.Distance(camera.Aim.origin, centre) <= kept + 0.05f, $"{Vector3.Distance(camera.Aim.origin, centre):F2} m of {kept:F2}");

                before = camera.Aim.origin;
                Vector3 asked = Vector3.zero;
                for (int i = 0; i < 20; i++) { KitProbe.FlyMove(player, new Vector3(0f, 0f, 1f), Vector2.zero); yield return null; asked = camera.MoveInput; }
                Check("orbit: movement is reported and moves nothing", asked.z > 0.9f && Vector3.Distance(before, camera.Aim.origin) < 0.05f, $"input {asked}");

                yield return null;
                KitProbe.FlyArrow(player, new Vector2Int(1, 0));
                yield return null;
                var step = camera.Arrow;
                yield return null;
                Check("orbit: the D-pad gives one step", step == new Vector2Int(1, 0) && camera.Arrow == Vector2Int.zero, $"{step}, then {camera.Arrow}");

                for (int i = 0; i < 10; i++) { KitProbe.FlyPress(player, ModFlyButton.Use); yield return null; }
                yield return null;
                float released = camera.ReleasedAfter(ModFlyButton.Use);
                yield return null;
                Check("orbit: ReleasedAfter says how long, once", released > 0f && camera.ReleasedAfter(ModFlyButton.Use) == 0f, $"{released:F2} s");

                ModHints.Set(this, player, "Orbit", new[] { ModHint.Move("Slide"), ModHint.Arrows("Nudge") }, false);
                yield return Wait(1f);
                string hints = KitProbe.FlyHints(player) ?? "";
                Check("orbit: the move and arrow hints are pictures", hints.Contains("words False"), hints);
                ModHints.Clear(this, player);

                camera.StopOrbit();
                before = camera.Aim.origin;
                yield return null;
                Check("orbit: after StopOrbit it stays where it was", !camera.Orbiting && Vector3.Distance(before, camera.Aim.origin) < 0.05f);
            }
            finally
            {
                camera.Stop();
                ModHints.Clear(this, player);
            }
        }
    }
}
