using System;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>Why a <see cref="ModFlyCamera"/> ended. This enum may gain values: treat unknown ones as <see cref="Failed"/>.</summary>
    public enum ModFlyEnd
    {
        /// <summary>Something went wrong (logged). Also what a variable holds before it's set.</summary>
        Failed = 0,
        /// <summary><see cref="ModFlyCamera.Stop"/>.</summary>
        Stopped,
        /// <summary>The character died, is gone, or is a new one.</summary>
        CharacterGone,
        /// <summary>The character sat down or got into something.</summary>
        Seated,
        /// <summary>A cutscene holds the player (not told on game 0.9.6.5; <see cref="CameraTaken"/> covers it there).</summary>
        Cutscene,
        /// <summary>The game gave the camera something else to follow.</summary>
        CameraTaken,
        /// <summary>The player left.</summary>
        PlayerLeft,
        /// <summary>The world unloaded.</summary>
        WorldUnloaded,
    }

    /// <summary>Settings for <see cref="ModFlyCamera.Start"/>.</summary>
    public sealed class ModFlyOptions
    {
        /// <summary>How far from the character the camera can fly, in metres.</summary>
        public float Range { get; set; } = 80f;

        /// <summary>Called once when a camera that started ends, for any reason, after everything is back as it was.</summary>
        public Action<ModFlyEnd> Ended { get; set; }
    }

    /// <summary>
    /// A camera one local player flies around their character, while the character stays where it stands: its movement and
    /// interaction are off, so are the game's map, emote wheel and camera button. Every split-screen player can have their
    /// own. Sticks or WASD and mouse to fly and look, LT/RT (Q, E or Space) down and up, a click of the left stick (or
    /// Shift held) faster. Main thread.
    /// </summary>
    public sealed class ModFlyCamera : IDisposable
    {
        internal readonly PluginBase Mod;
        internal readonly float Range;
        internal readonly Action<ModFlyEnd> Ended;
        internal readonly bool[] Presses = new bool[FlyButtonState.Count];
        internal readonly FlyButtonState Buttons = new FlyButtonState();
        internal readonly FlyMotion Motion = new FlyMotion();
        internal FlySession Session;
        internal readonly FlyArrowState Arrows = new FlyArrowState();
        internal Func<Vector3> OrbitCentre;   // null: flying
        internal Vector3 OrbitAt;             // what it returned last
        internal float OrbitDistance;
        internal Vector3 LastMove;
        internal Vector2Int LastArrow;
        internal bool LastFine;

        private ModFlyCamera(PluginBase mod, ModPlayer player, ModFlyOptions options)
        {
            Mod = mod;
            Player = player;
            Range = options?.Range ?? 80f;
            Ended = options?.Ended;
        }

        /// <summary>
        /// Starts flying. It starts behind the character, looking past it. Never null: when it can't (the player isn't on this machine, has no character, is dead, seated or in
        /// a cutscene, already flies, or the game's free camera is on), <see cref="Active"/> is false and <see cref="Error"/>
        /// says why, and <see cref="ModFlyOptions.Ended"/> isn't called.
        /// </summary>
        public static ModFlyCamera Start(PluginBase mod, ModPlayer player, ModFlyOptions options = null)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            var camera = new ModFlyCamera(mod, player, options);
            FlyCameraFeature.Begin(camera);
            return camera;
        }

        /// <summary>It's flying.</summary>
        public bool Active { get; internal set; }

        /// <summary>Why <see cref="Start"/> failed, or what ended it with <see cref="ModFlyEnd.Failed"/>; else null.</summary>
        public string Error { get; internal set; }

        /// <summary>The player it was started for.</summary>
        public ModPlayer Player { get; }

        /// <summary>From the camera through the centre of the player's view.</summary>
        public Ray Aim => new Ray(Motion.Position, Motion.Forward);

        /// <summary>
        /// The button was pressed in the toolkit's last update (raising and lowering also repeat while held). It keeps that
        /// value until the next update, so reading it once in each Update sees every press exactly once.
        /// </summary>
        public bool Pressed(ModFlyButton b) => Active && (uint)b < (uint)Presses.Length && Presses[(int)b];

        /// <summary>The button was let go in the toolkit's last update, within 0.25 s of being pressed.</summary>
        public bool Tapped(ModFlyButton b) => Active && (uint)b < (uint)Presses.Length && Buttons.Tapped[(int)b];

        /// <summary>How many seconds the button has been held; 0 when it's up.</summary>
        public float HeldFor(ModFlyButton b) => Active && (uint)b < (uint)Presses.Length ? Buttons.HeldFor[(int)b] : 0f;

        /// <summary>A notch of the mouse wheel for this button in the toolkit's last update.</summary>
        public bool Wheeled(ModFlyButton b) => Active && (uint)b < (uint)Presses.Length && Buttons.Notched[(int)b];

        /// <summary>The wheel's notch in this frame came with Shift: turn a little. (0.7.0)</summary>
        public bool WheelFine => Active && LastFine;

        /// <summary>
        /// How long the button had been held, in seconds, in the toolkit's update in which it was let go; 0 in every other,
        /// and while the camera can't take input. (0.7.0)
        /// </summary>
        public float ReleasedAfter(ModFlyButton b) => Active && (uint)b < (uint)Presses.Length ? Buttons.Released[(int)b] : 0f;

        /// <summary>
        /// The movement the player asks for in the toolkit's last update: sideways, up and forward, each -1 to 1. Zero while
        /// the camera can't take input. It's also there while <see cref="Orbiting"/>, when it moves nothing; an arrow key that
        /// is down then isn't counted, since <see cref="Arrow"/> has it. (0.7.0)
        /// </summary>
        public Vector3 MoveInput => Active ? LastMove : Vector3.zero;

        /// <summary>
        /// A step of the D-pad or the arrow keys in the toolkit's last update: x right, y up, each -1, 0 or 1. Holding repeats
        /// it after 0.4 s, 10 times a second. Zero while the camera can't take input. D-pad left and right are also
        /// <see cref="ModFlyButton.Undo"/> and <see cref="ModFlyButton.Redo"/>: a mod reads one of the two. (0.7.0)
        /// </summary>
        public Vector2Int Arrow => Active ? LastArrow : Vector2Int.zero;

        /// <summary>
        /// Goes round a thing: the camera keeps looking at <paramref name="centre"/> (asked in every update) at the distance it
        /// has now, held between 2.5 and 14 m. Looking goes round it, something in between brings the camera nearer, and
        /// movement doesn't move it. Again while orbiting: a new centre. Does nothing when it isn't flying. (0.7.0)
        /// </summary>
        public void Orbit(Func<Vector3> centre)
        {
            if (centre == null) throw new ArgumentNullException(nameof(centre));
            FlyCameraFeature.Orbit(this, centre);
        }

        /// <summary>Flies on from where it is. (0.7.0)</summary>
        public void StopOrbit() => OrbitCentre = null;

        /// <summary><see cref="Orbit"/> holds it. (0.7.0)</summary>
        public bool Orbiting => Active && OrbitCentre != null;

        /// <summary>The camera is at <see cref="ModFlyOptions.Range"/> and held there.</summary>
        public bool AtRange => Active && Motion.AtRange;

        /// <summary>Ends it and gives the camera and input back. Safe to call more than once.</summary>
        public void Stop() => FlyCameraFeature.End(this, ModFlyEnd.Stopped);

        /// <summary>The same as <see cref="Stop"/>.</summary>
        public void Dispose() => Stop();
    }
}
