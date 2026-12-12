using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Console commands on F6 (the game's own console, yasirkula's In-game Debug Console). Arguments are split on spaces and
    /// parsed with the invariant culture ("12.5" is always twelve and a half). Commands that change the game should go through
    /// the same host-checked path as the mod's menu items. A name can belong to one mod only.
    /// </summary>
    public static class ModConsole
    {
        /// <summary>Adds a command. Returns false if the name is taken.</summary>
        public static bool Add(BaseUnityPlugin mod, string name, string help, Action<ConsoleCall> run) => ConsoleFeature.Add(mod, name, help, run);

        /// <summary>Writes a line to the console's log.</summary>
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

        public void Reply(string text) => ConsoleFeature.Print(text);
        public void Error(string text) => ConsoleFeature.PrintError(text);
    }
}
