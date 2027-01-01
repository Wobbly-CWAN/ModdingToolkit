using System;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// Who is in control: free roam, or a game mode. While a mode is in control, users' cheats are off and mods that step back
    /// do nothing. It lives in memory only: nothing is saved, and nobody's settings change.
    /// </summary>
    public static class ModGameMode
    {
        /// <summary>
        /// False when the switch can't work on this game version or failed to start: <see cref="Begin"/> then answers null for
        /// good. True otherwise, also when Begin would say no right now.
        /// </summary>
        public static bool Available => GameModeRules.NeverWhy() == null;

        /// <summary>A mode is in control. On a joined PC: what the host said.</summary>
        public static bool Running => GameModeFeature.State != null;

        /// <summary>The mode in control; null in free roam.</summary>
        public static ModGameModeInfo Current => GameModeFeature.State;

        /// <summary>
        /// True in free roam, and when the mode leaves this feature on; "cheats" is never left on. Ask where your mod acts, and
        /// save nothing because of the answer. Only about game modes: whether cheats are on at all is <see cref="ModCheats.On"/>.
        /// </summary>
        public static bool Allows(string feature) => GameModeRules.Allows(GameModeFeature.State, feature);

        /// <summary>Why not, as a sentence for players; null when the feature is allowed.</summary>
        public static string WhyOff(string feature)
        {
            var s = GameModeFeature.State;
            if (GameModeRules.Allows(s, feature)) return null;
            return feature == GameModeRules.Cheats ? GameModeTexts.CheatsOff(s.Name) : GameModeTexts.Off(s.Name);
        }

        /// <summary>A mode took control, changed or let go. Main thread, at once, on every PC with the toolkit.</summary>
        public static event Action Changed { add => GameModeFeature.Changed += value; remove => GameModeFeature.Changed -= value; }

        /// <summary>
        /// Takes control for a game mode, on the host's PC (or offline). Keep the hold and dispose it when the mode ends.
        /// Only one at a time: the first keeps it. Refused: null, with the reason in <paramref name="whyNot"/> and a log line.
        /// A world unload, the mod being destroyed, or this PC no longer being the host ends the hold by itself.
        /// <see cref="Available"/> says whether it can be given at all.
        /// </summary>
        public static ModGameModeHold Begin(PluginBase mod, ModGameModeOptions mode, out string whyNot) => GameModeFeature.Begin(mod, mode, out whyNot);

        /// <summary>For the host's notice: this mod knows about game modes and changes nothing in them.</summary>
        public static void CarriesOn(PluginBase mod) => GameModeFeature.CarriesOn(mod);
    }

    /// <summary>
    /// Control over the game, from <see cref="ModGameMode.Begin"/>. Inside a Changed, ActiveHereChanged or ModWorld.Loaded
    /// handler, <see cref="Dispose"/> and <see cref="Change"/> are carried out after that round of handlers, the last one only.
    /// Main thread.
    /// </summary>
    public sealed class ModGameModeHold : IDisposable
    {
        internal bool Ended;
        internal ModGameModeHold(PluginBase owner) { Owner = owner; }
        internal PluginBase Owner { get; }

        /// <summary>False once it has ended.</summary>
        public bool Active => !Ended;

        /// <summary>From one mode to the next, without a moment of free roam in between. Nothing after the end.</summary>
        public void Change(ModGameModeOptions mode) => GameModeFeature.Change(this, mode);

        /// <summary>Back to free roam. Calling it again does nothing.</summary>
        public void Dispose() => GameModeFeature.End(this);
    }
}
