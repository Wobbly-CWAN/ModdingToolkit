using System;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>The player's anti-aliasing choice. The numbers match the game's own setting on every version.</summary>
    public enum ModAntialiasing
    {
        /// <summary>Off.</summary>
        None = 0,
        /// <summary>FXAA.</summary>
        Fxaa = 1,
        /// <summary>SMAA.</summary>
        Smaa = 2,
        /// <summary>TAA.</summary>
        Taa = 3,
        /// <summary>The game's cinematic TAA.</summary>
        Ctaa = 4,
    }

    /// <summary>
    /// The player's graphics options and when the game applies them. The game re-applies all its settings (and resets the
    /// quality level, which undoes <c>QualitySettings</c> changes such as shadow distance, cascades and LOD bias) on load, on
    /// Options Apply, on control remaps and whenever a split-screen player joins or leaves. Set your <c>QualitySettings</c>
    /// values in <see cref="QualityReset"/> and they survive all of those.
    /// </summary>
    public static class ModGraphics
    {
        /// <summary>False when this game version lacks what the toolkit hooks; then the events never fire.</summary>
        public static bool Available => GraphicsFeature.Ready;

        /// <summary>The player's options as of the game's last apply (read from its data when the toolkit starts), or null before the game has any.</summary>
        public static ModGraphicsOptions Options => GraphicsFeature.CurrentOptions();

        /// <summary>
        /// The game has just set the quality level (which resets quality knobs) and its own settings handlers haven't run yet:
        /// reapply your <c>QualitySettings</c> values here. On a split-screen join or leave, <see cref="ModCameras.Count"/>
        /// already has the new number of cameras. A plain event: each handler is guarded on its own.
        /// </summary>
        public static event Action QualityReset { add { GraphicsFeature.ResetHandlers += value; } remove { GraphicsFeature.ResetHandlers -= value; } }

        /// <summary>All the game's settings handlers have run (also when one of them threw). <see cref="Options"/> is current.</summary>
        public static event Action Applied { add { GraphicsFeature.AppliedHandlers += value; } remove { GraphicsFeature.AppliedHandlers -= value; } }
    }

    /// <summary>The graphics options the player chose in the game's Options screen.</summary>
    public sealed class ModGraphicsOptions
    {
        internal ModGraphicsOptions(int quality, ModAntialiasing aa, ShadowQuality shadows, float renderDistance, bool hdr, bool? reflections)
        {
            QualityLevel = quality; Antialiasing = aa; Shadows = shadows; RenderDistance = renderDistance; Hdr = hdr; Reflections = reflections;
        }

        /// <summary>The Unity quality level index.</summary>
        public int QualityLevel { get; }

        /// <summary>The anti-aliasing mode. A mode a later game version adds shows as its number, outside the named values.</summary>
        public ModAntialiasing Antialiasing { get; }

        /// <summary>The shadow setting.</summary>
        public ShadowQuality Shadows { get; }

        /// <summary>The render distance slider, 0.2 to 1 (0.4 to 1 on game 0.9.6.5).</summary>
        public float RenderDistance { get; }

        /// <summary>HDR is allowed.</summary>
        public bool Hdr { get; }

        /// <summary>Planar reflections are on; null on game versions without that option (0.9.6.5).</summary>
        public bool? Reflections { get; }

        /// <inheritdoc/>
        public override string ToString() =>
            $"quality {QualityLevel}, AA {Antialiasing}, shadows {Shadows}, distance {RenderDistance:0.##}, HDR {Hdr}, reflections {(Reflections.HasValue ? Reflections.ToString() : "n/a")}";
    }
}
