using System;
using System.IO;
using BepInEx.Configuration;

namespace ModdingToolkit
{
    /// <summary>
    /// Direct reads and writes of one value in a slot's settings file on disk, for a slot this machine doesn't hold loaded:
    /// an online client's own world (Achievements.SwitchOffInMyWorld). Same format, parser and writer as a loaded world's file,
    /// merged into what's there (every other key is kept), with the temp file beside the save root, never inside it.
    /// </summary>
    internal static partial class WorldFeature
    {
        /// <summary>
        /// Why a slot folder's file can't be written directly, or null if it can. A slot without SlotInfo.sav is refused because
        /// the next load treats its settings file as an abandoned world's and replaces it (see LoadFile), so the value would be lost.
        /// </summary>
        internal static string DirectRefusal(string slotDir, string tmpDir)
        {
            if (string.IsNullOrEmpty(slotDir) || string.IsNullOrEmpty(tmpDir)) return "the save folder is unknown";
            if (loadedDir != null && SameDir(loadedDir, slotDir)) return "it is the world loaded on this machine, whose file the toolkit holds and rewrites";
            if (!File.Exists(Path.Combine(slotDir, "SlotInfo.sav"))) return "it has no SlotInfo.sav, so the toolkit would treat its settings file as an abandoned world's and replace it";
            return null;
        }

        /// <summary>
        /// The string setting section.key in the slot folder's file for this GUID, converted as a bound string setting reads it,
        /// or null if absent. Throws if the file can't be read.
        /// </summary>
        internal static string ReadDirect(string slotDir, string guid, string section, string key)
        {
            var st = DirectState(slotDir, null, 0, guid);
            if (File.Exists(st.Path)) Parse(st);
            return st.Raw.TryGetValue(Id(section, key), out var raw) ? (string)TomlTypeConverter.ConvertToValue(raw, typeof(string)) : null;
        }

        /// <summary>
        /// Sets the string setting section.key in the slot folder's file to update(old value or null), keeping every other key, and
        /// stores it as a bound string setting would. update returning null or the old value writes nothing. Returns false (logged)
        /// when refused or when the file can't be read or written.
        /// </summary>
        internal static bool WriteDirect(string slotDir, string tmpDir, int slot, string guid, string section, string key, Func<string, string> update)
        {
            var refusal = DirectRefusal(slotDir, tmpDir);
            if (refusal != null) { Warn($"{guid}: not writing {section}.{key} into {slotDir}: {refusal}"); return false; }
            var st = DirectState(slotDir, tmpDir, slot, guid);
            try { if (File.Exists(st.Path)) Parse(st); }
            catch (Exception e) { Warn($"{guid}: cannot read {st.Path}: {e.Message}; not writing {section}.{key}"); return false; }
            var id = Id(section, key);
            string old = null;
            try { if (st.Raw.TryGetValue(id, out var raw)) old = (string)TomlTypeConverter.ConvertToValue(raw, typeof(string)); }
            catch (Exception e) { Warn($"{guid}: cannot read {section}.{key} in {st.Path}: {e.Message}; not writing it"); return false; }
            var value = update(old);
            if (value == null || value == old) return true;
            st.Raw[id] = TomlTypeConverter.ConvertToString(value, typeof(string));
            Write(st);
            if (st.Dirty) Write(st);   // one immediate retry; the writer logs the first failure
            if (st.Dirty) { ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"[world] {guid}: could not write {section}.{key} into {st.Path}; gave up")); return false; }
            return true;
        }

        private static FileState DirectState(string slotDir, string tmpDir, int slot, string guid)
        {
            var dir = slotDir.TrimEnd('/', '\\') + "/";
            var st = new FileState
            {
                Guid = guid, Active = true, Slot = slot, Path = dir + "Mods/" + Sanitize(guid) + ".cfg",
                TmpPath = tmpDir == null ? null : Path.Combine(tmpDir, ".cwan-toolkit-" + TempName(guid) + "-slot" + slot + "-direct.tmp"),
            };
            // The bound settings only give the written file its description comments.
            if (ByGuid.TryGetValue(guid, out var live)) st.Bound.AddRange(live.Bound);
            return st;
        }

        private static bool SameDir(string a, string b)
        {
            try { return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        }

        private static string Norm(string p)
        {
            var s = Path.GetFullPath(p).Replace('\\', '/');
            while (s.Contains("//")) s = s.Replace("//", "/");
            return s.TrimEnd('/');
        }
    }
}
