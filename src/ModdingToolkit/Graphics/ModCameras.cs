using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The game's gameplay cameras (one per local player, so up to four in split-screen) and a hook into each one's frame.
    /// Write per-camera render state (fog, ambient light, sky) in <see cref="OnBeforeRender"/>: it runs after every game
    /// writer of that state and before the reflection probes render, so the probes and the camera both see your values.
    /// <para>
    /// The game rewrites fog end, fog colour, <c>RenderSettings.ambientSkyColor</c>, the sun and moon and
    /// <c>QualitySettings.shadows</c> for each camera. It doesn't rewrite <c>ambientMode</c>, the equator and ground colours,
    /// <c>lodBias</c>, <c>shadowDistance</c> or the skybox's properties: if you set one of those in OnBeforeRender, put it back
    /// in <see cref="OnAfterRender"/>, or the next camera and the character preview see it.
    /// </para>
    /// Works on every game version the toolkit supports; <see cref="Available"/> is false only if a game update moved what it
    /// hooks, and then nothing here fires.
    /// </summary>
    public static class ModCameras
    {
        /// <summary>False when this game version lacks what the toolkit hooks; then <see cref="All"/> is empty and nothing fires.</summary>
        public static bool Available => CamerasFeature.Ready;

        /// <summary>
        /// The cameras that got <see cref="Added"/> and still exist, ordered by <see cref="ModCamera.LocalPlayerId"/>. A camera
        /// destroyed without the game saying so (at quit, for example) is dropped here, with a <see cref="Removed"/> for it.
        /// </summary>
        public static IReadOnlyList<ModCamera> All => CamerasFeature.AllNow();

        /// <summary>
        /// How many gameplay cameras the game has now. Unlike <see cref="All"/>, it already counts a joining player's camera
        /// before <see cref="Added"/>, so a <see cref="ModGraphics.QualityReset"/> handler sees the new layout.
        /// </summary>
        public static int Count => CamerasFeature.GameCount();

        /// <summary>
        /// A camera is ready: its player and layer are set. The order on a join is <see cref="ModGraphics.QualityReset"/>,
        /// <see cref="ModGraphics.Applied"/>, then Added. A plain event: each handler is guarded on its own.
        /// </summary>
        public static event Action<ModCamera> Added { add { CamerasFeature.AddedHandlers += value; } remove { CamerasFeature.AddedHandlers -= value; } }

        /// <summary>A camera's <see cref="ModCamera.LocalPlayerId"/> (and so its layer) changed after it was added.</summary>
        public static event Action<ModCamera> Changed { add { CamerasFeature.ChangedHandlers += value; } remove { CamerasFeature.ChangedHandlers -= value; } }

        /// <summary>
        /// A camera that got <see cref="Added"/> went away. The order on a leave is <see cref="ModGraphics.QualityReset"/>,
        /// <see cref="ModGraphics.Applied"/>, then Removed.
        /// </summary>
        public static event Action<ModCamera> Removed { add { CamerasFeature.RemovedHandlers += value; } remove { CamerasFeature.RemovedHandlers -= value; } }

        /// <summary>
        /// Calls <paramref name="handler"/> for each gameplay camera, each frame, after the game's own per-camera writers and
        /// before the reflection probes. Lowest <paramref name="order"/> first, so on a value two mods both set the higher order
        /// wins; equal orders run in the order they were added. Inside the handler the camera's transform includes the game's
        /// camera shake. A handler that throws is switched off (logged once; see <see cref="ModCameraHook.Error"/>), and so
        /// are your mod's other hooks with the same <paramref name="name"/>: give a before-hook and the after-hook that
        /// restores what it set the same name, so one never runs without the other. When the before-hook throws, its
        /// after-hooks still run once for that camera, then stop, so restore only what the before-hook saved that frame
        /// (keep a saved flag). Add and dispose hooks outside rendering
        /// (in Update, or an event handler), so a camera never runs one half of a pair. Dispose the handle to stop, or tie it
        /// to a <see cref="ModScope"/>: <c>scope.OnEnd(hook.Dispose)</c>.
        /// </summary>
        public static ModCameraHook OnBeforeRender(BaseUnityPlugin mod, string name, Action<ModCamera> handler, int order = 0) =>
            CamerasFeature.Hook(true, mod, name, handler, order);

        /// <summary>
        /// Calls <paramref name="handler"/> after each gameplay camera rendered, before the game restores its fog colour.
        /// Highest <paramref name="order"/> first, and equal orders in reverse, so save-and-restore pairs made in
        /// <see cref="OnBeforeRender"/> with the same orders unwind correctly.
        /// </summary>
        public static ModCameraHook OnAfterRender(BaseUnityPlugin mod, string name, Action<ModCamera> handler, int order = 0) =>
            CamerasFeature.Hook(false, mod, name, handler, order);
    }

    /// <summary>A mod's per-frame camera hook. Dispose it to stop it.</summary>
    public sealed class ModCameraHook : IDisposable
    {
        internal readonly Action<ModCamera> Handler;
        internal readonly int Order;
        internal readonly long Seq;
        internal readonly bool Before;
        internal object FinalFor;   // stopped with its failed before-hook: runs once more, after this camera renders

        internal ModCameraHook(bool before, BaseUnityPlugin mod, string name, Action<ModCamera> handler, int order, long seq)
        {
            Before = before; Mod = mod; Name = name ?? ""; Handler = handler; Order = order; Seq = seq;
        }

        /// <summary>The mod that added it.</summary>
        public BaseUnityPlugin Mod { get; }

        /// <summary>The name it was added with (used in its log line).</summary>
        public string Name { get; }

        /// <summary>True while it runs: false once disposed, once its handler (or its pair's) threw, or when <see cref="ModCameras.Available"/> is false.</summary>
        public bool Active { get; internal set; }

        /// <summary>Why it stopped on its own (its handler's exception, its pair's, or the feature being off), or null.</summary>
        public string Error { get; internal set; }

        /// <summary>Stops the hook. Safe to call more than once.</summary>
        public void Dispose()
        {
            if (!Active) return;
            Active = false;
            CamerasFeature.Unhook(this);
        }

        internal void Fail(Exception e, object game)
        {
            if (!Active) return;
            Active = false;
            Error = e.GetType().Name + ": " + e.Message;
            ModSafe.Report(Mod, (Before ? "camera hook (before render) " : "camera hook (after render) ") + Name, e);
            CamerasFeature.Unhook(this);
            CamerasFeature.FailPair(this, game);
        }

        /// <inheritdoc/>
        public override string ToString() => $"{Callbacks.Name(Mod)} {Name} ({(Active ? "on" : "off" + (Error != null ? ": " + Error : ""))})";
    }

    /// <summary>One gameplay camera: one local player's view.</summary>
    public sealed class ModCamera
    {
        internal readonly object Game;
        internal bool Live;   // added and not removed
        internal float PendingSince = -1f;   // when it got its first id, while not added
        private Camera camera;

        internal ModCamera(object game, Camera camera, int localPlayerId)
        {
            Game = game; this.camera = camera; LocalPlayerId = localPlayerId; PlayerLayer = LayerFor(localPlayerId);
        }

        internal static int LayerFor(int localPlayerId) => LayerMask.NameToLayer("Player" + (localPlayerId + 1));

        /// <summary>The Unity camera that renders this player's view.</summary>
        public Camera Camera => camera != null ? camera : (camera = CamerasFeature.CameraOf(Game));

        /// <summary>
        /// The game's local player id, 0 to 3: the same as <see cref="ModPlayer.LocalPlayerId"/>. Not a rank: when a player
        /// drops out, the game reuses the lowest free id.
        /// </summary>
        public int LocalPlayerId { get; internal set; }

        /// <summary>The layer index of <c>Player&lt;LocalPlayerId + 1&gt;</c>: what only this camera renders (its post-processing volume, for example).</summary>
        public int PlayerLayer { get; internal set; }

        /// <summary>The local player this camera follows, or null when the game hasn't given it one.</summary>
        public ModPlayer Player => CamerasFeature.PlayerOf(this);

        /// <summary>The Unity camera still exists.</summary>
        public bool IsValid => Camera != null && Game is UnityEngine.Object o && o != null;

        /// <summary>
        /// The camera is inside one of the game's ambient areas (house interiors, caves and the like), where the game uses its
        /// own ambient light instead of the sky's. The game decides this about twice a second and fades its light over about a
        /// second, so fade your own changes rather than cutting them. It tests the camera's position, not the player's. False
        /// while the camera has no player.
        /// </summary>
        public bool InAmbientTrigger => CamerasFeature.InAmbient(this);

        /// <summary>Escape hatch: the game's GameplayCamera. Its API can change with any game update.</summary>
        public object GameCamera => Game;

        /// <inheritdoc/>
        public override string ToString() => $"camera {LocalPlayerId}{(IsValid ? "" : " (gone)")}";
    }
}
