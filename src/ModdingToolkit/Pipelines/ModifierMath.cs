// Combining one step's modifiers on one value. No Unity types: the offline tests compile this file.
using System;

namespace ModdingToolkit
{
    /// <summary>One value, one step; reset by <see cref="Clear"/> (a default struct isn't cleared).</summary>
    internal struct ValueAcc
    {
        internal float Add, Times;
        internal bool HasSet, HasLo, HasHi;
        internal float Set, Lo, Hi;
        internal int SetRank, LoRank, HiRank, SetCount, SetFrom;
        internal bool LimitClash, SetClash;
        internal int Touched;

        internal void Clear()
        {
            this = default;
            Times = 1f;
        }

        internal void Apply(ModModifierKind kind, float v, int rank, int fromHook)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return;
            switch (kind)
            {
                case ModModifierKind.Add: Add += v; break;
                case ModModifierKind.Times: Times *= v; break;
                case ModModifierKind.Set:
                    if (HasSet && fromHook != SetFrom) SetClash = true;
                    if (!HasSet || rank >= SetRank) { Set = v; SetRank = rank; SetFrom = fromHook; }
                    HasSet = true;
                    SetCount++;
                    break;
                case ModModifierKind.AtLeast:
                    Lo = HasLo ? Math.Max(Lo, v) : v;
                    LoRank = HasLo ? Math.Max(LoRank, rank) : rank;
                    HasLo = true;
                    break;
                case ModModifierKind.AtMost:
                    Hi = HasHi ? Math.Min(Hi, v) : v;
                    HiRank = HasHi ? Math.Max(HiRank, rank) : rank;
                    HasHi = true;
                    break;
                default: return;
            }
            Touched++;
        }

        internal float Result(float gameValue)
        {
            float r = (gameValue + Add) * Times;
            if (HasSet) r = Set;
            if (HasLo && HasHi && Lo > Hi)
            {
                LimitClash = true;
                r = LoRank > HiRank ? Lo : Hi;
            }
            else
            {
                if (HasLo) r = Math.Max(r, Lo);
                if (HasHi) r = Math.Min(r, Hi);
            }
            return r;
        }
    }
}
