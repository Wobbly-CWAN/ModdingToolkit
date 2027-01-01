using System;

namespace ModdingToolkit
{
    /// <summary>The per-world cheats switch (console: cheats, cheats on, cheats off). Switching goes through the console or the Mods window, so the achievements confirm can't be skipped.</summary>
    public static class ModCheats
    {
        /// <summary>True while cheats are on in the loaded world: on the host or offline from the world's file, on a modded client the host's value. False outside a world and on a client whose host has no ModdingToolkit or one before 0.4.9. For something a player does, ask <see cref="ModPermissions.Can"/> or <see cref="WorldConfigFile.ActiveHere"/>: <c>On</c> only says whether the world allows cheats. During a game mode (<see cref="ModGameMode"/>) it stays true on the host, for the mode's own use, and is false on joined PCs.</summary>
        public static bool On => CheatsSwitch.On;
        /// <summary>On changed: switched, a world loaded or unloaded, or the host sent a new value. Main thread.</summary>
        public static event Action Changed { add => CheatsSwitch.Changed += value; remove => CheatsSwitch.Changed -= value; }
    }
}
