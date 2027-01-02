// What a player of this PC is shown of a light column: its node's visibility and material, read from the game's own objects.
// Linked into ToolkitSelfTest, TwoPcTest and NetPartner: nothing from the toolkit here. By reflection, as the fields are private and on Game Pass are properties.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace CwanTestShared
{
    internal static class RaceNodes
    {
        /// <summary>The game's column objects on this PC, and the ring objects.</summary>
        internal static List<RaceJobMission> Columns() => UnityEngine.Object.FindObjectsOfType<RaceJobMission>().ToList();
        internal static List<RaceJobSpeedBoost> Rings() => UnityEngine.Object.FindObjectsOfType<RaceJobSpeedBoost>().ToList();

        /// <summary>The look in the node list for that player, as ModRaceMarkerLook's name. "?": a material that's none of the four.</summary>
        internal static string Look(RaceJobMission column, PlayerController pc)
        {
            var track = column.GetComponentInChildren<RaceJobTrack>(true);
            int local = pc.GetLocalPlayerid();
            foreach (var node in column.GetComponentsInChildren<RaceJobMarkerNode>(true))
            {
                if (!node.IsVisible(pc)) continue;
                var shown = ((IList<Material>)Read(node, "playerMaterials"))[local];
                foreach (var (field, look) in new[]
                {
                    ("finishNodeMaterial", "Finish"), ("nextNodeMaterial", "Green"), ("secondNodeMaterial", "Yellow"), ("thirdNodeMaterial", "Red"),
                })
                    if (shown && ((Material)Read(track, field)).name == shown.name) return look;
                return "?";
            }
            return "Hidden";
        }

        private static object Read(object of, string name)
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            for (var type = of.GetType(); type != null; type = type.BaseType)
            {
                var property = type.GetProperty(name, F);
                if (property != null) return property.GetValue(of, null);
                var field = type.GetField(name, F);
                if (field != null) return field.GetValue(of);
            }
            throw new MissingFieldException(of.GetType().Name, name);
        }
    }
}
