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

        /// <summary>
        /// The mod steers: the toolkit reads no keys, mouse or pad for this camera, and moves it by what
        /// <see cref="ModFlyCamera.Drive"/> hands over. <see cref="ModFlyCamera.Pressed"/>, <see cref="ModFlyCamera.Arrow"/>,
        /// <see cref="ModFlyCamera.MoveInput"/> and the other read-outs of the buttons stay empty. The character gets no input,
        /// as with every fly camera. Showing and locking the cursor is up to the mod. The game's sandbox key or button doesn't
        /// open the mod menu during the flight (F2 does). Alone, mouse and keyboard, one player. (0.9.0, may still change)
        /// </summary>
        public bool OwnInput { get; set; }

        /// <summary>
        /// It flies through things instead of sliding along them, and stays 0.5 m or more above the ground (the game's
        /// terrain; where there is none below, it's free). (0.9.0, may still change)
        /// </summary>
        public bool PassThrough { get; set; }

        /// <summary>
        /// The character stays where it stood at the start: the host moves it back when it's more than 1.5 m away, looked at
        /// twice a second. The camera lives on when the character dies or respawns, and holds the new one at the same place;
        /// <see cref="Range"/> is measured from that place. It doesn't end when the character is seated, in a cutscene, or the
        /// game gives the camera something else to follow either (the character isn't moved while seated or in a cutscene).
        /// What ends it is <see cref="ModFlyCamera.Stop"/>, a world change, the player leaving, an error, or (on Steam) the mod
        /// being unloaded; on Game Pass stop it in your <c>Unload</c>. Stop it before you move the character elsewhere. It doesn't keep the character from harm, and on a joined
        /// player's machine nothing is held. (0.9.0, may still change)
        /// </summary>
        public bool HoldBody { get; set; }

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
        internal readonly bool OwnInput, PassThrough, HoldBody;
        internal FlyHold Hold;               // HoldBody only
        internal bool WarnedHold;
        internal readonly FlyDrive Driven = new FlyDrive();
        internal bool WarnedGoTo;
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
            OwnInput = options?.OwnInput ?? false;
            PassThrough = options?.PassThrough ?? false;
            HoldBody = options?.HoldBody ?? false;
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

        /// <summary>Where the camera is. (0.9.0, may still change)</summary>
        public Vector3 Position => Motion.Position;

        /// <summary>Which way it looks around the up axis, in degrees: 0 is +z, 90 is +x. (0.9.0, may still change)</summary>
        public float Yaw => Motion.Yaw;

        /// <summary>
        /// How far it looks down, in degrees, -85 to 85; negative is up. It counts like Unity's angles, the other way round
        /// from <see cref="Drive"/>'s look: looking up 30 degrees is Drive y = +30, Pitch = -30. (0.9.0, may still change)
        /// </summary>
        public float Pitch => Motion.Pitch;

        /// <summary>
        /// The speed in metres a second, 5 at the start; fast is three times it. Setting it works with
        /// <see cref="ModFlyOptions.OwnInput"/> only, and holds it between 1 and 200. (0.9.0, may still change)
        /// </summary>
        public float Speed
        {
            get => Motion.Cruise;
            set { if (OwnInput) Motion.SetCruise(value); }
        }

        /// <summary>
        /// Steers a camera with <see cref="ModFlyOptions.OwnInput"/> for a frame. <paramref name="move"/> is sideways, up and
        /// forward, each -1 to 1; <paramref name="look"/> is how far to turn now, in degrees, x to the right and y up (positive
        /// y looks up, unlike <see cref="Pitch"/>: looking up 30 degrees is Drive y = +30, Pitch = -30). Call it
        /// once in each Update: the camera takes it in the toolkit's next update, and an update without a new one has nothing
        /// pressed, so the camera comes to rest. Of two calls before that the last counts. Numbers that aren't finite count as
        /// 0. Does nothing without <see cref="ModFlyOptions.OwnInput"/>, or when it isn't flying. (0.9.0, may still change)
        /// </summary>
        public void Drive(Vector3 move, Vector2 look, bool fast)
        {
            if (Active && OwnInput) Driven.Set(move, look, fast);
        }

        /// <summary>
        /// Puts the camera there, at rest, looking along <paramref name="yaw"/> and <paramref name="pitch"/> (as
        /// <see cref="Yaw"/> and <see cref="Pitch"/>, like Unity's angles: positive pitch looks down, so looking up 30 degrees is
        /// Pitch = -30, where <see cref="Drive"/> takes y = +30), then holds it to its range and, with
        /// <see cref="ModFlyOptions.PassThrough"/>, above the ground. Ends an orbit. Does nothing when it isn't flying, or when
        /// a number isn't finite (logged once). (0.9.0, may still change)
        /// </summary>
        public void GoTo(Vector3 position, float yaw, float pitch) => FlyCameraFeature.GoTo(this, position, yaw, pitch);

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
