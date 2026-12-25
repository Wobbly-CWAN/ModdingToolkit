// The EOS run's privacy rules (SelfTestPlugin.Eos.cs): what the host checks before it hands out the invite code, what the
// client refuses, and the saved option the kit sets and puts back. No game types here: NetLayerTests links this file.
namespace ModdingToolkit.Testing
{
    internal static class KitPrivacy
    {
        /// <summary>What the host's own invite-code lookup said about its session.</summary>
        internal enum Lookup { NotRun, NotFound, FriendsOnly, Public }

        /// <summary>
        /// The host's verdict. Null when the lobby is friends-only, else why not. <paramref name="option"/> is the saved
        /// option (null: unreadable), <paramref name="manager"/> whether the manager's publicType is FriendsOnly (null:
        /// unreadable), <paramref name="lastLogged"/> the last "PublicType changed:" value the game logged (null: none seen).
        /// The lookup only fails the check when EOS answers with friends-only False; not found or not run leaves the
        /// verdict to the option and the manager.
        /// </summary>
        internal static string HostRefusal(bool? option, bool? manager, string lastLogged, Lookup lookup)
        {
            if (option != true) return option == null ? "the saved option bOnlyFriends can't be read" : "the saved option bOnlyFriends is False";
            if (manager != true) return manager == null ? "the manager's publicType can't be read" : "the manager's publicType isn't FriendsOnly";
            if (lastLogged != null && lastLogged != "FriendsOnly") return $"the game's last 'PublicType changed' line says {lastLogged}";
            if (lookup == Lookup.Public) return "EOS lists the session with friends-only False";
            return null;
        }

        /// <summary>
        /// The client's verdict on the session it found: null to join, else why not. A lookup that couldn't run, or a
        /// session whose details couldn't be read, joins (the host checked its lobby before it gave the code out).
        /// </summary>
        internal static string ClientRefusal(bool lookupRan, bool hasDetails, bool friendsOnly) =>
            lookupRan && hasDetails && !friendsOnly ? "the host's session reads friends-only False: a public lobby, so this client stays out" : null;

        private static bool _set, _was;

        /// <summary>Remembers the option's value before the kit's first write. Later calls keep the first value. True when it remembered.</summary>
        internal static bool Remember(bool current)
        {
            if (_set) return false;
            _was = current; _set = true;
            return true;
        }

        /// <summary>The remembered value, once: true and the value when there's one to put back, then forgets it.</summary>
        internal static bool TakeRestore(out bool was)
        {
            was = _was;
            if (!_set) return false;
            _set = false;
            return true;
        }

        /// <summary>Tests only.</summary>
        internal static void Reset() { _set = false; _was = false; }
    }
}
