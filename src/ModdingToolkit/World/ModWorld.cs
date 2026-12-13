using System;

namespace ModdingToolkit
{
    /// <summary>What kind of place the game has loaded. See <see cref="ModWorld.Kind"/>.</summary>
    public enum WorldKind
    {
        /// <summary>Nothing announced yet, or between <see cref="ModWorld.Unloading"/> and the next <see cref="ModWorld.Loaded"/>.</summary>
        None = 0,
        /// <summary>The main menu.</summary>
        MainMenu = 1,
        /// <summary>Wobbly Island, its interiors and its missions included.</summary>
        Island = 2,
        /// <summary>Space (game 1.0 and later).</summary>
        Space = 3,
        /// <summary>The arcade lobby.</summary>
        ArcadeLobby = 4,
        /// <summary>An arcade game.</summary>
        Arcade = 5,
        /// <summary>A world this toolkit version doesn't know (one a later game version added). Counts as free roam.</summary>
        Other = 6,
    }

    /// <summary>
    /// Where the game is, and when that changes: the one place mods ask "am I on the island?" instead of each reading game
    /// scenes their own way. Works the same offline, on the host and on online clients. Fields read outside a world give
    /// <see cref="WorldKind.None"/> and false; nothing here throws.
    /// </summary>
    public static class ModWorld
    {
        /// <summary>False when this game version lacks what the toolkit reads; then <see cref="Kind"/> stays None and the events never fire.</summary>
        public static bool Available => WorldEvents.Ready;

        /// <summary>
        /// The kind of the loaded world, as announced by <see cref="Loaded"/>: it changes only when the events fire, so it's None
        /// during loading screens.
        /// </summary>
        public static WorldKind Kind => WorldEvents.Current;

        /// <summary>
        /// Free roam: the island or Space, with house interiors and mission scenes (<see cref="WorldKind.Other"/> too). False on
        /// the main menu, in the arcade lobby and arcade games, and while loading.
        /// </summary>
        public static bool IsFreeRoam
        {
            get { var k = Kind; return k == WorldKind.Island || k == WorldKind.Space || k == WorldKind.Other; }
        }

        /// <summary>
        /// The game's free-play gamemode is running (FreemodeGamemode, in a world that's loaded). Narrower than free roam on
        /// some builds and scenes; combine it with <see cref="Kind"/> for "free play on the island". Refreshed about once a second.
        /// </summary>
        public static bool IsFreemode => WorldEvents.Freemode;

        /// <summary>
        /// The save slot this machine's game is using (1 to 5), or 0 when none is chosen. On an online client it's the client's
        /// own slot (where its character is saved), not the host's world.
        /// </summary>
        public static int SaveSlot => WorldEvents.SafeSlot();

        /// <summary>
        /// A world finished loading: its scenes are in (for the island, its extra scenes too: City, Docks, Farm and the rest).
        /// Map chunks keep streaming around players afterwards. Fires for every kind, the main menu included. Per-world settings have their own
        /// <see cref="WorldConfigFile.WorldChanged"/>, which can come earlier or later. A handler may load another scene: the
        /// matching <see cref="Unloading"/> comes after every Loaded handler has run.
        /// </summary>
        public static event Action<WorldKind> Loaded
        {
            add { WorldEvents.LoadedHandlers += value; }
            remove { WorldEvents.LoadedHandlers -= value; }
        }

        /// <summary>
        /// The world is about to be replaced: a new world, the main menu, leaving a session, or quitting the game. Fires before
        /// the old scenes go, while its objects still exist. Inside the handlers <see cref="Kind"/>, <see cref="IsFreeRoam"/> and
        /// <see cref="WorldConfigFile.ActiveHere"/> still describe the world that's ending. <see cref="ModScope"/>s end right
        /// after these handlers; then Kind is None. Normally all of this runs before the game's own pre-load work (its save, the
        /// island switching off). One exception: a scene load started from inside a <see cref="Loaded"/> or
        /// <see cref="WorldConfigFile.ActiveHereChanged"/> handler gets its Unloading once those handlers have all run, which is
        /// after the game's pre-load work. Start such loads a frame later if your undos must come before the game saves.
        /// </summary>
        public static event Action<WorldKind> Unloading
        {
            add { WorldEvents.UnloadingHandlers += value; }
            remove { WorldEvents.UnloadingHandlers -= value; }
        }
    }
}
