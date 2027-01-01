using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Text on a player's screen, in that player's split-screen view: a feed of lines at the left (what other games call
    /// toasts or a chat log), a large line in the centre and a headline under the top edge; the game's own prompt with up to 8
    /// choices; and a one-line text input under the feed. Drawn in the game's font and style; text only (panels and layouts
    /// wait for a UI kit).
    /// <para>
    /// Any player: a local player's text shows here at once. Another machine's player only from the host (a server script
    /// is the host), over the toolkit's own channel; that machine needs ModdingToolkit 0.4.5 or later. Every call says what
    /// happened (<see cref="ModSendResult"/>, or the handle's <c>Result</c>), and nothing throws into the mod. Main thread
    /// only: a call from another thread does nothing and returns <see cref="ModSendResult.Failed"/>.
    /// </para>
    /// Text is plain and already in the player's language. The game's font has ASCII and Latin-1 only: other characters
    /// show as '?'.
    /// </summary>
    public static class ModNotify
    {
        /// <summary>False when this game version lacks what the toolkit draws on; then nothing shows and calls return <see cref="ModSendResult.Failed"/>.</summary>
        public static bool Available => NotifyFeature.Ready;

        /// <summary>How many lines the feed shows at most (8).</summary>
        public static int FeedLines => NotifyFeature.FeedLines;

        /// <summary>
        /// How many choices a prompt takes (8). 3 when a game update moved what the toolkit needs to lay out more than the
        /// game's own row holds.
        /// </summary>
        public static int MaxChoices => NotifyPrompts.MaxChoices;

        /// <summary>
        /// True while the toolkit has the keyboard for typing: an input line (<see cref="Input"/>), the console window, or a kit
        /// input row being typed in (0.4.7). A
        /// mod with its own hotkeys should skip them then, so typing "m" in the chat doesn't also run them.
        /// </summary>
        public static bool IsTyping => NotifyInput.IsOpen || ConsoleFeature.InputCaptured || KitField.Typing;

        /// <summary>
        /// Shows <paramref name="text"/> to <paramref name="player"/> at <paramref name="place"/>. In the feed it's a new line
        /// (the same text while it still shows only restarts its time); in the other places it replaces what's there. Echoed
        /// to the console, which also writes it to the log. Returns <see cref="ModSendResult.RanHere"/> for a local player, <see cref="ModSendResult.Queued"/>
        /// when it went to another machine, or why not (<see cref="ModSendResult.NotAuthority"/>: only the host shows text to
        /// another machine's player; <see cref="ModSendResult.PeerTooOld"/>: that machine's toolkit predates 0.4.5).
        /// Text is cut to 200 characters (logged once).
        /// </summary>
        public static ModSendResult Show(PluginBase mod, ModPlayer player, ModNotifyPlace place, string text, ModNotifyOptions options = null) =>
            NotifyFeature.Show(mod, player, place, text, options);

        /// <summary>
        /// Takes this mod's text off <paramref name="player"/>'s <paramref name="place"/>: its message there, or all its feed
        /// lines. Another mod's text stays. The same results as <see cref="Show"/>.
        /// </summary>
        public static ModSendResult Clear(PluginBase mod, ModPlayer player, ModNotifyPlace place) =>
            NotifyFeature.Clear(mod, player, place);

        /// <summary>
        /// Asks <paramref name="player"/> to pick one of <paramref name="choices"/> in the game's own prompt (its frame,
        /// buttons and sounds; the player's game input waits meanwhile). Up to <see cref="MaxChoices"/>; from 4 on they stand
        /// in two columns. No choices (null or empty) shows the game's OK. <paramref name="text"/> fits about 8 lines.
        /// <para>
        /// One prompt at a time per player: this one waits while another (the game's or a mod's) is showing.
        /// <paramref name="done"/> runs exactly once, on the main thread of this machine: with the choice, or with -1 and the
        /// reason it ended (<see cref="ModPromptEnd"/>). For another machine's player (host only) the answer comes back over
        /// the network, and the prompt times out after <see cref="ModPromptOptions.TimeoutSeconds"/> (60 s by default).
        /// </para>
        /// Fields are cut to their limits (title 60 characters, text 400, each choice 32; logged once).
        /// </summary>
        public static ModPrompt Prompt(PluginBase mod, ModPlayer player, string title, string text, IList<string> choices,
                                       Action<ModPromptAnswer> done, ModPromptOptions options = null) =>
            NotifyPrompts.Prompt(mod, player, title, text, choices, done, options);

        /// <summary>
        /// The game's own banner (top left, about 3 s, queued) on that player's machine; machines without the toolkit show it too.
        /// One banner per machine for all its split-screen players. 200 characters, not counting colour and other text tags; with tags at most 1,000 bytes. Longer texts are cut. Host: any player. Client or
        /// offline: this PC's players only.
        /// </summary>
        public static ModSendResult Banner(PluginBase mod, ModPlayer player, string text) => NotifyBanner.Banner(mod, player, text);

        /// <summary>The game's banner on every machine: 200 characters, not counting colour and other text tags; with tags at most 1,000 bytes. Longer texts are cut. Host or offline only.</summary>
        public static ModSendResult BannerToAll(PluginBase mod, string text) => NotifyBanner.BannerToAll(mod, text);

        /// <summary>
        /// Opens a one-line text input under <paramref name="player"/>'s feed: <paramref name="label"/> (for example
        /// "Custom Text> ") and then what they type. Enter sends it, Esc cancels. While it's open the feed shows its last
        /// lines without fading, the player's game input waits, and the keyboard reaches nothing else.
        /// <para>
        /// The keyboard belongs to local player 1 (the game gives it to no one else), so only that player can type; any other
        /// player gets <see cref="ModInputEnd.NotShown"/>, as does a second input while one is open. Local only.
        /// <paramref name="done"/> runs exactly once: with the text, or with null and the reason (<see cref="ModInputEnd"/>).
        /// </para>
        /// </summary>
        public static ModTextInput Input(PluginBase mod, ModPlayer player, string label, Action<ModInputAnswer> done, ModInputOptions options = null) =>
            NotifyInput.Open(mod, player, label, done, options);
    }

    /// <summary>Where <see cref="ModNotify.Show"/> puts text in a player's view. Later toolkits may add places.</summary>
    public enum ModNotifyPlace
    {
        /// <summary>A line in the feed at the left, above the minimap. Newest at the bottom; each fades after its time (5 s by default).</summary>
        Feed = 0,
        /// <summary>Large text in the middle of the view, one at a time (2 s by default). A countdown is a call a second.</summary>
        Center = 1,
        /// <summary>A headline under the top edge, one at a time (4 s by default): "Lap 2/3", "Storm warning".</summary>
        UpperCenter = 2,
    }

    /// <summary>How a message shows. Copied when it's sent.</summary>
    public sealed class ModNotifyOptions
    {
        /// <summary>How long it shows, in seconds. Null: the place's default. 0 or less: until it's replaced or cleared.</summary>
        public float? Seconds { get; set; }

        /// <summary>The text's colour. Null: white.</summary>
        public Color? Color { get; set; }
    }

    /// <summary>How a <see cref="ModNotify.Prompt"/> behaves. Copied when it's shown.</summary>
    public sealed class ModPromptOptions
    {
        /// <summary>
        /// Seconds until it closes by itself and answers <see cref="ModPromptEnd.TimedOut"/>, counted from when it was asked
        /// (also while it waits behind another prompt). Null: none for a local player, 60 for another machine's player.
        /// 0 or less: none.
        /// </summary>
        public float? TimeoutSeconds { get; set; }

        /// <summary>
        /// The choice Back answers with: while the prompt shows, Back from its player (B on their pad, or Esc) closes it and
        /// answers <see cref="ModPromptEnd.Chosen"/> with this index. Null: Back does nothing. An index outside the choices is
        /// ignored. Local players' prompts only.
        /// </summary>
        public int? BackChoice { get; set; }
    }

    /// <summary>Why a prompt ended. Later toolkits may add reasons.</summary>
    public enum ModPromptEnd
    {
        /// <summary>Something in the toolkit failed (it's in the log).</summary>
        Failed = 0,
        /// <summary>The player picked <see cref="ModPromptAnswer.Choice"/>.</summary>
        Chosen,
        /// <summary>The mod closed it (<see cref="ModPrompt.Close"/>).</summary>
        Closed,
        /// <summary>The game replaced or hid it.</summary>
        ClosedByGame,
        /// <summary>The player left the session.</summary>
        PlayerLeft,
        /// <summary>The world unloaded or the session ended.</summary>
        WorldUnloaded,
        /// <summary><see cref="ModPromptOptions.TimeoutSeconds"/> passed.</summary>
        TimedOut,
        /// <summary>It was never shown: see <see cref="ModPrompt.Result"/> and <see cref="ModPrompt.Error"/>.</summary>
        NotShown,
    }

    /// <summary>What a prompt's <c>done</c> gets.</summary>
    public sealed class ModPromptAnswer
    {
        internal ModPromptAnswer(ModPlayer player, int choice, string choiceText, ModPromptEnd how)
        {
            Player = player; Choice = choice; ChoiceText = choiceText; How = how;
        }

        /// <summary>The player who was asked.</summary>
        public ModPlayer Player { get; }

        /// <summary>The index of the choice picked, or -1. With no choices, pressing the game's OK is 0.</summary>
        public int Choice { get; }

        /// <summary>The picked choice's text as shown, or null.</summary>
        public string ChoiceText { get; }

        /// <summary>Why it ended.</summary>
        public ModPromptEnd How { get; }

        /// <inheritdoc/>
        public override string ToString() => How == ModPromptEnd.Chosen ? $"{Player}: {Choice} ({ChoiceText})" : $"{Player}: {How}";
    }

    /// <summary>A prompt that's waiting, showing or done. Close it to take it away.</summary>
    public sealed class ModPrompt : IDisposable
    {
        internal readonly NotifyPrompts.Job Job;

        internal ModPrompt(PluginBase mod, ModPlayer player, NotifyPrompts.Job job) { Mod = mod; Player = player; Job = job; }

        /// <summary>The mod that asked.</summary>
        public PluginBase Mod { get; }

        /// <summary>The player asked.</summary>
        public ModPlayer Player { get; }

        /// <summary>
        /// <see cref="ModSendResult.RanHere"/> for a local player, <see cref="ModSendResult.Queued"/> when it went to another
        /// machine, or why it wasn't shown.
        /// </summary>
        public ModSendResult Result { get; internal set; }

        /// <summary>Why it wasn't shown, or null.</summary>
        public string Error { get; internal set; }

        /// <summary>True until <c>done</c> has run.</summary>
        public bool Active => Job != null && !Job.Ended;

        /// <summary>How it ended, once it has (<see cref="ModPromptEnd.Failed"/> until then).</summary>
        public ModPromptEnd How => Job?.How ?? ModPromptEnd.NotShown;

        /// <summary>Takes it away; <c>done</c> gets <see cref="ModPromptEnd.Closed"/>. Safe to call more than once and after it ended.</summary>
        public void Close() => NotifyPrompts.Close(this);

        /// <summary>The same as <see cref="Close"/>.</summary>
        public void Dispose() => Close();

        /// <inheritdoc/>
        public override string ToString() => $"{Callbacks.Name(Mod)} prompt for {Player} ({(Active ? "active" : How.ToString())}{(Error != null ? ": " + Error : "")})";
    }

    /// <summary>How a <see cref="ModNotify.Input"/> line behaves. Copied when it opens.</summary>
    public sealed class ModInputOptions
    {
        /// <summary>The most characters the player can type (120 by default, 1 to 500).</summary>
        public int MaxLength { get; set; } = 120;

        /// <summary>Text already in the line when it opens. Empty by default.</summary>
        public string Text { get; set; } = "";
    }

    /// <summary>Why an input line ended. Later toolkits may add reasons.</summary>
    public enum ModInputEnd
    {
        /// <summary>Something in the toolkit failed (it's in the log).</summary>
        Failed = 0,
        /// <summary>The player pressed Enter: <see cref="ModInputAnswer.Text"/> is what they typed (possibly empty).</summary>
        Submitted,
        /// <summary>The player pressed Esc.</summary>
        Cancelled,
        /// <summary>The mod closed it (<see cref="ModTextInput.Close"/>).</summary>
        Closed,
        /// <summary>The player left.</summary>
        PlayerLeft,
        /// <summary>The world unloaded.</summary>
        WorldUnloaded,
        /// <summary>It was never shown: see <see cref="ModTextInput.Error"/>.</summary>
        NotShown,
    }

    /// <summary>What an input line's <c>done</c> gets.</summary>
    public sealed class ModInputAnswer
    {
        internal ModInputAnswer(ModPlayer player, string text, ModInputEnd how) { Player = player; Text = text; How = how; }

        /// <summary>The player who typed.</summary>
        public ModPlayer Player { get; }

        /// <summary>What they typed when they pressed Enter; null otherwise.</summary>
        public string Text { get; }

        /// <summary>Why it ended.</summary>
        public ModInputEnd How { get; }

        /// <inheritdoc/>
        public override string ToString() => How == ModInputEnd.Submitted ? $"{Player}: \"{Text}\"" : $"{Player}: {How}";
    }

    /// <summary>An open input line. Close it to take it away.</summary>
    public sealed class ModTextInput : IDisposable
    {
        internal readonly NotifyInput.Line Line;

        internal ModTextInput(PluginBase mod, ModPlayer player, NotifyInput.Line line) { Mod = mod; Player = player; Line = line; }

        /// <summary>The mod that opened it.</summary>
        public PluginBase Mod { get; }

        /// <summary>The player typing.</summary>
        public ModPlayer Player { get; }

        /// <summary>Why it wasn't shown, or null.</summary>
        public string Error { get; internal set; }

        /// <summary>True until <c>done</c> has run.</summary>
        public bool Active => Line != null && !Line.Ended;

        /// <summary>What's typed so far.</summary>
        public string Text => Line?.Text.ToString() ?? "";

        /// <summary>How it ended, once it has (<see cref="ModInputEnd.Failed"/> until then).</summary>
        public ModInputEnd How => Line?.How ?? ModInputEnd.NotShown;

        /// <summary>Takes it away; <c>done</c> gets <see cref="ModInputEnd.Closed"/>. Safe to call more than once and after it ended.</summary>
        public void Close() => NotifyInput.Close(this);

        /// <summary>The same as <see cref="Close"/>.</summary>
        public void Dispose() => Close();

        /// <inheritdoc/>
        public override string ToString() => $"{Callbacks.Name(Mod)} input for {Player} ({(Active ? "open" : How.ToString())}{(Error != null ? ": " + Error : "")})";
    }
}
