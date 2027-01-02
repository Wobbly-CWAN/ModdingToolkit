// The guest's side of TwoPcTest's partner markers rows (0.10.0): the host puts up a light column and a race ring. This PC's
// toolkit is older than ModRaceMarkers, or it has none: what it sees comes from the game alone.
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using CwanTestShared;
using UnityEngine;

namespace NetPartner
{
    public partial class NetPartnerPlugin
    {
        private ConfigEntry<bool> _markers, _hidden;
        private readonly List<string> _looks = new List<string>();
        private bool _sawColumn, _sawRing, _columnWent, _ringWent;
        private string _columnLooks = "no column";

        private void BindMarkers()
        {
            _markers = Config.Bind("Markers", "Expect", false,
                "Client only: the host adds a light column and a race ring; this PC has to see both and see them go.");
            _hidden = Config.Bind("Markers", "Hidden", false,
                "With Expect, for a host that hides the column from this player as it stands and shows it later: join again while it's hidden and take pictures.");
        }

        // ---- Hidden = true: a friend without mods (TwoPcTest PeerMode = nomods) ----
        // The host can't talk to this PC. It hides the column as it stands, waits for this player to leave and join again,
        // shows the column, then removes both.

        private HashSet<int> _columnsBefore, _ringsBefore;
        private Vector3? _columnAt, _ringAt;

        private static bool At(Component o, Vector3? place) => place.HasValue && Vector3.Distance(o.transform.position, place.Value) < 1f;

        // Ours: where it stood before (a new join makes new objects), else the one that wasn't there at the start.
        private RaceJobMission OurColumn() => RaceNodes.Columns().FirstOrDefault(o => _columnAt.HasValue ? At(o, _columnAt) : !_columnsBefore.Contains(o.GetInstanceID()));
        private RaceJobSpeedBoost OurRing() => RaceNodes.Rings().FirstOrDefault(o => _ringAt.HasValue ? At(o, _ringAt) : !_ringsBefore.Contains(o.GetInstanceID()));

        private IEnumerator HiddenMarkersRun()
        {
            _columnsBefore = new HashSet<int>(RaceNodes.Columns().Select(o => o.GetInstanceID()));
            _ringsBefore = new HashSet<int>(RaceNodes.Rings().Select(o => o.GetInstanceID()));

            var seen = new Seen();
            yield return LookAtColumn(seen, 120f, 12f);
            Check("net partner markers: sees the host's column appear", seen.Appeared, "");
            if (!seen.Appeared) yield break;
            Check("net partner markers: hidden from this player 6 s after it appears, and stays so", seen.HiddenAfter(6f), seen.ToString());
            var ring = OurRing();
            Check("net partner markers: sees the host's race ring", ring, "");
            if (ring) _ringAt = ring.transform.position;
            yield return Picture("column-hidden");

            var ok = new bool[1];
            yield return Rejoin(ok);
            Check("net partner markers: leaves and joins again while it's hidden", ok[0], "");
            if (!ok[0]) yield break;
            seen = new Seen();
            yield return LookAtColumn(seen, 60f, 12f);
            Check("net partner markers: after joining again it's there and hidden", seen.Appeared && seen.OnlyHidden, seen.ToString());

            float t0 = Time.realtimeSinceStartup;
            while (!Shows("Green") && Connected() && Time.realtimeSinceStartup - t0 < 90f) yield return Wait(0.5f);
            bool green = Shows("Green");
            Check("net partner markers: shown again, green", green, $"{Time.realtimeSinceStartup - t0:F0} s");
            if (green)
            {
                yield return Wait(3f);
                yield return Picture("column-shown");
            }

            t0 = Time.realtimeSinceStartup;
            bool columnGone = false, ringGone = false;
            // Only while the session runs: everything goes when it ends.
            while (!(columnGone && ringGone) && !_menuAgain && Connected() && Time.realtimeSinceStartup - t0 < 60f)
            {
                yield return Wait(0.5f);
                if (_menuAgain || !Connected()) break;
                columnGone = !OurColumn();
                ringGone = _ringAt.HasValue && !OurRing();
            }
            Check("net partner markers: and both go when the host removes them", columnGone && ringGone, $"column {columnGone}, ring {ringGone}");
        }

        private bool Shows(string look)
        {
            var pc = LocalController();
            var column = OurColumn();
            return pc && column && RaceNodes.Look(column, pc) == look;
        }

        // The looks of one column from when it's first there: each change with its time.
        private sealed class Seen
        {
            internal readonly List<(float At, string Look)> Changes = new List<(float, string)>();
            internal bool Appeared => Changes.Count > 0;
            internal bool OnlyHidden => Changes.Count == 1 && Changes[0].Look == "Hidden";
            internal bool HiddenAfter(float seconds) => Appeared && Changes[Changes.Count - 1].Look == "Hidden" && Changes[Changes.Count - 1].At <= seconds;
            public override string ToString() => string.Join(", ", Changes.Select(c => $"{c.Look} from {c.At:F1} s"));
        }

        private IEnumerator LookAtColumn(Seen seen, float wait, float watch)
        {
            float t0 = Time.realtimeSinceStartup;
            RaceJobMission column = null;
            PlayerController pc = null;
            while (Connected() && Time.realtimeSinceStartup - t0 < wait)
            {
                pc = LocalController();
                column = OurColumn();
                if (pc && column) break;
                yield return null;
            }
            if (!pc || !column) yield break;
            _columnAt = column.transform.position;
            t0 = Time.realtimeSinceStartup;
            while (column && Time.realtimeSinceStartup - t0 < watch)
            {
                var look = RaceNodes.Look(column, pc);
                if (!seen.Appeared || seen.Changes[seen.Changes.Count - 1].Look != look)
                {
                    seen.Changes.Add((Time.realtimeSinceStartup - t0, look));
                    Say($"markers: a column, {seen}");
                }
                yield return Wait(0.25f);
            }
        }

        // The screen with the camera 60 m from the column, looking at it: the same view hidden and shown.
        private IEnumerator Picture(string name)
        {
            var pc = LocalController();
            var column = OurColumn();
            var camera = pc && pc.GetGameplayCamera() ? pc.GetGameplayCamera().GetCamera() : Camera.main;
            if (!pc || !column || !camera || !pc.GetPlayerCharacter()) { Check($"net partner markers: picture {name}", false, "no camera or column"); yield break; }
            var node = column.GetComponentInChildren<RaceJobMarkerNode>(true);
            var foot = node ? node.transform.position : column.transform.position;
            var away = pc.GetPlayerCharacter().GetPlayerPosition() - foot;
            away.y = 0f;
            away = away.sqrMagnitude > 1f ? away.normalized : Vector3.back;
            var from = foot + away * 60f + Vector3.up * 18f;
            var turn = Quaternion.LookRotation(foot + Vector3.up * 12f - from);
            Camera.CameraCallback aim = c => { if (c == camera) c.transform.SetPositionAndRotation(from, turn); };
            var folder = Path.Combine(Paths.GameRootPath, "NetPartner-shots");   // the runners fetch *-shots folders
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, name + ".png");
            Camera.onPreCull += aim;
            yield return Wait(1f);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(file);
            yield return null;
            yield return null;
            Camera.onPreCull -= aim;
            yield return Wait(1f);
            Check($"net partner markers: picture {name}", File.Exists(file), file);
        }

        private IEnumerator WatchMarkers()
        {
            var columns = new HashSet<int>(RaceNodes.Columns().Select(o => o.GetInstanceID()));
            var rings = new HashSet<int>(RaceNodes.Rings().Select(o => o.GetInstanceID()));
            while (true)
            {
                var pc = LocalController();
                var column = RaceNodes.Columns().FirstOrDefault(o => !columns.Contains(o.GetInstanceID()));
                bool ring = RaceNodes.Rings().Any(o => !rings.Contains(o.GetInstanceID()));
                if (column && pc)
                {
                    var look = RaceNodes.Look(column, pc);
                    if (look != _columnLooks) { Say($"markers: a column, {look}"); _looks.Add(look); }
                    _columnLooks = look;
                    _sawColumn |= look == "Green";
                }
                // Only while the session runs: everything goes when it ends.
                else if (_sawColumn && !column && Connected()) _columnWent = true;
                if (ring) _sawRing = true;
                else if (_sawRing && Connected()) _ringWent = true;
                yield return Wait(0.5f);
            }
        }

        private void CheckMarkers()
        {
            Check("net partner markers: sees the host's light column, green", _sawColumn, _columnLooks);
            Check("net partner markers: sees the host's race ring", _sawRing, "");
            Check("net partner markers: and both go when the host removes them", _columnWent && _ringWent, $"column {_columnWent}, ring {_ringWent}");
        }
    }
}
