using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>What a running <see cref="ModFlyCamera"/> holds of the game, and which of Start's steps it has to undo.</summary>
    internal sealed class FlySession
    {
        internal PlayerController Controller;
        internal PlayerControllerInputManager Input;
        internal GameplayCamera Camera;
        internal PlayerCharacter Character;
        internal CameraFocus Focus;
        internal ModCameraHook Hook;
        internal FlySweep Sweep;
        internal Quaternion Facing;   // HoldBody: upright, the way the character looked at the start
        internal readonly object Handle = new object();
        internal bool TransformOff, InteractorOff, RoomOff, FocusOff, FocusWasEnabled, HookFailed;
    }

    /// <summary>
    /// Behind <see cref="ModFlyCamera"/>. The camera is the game's own GameplayCamera: the CameraFocus it follows is switched
    /// off (so the game stops writing the camera, except on 0.9.6.5) and the pose is written here, in LateUpdate and again
    /// before the camera renders. Whatever throws, everything is put back.
    /// </summary>
    internal static class FlyCameraFeature
    {
        private const string Log = "[fly camera] ";

        private static readonly List<ModFlyCamera> Flying = new List<ModFlyCamera>();
        private static ModdingToolkitPlugin toolkit;
        private static bool ready;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            toolkit = plugin;
            FlyInput.Init();
            WorldEvents.UnloadingHandlers += _ => { foreach (var c in Flying.ToArray()) End(c, ModFlyEnd.WorldUnloaded); };
            ready = true;
        }

        internal static void Begin(ModFlyCamera c)
        {
            try
            {
                c.Error = ready ? TryBegin(c) : "the fly camera isn't available on this game version";
                if (c.Error == null) return;
            }
            catch (Exception e)
            {
                c.Error = e.GetType().Name + ": " + e.Message;
                ModdingToolkitPlugin.LogSource?.LogError($"{Log}[{Callbacks.Name(c.Mod)}] couldn't start: {e}");
            }
            Undo(c);
        }

        /// <summary>Null when it started; else why not.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string TryBegin(ModFlyCamera c)
        {
            var player = c.Player;
            if (player == null || !player.IsLocal || !player.IsValid) return "not a player on this machine";
            var pc = player.GameController as PlayerController ?? ModInterop.As<PlayerController>(player.GameController);
            if (!pc) return "not a player on this machine";
            var character = pc.GetPlayerCharacter();
            if (!character) return "the player has no character";
            if (player.IsDead == true) return "the character is dead";
            if (player.IsSeated == true) return "the character is seated";
            if (player.InCutscene == true) return "a cutscene is playing";
            if (Flying.Any(f => f.Player.Equals(player))) return "this player already flies";
            if (pc.IsInFreeCam()) return "the game's free camera is on";
            var camera = pc.GetGameplayCamera();
            if (!camera || !camera.GetCamera()) return "the player has no gameplay camera";
            var input = pc.GetPlayerControllerInputManager();
            if (!input) return "the player has no input";

            var s = c.Session = new FlySession { Controller = pc, Input = input, Camera = camera, Character = character };
            s.Sweep = (Vector3 from, Vector3 direction, float distance, out float hit, out Vector3 normal) => Sweep(camera, from, direction, distance, out hit, out normal);
            if (c.OwnInput) c.Motion.PerLook = 1f;   // Drive's look is in degrees
            if (c.PassThrough) c.Motion.Floor = (Vector3 at, out float height) => Floor(camera, at, out height);
            c.Motion.StartBehind(character.GetPlayerPosition(), camera.transform.eulerAngles.y, s.Sweep);
            if (c.HoldBody)
            {
                c.Hold = new FlyHold(character.GetPlayerPosition());
                s.Facing = Quaternion.Euler(0f, PlayerMovesGame.GameYaw(pc) ?? camera.transform.eulerAngles.y, 0f);
            }
            var key = GameTypes.Key(s.Handle);

            // Each step is recorded before it's done, so a throw in it is undone too.
            s.TransformOff = true;
            input.DisablePlayerTransformInput(key);
            s.InteractorOff = true;
            input.DisableInteratorInput(key);
            input.ResetPlayerInput();
            s.RoomOff = true;
            camera.DisableActiveRoom(key);
            s.Focus = camera.GetCameraFocus();
            if (s.Focus)
            {
                s.FocusWasEnabled = s.Focus.enabled;
                s.FocusOff = true;
                s.Focus.enabled = false;
            }
            s.Hook = ModCameras.OnBeforeRender(toolkit, "fly camera " + player.NetworkId, mc => BeforeRender(c, mc));
            if (!s.Hook.Active) return "the camera hook is off: " + s.Hook.Error;

            FlyInput.Forget(player);
            Array.Clear(c.Presses, 0, c.Presses.Length);
            Flying.Add(c);
            c.Active = true;
            return null;
        }

        internal static bool Flies(ModPlayer player)
        {
            foreach (var c in Flying)
                if (c.Active && c.Player.Equals(player)) return true;
            return false;
        }

        internal static void Orbit(ModFlyCamera c, Func<Vector3> centre)
        {
            if (!c.Active) return;
            bool was = c.OrbitCentre != null;
            c.OrbitCentre = centre;
            c.OrbitAt = c.Aim.GetPoint(FlyMotion.OrbitNearest);   // what it keeps looking at if the first call throws
            c.OrbitAt = Centre(c);
            if (!was) c.OrbitDistance = c.Motion.OrbitStart(c.OrbitAt);
        }

        private static Vector3 Centre(ModFlyCamera c) => Callbacks.Guard(c.Mod, "a ModFlyCamera Orbit centre", c.OrbitCentre, c.OrbitAt);

        internal static void End(ModFlyCamera c, ModFlyEnd why)
        {
            if (!c.Active) return;
            c.Active = false;
            c.OrbitCentre = null;
            c.LastMove = Vector3.zero;
            c.LastArrow = Vector2Int.zero;
            c.LastFine = false;
            Flying.Remove(c);
            Array.Clear(c.Presses, 0, c.Presses.Length);
            Undo(c);
            if (c.Ended != null) Callbacks.Guard(c.Mod, "a ModFlyCamera Ended handler", () => c.Ended(why));
        }

        private static void Fail(ModFlyCamera c, Exception e)
        {
            if (!c.Active) return;
            c.Error = e.GetType().Name + ": " + e.Message;
            ModdingToolkitPlugin.LogSource?.LogError($"{Log}[{Callbacks.Name(c.Mod)}] ended after an error: {e}");
            End(c, ModFlyEnd.Failed);
        }

        // Each on its own: one that fails or whose object is gone doesn't keep the rest.
        private static void Undo(ModFlyCamera c)
        {
            var s = c.Session;
            if (s == null) return;
            c.Session = null;
            Try("removing the camera hook", () => s.Hook?.Dispose());
            Try("giving the camera back", () => { if (s.FocusOff && s.Focus) s.Focus.enabled = s.FocusWasEnabled; });
            Try("allowing camera rooms", () => { if (s.RoomOff && s.Camera) s.Camera.EnableActiveRoom(GameTypes.Key(s.Handle)); });
            Try("giving interaction back", () => { if (s.InteractorOff && s.Input) s.Input.EnableInteratorInput(GameTypes.Key(s.Handle)); });
            Try("giving movement back", () => { if (s.TransformOff && s.Input) s.Input.EnablePlayerTransformInput(GameTypes.Key(s.Handle)); });
        }

        private static void Try(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError($"{Log}{what} failed: {e}"); }
        }

        // ------------------------------------------------------------------ each frame

        internal static void Tick()
        {
            if (Flying.Count == 0) return;
            foreach (var c in Flying.ToArray())
            {
                if (!c.Active) continue;
                try
                {
                    // With these two nobody steers, or nothing else ends it, once the mod is gone. Steam: its plugin was
                    // destroyed; on Game Pass a plugin isn't a Unity object, so the mod stops the camera itself.
                    var why = (c.OwnInput || c.HoldBody) && (object)c.Mod is UnityEngine.Object mod && !mod ? ModFlyEnd.Stopped
                        : c.HoldBody ? LostHeld(c) : Lost(c);
                    if (why.HasValue) End(c, why.Value);
                    else
                    {
                        if (c.HoldBody) KeepBody(c);
                        Move(c);
                    }
                }
                catch (Exception e) { Fail(c, e); }
            }
        }

        internal static void LateTick()
        {
            if (Flying.Count == 0) return;
            foreach (var c in Flying.ToArray())
            {
                if (!c.Active) continue;
                try { Pose(c); }
                catch (Exception e) { Fail(c, e); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ModFlyEnd? Lost(ModFlyCamera c)
        {
            var s = c.Session;
            if (s.Hook.Error != null) { c.Error = s.Hook.Error; return ModFlyEnd.Failed; }
            if (!s.Controller || !c.Player.IsValid) return ModFlyEnd.PlayerLeft;
            var character = s.Controller.GetPlayerCharacter();
            if (!character || character != s.Character || c.Player.IsDead == true) return ModFlyEnd.CharacterGone;
            if (c.Player.IsSeated == true) return ModFlyEnd.Seated;
            if (c.Player.InCutscene == true) return ModFlyEnd.Cutscene;
            if (!s.Camera || s.Camera.GetCameraFocus() != s.Focus) return ModFlyEnd.CameraTaken;
            return null;
        }

        // ModFlyOptions.HoldBody: nothing that happens to the character ends it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ModFlyEnd? LostHeld(ModFlyCamera c)
        {
            var s = c.Session;
            if (s.Hook.Error != null) { c.Error = s.Hook.Error; return ModFlyEnd.Failed; }
            if (!s.Controller || !c.Player.IsValid) return ModFlyEnd.PlayerLeft;
            if (!s.Camera) return ModFlyEnd.CameraTaken;
            if (s.Camera.GetCameraFocus() != s.Focus) TakeFocus(s);
            return null;
        }

        // A new character, a seat: the game gave the camera something else to follow. That one is switched off instead.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TakeFocus(FlySession s)
        {
            var next = s.Camera.GetCameraFocus();
            if (!next) return;
            if (s.FocusOff && s.Focus) s.Focus.enabled = s.FocusWasEnabled;
            s.Focus = next;
            s.FocusWasEnabled = next.enabled;
            s.FocusOff = true;
            next.enabled = false;
        }

        private static void KeepBody(ModFlyCamera c)
        {
            if (!Net.IsAuthority || !c.Hold.Due(Time.unscaledTime)) return;
            // The camera stays whatever happens here: a character that is just appearing may not be movable yet.
            try { MoveBack(c); }
            catch (Exception e)
            {
                if (c.WarnedHold) return;
                c.WarnedHold = true;
                ModdingToolkitPlugin.LogSource?.LogWarning($"{Log}[{Callbacks.Name(c.Mod)}] couldn't hold the character: {e}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MoveBack(ModFlyCamera c)
        {
            var player = c.Player;
            if (player.IsDead == true || player.IsSeated == true || player.InCutscene == true) return;
            var character = c.Session.Controller.GetPlayerCharacter();
            if (!character || !c.Hold.Away(character.GetPlayerPosition())) return;
            PlayerMovesGame.MoveAndLand(c.Session.Controller, c.Hold.Place, c.Session.Facing, false);
        }

        /// <summary>What the range is measured from: the character, or where it's held (it may be dead or not there yet).</summary>
        private static Vector3 Body(ModFlyCamera c) => c.Hold != null ? c.Hold.Place : c.Session.Character.GetPlayerPosition();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Move(ModFlyCamera c)
        {
            var s = c.Session;
            if (c.OwnInput) { MoveDriven(c); return; }
            var f = FlyInput.Read(s.Controller, s.Camera, c.Player, c.Buttons, c.Presses, Time.unscaledTime);
            c.LastFine = f.WheelFine;
            if (!f.Allowed) c.Arrows.Disarm();
            c.LastArrow = f.Allowed ? c.Arrows.Step(f.ArrowX, f.ArrowY, Time.unscaledTime) : Vector2Int.zero;
            var move = FlyKeys.Movement(f.Move, c.OrbitCentre != null, f.KeyArrowX, f.KeyArrowY);
            c.LastMove = new Vector3(Mathf.Clamp(move.x, -1f, 1f), Mathf.Clamp(move.y, -1f, 1f), Mathf.Clamp(move.z, -1f, 1f));

            if (c.OrbitCentre != null)
            {
                c.OrbitAt = Centre(c);
                c.Motion.OrbitStep(c.OrbitAt, c.OrbitDistance, f.LookX, f.LookY, s.Sweep);
            }
            else c.Motion.Step(f.Move, f.Boost, f.LookX, f.LookY, Time.deltaTime, s.Sweep, Body(c), c.Range);
        }

        // ModFlyOptions.OwnInput: nothing is read here, so the buttons, arrows and movement stay empty.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MoveDriven(ModFlyCamera c)
        {
            var s = c.Session;
            c.Driven.Take(out var move, out var look, out bool fast);
            if (c.OrbitCentre != null)
            {
                c.OrbitAt = Centre(c);
                c.Motion.OrbitStep(c.OrbitAt, c.OrbitDistance, look.x, look.y, s.Sweep);
            }
            else c.Motion.Step(move, fast, look.x, look.y, Time.deltaTime, s.Sweep, Body(c), c.Range);
        }

        internal static void GoTo(ModFlyCamera c, Vector3 position, float yaw, float pitch)
        {
            if (!c.Active) return;
            try { GoToNow(c, position, yaw, pitch); }
            catch (Exception e) { Fail(c, e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void GoToNow(ModFlyCamera c, Vector3 position, float yaw, float pitch)
        {
            if (c.Hold == null && !c.Session.Character) return;   // it ends in the next update
            if (c.Motion.GoTo(position, yaw, pitch, Body(c), c.Range)) c.OrbitCentre = null;
            else if (!c.WarnedGoTo)
            {
                c.WarnedGoTo = true;
                ModdingToolkitPlugin.LogSource?.LogWarning($"{Log}[{Callbacks.Name(c.Mod)}] GoTo ignored: not a finite place or direction");
            }
        }

        private const float FloorReach = 1000f;
        private static readonly RaycastHit[] Under = new RaycastHit[64];

        // The highest terrain at the camera's x and z. The ray starts far above: a hill entered in one step is over the camera.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Floor(GameplayCamera camera, Vector3 at, out float height)
        {
            height = 0f;
            bool any = false;
            int n = GameArrays.RaycastNonAlloc(new Ray(new Vector3(at.x, at.y + FloorReach, at.z), Vector3.down), Under,
                FloorReach * 2f, camera.GetCollisionLayerMask().value, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var collider = Under[i].collider;
                if (!collider || ModInterop.As<TerrainCollider>(collider) == null) continue;
                float top = Under[i].point.y;
                if (!any || top > height) height = top;
                any = true;
            }
            return any;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Sweep(GameplayCamera camera, Vector3 from, Vector3 direction, float distance, out float hit, out Vector3 normal)
        {
            // Triggers ignored; a collider the sphere already overlaps isn't reported, so the camera can't get stuck in one.
            bool any = Physics.SphereCast(from, FlyMotion.Radius, direction, out RaycastHit h, distance, camera.GetCollisionLayerMask().value,
                QueryTriggerInteraction.Ignore);
            hit = any ? h.distance : 0f;
            normal = any ? h.normal : Vector3.zero;
            return any;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Pose(ModFlyCamera c)
        {
            var camera = c.Session.Camera;
            if (camera) camera.transform.SetPositionAndRotation(c.Motion.Position, Quaternion.Euler(c.Motion.Pitch, c.Motion.Yaw, 0f));
        }

        private static void BeforeRender(ModFlyCamera c, ModCamera view)
        {
            try
            {
                if (c.Active && view.Camera == c.Session.Camera.GetCamera()) Pose(c);
            }
            catch (Exception e) { Fail(c, e); }
        }
    }
}
