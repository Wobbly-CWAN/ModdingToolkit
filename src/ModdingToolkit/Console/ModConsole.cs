using System;
using System.Collections.Generic;
using System.Text;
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

        public bool TryFloat(int index, out float value) => ConsoleFeature.TryFloat(Args, index, out value);
        public bool TryInt(int index, out int value) => ConsoleFeature.TryInt(Args, index, out value);
        /// <summary>Three numbers from <paramref name="start"/> on.</summary>
        public bool TryVector3(int start, out Vector3 value) => ConsoleFeature.TryVector3(Args, start, out value);

        // Internal until the next slice: commands added with ConsoleFeature.AddWords get these.
        internal IReadOnlyList<string> Words { get; set; } = new string[0];
        internal bool Confirmed { get; set; }
        internal int ExplicitPlayer { get; set; } = -1;

        /// <summary>True when <see cref="Player"/> may use the capability now; otherwise prints why not.</summary>
        internal bool Require(string capability)
        {
            var can = ModPermissions.Can(Player, capability);
            if (can.State == ModPermissionState.Yes) return true;
            if (can.State != ModPermissionState.Unknown) Error(can.Reason);
            else if (can.Reason == PermissionsFeature.WaitingForHost) Error("Waiting for the host; try again in a moment.");
            else Error("Waiting for the host (try again in a moment): " + can.Reason);
            return false;
        }

        /// <summary>Says <paramref name="text"/>, then the line to type to go ahead.</summary>
        internal void AskConfirm(string text)
        {
            Reply(text);
            Reply("To go ahead: " + Line(withConfirm: true));
        }

        /// <summary>The command as it would be typed: name, words, the player option and, when asked for, confirm.</summary>
        internal string Line(bool withConfirm)
        {
            var line = new StringBuilder(Name);
            foreach (var w in Words) line.Append(' ').Append(w.IndexOf(' ') >= 0 ? "\"" + w + "\"" : w);
            if (ExplicitPlayer >= 0) line.Append(" p").Append(ExplicitPlayer + 1);
            if (withConfirm) line.Append(" confirm");
            return line.ToString();
        }

        public void Reply(string text) => ConsoleFeature.Print(text);
        public void Error(string text) => ConsoleFeature.PrintError(text);
    }
}
