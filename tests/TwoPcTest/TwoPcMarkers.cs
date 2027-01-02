// TwoPcTest's race marker rows (0.10.0, Only = markers). The guest's PC reads its own node list. The rows marked [0279]
// say what a player a column is hidden from doesn't see, which run 0279 has to show first; they repeat it on this code.
// With PeerMode = oldhud the guest is tests/NetPartner with an older toolkit, with PeerMode = nomods it has none: it watches
// for the markers by itself (NetPartner/Markers.cs, [Markers] Expect = true) and its own result says what it saw.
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
        // The game's objects that were there before the case: only what came since is ours.
        private static HashSet<int> _mkColumns = new HashSet<int>(), _mkRings = new HashSet<int>();

        private static void MkBaseline()
        {
            _mkColumns = new HashSet<int>(RaceNodes.Columns().Select(o => o.GetInstanceID()));
            _mkRings = new HashSet<int>(RaceNodes.Rings().Select(o => o.GetInstanceID()));
        }

        private static List<RaceJobMission> MkColumns() => RaceNodes.Columns().Where(o => !_mkColumns.Contains(o.GetInstanceID())).ToList();
        private static int MkRings() => RaceNodes.Rings().Count(o => !_mkRings.Contains(o.GetInstanceID()));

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
                yield return WaitFor(() => column.IsReady, 30f);
                yield return Wait(3f);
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
            }
            finally
            {
                column.Remove();
                ring?.Remove();
            }
            yield return Wait(2f);
            Check("markers: removed, none left on the host", MkColumns().Count == 0 && MkRings() == 0, $"{MkColumns().Count} columns, {MkRings()} rings");
            yield return Step("mk-none");
        }

        /// <summary>PeerMode = nomods: the guest is NetPartner with no toolkit at all, a friend without mods.</summary>
        private IEnumerator HostNoMods()
        {
            yield return WaitFor(() => Remote?.Position.HasValue == true, 60f);
            yield return Wait(20f);   // the guest settles for 10 s before it starts to look
            Check("no mods: the guest has no toolkit", Remote != null && Remote.Peer == null, $"{Remote?.Peer}");
            yield return HostOldMarkers(true);
        }

        /// <summary>A column and a ring for a guest that doesn't run this test: its toolkit is older, or it has none.</summary>
        private IEnumerator HostOldMarkers(bool hide = false)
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
                yield return Wait(hide ? 15f : 25f);   // the guest looks twice a second; a look is repeated after 3 and 10 s
                if (hide)
                {
                    // The guest's own result says whether it saw Green, Hidden, Green.
                    column.SetLook(Remote, ModRaceMarkerLook.Hidden);
                    yield return Wait(5f);
                    Check("partner markers: [0279] hidden from the friend, the host sees it", MkLooks() == "Green", MkLooks());
                    column.SetLook(Remote, null);
                    column.SetLook(Me, ModRaceMarkerLook.Hidden);
                    yield return Wait(5f);
                    Check("partner markers: hidden from the host, which sees none", MkLooks() == "Hidden", MkLooks());
                }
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
                    Check("client markers: the ring is there", MkRings() == 1, $"{MkRings()}");
                    break;
                case "mk-none":
                    yield return WaitFor(() => MkColumns().Count == 0 && MkRings() == 0, 15f);
                    Check("client markers: removed, none left on the guest", MkColumns().Count == 0 && MkRings() == 0, $"{MkColumns().Count} columns, {MkRings()} rings");
                    break;
                default:
                    Check($"client: knows the case '{name}'", false);
                    break;
            }
        }
    }
}
#endif
