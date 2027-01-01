// 0.9.0, a square whose old scene is still going, with a guest: last in the empty world's run, back on the island. The guest
// stays at the far place while the host makes the trips. With the toolkit the guest lists the chairs it has; a guest without
// mods watches for two on one spot (NetPartner's Trip.cs).
using System;
using System.Collections;
using System.Linq;
using CwanTestShared;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace TwoPcTest
{
    public partial class TwoPc
    {
        private IEnumerator EmSquares()
        {
            var p = Me;
            if (p == null || Remote == null || ModWorld.Kind != WorldKind.Island) { Check("squares: host and guest on the island", false, $"{ModWorld.Kind}"); yield break; }
            ModWorldObjects.Track(this, new[] { SquareTrips.Chair });
            var t = new SquareTrips(p, (to, done) => p.Teleport(this, to, null, true, done));
            bool ready = false;
            yield return t.Prepare(x => ready = x);
            Check("squares: ground at the square and at the far place", ready, $"{t.C}, {t.F}");
            if (!ready) yield break;
            // The guest stays far off: a player near the square would keep it loaded.
            var theirs = new PlMove();
            Remote.Teleport(this, t.F + Vector3.up * 0.1f, null, true, theirs.Done);
            yield return PlAnswer(theirs);
            Check("squares: the guest is at the far place", theirs.Ok, theirs.Show);
            yield return Until(() => { t.Keep(); return t.Made.Count > 0; }, 20f);
            Check("squares: a chair is on the square before the trips", t.Made.Count == 1, $"{t.Made.Count}");
            if (HasPartner) yield return EmSquareList(t, "before any trip", true, x => { });

            var waits = new[] { 0f, 0.3f, 0.6f, 1f, 2f };
            int gaps = 0;
            foreach (float seconds in waits)
            {
                yield return t.Trip(seconds, 0);
                Check($"squares: trip with {seconds} s: one chair is made and none is lost", t.Left && t.Made.Count == 1 && t.Lost == 0 && t.NotPut == 0, t.Show);
                if (t.GapMet) gaps++;
                if (HasPartner) yield return EmSquareList(t, $"after the trip with {seconds} s", true, x => { });
            }
            Info($"squares: the gap was met in {gaps} of 5 trips");
            if (!HasPartner) yield break;

            // Last: this leaves a dead copy on the guest's PC.
            bool shown = false, wait = KitProbe.SquareWait;
            try
            {
                KitProbe.SquareWait = false;
                for (int i = 1; i <= 5 && !shown; i++)
                {
                    yield return t.Trip(waits[i - 1], 0);
                    Info($"squares: off, trip {i}, {waits[i - 1]} s: {t.Show}");
                    yield return EmSquareList(t, $"off, trip {i}", false, x => shown = x);
                }
            }
            finally { KitProbe.SquareWait = wait; }
            if (shown) Check("squares: without the wait the guest has a chair twice", true);
            else Skip("squares: without the wait the guest has a chair twice", "fault not shown");
        }

        private static string EmChairs(Vector3 at) =>
            string.Join(",", UnityEngine.Object.FindObjectsOfType<DynamicObject>()
                .Where(d => (d.GetAssetIdRaw() ?? "").Replace("-", "").ToLowerInvariant() == EmChair && d.IsSpawnedObject()
                    && d.networkObject != null && Vector2.Distance(new Vector2(d.transform.position.x, d.transform.position.z), new Vector2(at.x, at.z)) <= 60f)
                .Select(d => d.networkObject.GetNetworkID().ToString()).OrderBy(x => x, StringComparer.Ordinal).ToArray());

        // The guest's chairs on the square against the host's. expectSame: a difference fails. more: the guest has one the host hasn't.
        private IEnumerator EmSquareList(SquareTrips t, string when, bool expectSame, Action<bool> more)
        {
            yield return Wait(5f);
            var call = new StepCall { Arg = PlText(t.C.x, t.C.z), Timeout = 30f, Check = false };
            yield return Step("sq-list", call);
            var mine = EmChairs(t.C);
            var guest = call.Data ?? "";
            var host = mine.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            more(call.Answered && guest.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Except(host).Any());
            string detail = $"host [{mine}], guest [{guest}] {call.Error}";
            if (expectSame) Check($"squares: {when}: the guest has the same chairs as the host", call.Answered && host.Length == 1 && guest == mine, detail);
            else Info($"squares: {when}: {detail}");
        }
    }
}
