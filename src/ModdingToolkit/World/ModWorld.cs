using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit
{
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
        /// the main menu, in the arcade lobby and arcade games, in the empty world (<see cref="WorldKind.Empty"/>), and while
        /// loading. Money and per-world files go by this; see <see cref="IsPlayable"/> for where players can play.
        /// </summary>
        public static bool IsFreeRoam => KindRules.FreeRoam(Kind);

        /// <summary>
        /// A world where players walk about and mods can spawn and move things: free roam, and the empty world
        /// (<see cref="WorldKind.Empty"/>). False on the main menu, in the arcade and while loading. May still change.
        /// </summary>
        public static bool IsPlayable => KindRules.Playable(Kind);

        /// <summary>
        /// The game's free-play gamemode is running (FreemodeGamemode, in a world that's loaded). Narrower than free roam on
        /// some builds and scenes; combine it with <see cref="Kind"/> for "free play on the island". Refreshed about once a second.
        /// </summary>
        public static bool IsFreemode => WorldEvents.Freemode;

        /// <summary>
        /// The game loads scenes without its usual delay: while it shows its loading screen, and for 3 s after anything asked
        /// for that, such as a teleport by the toolkit on this machine. A mod may spend more of each frame on building its
        /// own things then. It doesn't mean that a loading screen is up. False on games without the check (0.9.6.5). Main thread.
        /// </summary>
        public static bool LoadsAtOnce => WorldObjectsFeature.Safe("ModWorld.LoadsAtOnce", () => WorldObjectsFeature.LoadsAtOnce(), false);

        /// <summary>
        /// How far under deep water a place for someone's feet is, in metres: 0 when there's no deep water over it, which
        /// is checked up to 3 m above. float.MaxValue when it can't be read, so a test for shallow enough fails. Main thread.
        /// </summary>
        public static float WaterDepth(UnityEngine.Vector3 feet) => WorldObjectsFeature.Safe("ModWorld.WaterDepth", () => DeepWater.Over(feet), float.MaxValue);

        /// <summary>
        /// The name of the loaded map square at this place, or null. Null too while the game is still removing the square's old
        /// scene, when everybody left and somebody is back within moments: what is made there then would go with it. Ask again
        /// a moment later. Outside the map's grid (more than 1500 m out) there are no
        /// squares: on the island it's the active scene's name there, and nothing the game unloads takes what's put there.
        /// Only the host's game keeps the list of loaded squares: on a guest's PC this is null inside the grid, also where
        /// the player stands. The empty world has no squares: there it's the active scene's name on every PC, up to 1490 m
        /// from the middle along X and Z, at any height, and null further out.
        /// </summary>
        public static string AreaAt(Vector3 position) =>
            WorldObjectsFeature.Safe("ModWorld.AreaAt", () => WorldObjectsFeature.AreaAt(position), (string)null);

        /// <summary>
        /// Adds the grid's loaded squares to <paramref name="into"/>. Square (x, y) spans x * 100 to (x + 1) * 100 metres along
        /// X, and y the same along Z. Only the host's game keeps this list: on a guest's PC nothing is added. A square is in the
        /// list before its scene is there, and while an old one is still being removed: for placing things ask <see cref="AreaAt"/>.
        /// </summary>
        public static void LoadedSquares(ICollection<Vector2Int> into) =>
            WorldObjectsFeature.Safe("ModWorld.LoadedSquares", () => { WorldObjectsFeature.LoadedSquares(into); return true; }, false);

        /// <summary>Adds the squares the game is told to keep loaded (a teleport's target, say). Numbered as in <see cref="LoadedSquares"/>.</summary>
        public static void KeptSquares(ICollection<Vector2Int> into) =>
            WorldObjectsFeature.Safe("ModWorld.KeptSquares", () => { WorldObjectsFeature.KeptSquares(into); return true; }, false);

        /// <summary>
        /// The scene of the first solid thing within 20 m below this place, or null. Loose objects, vehicles and players don't
        /// count: they may belong to another scene than the floor they're on.
        /// </summary>
        public static string SceneBelow(Vector3 position) =>
            WorldObjectsFeature.Safe("ModWorld.SceneBelow", () => WorldObjectsFeature.SceneBelow(position), (string)null);

        /// <summary>
        /// The save slot this machine's game is using (1 to 5), or 0 when none is chosen. On an online client it's the client's
        /// own slot (where its character is saved), not the host's world. In the empty world it's still that slot, though
        /// nothing a mod does there belongs in it.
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

        /// <summary>
        /// Whether a trip from this world to <paramref name="to"/> exists for this player: one of this machine's players, on
        /// the island going to Space or in Space going back, on game 1.0 or later. No side effects. <see cref="Travel"/> can
        /// still refuse (astronaut training, a job, the player's state) and says why. Main thread.
        /// </summary>
        public static bool CanTravel(ModPlayer player, WorldKind to) => TravelFeature.Can(player, to);

        /// <summary>
        /// Starts the game's own trip to <paramref name="to"/> for one of this machine's players, as the NPC by the rocket
        /// (or by the ship home) does: on a job the game asks to quit it first, then the player gets the game's Yes/No, then
        /// every other player votes (a No, or 20 s without an answer, cancels), the cutscene plays and the game saves on the
        /// way. Works offline, on the host and on a client. The game's own requirement stays (astronaut training for Space);
        /// when it isn't met the game shows its reason. Closes the Mods menu for that player, since the game's prompt needs
        /// the input. Main thread.
        /// </summary>
        public static ModTravelResult Travel(ModPlayer player, WorldKind to) => TravelFeature.Go(player, to);
    }
}
