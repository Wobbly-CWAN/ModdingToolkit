using System;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Makes any GameObject usable with the player's own interact key (by default F, or Y on an Xbox pad) and the game's own prompt, and
    /// outlines it for the local player who would use it. The game's interact scan does the rest: it picks the nearest
    /// interactable within about a metre of the player's hips, shows the prompt with that player's key, routes split-screen
    /// players, and stays quiet in menus, the console, free cam and while dead. Not from a seat: while seated, the game's key
    /// leaves the seat.
    /// <para>
    /// Local only: <c>onUse</c> runs on the machine of the local player who pressed the key. Anything the rest of the session
    /// must see is the mod's to send.
    /// </para>
    /// Works on every game version the toolkit supports; <see cref="Available"/> is false only if a game update moved what
    /// it hooks, and then <see cref="Add"/> returns an inert handle.
    /// </summary>
    public static class ModInteract
    {
        /// <summary>False when this game version lacks what the toolkit hooks; then nothing can be added.</summary>
        public static bool Available => InteractFeature.Ready;

        /// <summary>False when the outline can't be drawn here (interaction still works without it).</summary>
        public static bool HighlightAvailable => InteractFeature.Ready && InteractOutline.Ready;

        /// <summary>The default outer band: the pale yellow the game puts around a selected button.</summary>
        public static Color DefaultHighlightColor => new Color32(255, 243, 134, 255);

        /// <summary>The default inner line: the dark brown rim of the game's buttons.</summary>
        public static Color DefaultHighlightRimColor => new Color32(77, 38, 0, 255);

        /// <summary>Lets players use an object with their interact key, with the game's own prompt and an outline.</summary>
        /// <remarks>
        /// <para>
        /// Call it on the main thread once the object exists, for example after <see cref="ModWorld.Loaded"/>.
        /// It works for the players of this PC only, so in an online game every PC whose players should use the object has to add it.
        /// <paramref name="onUse"/> runs only on the PC of the player who pressed the key; with split screen it gets the right player.
        /// Send anything the others must see in a channel message.
        /// </para>
        /// <para>
        /// The game finds the target through an enabled collider on it or under it (a trigger is fine) on a layer its interact scan sees,
        /// and measures the distance to the target's own transform. The outline covers the target's mesh renderers and skips TextMeshPro labels.
        /// </para>
        /// <para>It ends when you dispose the handle or the target is destroyed. With a <see cref="ModScope"/>: <c>scope.OnEnd(handle.Dispose)</c>.</para>
        /// </remarks>
        /// <param name="mod">Your plugin.</param>
        /// <param name="name">A name for log lines. Players don't see it; for their text set <see cref="ModInteractOptions.Prompt"/>.</param>
        /// <param name="target">The object to use.</param>
        /// <param name="onUse">Gets the local player who pressed the key. An exception from it is logged.</param>
        /// <param name="options">Prompt, rules and outline; copied here. Null uses the defaults, with the game's word "Interact".</param>
        /// <returns>
        /// A handle, never null. When the object couldn't be added, <see cref="ModInteractable.Active"/> is false and <see cref="ModInteractable.Error"/> says why.
        /// A handle can also be active with an <see cref="ModInteractable.Error"/>: no collider on a layer the game sees.
        /// </returns>
        /// <example><code>
        /// public void AddDoorbell(GameObject button)
        /// {
        ///     var handle = ModInteract.Add(this, "doorbell", button,
        ///         player =&gt; Logger.LogInfo(player.Name + " rang the bell"),
        ///         new ModInteractOptions { Prompt = player =&gt; "Ring" });
        ///     if (handle.Error != null) Logger.LogWarning(handle.Error);
        /// }
        /// </code></example>
        public static ModInteractable Add(PluginBase mod, string name, GameObject target, Action<ModPlayer> onUse, ModInteractOptions options = null) =>
            InteractFeature.Add(mod, name, target, onUse, options);
    }

    /// <summary>How a <see cref="ModInteract"/> target behaves. Copied when it's added.</summary>
    public sealed class ModInteractOptions
    {
        /// <summary>
        /// Whether this local player may use it now; null means always. Asked when the game scans (about three times a
        /// second) and again inside the use, because the game reuses a scan for up to 0.3 s: two quick presses never use a
        /// target that said no in between. A handler that throws reads as false (logged once).
        /// </summary>
        public Func<ModPlayer, bool> CanUse { get; set; }

        /// <summary>The prompt text for this player; null (or a null or empty result) shows the game's own "Interact".</summary>
        public Func<ModPlayer, string> Prompt { get; set; }

        /// <summary>
        /// Close-range priority, in metres along the ground from the player's hips to the target's colliders (counting
        /// colliders from 0.6 m below to 1.2 m above the hips, so a high button and a low one are close at the same step).
        /// Within it the target beats every game interactable, a car's own included, even past the game's 1 m scan; beyond
        /// it, it isn't offered at all, so a step to the side gives the game's own pick back. It sets the reach too, past the
        /// game's 1 m if it's larger, so keep it to what "standing at it" means (about 0.6 m). Null (the default): no
        /// priority, the game picks by distance to each interactable's transform. Must be above 0.
        /// </summary>
        public float? PriorityRange { get; set; }

        /// <summary>Outline it for the player who would use it. On by default.</summary>
        public bool Highlight { get; set; } = true;

        /// <summary>The outline's outer band. Defaults to <see cref="ModInteract.DefaultHighlightColor"/>.</summary>
        public Color HighlightColor { get; set; } = ModInteract.DefaultHighlightColor;

        /// <summary>The thin line between the object and the band; alpha 0 for none. Defaults to <see cref="ModInteract.DefaultHighlightRimColor"/>.</summary>
        public Color HighlightRimColor { get; set; } = ModInteract.DefaultHighlightRimColor;
    }

    /// <summary>A mod's interactable object. Dispose it to remove it.</summary>
    public sealed class ModInteractable : IDisposable
    {
        internal readonly Action<ModPlayer> OnUse;
        internal readonly Func<ModPlayer, bool> CanUseFn;
        internal readonly Func<ModPlayer, string> PromptFn;
        internal Component Component;
        internal Renderer[] Renderers = new Renderer[0];
        internal int[] SubMeshes = new int[0];
        internal float GatheredAt;
        internal bool ComponentGone;   // destroyed with its target: Remove mustn't Destroy it again
        internal Collider[] Colliders = new Collider[0];
        internal bool Added;

        internal ModInteractable(PluginBase mod, string name, GameObject target, Action<ModPlayer> onUse, ModInteractOptions o)
        {
            Mod = mod; Name = name ?? ""; Target = target; OnUse = onUse;
            CanUseFn = o.CanUse; PromptFn = o.Prompt; PriorityRange = o.PriorityRange;
            Highlight = o.Highlight; HighlightColor = o.HighlightColor; HighlightRimColor = o.HighlightRimColor;
        }

        /// <summary>The mod that added it.</summary>
        public PluginBase Mod { get; }

        /// <summary>The name it was added with (used in its log lines).</summary>
        public string Name { get; }

        /// <summary>The object it makes usable.</summary>
        public GameObject Target { get; }

        /// <summary>See <see cref="ModInteractOptions.PriorityRange"/>.</summary>
        public float? PriorityRange { get; }

        /// <summary>Whether it's outlined for the player who would use it. Takes effect from the next frame.</summary>
        public bool Highlight { get; set; }

        /// <summary>The outline's outer band.</summary>
        public Color HighlightColor { get; set; }

        /// <summary>The outline's inner line; alpha 0 for none.</summary>
        public Color HighlightRimColor { get; set; }

        /// <summary>True until disposed or the target is destroyed. False from the start when <see cref="ModInteract.Available"/> is false or it couldn't be added.</summary>
        public bool Active => Added && Target != null && Component != null;

        /// <summary>
        /// Why it doesn't work, or null. Also set (while it stays added) when no collider at or under the target is on a
        /// layer the game's scan sees, since then the game never offers it. A collider that's only switched off (the game
        /// does that far away) is fine.
        /// </summary>
        public string Error { get; internal set; }

        /// <summary>
        /// This local player's interact key would use it now: the game shows its prompt for it. False for a remote player, in
        /// menus, in free cam and while dead.
        /// </summary>
        public bool IsTargetedBy(ModPlayer localPlayer) => InteractFeature.IsTargetedBy(this, localPlayer);

        /// <summary>Removes it from the target. Safe to call more than once.</summary>
        public void Dispose()
        {
            if (!Added) return;
            Added = false;
            InteractFeature.Remove(this);
        }

        /// <inheritdoc/>
        public override string ToString() => $"{Callbacks.Name(Mod)} {Name} ({(Active ? "on" : "off")}{(Error != null ? ": " + Error : "")})";
    }
}
