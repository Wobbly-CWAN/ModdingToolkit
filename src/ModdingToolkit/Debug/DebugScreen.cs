using System;
using System.Collections.Generic;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// A Minecraft-style debug screen for mod builders (F3; F3+C copies player 1's position as a "tp x y z" line).
    /// One panel per local player inside their viewport, plus game, session and world lines. Mods add sections.
    /// </summary>
    public static class DebugScreen
    {
        public static bool Visible { get => DebugFeature.Visible; set => DebugFeature.Visible = value; }

        /// <summary>A section in each local player's panel. <paramref name="lines"/> runs a few times a second while the screen is visible.</summary>
        public static void AddPlayerSection(BaseUnityPlugin mod, string title, Func<ModPlayer, IEnumerable<string>> lines) => DebugFeature.AddPlayerSection(mod, title, lines);

        /// <summary>A section shown once, with the game and session lines.</summary>
        public static void AddSection(BaseUnityPlugin mod, string title, Func<IEnumerable<string>> lines) => DebugFeature.AddSection(mod, title, lines);
    }
}
