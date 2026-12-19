// Game Pass build of the kit's edition-specific game calls (IL2CPP: the game's lists and delegates are Il2CppSystem types).
// Mono/KitGame.Mono.cs has the same names for Steam.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HawkNetworking;
using Il2CppInterop.Runtime;

namespace ModdingToolkit.Testing
{
    internal static class KitGame
    {
        /// <summary>A managed copy of the game's list (empty for null).</summary>
        internal static List<T> Items<T>(Il2CppSystem.Collections.Generic.List<T> list)
        {
            var r = new List<T>();
            if (list == null) return r;
            for (int i = 0; i < list.Count; i++) r.Add(list[i]);
            return r;
        }

        /// <summary>LocalPlayerManager's private static profile table (a public interop property here).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SetPlayerSelect(int id, int profile) => LocalPlayerManager.LocalPlayerPlayerSelect[id] = profile;

        /// <summary>How many pages a mission's picture pages have (an interop property here).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int PageCount(UIMissionCutscenePages c) => c.pages?.Length ?? 0;

        /// <summary>SaveGameManager.SetActiveSlot with a managed callback.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SetActiveSlot(Action<SaveSlotInfoData> then, int slot)
            => SaveGameManager.Instance.SetActiveSlot(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<SaveSlotInfoData>>(then), slot);

        /// <summary>
        /// Takes RichPresenceManager's handler out of the direct-IP transport's onConnect (see DirectIp.StripRichPresence).
        /// Returns the delegate now in place.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object StripRichPresence(HawkNetworkManager m, object last)
        {
            var d = m.onConnect;
            if (d == null || (last is Il2CppSystem.Action l && l.Pointer == d.Pointer)) return d;
            Il2CppSystem.Delegate kept = null;
            foreach (var a in d.GetInvocationList())
                if (!(a.Target is RichPresenceManager)) kept = kept == null ? a : Il2CppSystem.Delegate.Combine(kept, a);
            m.onConnect = kept?.Cast<Il2CppSystem.Action>();
            return m.onConnect;
        }
    }
}
