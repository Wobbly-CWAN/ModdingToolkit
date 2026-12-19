// Steam build of the kit's edition-specific game calls. Il2Cpp/KitGame.Il2Cpp.cs has the same names for Game Pass.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HawkNetworking;
using HarmonyLib;

namespace ModdingToolkit.Testing
{
    internal static class KitGame
    {
        /// <summary>The game's list as a managed one (Mono: the list itself, or an empty one for null).</summary>
        internal static List<T> Items<T>(List<T> list) => list ?? new List<T>();

        /// <summary>LocalPlayerManager's private static profile table: which profile a joining local id plays.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SetPlayerSelect(int id, int profile)
        {
#pragma warning disable CWAN006 // Steam-only file: a real field here (Il2Cpp/KitGame.Il2Cpp.cs uses the interop property)
            var f = AccessTools.Field(typeof(LocalPlayerManager), "LocalPlayerPlayerSelect") ?? throw new MissingFieldException(nameof(LocalPlayerManager), "LocalPlayerPlayerSelect");
#pragma warning restore CWAN006
            ((Dictionary<int, int>)f.GetValue(null))[id] = profile;
        }

        /// <summary>How many pages a mission's picture pages have (their private array).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int PageCount(UIMissionCutscenePages c) => (GameMembers.Field(typeof(UIMissionCutscenePages), "pages")?.GetValue(c) as Array)?.Length ?? 0;

        /// <summary>SaveGameManager.SetActiveSlot with a managed callback.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SetActiveSlot(Action<SaveSlotInfoData> then, int slot) => SaveGameManager.Instance.SetActiveSlot(then, slot);

        /// <summary>
        /// Takes RichPresenceManager's handler out of the direct-IP transport's onConnect (see DirectIp.StripRichPresence).
        /// Returns the delegate now in place.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object StripRichPresence(HawkNetworkManager m, object last)
        {
            var d = m.onConnect;
            if (d == null || ReferenceEquals(d, last)) return d;
            Action kept = null;
            foreach (Action a in d.GetInvocationList()) if (!(a.Target is RichPresenceManager)) kept += a;
            m.onConnect = kept;
            return kept;
        }
    }
}
