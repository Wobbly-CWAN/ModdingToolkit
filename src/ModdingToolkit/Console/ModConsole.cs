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
        /// <summary>Adds a command. Returns false if the name is taken.</summary>
        public static bool Add(PluginBase mod, string name, string help, Action<ConsoleCall> run) => ConsoleFeature.Add(mod, name, help, run);

        /// <summary>
        /// Adds a command run by the toolkit's own parser (quotes, commas kept, no argument limit) with gates. False if the name is
        /// taken, or a toolkit name. Add copies Name, Help, NeedsCheats, Audience, Runs, Cooldown and the capability; later changes
        /// to the object are ignored. The default capability is written back to command.Capability. The capability is declared.
        /// The host answers every capability, so a command that runs on a client works only when the host runs the mod too.
        /// It runs only with a player in a world: elsewhere the gate refuses it ("No player." or "Not in a world.").
        /// </summary>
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
        public string Name { get; }
        /// <summary>The arguments after the command name, split on spaces and commas; parentheses are dropped. Quotes are not kept: "a b" is two arguments.</summary>
        public IReadOnlyList<string> Args { get; }
        /// <summary>The local player the command acts for: player 1 unless the arguments end with "p1" to "p4" (removed from Args). Null outside a session (for example on the main menu): check it before use.</summary>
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

        public void Reply(string text)
        {
            if (FirstReply == null) FirstReply = text;
            ConsoleFeature.Say(Sink, text, false);
        }

        public void Error(string text)
        {
            if (FirstError == null) FirstError = text;
            ConsoleFeature.Say(Sink, text, true);
        }
    }
}
