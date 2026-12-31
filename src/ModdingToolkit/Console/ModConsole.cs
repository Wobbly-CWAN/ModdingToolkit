using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Console commands, typed in the toolkit's console window (F6 by default; run by the game's bundled command parser,
    /// yasirkula's In-game Debug Console). Arguments are split on spaces and parsed with the invariant culture ("12.5" is
    /// always twelve and a half). Commands that change the game should go through the same host-checked path as the mod's
    /// menu items. A name can belong to one mod only. Settings need no command: the built-in config command reads and
    /// changes every mod's config entries and per-world settings.
    /// </summary>
    public static class ModConsole
    {
        /// <summary>Adds a console command with a plain handler. It runs on the PC where the line is typed, with no host or cheats checks.</summary>
        /// <remarks>
        /// <para>
        /// Call it in <c>Awake</c>. The handler runs on the main thread, and also on the main menu, where <see cref="ConsoleCall.Player"/> is null.
        /// An exception from it is logged, and the console shows that the command failed.
        /// </para>
        /// <para>
        /// The other overload, <see cref="ModConsole.Add(PluginBase, ModCommand)"/>, can check cheats and permissions, run on the host and limit how often a command is used.
        /// Commands added here also differ from those in these ways:
        /// </para>
        /// <list type="bullet">
        /// <item><description>The line can have at most four words after the command name. A quoted group counts as one, and so does <c>p1</c> to <c>p4</c>.</description></item>
        /// <item><description><see cref="ConsoleCall.Player"/> can be null, and <see cref="ModConsole.Execute"/> can't choose the player.</description></item>
        /// <item><description>A final <c>confirm</c> is an ordinary word, and <see cref="ConsoleCall.Confirmed"/> is always false.</description></item>
        /// <item><description><see cref="ConsoleCall.Refuse"/> shows its text, but <see cref="ModConsole.Ran"/> reports the line as run.</description></item>
        /// </list>
        /// </remarks>
        /// <param name="mod">Your plugin.</param>
        /// <param name="name">What the player types. No spaces; upper and lower case are the same.</param>
        /// <param name="help">One line shown by the <c>help</c> command. Null shows no text.</param>
        /// <param name="run">The code to run. Null makes the call return false.</param>
        /// <returns>
        /// False when the command wasn't added: the name is empty, contains a space, belongs to the console (<c>help</c>, <c>sysinfo</c>, <c>logs.save</c>)
        /// or is already taken, or this game version has no console. The log says why for a taken or refused name.
        /// </returns>
        /// <example><code>
        /// ModConsole.Add(this, "hello", "Says hello to you", call =&gt;
        /// {
        ///     if (call.Player == null) { call.Error("Load a world first."); return; }
        ///     call.Reply("Hello, " + call.Player.Name);
        /// });
        /// </code></example>
        public static bool Add(PluginBase mod, string name, string help, Action<ConsoleCall> run) => ConsoleFeature.Add(mod, name, help, run);

        /// <summary>Adds a command that the toolkit reads and checks itself: quotes, any number of words, cheats, permissions, a cooldown and running on the host.</summary>
        /// <remarks>
        /// <para>
        /// Call it in <c>Awake</c>. Set up <paramref name="command"/> first: its values are copied here, and later changes are ignored.
        /// For a short command that needs no checks, or one for the main menu, use the overload that takes a name, a help text and a handler.
        /// </para>
        /// <list type="bullet">
        /// <item><description>It needs a player in a world. Elsewhere the line is refused with an error, and your handler isn't called.</description></item>
        /// <item><description><see cref="ModCommand.NeedsCheats"/>, <see cref="ModCommand.Audience"/> and permission policies are checked before your handler. <see cref="ModCommand.Cooldown"/> applies on the host and offline.</description></item>
        /// <item><description>With <see cref="ModCommandRuns.Here"/> the handler runs on the PC where the line is typed. On a client, the host answers the permission, so the host needs your mod too.</description></item>
        /// <item><description>With <see cref="ModCommandRuns.OnHost"/> a client's line is sent to the host. The handler runs there, <see cref="ConsoleCall.Player"/> is the client's player, and replies go back to the client. The host needs your mod, and a sent line has at most 300 characters.</description></item>
        /// </list>
        /// </remarks>
        /// <param name="mod">Your plugin.</param>
        /// <param name="command">The name, help text, handler and rules. When <see cref="ModCommand.Capability"/> is empty, the default is written into it.</param>
        /// <returns>
        /// False when the command wasn't added: an argument is null, the name is empty, contains a space or is taken, the capability isn't 1 to 64 characters without spaces, or this game version has no console.
        /// </returns>
        /// <example><code>
        /// ModConsole.Add(this, new ModCommand("announce", "announce &lt;text&gt;: logs a line on the host", call =&gt;
        /// {
        ///     if (call.Words.Count == 0) { call.Error("Type the text after the command."); return; }
        ///     Logger.LogInfo(call.Player.Name + " says: " + string.Join(" ", call.Words));
        ///     call.Reply("Sent");
        /// })
        /// {
        ///     Runs = ModCommandRuns.OnHost,
        ///     Cooldown = 5f,
        /// });
        /// </code></example>
        public static bool Add(PluginBase mod, ModCommand command) => ConsoleFeature.Add(mod, command);

        /// <summary>
        /// Host side: the form of a toolkit command aimed at players on other PCs ("money Anna 500"). One mod per name; only the
        /// names the toolkit offers it for (0.4.10: money). False otherwise. The engine resolves the names, checks the command's
        /// gate with the targets and its Cooldown, and calls run with ConsoleCall.Targets set. Runs is ignored.
        /// </summary>
        public static bool AddOthers(PluginBase mod, ModCommand command) => ConsoleFeature.AddOthers(mod, command);

        /// <summary>
        /// Runs a line as that local player would type it: the same parser, gates and forwarding. Output goes to output(text,
        /// isError), or to the console when null; output may come later for a line that waits (a gift). Main thread. Never throws.
        /// A trailing "confirm" in the line counts as the player's confirmation, as when typed.
        /// </summary>
        public static void Execute(PluginBase mod, ModPlayer player, string line, Action<string, bool> output = null) => ConsoleFeature.Execute(mod, player, line, output);

        /// <summary>
        /// On the host (and offline), once per finished line of a toolkit-run command: typed there, forwarded, or reported by a
        /// client. A line that waits for a player's answer raises it when the answer comes or the wait ends.
        /// Raised synchronously on the main thread when the line finishes: right after the handler returns or, for a line that
        /// waits (ExchangeMoney), right after the wait's done callback has run, in the same frame. So a done callback runs before
        /// its line's Ran. The one exception: a line whose answer never came is ended by the toolkit 5 s after its wait, with
        /// Result Failed, and a later done still runs.
        /// </summary>
        public static event Action<ModCommandRan> Ran;
        internal static void RaiseRan(ModCommandRan e) => Callbacks.Guard(null, "ModConsole.Ran", () => Ran?.Invoke(e));

        /// <summary>Writes a line to the console's log (and Unity's). Rich-text tags are stripped in the window.</summary>
        public static void Print(string text) => ConsoleFeature.Print(text);
    }

    /// <summary>One run of a command.</summary>
    public sealed class ConsoleCall
    {
        internal ConsoleCall(string name, IReadOnlyList<string> args, ModPlayer player) { Name = name; Args = args; Player = player; }
        /// <summary>The command's name as it was added, whatever letter case the player typed.</summary>
        public string Name { get; }
        /// <summary>The words after the command name, split on spaces and commas. Empty when there are none, never null.</summary>
        /// <remarks>
        /// Parentheses are dropped. Quotes don't keep words together here: <c>"a b"</c> is two entries. Use <see cref="Words"/> to keep quoted text whole.
        /// A final <c>p1</c> to <c>p4</c> is removed, and so is <c>confirm</c> for a command added as a <see cref="ModCommand"/>.
        /// <see cref="TryInt"/>, <see cref="TryFloat"/> and <see cref="TryVector3"/> read numbers from it.
        /// </remarks>
        public IReadOnlyList<string> Args { get; }
        /// <summary>The player the command acts for: player 1 on this PC, unless the line ends with <c>p1</c> to <c>p4</c>.</summary>
        /// <remarks>
        /// <para>
        /// For a command added as a <see cref="ModCommand"/> it is never null in the handler. A line that <see cref="ModConsole.Execute"/> runs acts for the player given there, unless it ends with <c>p1</c> to <c>p4</c>.
        /// On the host, for a line sent by a client, it is the client's player.
        /// </para>
        /// <para>
        /// For a command added with <c>Add(mod, name, help, run)</c> it is null outside a world, for example on the main menu: check it before use.
        /// Such a command ignores the player given to <see cref="ModConsole.Execute"/>.
        /// </para>
        /// <para>When the line names a split-screen player who isn't there, the handler isn't called.</para>
        /// </remarks>
        public ModPlayer Player { get; }

        // Output, waiting and the result that Ran reports.
        internal Action<string, bool> Sink;
        internal Word[] Typed;   // Words with their quoting
        internal string RefusedReason, Failure, FirstError, FirstReply, HeldReason, FinalReason;
        internal ModCommandResult? Result, HeldResult;
        internal ModCommandResult FinalResult;
        internal int Holds;
        internal float HoldSeconds, HoldDeadline;
        internal bool HandlerReturned, RanFired, Finished, Forwarded, ReportDid;
        internal Action<ConsoleCall> AfterFinish, SendWait;

        /// <summary>
        /// Refuses this run: prints the reason as an error, and <see cref="ModConsole.Ran"/> reports Refused with it (an
        /// <see cref="Error"/> alone reports Ran). For a rule the handler checks itself; <see cref="Require(string)"/> refuses the
        /// same way. Return from the handler after it. A blank reason prints "Refused.".
        /// </summary>
        public void Refuse(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) reason = "Refused.";
            if (RefusedReason == null) RefusedReason = reason;
            Error(reason);
        }

        public bool TryFloat(int index, out float value) => ConsoleFeature.TryFloat(Args, index, out value);
        public bool TryInt(int index, out int value) => ConsoleFeature.TryInt(Args, index, out value);
        /// <summary>Three numbers from <paramref name="start"/> on.</summary>
        public bool TryVector3(int start, out Vector3 value) => ConsoleFeature.TryVector3(Args, start, out value);

        /// <summary>The line as typed, trimmed (on the host, the forwarded line). For a command added with Add(mod, name, help, run), rebuilt from the console library's arguments.</summary>
        public string Line { get; internal set; }
        /// <summary>The words after the name, with quoted groups whole, without the trailing p1-p4 and "confirm".</summary>
        public IReadOnlyList<string> Words { get; internal set; } = new string[0];
        /// <summary>The players this run is aimed at; empty when it is aimed at the runner's own things.</summary>
        public IReadOnlyList<ModPlayer> Targets { get; internal set; } = new ModPlayer[0];
        /// <summary>The connection the line came from; null when typed on this machine.</summary>
        public ModPeer From { get; internal set; }
        /// <summary>True when the line ended with "confirm".</summary>
        public bool Confirmed { get; internal set; }
        internal int ExplicitPlayer { get; set; } = -1;

        /// <summary>
        /// On a client: sends the line to the host to run (or prints why it can't) and returns true, so the handler returns. False
        /// on the host and offline, where the handler carries on.
        /// </summary>
        public bool ForwardToHost() => ConsoleFeature.ForwardToHost(this);

        /// <summary>True when <see cref="Player"/> may use the capability now, aimed at <see cref="Targets"/>; otherwise prints why not.</summary>
        public bool Require(string capability)
        {
            var can = Targets.Count == 0 ? ModPermissions.Can(Player, capability) : PermissionsFeature.CanAimed(Player, capability, Targets);
            if (can.State == ModPermissionState.Yes) return true;
            if (can.State != ModPermissionState.Unknown) Refuse(can.Reason);
            else if (can.Reason == PermissionsFeature.WaitingForHost) Refuse("Waiting for the host; try again in a moment.");
            else Refuse("Waiting for the host (try again in a moment): " + can.Reason);
            return false;
        }

        /// <summary>
        /// Asks for the capability aimed at these players (on the host: every policy, live, with the targets in the ask) and
        /// records them as this call's <see cref="Targets"/>, which <see cref="ModConsole.Ran"/> reports. False prints the refusal,
        /// and Ran reports Refused with it.
        /// </summary>
        public bool Require(string capability, IReadOnlyList<ModPlayer> targets)
        {
            Targets = targets ?? new ModPlayer[0];
            return Require(capability);
        }

        /// <summary>Says <paramref name="text"/>, then the line to type to go ahead.</summary>
        public void AskConfirm(string text)
        {
            Reply(text);
            Reply("To go ahead: " + LineWith(withConfirm: true));
        }

        /// <summary>The command as it would be typed: name, words, the player option and, when asked for, confirm.</summary>
        internal string LineWith(bool withConfirm)
        {
            var words = new List<Word> { new Word(Name) };
            if (Typed != null) words.AddRange(Typed);
            else foreach (var w in Words) words.Add(new Word(w));
            var line = CommandLine.Join(words);
            if (ExplicitPlayer >= 0) line += " p" + (ExplicitPlayer + 1);
            if (withConfirm) line += " confirm";
            return line;
        }

        /// <summary>Writes an answer to whoever ran the command.</summary>
        /// <remarks>
        /// <para>Call it from your handler, on the main thread. It can be called several times. A line written after the handler has returned may not reach the player.</para>
        /// <list type="bullet">
        /// <item><description>Typed in the console: the line appears there and in the log.</description></item>
        /// <item><description>Run by <see cref="ModConsole.Execute"/> with an output callback: the callback gets it.</description></item>
        /// <item><description>Sent by a client and run on the host: it appears on the client's PC. Each line is cut to 900 bytes.</description></item>
        /// <item><description>Run by a bound key: it appears in the console.</description></item>
        /// </list>
        /// </remarks>
        /// <param name="text">The answer. It may have several lines.</param>
        /// <example><code>
        /// ModConsole.Add(this, "where", "Shows where you are", call =&gt;
        /// {
        ///     var position = call.Player?.Position;
        ///     if (position == null) { call.Error("You're not in a world yet."); return; }
        ///     call.Reply("You are at " + position.Value);
        /// });
        /// </code></example>
        public void Reply(string text)
        {
            if (FirstReply == null) FirstReply = text;
            ConsoleFeature.Say(Sink, text, false);
        }

        /// <summary>Answers the command with an error line. It doesn't stop your code, so return afterwards.</summary>
        /// <remarks>
        /// <para>
        /// The line goes to the same place as a <see cref="Reply"/>, marked as an error. For a command run by a bound key, the player sees it as a message on screen.
        /// </para>
        /// <para>
        /// <see cref="ModConsole.Ran"/> still reports the line as run. To have a <see cref="ModCommand"/> reported as refused, use <see cref="Refuse"/>.
        /// </para>
        /// </remarks>
        /// <param name="text">What went wrong and what to type instead.</param>
        /// <example><code>
        /// ModConsole.Add(this, "wait", "wait &lt;seconds&gt;", call =&gt;
        /// {
        ///     if (!call.TryFloat(0, out float seconds)) { call.Error("Type a number, for example: wait 2.5"); return; }
        ///     call.Reply("Waiting " + seconds + " s");
        /// });
        /// </code></example>
        public void Error(string text)
        {
            if (FirstError == null) FirstError = text;
            ConsoleFeature.Say(Sink, text, true);
        }
    }
}
