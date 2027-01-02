// TwoPcTest's race marker rows (0.10.0, Only = markers). The guest's PC reads its own node list. The rows marked [0279]
// say what a player a column is hidden from doesn't see, which run 0279 has to show first; they repeat it on this code.
// With PeerMode = oldhud the guest is tests/NetPartner with an older toolkit, with PeerMode = nomods it has none: it watches
// for the markers by itself (NetPartner/Markers.cs, [Markers] Expect = true) and its own result says what it saw. With
// nomods it also leaves and joins again by itself (Hidden = true) and takes the pictures.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using CwanTestShared;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

#if !OLDCLIENT
namespace TwoPcTest
{
    public partial class TwoPc
    {
        // The game's objects that were there before the case: only what came since is ours. Ids are enough for columns, no
        // scene has one. The island does have rings of its own, which MkGames leaves out.
        private static HashSet<int> _mkColumns = new HashSet<int>(), _mkRings = new HashSet<int>();

        private static void MkBaseline()
        {
            _mkColumns = new HashSet<int>(RaceNodes.Columns().Select(o => o.GetInstanceID()));
            _mkRings = new HashSet<int>(RaceNodes.Rings().Select(o => o.GetInstanceID()));
        }

        private static List<RaceJobMission> MkColumns() => RaceNodes.Columns().Where(o => !_mkColumns.Contains(o.GetInstanceID())).ToList();
        // The island's own 16, on the boat race's ramps. By name: joining again loads the world anew, and ids from before don't count.
        private static bool MkGames(Component o)
        {
            for (var t = o.transform; t; t = t.parent) if (t.name == "BoatRace") return true;
            return false;
        }

        private static string MkPath(Component o)
        {
            var path = o.name;
            for (var t = o.transform.parent; t; t = t.parent) path = t.name + "/" + path;
            return path;
        }

        private static List<RaceJobSpeedBoost> MkRingList() =>
            RaceNodes.Rings().Where(o => !_mkRings.Contains(o.GetInstanceID()) && !MkGames(o)).ToList();
        private static int MkRings() => MkRingList().Count;
        private static string MkRingText() => $"{MkRings()} rings ({string.Join(", ", MkRingList().Take(3).Select(MkPath))}), the game's own {RaceNodes.Rings().Count(MkGames)}";

        // "Green,Yellow": what each player of this PC sees of the one column, first player first.
        private static string MkLooks()
        {
            var columns = MkColumns();
            if (columns.Count != 1) return columns.Count + " columns";
            return string.Join(",", LocalPcs().OrderBy(pc => pc.GetLocalPlayerid()).Select(pc => RaceNodes.Look(columns[0], pc)));
        }

        private IEnumerator MkSees(string what, string guest)
        {
            yield return Wait(1.5f);
            var host = MkLooks();
            Check($"markers: {what}: the host sees Green", host == "Green", host);
            yield return Step("mk-look", guest);
        }

        private IEnumerator HostMarkers()
        {
            if (!HasPartner || Me?.Position == null) { Skip("markers: two PCs", "the client doesn't run this test, or the host has no character"); yield break; }
            MkBaseline();
            yield return Step("mk-start");
            var at = Me.Position.Value + new Vector3(0f, 0f, 25f);
            var column = ModRaceMarkers.Add(this, ModRaceMarkerKind.Column, at, out var why);
            Check("markers: the host adds a column", column != null, $"{why}");
            if (column == null) yield break;
            ModRaceMarker ring = null;
            try
            {
                float t0 = Time.realtimeSinceStartup;
                while (!column.IsReady && Time.realtimeSinceStartup - t0 < 30f) yield return null;
                // In the frame it stands: the guest's PC is still making the object, and both messages wait for it.
                column.SetLook(Remote, ModRaceMarkerLook.Hidden);
                yield return Wait(6f);
                yield return MkSees("hidden for the guest in the frame it stands, still 6 s later", "Hidden");
                column.SetLook(Remote, null);
                yield return MkSees("green for all", "Green");

                column.SetLook(Remote, ModRaceMarkerLook.Hidden);
                yield return MkSees("[0279] hidden for the guest", "Hidden");
                column.SetLook(Remote, null);
                yield return MkSees("its own look taken back", "Green");

                // Hidden for everybody but the host's player, and the guest joins again.
                column.SetLook(Me, ModRaceMarkerLook.Green);
                column.SetLook(ModRaceMarkerLook.Hidden);
                yield return MkSees("[0279] hidden but for the host's player", "Hidden");
                var again = new Outcome();
                yield return ClientRejoin(again, 5f);
                Check("markers: the guest leaves and joins again", again.Ok, again.Detail ?? "");
                if (!again.Ok) yield break;
                yield return Wait(15f);   // past the repeats of a look
                yield return MkSees("[0279] joined again while it's hidden", "Hidden");
                column.SetLook(ModRaceMarkerLook.Green);
                column.SetLook(Me, null);
                yield return MkSees("green again", "Green");

                // A second player on the guest's PC, with another look.
                yield return Step("mk-join", "", 120f);
                yield return WaitFor(() => Net.Players.Count(p => !p.IsLocal && p.Position.HasValue) == 2, 60f);
                var guests = Net.Players.Where(p => !p.IsLocal).OrderBy(p => p.LocalPlayerId).ToList();
                Check("markers: a second player on the guest's PC", guests.Count == 2, $"{guests.Count}");
                if (guests.Count == 2)
                {
                    column.SetLook(guests[1], ModRaceMarkerLook.Yellow);
                    yield return Wait(12f);
                    yield return MkSees("[0279] two players on one PC with a look each", "Green,Yellow");
                }
                yield return Step("mk-drop", "", 120f);

                yield return Step("mk-add");
                ring = ModRaceMarkers.Add(this, ModRaceMarkerKind.Ring, at + new Vector3(35f, 14f, 0f), out why);
                Check("markers: the host adds a ring", ring != null, $"{why}");
                if (ring != null) yield return WaitFor(() => ring.IsReady, 30f);
                yield return Step("mk-ring", "1");

                // The ring goes while the guest is still loading: their PC must not make it after all.
                if (ring != null)
                {
                    var rejoined = new Outcome();
                    float inAt = 0f;
                    IEnumerator RemoveWhileLoading()
                    {
                        inAt = Time.realtimeSinceStartup;
                        ring.Remove();
                        yield break;
                    }
                    yield return ClientRejoin(rejoined, 5f, null, RemoveWhileLoading);
                    Check("markers: the guest joins again and the ring is removed while they load", rejoined.Ok, rejoined.Detail ?? "");
                    if (!rejoined.Ok) yield break;
                    // Only a loading time over 15 s shows the old fault; a shorter one passes either way.
                    Info($"markers: the guest took {Time.realtimeSinceStartup - inAt:F0} s to load after the ring was removed");
                    yield return Step("mk-noring");
                }
            }
            finally
            {
                column.Remove();
                ring?.Remove();
            }
            yield return Wait(2f);
            Check("markers: removed, none left on the host", MkColumns().Count == 0 && MkRings() == 0, $"{MkColumns().Count} columns, {MkRingText()}");
            yield return Step("mk-none");
        }

        /// <summary>PeerMode = nomods: the guest is NetPartner with no toolkit at all, a friend without mods.</summary>
        private IEnumerator HostNoMods()
        {
            yield return WaitFor(() => Remote?.Position.HasValue == true, 60f);
            yield return Wait(20f);   // the guest settles for 10 s before it starts to look
            Check("no mods: the guest has no toolkit", Remote != null && Remote.Peer == null, $"{Remote?.Peer}");
            if (Me?.Position == null || Remote == null) { Check("no mods: the host and the guest are there", false); yield break; }
            MkBaseline();
            var at = Me.Position.Value + new Vector3(0f, 0f, 25f);
            var column = ModRaceMarkers.Add(this, ModRaceMarkerKind.Column, at, out var why);
            var ring = ModRaceMarkers.Add(this, ModRaceMarkerKind.Ring, at + new Vector3(35f, 14f, 0f), out var ringWhy);
            Check("no mods: the host adds a column and a ring", column != null && ring != null, $"{why}, {ringWhy}");
            if (column == null || ring == null) yield break;
            try
            {
                float t0 = Time.realtimeSinceStartup;
                while (!column.IsReady && Time.realtimeSinceStartup - t0 < 30f) yield return null;
                // In the frame it stands. The guest's own result says what it saw, and when.
                column.SetLook(Remote, ModRaceMarkerLook.Hidden);
                yield return Wait(6f);
                Check("no mods: hidden from the friend, the host sees it", MkLooks() == "Green", MkLooks());

                // The friend leaves by itself once it has seen it hidden, and joins again.
                var gone = new Outcome();
                yield return Until(() => Remote == null, 90f, gone);
                Check("no mods: the friend leaves while it's hidden", gone.Ok);
                if (!gone.Ok) yield break;
                // A player's own look is forgotten when they leave: hidden for everybody but the host now.
                column.SetLook(Me, ModRaceMarkerLook.Green);
                column.SetLook(ModRaceMarkerLook.Hidden);
                var back = new Outcome();
                yield return Until(() => Remote?.Position.HasValue == true, 300f, back);
                Check("no mods: and joins again", back.Ok, $"{back.Seconds:F0} s");
                if (!back.Ok) yield break;
                yield return Wait(30f);   // the friend looks for 12 s; the repeats are over
                Check("no mods: still hidden from the friend, the host sees it", MkLooks() == "Green", MkLooks());
                column.SetLook(ModRaceMarkerLook.Green);
                column.SetLook(Me, null);
                yield return Wait(20f);   // the friend's picture with the column
            }
            finally
            {
                column.Remove();
                ring.Remove();
            }
            yield return Wait(10f);
        }

        /// <summary>A column and a ring for a guest that doesn't run this test: its toolkit is older, or it has none.</summary>
        private IEnumerator HostOldMarkers()
        {
            if (Me?.Position == null || Remote == null) { Check("partner markers: the host and the guest are there", false); yield break; }
            MkBaseline();
            var at = Me.Position.Value + new Vector3(0f, 0f, 25f);
            var column = ModRaceMarkers.Add(this, ModRaceMarkerKind.Column, at, out var why);
            var ring = ModRaceMarkers.Add(this, ModRaceMarkerKind.Ring, at + new Vector3(35f, 14f, 0f), out var ringWhy);
            Check("partner markers: the host adds a column and a ring", column != null && ring != null, $"{why}, {ringWhy}");
            if (column != null && ring != null)
            {
                yield return WaitFor(() => column.IsReady && ring.IsReady, 30f);
                Check("partner markers: both stand", column.IsReady && ring.IsReady);
                yield return Wait(25f);   // the guest looks twice a second; a look is repeated after 3 and 10 s
            }
            column?.Remove();
            ring?.Remove();
            yield return Wait(5f);
        }

        // ================================================================== guest

        private IEnumerator ClientMarkers(string name, string arg)
        {
            switch (name)
            {
                case "mk-start":
                    MkBaseline();
                    break;
                case "mk-look":
                    yield return WaitFor(() => MkLooks() == arg, 20f);
                    yield return Wait(1f);
                    Check($"client markers: the node list says {arg}", MkLooks() == arg, MkLooks());
                    break;
                case "mk-join":
                {
                    var joined = new Outcome();
                    yield return JoinLocalPlayer(joined);
                    Check("client markers: a second player joins", joined.Ok);
                    break;
                }
                case "mk-drop":
                    yield return DropJoinedPlayers();
                    break;
                case "mk-add":
                {
                    var at = Me?.Position ?? Vector3.zero;
                    var check = ModRaceMarkers.Check(ModRaceMarkerKind.Column, at);
                    var mine = ModRaceMarkers.Add(this, ModRaceMarkerKind.Column, at, out var why);
                    Check("client markers: a guest's Add gives NotAuthority",
                        mine == null && why == ModRaceMarkerResult.NotAuthority && check == ModRaceMarkerResult.NotAuthority, $"{check}, {why}");
                    break;
                }
                case "mk-ring":
                    yield return WaitFor(() => MkRings() == 1, 20f);
                    Check("client markers: the ring is there", MkRings() == 1, MkRingText());
                    break;
                case "mk-noring":
                    yield return Wait(5f);
                    Check("client markers: the ring removed while loading isn't there", MkRings() == 0, MkRingText());
                    break;
                case "mk-none":
                    yield return WaitFor(() => MkColumns().Count == 0 && MkRings() == 0, 15f);
                    Check("client markers: removed, none left on the guest", MkColumns().Count == 0 && MkRings() == 0, $"{MkColumns().Count} columns, {MkRingText()}");
                    break;
                default:
                    Check($"client: knows the case '{name}'", false);
                    break;
            }
        }
    }
}
#endif
