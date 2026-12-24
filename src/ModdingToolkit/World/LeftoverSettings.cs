using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ModdingToolkit
{
    /// <summary>
    /// Sets an abandoned world's settings file aside, as ModWorldStore does with its file: renamed to
    /// &lt;name&gt;.old-yyyyMMdd-HHmmss beside it, never deleted or written over. .NET files only, for the offline tests.
    /// </summary>
    internal static class LeftoverSettings
    {
        // Files that couldn't be moved: still another world's, whatever a later load finds.
        private static readonly HashSet<string> Stuck = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Whether the file at this path still waits to be set aside: nothing may be written over it or read from it.</summary>
        internal static bool Waits(string path) => Stuck.Contains(path);

        /// <summary>The file's new path, or null when there's none. A failed rename throws, and <see cref="Waits"/> until one works.</summary>
        internal static string SetAside(string path)
        {
            if (!File.Exists(path)) { Stuck.Remove(path); return null; }
            var name = path + ".old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var free = name;
            for (int i = 2; File.Exists(free) || Directory.Exists(free); i++) free = name + "-" + i;
            try { File.Move(path, free); }
            catch (Exception)
            {
                Stuck.Add(path);
                throw;
            }
            Stuck.Remove(path);
            return free;
        }
    }
}
