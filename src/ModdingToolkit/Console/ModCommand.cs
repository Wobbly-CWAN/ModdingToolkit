using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>
    /// A command run by the toolkit's own parser (quotes, commas kept, no argument limit) with gates. Add it with
    /// <see cref="ModConsole.Add(BepInEx.PluginBase, ModCommand)"/> or <see cref="ModConsole.AddOthers"/>.
    /// </summary>
    public sealed class ModCommand
    {
        private readonly Action<ConsoleCall> run;

        public ModCommand(string name, string help, Action<ConsoleCall> run)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            this.run = run ?? throw new ArgumentNullException(nameof(run));
            Help = help ?? "";
        }

        public string Name { get; }
        public string Help { get; }
        /// <summary>Refused while cheats are off in the world.</summary>
        public bool NeedsCheats { get; set; }
        /// <summary>Who may run it when no policy says otherwise.</summary>
        public ModAudience Audience { get; set; } = ModAudience.Everyone;
        /// <summary>Where it runs: on the PC it's typed on, or on the host.</summary>
        public ModCommandRuns Runs { get; set; } = ModCommandRuns.Here;
        /// <summary>Default "&lt;mod GUID without a leading 'cwan.'&gt;.&lt;name&gt;", lower case: "hosttools.kick". Filled in by Add.</summary>
        public string Capability { get; set; }
        /// <summary>Seconds per player between runs (checked on the host); 0 = only the general rate limit.</summary>
        public float Cooldown { get; set; }

        internal Action<ConsoleCall> RunAction => run;
    }

    /// <summary>May gain values.</summary>
    public enum ModCommandRuns { Here = 0, OnHost }

    /// <summary>May gain values.</summary>
    public enum ModCommandResult { Ran = 0, Refused, Unknown, TooFast, Failed }

    /// <summary>One finished line of a toolkit-run command. Sealed: members may be added.</summary>
    public sealed class ModCommandRan
    {
        internal ModCommandRan(ModPlayer player, ModPeer peer, string command, IReadOnlyList<string> words, IReadOnlyList<ModPlayer> targets,
            ModCommandResult result, string reason, bool forwarded, bool reported)
        {
            Player = player; Peer = peer; Command = command; Words = words ?? new string[0]; Targets = targets ?? new ModPlayer[0];
            Result = result; Reason = reason; Forwarded = forwarded; ReportedByClient = reported;
        }

        /// <summary>Who ran it (a remote player for forwarded and reported lines); never null.</summary>
        public ModPlayer Player { get; }
        /// <summary>The connection it came on; null when typed on the host.</summary>
        public ModPeer Peer { get; }
        public string Command { get; }
        public IReadOnlyList<string> Words { get; }
        /// <summary>The players it was aimed at, as the call had them at the end; empty if none.</summary>
        public IReadOnlyList<ModPlayer> Targets { get; }
        public ModCommandResult Result { get; }
        /// <summary>The refusal or error; for a line that ran, its first error line, or null; for a reported line, the client's result.</summary>
        public string Reason { get; }
        public bool Forwarded { get; }
        /// <summary>A client's word only: not checked by the host.</summary>
        public bool ReportedByClient { get; }
    }
}
