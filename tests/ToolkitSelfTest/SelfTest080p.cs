// 0.8.0, players (--only landing,seats,take): Teleport with landOnFeet, EnterVehicle and MovePlayers, TakeMoney. One source for
// both editions; this PC is the host or plays alone.
using System;
using System.Collections;
using System.Linq;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        // ================================================================== landing

        private IEnumerator LandingChecks080()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !Net.IsAuthority || !p.Position.HasValue) { Check("landing: a local player on the authority", false); yield break; }
            yield return Pm6Ready(p);
            var start = p.Position.Value;
            Vector3? a = Pm6Spot(start, 8f), b = Pm6Spot(start, 16f);
            if (!a.HasValue || !b.HasValue) yield break;
            var ground = new[] { a.Value - Vector3.up * 0.3f, b.Value - Vector3.up * 0.3f };   // Pm6Ground lifts by 0.3 m
            HawkNetworking.HawkNetworkBehaviour car = null;
            try
            {
                int turn = 0;
                foreach (var state in new[] { "standing", "limp", "knocked out" })
                    foreach (var rotated in new[] { true, false })
                    {
                        yield return Pm6Ready(p);
                        var ragdoll = Pm6Character(p).GetRagdollController();
                        if (state == "limp") ragdoll.Ragdoll();
                        else if (state == "knocked out") ragdoll.Knockout();
                        yield return Wait(1.5f);
                        if (state != "standing") Check("landing: " + state + " before the move", !ragdoll.IsActiveRagdoll());
                        int spot = turn++ % 2;
                        float facing = rotated ? 90f : Pm6Yaw(p);
                        // Flat on the ground the body has no yaw of its own to compare with.
                        bool compare = rotated || state == "standing";
                        var at = ground[spot] + Vector3.up * 0.05f;
                        var move = Lt8Land(p, at, rotated ? Quaternion.Euler(0f, 90f, 0f) : (Quaternion?)null);
                        yield return Pm6Answer(move, 8f);
                        yield return Wait(1f);
                        Lt8Stands(p, "landing: " + state + (rotated ? ", rotated" : ", as they face"), move, at, compare ? facing : (float?)null);
                    }

                // ---- out of a seat ----
                var prefab = St5Cars.Select(P5Prefab).FirstOrDefault(x => x != null);
                if (prefab == null) Skip("landing: seated", "no car prefab");
                else
                {
                    yield return Pm6Ready(p);
                    yield return P5Spawn(prefab, p.Position.Value + new Vector3(0f, 2f, 5f), nb => car = nb);
                    yield return Wait(3f);
                    var pc = (PlayerController)p.GameController;
                    var action = car ? car.GetComponentInChildren<ActionEnterExitInteract>(true) : null;
                    if (action) StGame.RequestEnter(pc.GetPlayerControllerInteractor(), action);
                    yield return WaitFor(() => p.IsSeated == true, 5f);
                    Check("landing: seated before the move", p.IsSeated == true);
                    var at = ground[0] + Vector3.up * 0.05f;
                    var move = Lt8Land(p, at, Quaternion.Euler(0f, 180f, 0f));
                    yield return Pm6Answer(move, 8f);
                    yield return Wait(1f);
                    Lt8Stands(p, "landing: seated", move, at, 180f);
                }

                // ---- held down ----
                yield return Pm6Ready(p);
                var held = Pm6Character(p).GetRagdollController();
                held.Ragdoll();
                held.LockRagdollState();
                try
                {
                    yield return Wait(1f);
                    var move = Lt8Land(p, b.Value, null);
                    yield return Pm6Answer(move, 8f);
                    Check("landing: held and lying answers StillLying, at the place",
                        move.Is(ModMoveStatus.StillLying) && move.Calls == 1 && move.Result.Reason != null && Pm6Near(p, b.Value), move.Show);
                }
                finally { held.UnlockRagdollState(); }

                // ---- the old Teleport ----
                yield return Pm6Ready(p);
                var lying = Pm6Character(p).GetRagdollController();
                lying.Ragdoll();
                yield return Wait(1f);
                var old = Pm6Teleport(p, a.Value);
                yield return Pm6Answer(old, 8f);
                yield return Wait(0.5f);
                Check("landing: the old Teleport leaves a limp player lying", old.Is(ModMoveStatus.Done) && !lying.IsActiveRagdoll(), old.Show);
            }
            finally
            {
                if (car) P5Remove(car);
            }
            yield return Pm6Ready(p);
            yield return Pm6Answer(Pm6Teleport(p, start), 8f);
        }

        private Pm6Move Lt8Land(ModPlayer p, Vector3 at, Quaternion? rotation)
        {
            var m = new Pm6Move();
            p.Teleport(this, at, rotation, true, m.Done);
            return m;
        }

        // Hip over the feet, feet on the ground, within 0.3 m of the spot, and facing that way.
        private static void Lt8Stands(ModPlayer p, string what, Pm6Move move, Vector3 at, float? yaw)
        {
            var ch = Pm6Character(p);
            var feet = ch.GetPlayerPosition();
            float hip = ch.GetHipRigidbody().position.y - feet.y;
            float off = new Vector2(feet.x - at.x, feet.z - at.z).magnitude;
            bool turned = !yaw.HasValue || Mathf.Abs(Mathf.DeltaAngle(Pm6Yaw(p), yaw.Value)) <= 10f;
            Check(what, move.Is(ModMoveStatus.Done) && move.Calls == 1 && ch.GetRagdollController().IsActiveRagdoll() && hip >= 0.35f
                && feet.y >= at.y - 0.1f && off <= 0.3f && turned,
                $"{move.Show}, hip {hip:0.00} m over the feet, feet {feet.y - at.y:0.00} m over the spot, {off:0.00} m off, yaw {Pm6Yaw(p):0} want {yaw:0}");
        }

        // ================================================================== take

        private IEnumerator TakeChecks080()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !p.Money.HasValue) { Check("take: a local player with a balance", false); yield break; }
            int was = p.Money.Value;
            try
            {
                p.SetMoney(this, 50);
                yield return Frames(2);
                ModMoneyResult r = null;
                int calls = 0;
                Action<ModMoneyResult> done = x => { r = x; calls++; };

                p.TakeMoney(this, 51, done);
                Check("take: one too many takes nothing, answered before the call returns",
                    calls == 1 && r.Status == ModMoneyStatus.NotEnough && r.Before == 50 && r.After == 50 && r.Reason != null && p.Money == 50,
                    $"{r}, {p.Money}, {calls} calls");

                p.TakeMoney(this, 50, done);
                Check("take: the exact balance is taken", calls == 2 && r.Status == ModMoneyStatus.Done && r.Before == 50 && r.After == 0
                    && r.Outcome == ModMoneyOutcome.Applied && r.Reason == null && p.Money == 0, $"{r}, {p.Money}");

                p.SetMoney(this, 50);
                ModMoneyResult first = null, second = null;
                p.TakeMoney(this, 50, x => first = x);
                p.TakeMoney(this, 50, x => second = x);
                Check("take: of two at once on money for one, the second gets NotEnough",
                    first?.Status == ModMoneyStatus.Done && second?.Status == ModMoneyStatus.NotEnough && p.Money == 0, $"{first}; {second}, {p.Money}");

                Check("take: 0 throws", Lt8Throws(() => p.TakeMoney(this, 0, done)));
                Check("take: a negative amount throws", Lt8Throws(() => p.TakeMoney(this, -5, done)));
                Check("take: no mod throws", Lt8Throws(() => p.TakeMoney(null, 5, done)));
                Check("take: no done throws", Lt8Throws(() => p.TakeMoney(this, 5, null)));
                Check("take: the refused calls didn't answer", calls == 2, calls + " calls");
            }
            finally { p.SetMoney(this, was); }
        }

        private static bool Lt8Throws(Action call)
        {
            try { call(); return false; }
            catch (ArgumentException) { return true; }
        }
    }
}
