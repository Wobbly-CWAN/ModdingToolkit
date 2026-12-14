using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Post-processing for mods: a volume of yours on every gameplay camera, seen by that camera only. The game blends its own
    /// volume at priority 0; lstwoMODS uses 1000. The toolkit doesn't arbitrate: pick a priority above what you want to override.
    /// </summary>
    public static class ModPostFx
    {
        /// <summary>False when the game's post-processing or <see cref="ModCameras"/> isn't available; then volumes are inert.</summary>
        public static bool Available => PostFxFeature.Ready;

        /// <summary>
        /// Adds one global volume per gameplay camera, now and for cameras added later, on that camera's Player layer, so only
        /// that camera blends it. It follows the camera's layer if it changes and goes away with the camera.
        /// <paramref name="profileFor"/> returns the PostProcessProfile to use for a camera, or null for no volume on that one.
        /// Give each camera its own profile if their values differ: changing one shared profile per camera doesn't work, because
        /// the blending happens once per camera per frame, possibly before <see cref="ModCameras.OnBeforeRender"/> (so a change
        /// made there can show a frame late). Dispose the handle to remove every volume, or tie it to a <see cref="ModScope"/>.
        /// </summary>
        public static ModVolume AddVolume(BaseUnityPlugin mod, string name, float priority, Func<ModCamera, ScriptableObject> profileFor) =>
            PostFxFeature.Add(mod, name, priority, profileFor);
    }

    /// <summary>A mod's post-processing volumes, one per gameplay camera. Dispose it to remove them.</summary>
    public sealed class ModVolume : IDisposable
    {
        internal readonly Func<ModCamera, ScriptableObject> ProfileFor;
        internal readonly Dictionary<ModCamera, Component> Volumes = new Dictionary<ModCamera, Component>();
        internal readonly Dictionary<ModCamera, float> CameraWeights = new Dictionary<ModCamera, float>();
        private float priority, weight = 1f;
        private bool enabled = true;

        internal ModVolume(BaseUnityPlugin mod, string name, float priority, Func<ModCamera, ScriptableObject> profileFor)
        {
            Mod = mod; Name = name ?? ""; this.priority = priority; ProfileFor = profileFor;
        }

        /// <summary>The mod that added it.</summary>
        public BaseUnityPlugin Mod { get; }

        /// <summary>The name it was added with (its objects are named after it).</summary>
        public string Name { get; }

        /// <summary>True until disposed. False from the start when <see cref="ModPostFx.Available"/> is false or no profileFor was given.</summary>
        public bool Active { get; internal set; }

        /// <summary>The volumes' priority: higher wins over lower where both set a value.</summary>
        public float Priority { get => priority; set { priority = value; PostFxFeature.Refresh(this); } }

        /// <summary>The weight on every camera, 0 to 1. A camera's effective weight is this times its <see cref="SetWeight"/> value.</summary>
        public float Weight { get => weight; set { weight = Mathf.Clamp01(value); PostFxFeature.Refresh(this); } }

        /// <summary>Whether the volumes blend at all.</summary>
        public bool Enabled { get => enabled; set { enabled = value; PostFxFeature.Refresh(this); } }

        /// <summary>
        /// One camera's weight, 0 to 1 (1 until set): the effect near a storm on one player's view only, for example. Cheap
        /// enough to call every frame. Ignored for a camera that isn't in <see cref="ModCameras.All"/>; a camera that's added
        /// again starts at 1.
        /// </summary>
        public void SetWeight(ModCamera camera, float weight)
        {
            if (camera == null || !camera.Live || !Active) return;
            CameraWeights[camera] = Mathf.Clamp01(weight);
            PostFxFeature.RefreshOne(this, camera);
        }

        /// <summary>
        /// The PostProcessVolume on that camera, or null. Read and change its <c>sharedProfile</c>, never <c>.profile</c>: that
        /// makes a private copy of the profile, which then no longer follows yours.
        /// </summary>
        public Component For(ModCamera camera) => camera != null && Volumes.TryGetValue(camera, out var v) && v != null ? v : null;

        /// <summary>Removes every volume. The profiles stay yours. Safe to call more than once.</summary>
        public void Dispose()
        {
            if (!Active) return;
            Active = false;
            PostFxFeature.Remove(this);
        }

        /// <inheritdoc/>
        public override string ToString() => $"{Callbacks.Name(Mod)} {Name} ({Volumes.Count} volumes{(Active ? "" : ", off")})";
    }
}
