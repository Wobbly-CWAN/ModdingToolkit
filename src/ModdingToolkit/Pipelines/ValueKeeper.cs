// The originals keeper for values written for one call and put back. No Unity types: the offline tests compile this file.
namespace ModdingToolkit
{
    internal interface IValueSlots
    {
        float Get(int i);
        void Set(int i, float value);
    }

    internal sealed class ValueKeeper
    {
        internal const int Count = 6;
        private readonly IValueSlots slots;
        internal readonly float[] Base = new float[Count], Written = new float[Count];
        internal int WrittenMask, BaseReadMask;
        internal int PassWrittenMask;   // what this pass wrote, kept after the put-back (tests)

        internal ValueKeeper(IValueSlots slots) => this.slots = slots;

        /// <summary>A new pass: the bases are read again on first touch.</summary>
        internal void StartPass() => BaseReadMask = PassWrittenMask = 0;

        /// <summary>The game's value of this pass: read from the field the first time it is touched.</summary>
        internal float Load(int i)
        {
            if ((BaseReadMask & (1 << i)) == 0)
            {
                Base[i] = slots.Get(i);
                BaseReadMask |= 1 << i;
            }
            return Base[i];
        }

        internal void Write(int i, float value)
        {
            Load(i);
            WrittenMask |= 1 << i;
            PassWrittenMask |= 1 << i;
            slots.Set(i, value);
            Written[i] = value;
        }

        /// <summary>
        /// Restores every field that still holds what was written; returns how many. <paramref name="adoptedMask"/> are those
        /// another writer changed since: theirs stays, and is the base next pass.
        /// </summary>
        internal int PutBack(out int adoptedMask)
        {
            adoptedMask = 0;
            int restored = 0;
            if (WrittenMask == 0) return 0;
            for (int i = 0; i < Count; i++)
            {
                int bit = 1 << i;
                if ((WrittenMask & bit) == 0) continue;
                if (slots.Get(i) == Written[i]) { slots.Set(i, Base[i]); restored++; }
                else adoptedMask |= bit;
            }
            WrittenMask = 0;
            return restored;
        }
    }
}
