// 0.9.0: the fly camera steered by a mod (--only flysteer): OwnInput with Drive, Speed, GoTo, PassThrough and HoldBody, and
// first that a camera without them still reads keys and ends as it did. Public API, input for the old camera through KitProbe.
// One source for both editions; run it as the host, on foot, on open ground.
using System.Collections;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private static bool TerrainAt090(Vector3 at, out float height)
        {
            height = 0f;
            bool any = false;
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t || !t.terrainData) continue;
                Vector3 corner = t.transform.position, size = t.terrainData.size;
                if (at.x < corner.x || at.z < corner.z || at.x > corner.x + size.x || at.z > corner.z + size.z) continue;
                float top = corner.y + t.SampleHeight(at);
                if (!any || top > height) height = top;
                any = true;
            }
            return any;
        }

        private IEnumerator FlySteerChecks()
        {
            var player = Net.LocalPlayers.FirstOrDefault();
            if (player == null || !player.Position.HasValue) { Check("flysteer: a local player with a character", false); yield break; }
            var stood = player.Position.Value;

            // ---- without the new options ----
            ModFlyEnd? oldEnd = null;
            var old = ModFlyCamera.Start(this, player, new ModFlyOptions { Ended = why => oldEnd = why });
            if (!old.Active) { Check("flysteer: a plain fly camera starts", false, old.Error); yield break; }
            try
            {
                for (int i = 0; i < 3; i++) yield return null;
                var at = old.Position;
                old.Drive(Vector3.forward, new Vector2(40f, 0f), true);
                old.Speed = 100f;
                yield return null;
                yield return null;
                Check("flysteer: without OwnInput, Drive and Speed do nothing", Vector3.Distance(at, old.Position) < 0.01f && old.Speed == 5f,
                    $"moved {Vector3.Distance(at, old.Position):F2} m, speed {old.Speed}");
                KitProbe.FlyPress(player, ModFlyButton.Use);
                yield return null;
                Check("flysteer: without OwnInput the buttons are read", old.Pressed(ModFlyButton.Use));
                player.Respawn(this);
                for (float t = 0f; t < 8f && old.Active; t += Time.unscaledDeltaTime) yield return null;
                Check("flysteer: without HoldBody a respawn ends it", !old.Active && (oldEnd == ModFlyEnd.CharacterGone || oldEnd == ModFlyEnd.CameraTaken), $"{oldEnd}");
            }
            finally { old.Stop(); }
            yield return Wait(5f);
            if (!player.Position.HasValue) { Check("flysteer: a character after the respawn", false); yield break; }
            stood = player.Position.Value;

            // ---- steered ----
            ModFlyEnd? end = null;
            var camera = ModFlyCamera.Start(this, player, new ModFlyOptions
            { OwnInput = true, PassThrough = true, HoldBody = true, Range = 2500f, Ended = why => end = why });
            if (!camera.Active) { Check("flysteer: the steered camera starts", false, camera.Error); yield break; }
            try
            {
                for (int i = 0; i < 3; i++) yield return null;
                var still = camera.Position;
                KitProbe.FlyPress(player, ModFlyButton.Use);
                KitProbe.FlyMove(player, Vector3.forward, new Vector2(1f, 0f));
                yield return null;
                yield return null;
                Check("flysteer: nothing of the keys or pad is read", !camera.Pressed(ModFlyButton.Use) && camera.MoveInput == Vector3.zero
                    && Vector3.Distance(still, camera.Position) < 0.01f);

                float yaw = camera.Yaw;
                camera.Drive(Vector3.zero, new Vector2(30f, 0f), false);
                yield return null;
                yield return null;
                Check("flysteer: look is in degrees", Mathf.Abs(Mathf.DeltaAngle(yaw + 30f, camera.Yaw)) < 0.5f, $"{yaw:F1} then {camera.Yaw:F1}");

                camera.Speed = 1000f;
                Check("flysteer: the speed is held to 200", camera.Speed == 200f, $"{camera.Speed}");
                camera.Speed = 20f;
                var from = camera.Position;
                for (float t = 0f; t < 1f; t += Time.deltaTime) { camera.Drive(Vector3.up, Vector2.zero, false); yield return null; }
                yield return Wait(0.5f);
                float rose = camera.Position.y - from.y;
                var rest = camera.Position;
                yield return Wait(0.5f);
                Check("flysteer: Drive flies at the set speed and rests without it", rose > 15f && rose < 26f && Vector3.Distance(rest, camera.Position) < 0.01f,
                    $"rose {rose:F1} m in 1 s at 20 m/s");

                camera.GoTo(stood + new Vector3(30f, 25f, 30f), 90f, 20f);
                yield return null;
                Check("flysteer: GoTo puts it there", Vector3.Distance(camera.Position, stood + new Vector3(30f, 25f, 30f)) < 0.1f
                    && Mathf.Abs(Mathf.DeltaAngle(camera.Yaw, 90f)) < 0.5f && Mathf.Abs(camera.Pitch - 20f) < 0.5f, $"{camera.Position}");
                camera.GoTo(new Vector3(float.NaN, 0f, 0f), 0f, 0f);
                Check("flysteer: GoTo to no place does nothing", Vector3.Distance(camera.Position, stood + new Vector3(30f, 25f, 30f)) < 0.1f);

                for (float t = 0f; t < 3f; t += Time.deltaTime) { camera.Drive(Vector3.down, Vector2.zero, true); yield return null; }
                // The terrain itself: PassThrough's floor is the terrain by design, and it goes through everything else.
                bool found = TerrainAt090(camera.Position, out float ground);
                Check("flysteer: PassThrough stops above the ground", found && camera.Position.y > ground + 0.4f && camera.Position.y < ground + 3f,
                    $"camera {camera.Position.y:F2}, ground {(found ? ground.ToString("F2") : "none below")}");

                // ---- the body ----
                ModMoveResult moved = null;
                player.Teleport(this, stood + new Vector3(8f, 1f, 0f), null, true, r => moved = r);
                for (float t = 0f; t < 10f && moved == null; t += Time.unscaledDeltaTime) yield return null;
                yield return Wait(2f);
                float off = player.Position.HasValue ? Vector3.Distance(player.Position.Value, stood) : -1f;
                Check("flysteer: HoldBody brings a moved body back", camera.Active && off >= 0f && off < 2.5f, $"{off:F2} m off, move {moved}");

                player.Respawn(this);
                yield return Wait(8f);
                off = player.Position.HasValue ? Vector3.Distance(player.Position.Value, stood) : -1f;
                Check("flysteer: the camera lives on over a respawn", camera.Active && end == null, $"ended {end}");
                Check("flysteer: the new body is held at the same place", off >= 0f && off < 2.5f, $"{off:F2} m off");
                var own = LocalPc().GetGameplayCamera();
                Check("flysteer: the view is still the camera's", own && Vector3.Distance(own.transform.position, camera.Position) < 0.1f
                    && (!own.GetCameraFocus() || !own.GetCameraFocus().enabled));
            }
            finally { camera.Stop(); }
            Check("flysteer: Stop ends it", end == ModFlyEnd.Stopped, $"{end}");
            yield return null;
            var after = LocalPc().GetGameplayCamera();
            Check("flysteer: the game's camera is back", after && after.GetCameraFocus() && after.GetCameraFocus().enabled);
        }
    }
}
