using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ModdingToolkit
{
    // No game types: tests/NetLayerTests compiles this file.

    /// <summary>What a mod says about the game mode it takes control with (<see cref="ModGameMode.Begin"/>).</summary>
    public sealed class ModGameModeOptions
    {
        /// <summary>The pack the mode is from. At most 64 characters, only A-Z a-z 0-9 _ . : -, anything else makes it empty.</summary>
        public string Pack { get; set; }
        /// <summary>The mode's id, with the same limits as <see cref="Pack"/>.</summary>
        public string Mode { get; set; }
        /// <summary>
        /// The name players see. Text tags are taken out and line breaks become spaces; at most 60 characters and 120 bytes of
        /// UTF-8. Empty: the mod's name.
        /// </summary>
        public string Name { get; set; }
        /// <summary>
        /// Features that stay on during the mode, such as "disasters". At most 16 names of 32 characters (A-Z a-z 0-9 _ . : -).
        /// "cheats" is never left on.
        /// </summary>
        public IReadOnlyList<string> LeaveOn { get; set; }
    }

    /// <summary>The game mode that's in control (<see cref="ModGameMode.Current"/>). It doesn't change: a new one replaces it.</summary>
    public sealed class ModGameModeInfo
    {
        internal ModGameModeInfo(string owner, string ownerName, string pack, string mode, string name, IReadOnlyList<string> leaveOn)
        { Owner = owner; OwnerName = ownerName; Pack = pack; Mode = mode; Name = name; LeaveOn = leaveOn; }

        /// <summary>The GUID of the mod in control.</summary>
        public string Owner { get; }
        /// <summary>That mod's name. On a joined PC without the mod its GUID, or empty.</summary>
        public string OwnerName { get; }
        public string Pack { get; }
        public string Mode { get; }
        /// <summary>The mode's name for players; never empty.</summary>
        public string Name { get; }
        public IReadOnlyList<string> LeaveOn { get; }
    }

    internal static class GameModeRules
    {
        internal const string Cheats = "cheats";
        internal const int MaxLeaveOn = 16, MaxFeature = 32, MaxId = 64, MaxName = 60, MaxNameBytes = 120, MaxGuidBytes = 64;

        // Unity's and TextMeshPro's tags, as in the console's log. Anything else in angle brackets is kept.
        private static readonly Regex Tags = new Regex(
            @"</?(?:b|i|u|s|color|size|material|quad|mark|sup|sub|noparse|font|link|align|alpha|nobr|sprite|style|voffset|indent|cspace|mspace|margin|lowercase|uppercase|smallcaps|width|line-height|pos|space|br)(?:=[^>]*)?\s*/?>|<#[0-9a-fA-F]{3,8}>",
            RegexOptions.IgnoreCase);

        private static bool Plain(char c) =>
            c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == '.' || c == ':' || c == '-';

        private static bool ValidName(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length > max) return false;
            foreach (char c in s) if (!Plain(c)) return false;
            return true;
        }

        internal static bool ValidFeature(string feature) => ValidName(feature, MaxFeature);

        /// <summary>A name for players, within the limits; may be empty.</summary>
        internal static string CleanName(string name)
        {
            var s = name ?? "";
            // Until nothing changes: taking one tag out can close up another.
            for (var before = ""; before != s;) { before = s; s = Tags.Replace(s, ""); }
            s = s.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace('\u2028', ' ').Replace('\u2029', ' ').Trim();
            return Cut(s, MaxName, MaxNameBytes).TrimEnd();
        }

        /// <summary>At most this many characters and bytes of UTF-8, never half a surrogate pair.</summary>
        internal static string Cut(string s, int chars, int bytes)
        {
            s = s ?? "";
            int n = Math.Min(s.Length, chars);
            while (n > 0 && (char.IsHighSurrogate(s[n - 1]) || Encoding.UTF8.GetByteCount(s.Substring(0, n)) > bytes)) n--;
            return s.Substring(0, n);
        }

        /// <summary>The limits on what a mode says about itself. <paramref name="log"/> hears of what was dropped.</summary>
        internal static ModGameModeInfo Make(string ownerGuid, string ownerName, ModGameModeOptions o, Action<string> log)
        {
            ownerName = ownerName ?? "";
            var name = CleanName(o?.Name);
            if (name.Length == 0) name = CleanName(ownerName);
            var leave = new List<string>();
            var dropped = new List<string>();
            if (o?.LeaveOn != null)
                foreach (var f in o.LeaveOn)
                {
                    if (f != Cheats && ValidFeature(f) && leave.Count < MaxLeaveOn) { if (!leave.Contains(f)) leave.Add(f); }
                    else dropped.Add(f ?? "null");
                }
            if (dropped.Count > 0) log?.Invoke("left on: dropped " + Cut(CleanName(string.Join(", ", dropped.ToArray())), 200, 400) + " (cheats can't be left on; at most 16 names of 32 characters, A-Z a-z 0-9 _ . : -)");
            return new ModGameModeInfo(ownerGuid ?? "", CleanName(ownerName), Id(o?.Pack, "pack", log), Id(o?.Mode, "mode", log), name, leave.AsReadOnly());
        }

        private static string Id(string s, string what, Action<string> log)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (ValidName(s, MaxId)) return s;
            log?.Invoke("the " + what + " id was left empty (at most 64 characters, A-Z a-z 0-9 _ . : -)");
            return "";
        }

        /// <summary>True in free roam, and when the mode leaves the feature on. "cheats" is never left on.</summary>
        internal static bool Allows(ModGameModeInfo state, string feature)
        {
            if (state == null) return true;
            if (feature == null || feature == Cheats) return false;
            for (int i = 0; i < state.LeaveOn.Count; i++) if (state.LeaveOn[i] == feature) return true;
            return false;
        }

        /// <summary>
        /// Whether a joined PC takes a state with this counter: a higher one always, an equal one when it differs (a repeat of
        /// what it already has changes nothing), a lower one never, so an old "running" that arrives late can't undo an "over".
        /// </summary>
        internal static bool Applies(uint have, uint counter, bool differs) => counter > have || counter == have && differs;

        /// <summary>Whether a per-world file's ActiveHere is off for the mode: it uses the cheats switch, or its feature isn't left on.</summary>
        internal static bool StepsBack(ModGameModeInfo state, bool cheatsSwitch, string feature) =>
            state != null && (cheatsSwitch || feature != null && !Allows(state, feature));
    }
}
