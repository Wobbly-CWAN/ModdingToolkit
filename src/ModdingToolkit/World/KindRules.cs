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
        /// <summary>The game's empty sandbox scene. Not free roam.</summary>
        Empty = 7,
    }

    /// <summary>What each kind counts as. No game or Unity types: the offline tests compile this file.</summary>
    internal static class KindRules
    {
        // The game's ArcadeMode.None and ArcadeMode.Game, as numbers.
        internal const int NoArcade = 0, ArcadeGame = 2;

        internal static bool FreeRoam(WorldKind k) => k == WorldKind.Island || k == WorldKind.Space || k == WorldKind.Other;

        internal static bool Playable(WorldKind k) => FreeRoam(k) || k == WorldKind.Empty;

        /// <summary>Whether the empty world's scene, played in this arcade mode, may not write anything to the real world.</summary>
        internal static bool Protects(int mode) => Unnamed(mode, true, false) == WorldKind.Empty;

        /// <summary>The kind of a scene the game has no LoadScene name for (arcade games, the empty sandbox, some menus).</summary>
        internal static WorldKind Unnamed(int mode, bool emptyHere, bool menuScene)
        {
            // Before the arcade test: a guest's lobby data can be stale. The arcade's own sandbox is a game, so it stays Arcade.
            if (emptyHere && mode != ArcadeGame) return WorldKind.Empty;
            if (mode != NoArcade) return WorldKind.Arcade;
            return menuScene ? WorldKind.MainMenu : WorldKind.None;
        }
    }
}
