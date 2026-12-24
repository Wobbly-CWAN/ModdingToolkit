// Vehicles as standing things (--only vehicle): a convertible held, put down, settled, painted, sat in, picked up, cancelled
// and deleted, and a tractor picked up with its trailer hitched.
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string StConvertible = "1d9adae2d47ad15479f0020a9e13e7fc";
        private const string StTractor = "834823469e869184fb3cb408b6d30351";
        private const string StTrailer = "3757dfa5f817b454bb901060eaa70c4a";

        private IEnumerator VehicleChecks()
        {
            var from = LocalPc().GetPlayerTransform().position;
            var at = StGround(from + new Vector3(8f, 0f, 8f));
            var other = StGround(from + new Vector3(-8f, 0f, 8f));
            if (ModWorldObjects.AreaAt(at) == null || ModWorldObjects.AreaAt(other) == null) { Check("vehicle: loaded squares beside the player", false, at.ToString()); yield break; }
            yield return Wait(1f);

            ModWorldObject car = null;
            yield return StVehicle(StConvertible, at, o => car = o);
            if (car == null) yield break;
            Check("vehicle: it's a vehicle that can be painted, held", car.IsVehicle && car.OwnTint != null && car.IsHeld, $"tint {car.OwnTint}");
            string left = StNotKept(car.GameObject);
            Check("vehicle: in the hand only looks are on it", left == "", left);
            float tyres = car.GameObject.GetComponentsInChildren<Renderer>().Where(r => r.enabled && r.bounds.size != Vector3.zero)
                .Min(r => r.bounds.min.y) - car.GameObject.transform.position.y;
            Check("vehicle: the box ends at the tyres", Mathf.Abs(car.LocalBox.min.y - tyres) <= 0.05f, $"box {car.LocalBox.min.y:F3}, seen {tyres:F3}");
            Check("vehicle: Loosen is false while held", !car.Loosen());
            var green = new Color(0.1f, 0.8f, 0.2f);
            Check("vehicle: painted in the hand", car.OwnTint != null && car.SetTint(green) && StCopyPainted(car.GameObject, green));

            ModRespawnResult? put = null;
            car.PutDown(at, Quaternion.identity, r => put = r);
            Check("vehicle: put down, it's the game's object with the colour", put == ModRespawnResult.Done && car.IsFixed && StPainted(car, green), $"result {put}");
            Check("vehicle: Loosen lets it settle, and it stays fixed", car.Loosen() && car.Loosen() && car.IsFixed && StSettling() == 1, $"{StSettling()} settling");
            yield return Wait(1f);
            yield return WaitFor(() => StSettling() == 0, 10f);
            Check("vehicle: it has settled near its place, the colour kept",
                StSettling() == 0 && car.IsValid && Vector3.Distance(car.GameObject.transform.position, at) < 1.5f && StPainted(car, green),
                car.IsValid ? car.GameObject.transform.position.ToString("F2") : "gone");
            var own = car.OwnTint.GetValueOrDefault();
            Check("vehicle: null gives it its own colour", car.SetTint(null) && StPainted(car, own));
            car.SetTint(green);

            var seats = car.GameObject.GetComponentInChildren<PlayerVehicle>().GetActionEnterExitInteract();
            seats.RequestEnter(LocalPc());
            yield return WaitFor(() => car.IsInUse, 5f);
            Check("vehicle: a player sits in it", car.IsInUse);
            Check("vehicle: then it's neither held nor deleted", !car.Hold() && !car.Delete() && car.IsValid && !car.IsHeld && car.IsInUse);
            seats.EvacuateAll(false);
            yield return WaitFor(() => !car.IsInUse, 5f);
            yield return Wait(1f);

            var where = car.GameObject.transform.position;
            Check("vehicle: picked up, the copy has the colour", car.Hold() && car.IsHeld && StNotKept(car.GameObject) == "" && StCopyPainted(car.GameObject, green));
            car.MoveHeld(other, Quaternion.Euler(0f, 90f, 0f));
            yield return Wait(0.5f);
            car.CancelHold();
            yield return WaitFor(() => !car.IsHeld, 10f);
            Check("vehicle: cancelled, it's back with the colour",
                !car.IsHeld && Vector3.Distance(car.GameObject.transform.position, where) < 0.2f && StPainted(car, green));
            yield return Wait(1f);
            car.Loosen();
            yield return Wait(0.2f);
            Check("vehicle: deleted while settling", car.Delete() && !car.IsValid && StSettling() == 0);

            // ---- a hitched trailer ----
            ModWorldObject tractor = null, trailer = null;
            yield return StVehicle(StTractor, at, o => tractor = o);
            yield return StVehicle(StTrailer, other, o => trailer = o);
            if (tractor == null || trailer == null) yield break;
            tractor.PutDown(at, Quaternion.identity, _ => { });
            trailer.PutDown(other, Quaternion.identity, _ => { });
            yield return Wait(1f);
            var connector = tractor.GameObject.GetComponentInChildren<PlayerVehicleTrailerConnector>(true);
            var part = trailer.GameObject.GetComponentInChildren<PlayerVehicleTrailerConnectorPart>(true);
            Check("vehicle: the tractor and the trailer have a hitch", connector != null && part != null);
            if (connector != null && part != null)
            {
                connector.AttachTrailer(part);
                Check("vehicle: hitched", part.IsConnected());
                yield return Wait(0.5f);
                Check("vehicle: the tractor is picked up", tractor.Hold());
                yield return Wait(0.5f);
                Check("vehicle: the trailer has no joint", !part.IsConnected() && part.GetComponent<ConfigurableJoint>() == null && trailer.IsValid);
            }
            tractor.Delete();
            trailer.Delete();
            yield return Wait(1f);

            var count = typeof(ModWorldObjects).Assembly.GetType("ModdingToolkit.WorldObjectsFeature")
                .GetProperty("StandPrefabCount", BindingFlags.Static | BindingFlags.NonPublic);
            Check("vehicle: no prefab is kept loaded", count != null && (int)count.GetValue(null) == 0, count?.GetValue(null)?.ToString() ?? "no property");
        }

        private IEnumerator StVehicle(string id, Vector3 at, Action<ModWorldObject> got)
        {
            ModWorldObject o = null;
            ModRespawnResult? result = null;
            ModWorldObjects.SpawnStanding(id, at, Quaternion.identity, new ModStandingOptions { Works = true, Drives = true }, (r, x) => { result = r; o = x; });
            yield return WaitFor(() => result != null, 25f);
            Check($"vehicle: {id} arrives", result == ModRespawnResult.Done && o != null, $"result {result}");
            got(o);
        }

        private static int StSettling() => (int)typeof(ModWorldObjects).Assembly.GetType("ModdingToolkit.WorldObjectsFeature")
            .GetProperty("SettlingCount", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);

        private static bool StPainted(ModWorldObject o, Color colour)
        {
            var paint = o.IsValid ? o.GameObject.GetComponentInChildren<PlayerVehicleCustomizeColour>(true) : null;
            return paint != null && StNear(paint.GetPrimaryColour(), colour);
        }

        private static bool StCopyPainted(GameObject copy, Color colour)
        {
            var renderer = copy.GetComponentInChildren<Renderer>(true);
            if (renderer == null) return false;
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            return StNear(block.GetColor(Shader.PropertyToID("_ReplaceColor")), colour);
        }

        private static bool StNear(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.02f;
    }
}
