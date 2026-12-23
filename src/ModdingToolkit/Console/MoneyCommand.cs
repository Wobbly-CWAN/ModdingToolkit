using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ModdingToolkit
{
    /// <summary>The money command: money [name] [N | +N | -N] [p1-p4] [confirm].</summary>
    internal static class MoneyCommand
    {
        private const string Help = "money shows your money. money N sets it, money +N adds, money -N takes away (cheats must be on). A name before the amount picks another player (another PC's player needs HostTools on the host); p2..p4 at the end acts as that local player.";
        private const string Examples = "money N sets your money, money +N adds, money -N takes away; for example money 500, money +500, money -500.";
        private const string NoWorld = "Not in a free-roam world.";
        private const string OwnPc = "Run money for your own players on your own PC.";

        private static readonly Regex Amount = new Regex("^([+-]?)([0-9][0-9,_]*)$", RegexOptions.Compiled);
        private static ModdingToolkitPlugin toolkit;

        internal static void Register(ModdingToolkitPlugin p)
        {
            toolkit = p;
            ConsoleFeature.AddWords(p, "money", Help, Run, forwardable: true);
        }

        private static bool InWorld => Net.InSession && ModWorld.IsFreeRoam;
        private static string N(long v) => v.ToString("N0", CultureInfo.InvariantCulture);
        private static bool InSpace => ModWorld.Kind == WorldKind.Space;

        private static void Run(ConsoleCall c)
        {
            var words = c.Words;
            if (c.From != null && words.Count == 0) { c.Refuse(OwnPc); return; }
            if (words.Count == 0) { List(c); return; }

            var last = words[words.Count - 1];
            var match = Amount.Match(last);
            if (!match.Success)
            {
                c.Error(words.Count == 1 ? Examples : "'" + last + "' isn't an amount: use a number, +number or -number.");
                return;
            }
            var sign = match.Groups[1].Value;
            var digits = match.Groups[2].Value.Replace(",", "").Replace("_", "");
            if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var size) || size > int.MaxValue) { c.Error("At most " + N(int.MaxValue) + "."); return; }
            if (size == 0 && sign.Length > 0) { c.Error("Nothing to change."); return; }
            bool set = sign.Length == 0;
            int amount = sign == "-" ? -(int)size : (int)size;

            var target = c.Player;
            if (words.Count > 1)
            {
                var name = new List<string>(words);
                name.RemoveAt(name.Count - 1);
                target = Find(c, string.Join(" ", name.ToArray()));
                if (target == null) return;
            }
            // A forwarded line never aims at its sender's own PC (their PC runs that itself); a player on another PC takes the
            // others-form, which its own capability gates.
            if (c.From != null && (target == null || target.ConnectionId == c.Player.ConnectionId)) { c.Refuse(OwnPc); return; }
            if (target != null && (c.From != null || !target.IsLocal)) { ConsoleFeature.RunOthers(c, "money", new[] { target }); return; }

            if (!PlayerMoney.Available) { c.Error("Money can't be changed on this game version (see the log)."); return; }
            if (!InWorld || target == null) { c.Error(NoWorld); return; }
            var before = target.Money;
            if (before == null) { c.Error(target.Name + "'s save hasn't loaded yet."); return; }
            if (!target.Equals(c.Player)) c.Targets = new[] { target };
            if (!c.Require("moddingtoolkit.money")) return;

            int delta = PlayerMoney.Delta(set, amount, before.Value);
            if (delta < 0 && !c.Require("moddingtoolkit.money.take")) return;
            if (delta == 0)
            {
                if (set) c.Reply(target.Name + " already has " + N(before.Value) + ".");
                else if (amount > 0) c.Reply(target.Name + "'s money is already at the most the game can hold.");
                else c.Reply(target.Name + " has no money to take.");
                return;
            }

            if (delta > 0 && Net.IsOnlineClient && Achievements.Available && AchievementsFeature.MineMarked() != true && !c.Confirmed)
            {
                c.AskConfirm("Adding money also switches achievements off in your own world (slot " + ModWorld.SaveSlot + ") for good; it's backed up first.");
                return;
            }

            var result = PlayerMoney.ApplyHere(target, toolkit, set, amount, out var markFailed);
            var text = Describe(target, set, amount, result, markFailed, out bool error);
            if (error) c.Error(text);
            else c.Reply(text);
            if (Net.IsOnlineClient) GrantsNet.SendDid(c.Player, c.LineWith(c.Confirmed), text);
        }

        private static string Describe(ModPlayer target, bool set, int amount, ModMoneyResult r, bool markFailed, out bool error)
        {
            error = false;
            switch (r.Status)
            {
                case ModMoneyStatus.Done:
                    long before = r.Before ?? 0, after = r.After ?? 0;
                    string what;
                    if (set) what = "set";
                    else if (amount < 0) what = after == 0 && -(long)amount > before ? "took all " + N(before) + "; asked for " + N(-(long)amount) : "took " + N(before - after);
                    else what = after == int.MaxValue && before + amount > int.MaxValue ? "added " + N(after - before) + ", the most the game can hold" : "added " + N(after - before);
                    var line = target.Name + (InSpace ? " (Space money)" : "") + ": " + N(before) + " \u2192 " + N(after) + " (" + what + ").";
                    if (!set && amount > 0 && !Achievements.Available) line += " Achievements can't be blocked on this game version.";
                    return line;
                case ModMoneyStatus.Unchanged:
                    return target.Name + "'s money didn't change; another mod is holding it (Cheats Menu's Infinite money?).";
                case ModMoneyStatus.NoSave:
                    error = true;
                    return target.Name + "'s save hasn't loaded yet.";
                default:
                    error = true;
                    return markFailed ? "Your own world couldn't be marked (see the log), so no money was added." : "That didn't work (see the log).";
            }
        }

        // money alone: works with cheats off.
        private static void List(ConsoleCall c)
        {
            if (!PlayerMoney.Available) { c.Error("Money can't be changed on this game version (see the log)."); return; }
            if (!InWorld) { c.Error(NoWorld); return; }
            var players = c.ExplicitPlayer >= 0 ? new[] { c.Player } : Net.LocalPlayers;
            foreach (var p in players)
            {
                var money = p.Money;
                c.Reply(p.Name + " (p" + (p.LocalIndex + 1) + "): " + (money.HasValue ? N(money.Value) + (InSpace ? " (Space money)" : "") : "? (the save hasn't loaded yet)"));
            }
        }

        // An exact name, else a unique start of one, among every player. Prints why not and returns null.
        private static ModPlayer Find(ConsoleCall c, string name)
        {
            var found = new List<ModPlayer>();
            foreach (var p in Net.Players)
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) found.Add(p);
            if (found.Count == 0)
                foreach (var p in Net.Players)
                    if (p.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)) found.Add(p);
            if (found.Count == 0) { c.Error("No player '" + name + "'."); return null; }
            if (found.Count > 1)
            {
                c.Error("'" + name + "' matches " + found.Count + " players: " + string.Join(", ", found.ConvertAll(p => p.Name).ToArray()) + ". Use more of the name.");
                return null;
            }
            return found[0];
        }
    }
}
