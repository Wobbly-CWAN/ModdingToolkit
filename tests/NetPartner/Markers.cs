// The guest's side of TwoPcTest's partner markers rows (0.10.0): the host puts up a light column and a race ring. This PC's
// toolkit is older than ModRaceMarkers, or it has none: what it sees comes from the game alone.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using CwanTestShared;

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
                "With Expect: the host also hides the column from this player and shows it again.");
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
            var looks = string.Join(",", _looks);
            if (_hidden.Value) Check("net partner markers: [0279] green, hidden from this player, green again", looks.Contains("Green,Hidden,Green"), looks);
            Check("net partner markers: sees the host's race ring", _sawRing, "");
            Check("net partner markers: and both go when the host removes them", _columnWent && _ringWent, $"column {_columnWent}, ring {_ringWent}");
        }
    }
}
