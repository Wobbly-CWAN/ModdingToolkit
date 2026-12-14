using System;
using BepInEx;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>Where <see cref="ModUI.CloneButton"/> puts the copy. This enum may gain values.</summary>
    public enum ModUIPlacement
    {
        /// <summary>
        /// Placed for you, as the Mods button on the main menu and pause menu. In a layout group it comes right after the
        /// source (a row is fitted so the buttons still fit). With no layout group: in a row, right after the source, with
        /// the buttons beside it moved aside; otherwise one step below the lowest button. When the source's arrow-key
        /// navigation is explicit, the copy is linked in right after the source (left/right in a row, up/down in a column).
        /// </summary>
        NextToSource,
        /// <summary>
        /// Where the source is, as its next sibling: you place it and set its navigation (a layout group, if any, still
        /// places it). Dispose doesn't undo arrows you changed on other buttons.
        /// </summary>
        Manual,
    }

    /// <summary>
    /// Game UI helpers that need no game types: copies of the game's own controls, so a mod's button looks, sounds and
    /// navigates like the game's (knowledge/toolkit-0.4.md, "ModUI.CloneButton"). Main thread.
    /// </summary>
    public static class ModUI
    {
        /// <summary>
        /// Copies one of the game's buttons with your label and click: the same look and sounds, a click event of its own
        /// (the game's handlers aren't copied), and the game's translators removed so your label stays. It lives under the
        /// source's parent, so it goes when the game's screen does. A label is in capitals if the source's was. A copy that
        /// couldn't be made is an inactive handle with an <see cref="ModUIButton.Error"/>; nothing throws. An exception from
        /// <paramref name="onClick"/> is logged with your mod's name.
        /// </summary>
        public static ModUIButton CloneButton(BaseUnityPlugin mod, Button source, string label, Action onClick, ModUIPlacement placement = ModUIPlacement.NextToSource)
        {
            if (mod == null) return new ModUIButton(null, "no mod given");
            if (!source) return new ModUIButton(null, "no source button");
            if (onClick == null) return new ModUIButton(null, "no onClick");
            if (!NetFeature.OnMain) return new ModUIButton(null, "called off the main thread");
            try
            {
                ModUIButton handle = null;
                var bc = ButtonCloner.Clone(source, label ?? "", () => Callbacks.Guard(mod, "button '" + (handle?.label ?? label) + "'", onClick), placement == ModUIPlacement.NextToSource);
                handle = new ModUIButton(bc, null) { label = label ?? "" };
                return handle;
            }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(mod)}] CloneButton '{label}' failed: {e.GetType().Name}: {e.Message}");
                return new ModUIButton(null, e.GetType().Name + ": " + e.Message);
            }
        }
    }

    /// <summary>A button made by <see cref="ModUI.CloneButton"/>. Main thread: elsewhere its setters and Dispose do nothing.</summary>
    public sealed class ModUIButton : IDisposable
    {
        private readonly ClonedButton bc;
        internal string label = "";

        internal ModUIButton(ClonedButton bc, string error) { this.bc = bc; Error = error; }

        /// <summary>The copy, for its position, navigation or interactable state; null when it couldn't be made or has gone, and off the main thread.</summary>
        public Button Button => NetFeature.OnMain && bc != null && bc.Clone ? bc.Clone : null;

        /// <summary>True while the copy exists: false when it couldn't be made, after <see cref="Dispose"/>, or once the game's screen is gone.</summary>
        public bool Active => Button != null;

        /// <summary>Why the copy couldn't be made; null otherwise.</summary>
        public string Error { get; }

        /// <summary>The text on the button.</summary>
        public string Label
        {
            get => label;
            set
            {
                if (!NetFeature.OnMain) return;
                label = value ?? "";
                if (bc != null && bc.Unit) ButtonCloner.SetLabel(bc.Unit, label, bc.Upper);
            }
        }

        /// <summary>Shown or hidden. With <see cref="ModUIPlacement.NextToSource"/> hiding also gives the neighbours their room and arrows back.</summary>
        public bool Visible
        {
            get => NetFeature.OnMain && bc != null && bc.Unit && bc.Unit.activeSelf;
            set { if (NetFeature.OnMain && bc != null && bc.Unit) bc.SetVisible(value); }
        }

        /// <summary>Removes the copy and puts back what it changed (neighbours moved aside, their arrows). Safe to call twice.</summary>
        public void Dispose()
        {
            if (!NetFeature.OnMain || bc == null || !bc.Unit) return;
            bc.SetVisible(false);
            UnityEngine.Object.Destroy(bc.Unit);
            bc.Unit = null;
            bc.Clone = null;
        }

        public override string ToString() => $"button '{label}' ({(Active ? "on" : Error ?? "gone")})";
    }
}
