using System.Collections.Generic;

namespace ModdingToolkit
{
    internal static partial class WorldFeature
    {
        /// <summary>Every per-world file a mod has asked for, for the ActiveHere tracker.</summary>
        internal static List<WorldConfigFile> AllFiles()
        {
            var list = new List<WorldConfigFile>();
            foreach (var st in ByGuid.Values) if (st.File != null) list.Add(st.File);
            return list;
        }
    }
}
