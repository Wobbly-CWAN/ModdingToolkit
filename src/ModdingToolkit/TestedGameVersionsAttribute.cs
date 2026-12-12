using System;
using System.Linq;

namespace ModdingToolkit
{
    /// <summary>
    /// Declares the game versions a mod was tested against. Put it on the concrete mod class.
    /// Each entry has one to four numeric parts; "1.2" matches 1.2.0.0, 1.2.0.5 and 1.2.3.0,
    /// while "1.2.0.0" matches only that exact four-part version.
    /// A warning is logged at startup when the running game matches none of the entries.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
    public sealed class TestedGameVersionsAttribute : Attribute
    {
        public string[] Versions { get; }

        public TestedGameVersionsAttribute(params string[] versions)
        {
            Versions = versions ?? new string[0];
        }

        /// <summary>True when <paramref name="running"/> matches the given entry prefix.</summary>
        public static bool Matches(string entry, Version running)
        {
            if (running == null || string.IsNullOrWhiteSpace(entry)) return false;
            var parts = entry.Trim().Split('.');
            if (parts.Length < 1 || parts.Length > 4) return false;
            var actual = new[] { running.Major, running.Minor, Math.Max(running.Build, 0), Math.Max(running.Revision, 0) };
            for (int i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], out int n) || n != actual[i]) return false;
            }
            return true;
        }

        public bool Matches(Version running) => Versions.Any(v => Matches(v, running));
    }
}
