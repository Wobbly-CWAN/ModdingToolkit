// Which owner flies, and why not. No Unity types: the offline tests compile this file.
using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    internal struct OwnerCandidate
    {
        internal object Hook;
        internal string Guid;
        internal int LoadIndex;
        internal long Seq;
    }

    internal enum StepWhy { Owner, NoRole, Unknown, Held, Locked, Failed, NotWanted }

    internal static class OwnerPick
    {
        /// <summary>The candidate that owns the role (null: the game). <paramref name="setting"/>: "" = first loaded, "game", or a GUID.</summary>
        internal static object Role(IReadOnlyList<OwnerCandidate> c, string setting, out string why)
        {
            why = null;
            if (c == null || c.Count == 0) return null;
            if (setting == "game") { why = "picked on the settings page"; return null; }
            var first = c[0];
            foreach (var x in c)
            {
                if (!string.IsNullOrEmpty(setting) && string.Equals(x.Guid, setting, StringComparison.OrdinalIgnoreCase))
                {
                    why = "picked on the settings page";
                    return x.Hook;
                }
                if (x.LoadIndex < first.LoadIndex || (x.LoadIndex == first.LoadIndex && x.Seq < first.Seq)) first = x;
            }
            why = string.IsNullOrEmpty(setting) ? "it loads first" : "the picked mod isn't there; it loads first";
            return first.Hook;
        }

        /// <summary>This step for one vehicle: the role's owner, or null with the reason.</summary>
        internal static object Step(object role, bool unknown, bool held, bool locked, bool failedHere, bool wants, out StepWhy why)
        {
            why = role == null ? StepWhy.NoRole
                : unknown ? StepWhy.Unknown
                : held ? StepWhy.Held
                : locked ? StepWhy.Locked
                : failedHere ? StepWhy.Failed
                : !wants ? StepWhy.NotWanted
                : StepWhy.Owner;
            return why == StepWhy.Owner ? role : null;
        }
    }
}
