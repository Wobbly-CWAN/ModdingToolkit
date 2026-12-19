using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// The game calls behind <see cref="ModNotify"/>, each in its own method so a game update that moves one fails only that
    /// call. Public game members, the same on 0.9.6.5 to 1.2: GameInstance.GetPlayerControllers, PlayerController.IsLocal /
    /// GetPlayerBasedUI / GetPlayerControllerInputManager / GetLocalPlayerid, PlayerBasedUI.GetUIGameplayCanvas /
    /// GetUIPromptCanvas, UIPlayerBasedGameplayCanvas.GetExternalCanvas, UIPlayerBasedPromptCanvas.ShowPrompt / HidePrompt,
    /// PromptButtonAction, PlayerControllerInputManager.DisableGameplayInput / EnableGameplayInput. Private, through
    /// reflection: UIPlayerBasedPromptCanvas.basicPrompt and UIPlayerBasedPromptBasicPrompt's titleText, descriptionText and
    /// buttonLayout (the prompt's layout, for more than 3 choices).
    /// </summary>
    internal static class NotifyGame
    {
        private static FieldInfo basicPromptField, titleField, descriptionField, layoutField;
        private static TMP_FontAsset font;
        private static bool fontLooked;

        /// <summary>Touches every public member once, so a changed game fails at start and not at a mod's first call.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Probe()
        {
            var t = new[] { typeof(GameInstance), typeof(PlayerBasedUI), typeof(UIPlayerBasedGameplayCanvas), typeof(UIPlayerBasedPromptCanvas) };
            if (AccessTools.Method(typeof(UIPlayerBasedGameplayCanvas), "GetExternalCanvas") == null) throw new MissingMethodException("UIPlayerBasedGameplayCanvas", "GetExternalCanvas");
            if (t[0] == null) throw new InvalidOperationException();
        }

        /// <summary>The prompt's private fields; throws when one is missing (then prompts are off, the rest stays).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void PromptFields()
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
            basicPromptField = GameMembers.Field(typeof(UIPlayerBasedPromptCanvas), "basicPrompt", F) ?? throw new MissingFieldException("UIPlayerBasedPromptCanvas", "basicPrompt");
            var bp = typeof(UIPlayerBasedPromptBasicPrompt);
            titleField = GameMembers.Field(bp, "titleText", F) ?? throw new MissingFieldException(bp.Name, "titleText");
            descriptionField = GameMembers.Field(bp, "descriptionText", F) ?? throw new MissingFieldException(bp.Name, "descriptionText");
            layoutField = GameMembers.Field(bp, "buttonLayout", F) ?? throw new MissingFieldException(bp.Name, "buttonLayout");
            if (AccessTools.Method(bp, "ShowPrompt", new[] { typeof(string), typeof(string), typeof(GamePromptActions) }) == null)
                throw new MissingMethodException(bp.Name, "ShowPrompt");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static MethodInfo BasicShowPrompt() =>
            AccessTools.Method(typeof(UIPlayerBasedPromptBasicPrompt), "ShowPrompt", new[] { typeof(string), typeof(string), typeof(GamePromptActions) });

        // ---- players ----

        /// <summary>This machine's players' controllers (not the mod machine's moddable ones).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void LocalControllers(List<object> into)
        {
            into.Clear();
            if (!UnitySingleton<GameInstance>.InstanceExists) return;
            var list = UnitySingleton<GameInstance>.Instance.GetPlayerControllers();
            if (list == null) return;
            foreach (var pc in list)
                if (pc && pc.IsLocal() && !(pc is ModdablePlayerController)) into.Add(pc);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Alive(object controller) => controller is PlayerController pc && pc;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int LocalId(object controller) => controller is PlayerController pc && pc ? pc.GetLocalPlayerid() : -1;

        /// <summary>Where the overlay goes: the player's external UI canvas (Screen Space - Camera on their UI camera). Null until it exists.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static RectTransform OverlayParent(object controller)
        {
            if (!(controller is PlayerController pc) || !pc) return null;
            var pbui = pc.GetPlayerBasedUI();
            if (!pbui) return null;
            var gameplay = pbui.GetUIGameplayCanvas();
            if (!gameplay) return null;
            var ext = gameplay.GetExternalCanvas();
            return ext ? ext.transform as RectTransform : null;
        }

        /// <summary>The game's UI font (TMP "Lavi SDF"); TMP's default when it isn't loaded.</summary>
        internal static TMP_FontAsset Font()
        {
            if (font) return font;
            if (fontLooked && Time.frameCount % 120 != 0) return TMP_Settings.defaultFontAsset;
            fontLooked = true;
            font = GameAssets.Keep(Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(f => f && f.name == "Lavi SDF"));
            return font ? font : TMP_Settings.defaultFontAsset;
        }

        // ---- input ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void DisableGameplay(object controller, object handle)
        {
            if (controller is PlayerController pc && pc) pc.GetPlayerControllerInputManager()?.DisableGameplayInput(GameTypes.Key(handle));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void EnableGameplay(object controller, object handle)
        {
            if (controller is PlayerController pc && pc) pc.GetPlayerControllerInputManager()?.EnableGameplayInput(GameTypes.Key(handle));
        }

        // ---- the prompt ----

        /// <summary>The player's basic prompt element, or null.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Component BasicPrompt(object controller)
        {
            if (!(controller is PlayerController pc) || !pc || basicPromptField == null) return null;
            var pbui = pc.GetPlayerBasedUI();
            var canvas = pbui ? pbui.GetUIPromptCanvas() : null;
            return canvas ? basicPromptField.GetValue(canvas) as Component : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        // The game's own test (activeSelf): its Show adds the input handle whenever it runs, so "showing" must mean what it means.
        internal static bool PromptShowing(Component basic) => basic is UIPlayerBasedPromptBasicPrompt p && p && p.IsShowing();

        /// <summary>Shows the game's prompt with these buttons; <paramref name="clicked"/> gets the index.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool ShowPrompt(object controller, string title, string text, IList<string> labels, Action<int> clicked)
        {
            if (!(controller is PlayerController pc) || !pc) return false;
            var pbui = pc.GetPlayerBasedUI();
            var canvas = pbui ? pbui.GetUIPromptCanvas() : null;
            if (!canvas) return false;
            var actions = new PromptButtonAction[labels.Count];
            for (int i = 0; i < labels.Count; i++)
            {
                int n = i;
                actions[i] = new PromptButtonAction(labels[i], GameDelegate.Of<GameAction>((Action)(() => clicked(n))));
            }
            canvas.ShowPrompt(title, text, actions);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void HidePrompt(object controller)
        {
            if (!(controller is PlayerController pc) || !pc) return;
            var pbui = pc.GetPlayerBasedUI();
            var canvas = pbui ? pbui.GetUIPromptCanvas() : null;
            if (canvas) canvas.HidePrompt();
        }

        /// <summary>
        /// Takes back one of the prompt's "gameplay input off" handles. The game's ShowPrompt over a prompt that's showing runs
        /// Show again, which adds a second copy of the same handle to the player's list (it's a List, and Hide removes one),
        /// so the player's gameplay input would stay off for good once that prompt closes.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void GiveBackPromptInput(Component basic)
        {
            if (basic is UIPlayerBasedElement el && el) el.SetGameplayInputEnabled(true);
        }

        /// <summary>This player's minimap (bottom left of their view), or null.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static RectTransform MinimapRect(object controller)
        {
            if (!(controller is PlayerController pc) || !pc) return null;
            var ui = pc.GetPlayerBasedUI();
            if (!ui) return null;
            var mm = ui.GetComponentInChildren<UIGameplayMinimap>(true);
            return mm ? mm.transform as RectTransform : null;
        }

        /// <summary>The game's localized "OK", or "OK".</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string OkText()
        {
            try
            {
                var pcm = UnitySingleton<PersistentContentManager>.GetRawInstance();
                var errors = pcm ? pcm.GetErrorData() : null;
                var s = errors?.ui_ok?.GetLocalizedString();
                return string.IsNullOrEmpty(s) ? "OK" : s;
            }
            catch { return "OK"; }
        }

        /// <summary>The prompt's layout parts: the button row, its group, the title and the description.</summary>
        internal static bool PromptParts(Component basic, out HorizontalOrVerticalLayoutGroup row, out TMP_Text title, out TMP_Text description)
        {
            row = null; title = null; description = null;
            if (!basic || layoutField == null) return false;
            row = layoutField.GetValue(basic) as HorizontalOrVerticalLayoutGroup;
            title = titleField.GetValue(basic) as TMP_Text;
            description = descriptionField.GetValue(basic) as TMP_Text;
            return row;
        }
    }
}
