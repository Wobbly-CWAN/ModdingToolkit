// The save slot's contents, as the game stores them (BinaryFormatter, or JSON), flattened to one value per line, so two
// reads can be compared as contents and not as file bytes. The toolkit's per-world files are included as text.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Formatters.Binary;
using ModdingToolkit;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private static string _e9Dir;   // taken on the island, before the first trip
        private static string _e9Picture;

        private static string SlotDir090() => _e9Dir ?? (_e9Dir = SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\') + "/GameSaves/SaveSlot_" + ModWorld.SaveSlot);

        private static DateTime? SlotInfoWritten090()
        {
            var file = SlotDir090() + "/SlotInfo.sav";
            return File.Exists(file) ? File.GetLastWriteTimeUtc(file) : (DateTime?)null;
        }

        /// <summary>A copy of the slot's files beside the screenshots, which the runner keeps with the run.</summary>
        private void KeepSlot090(string name)
        {
            try
            {
                var from = SlotDir090();
                var to = Path.Combine(BepInEx.Paths.GameRootPath, "ToolkitSelfTest-shots", "slot-files-" + name);
                foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                {
                    var target = to + file.Substring(from.Length);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(file, target, true);
                }
            }
            catch (Exception e) { Info($"empty: the slot's files couldn't be copied ({name}): {e.Message}"); }
        }

        /// <summary>Records the slot's picture: says whether it changed since the last call, and keeps a copy beside the screenshots. The
        /// picture's hash, null when there's none to compare.</summary>
        private string SlotPicture090(string when)
        {
            try
            {
                var file = SlotDir090() + "/SlotInfo.sav";
                object info;
                using (var stream = File.OpenRead(file)) info = new BinaryFormatter().Deserialize(stream);
                var bytes = info.GetType().GetField("smallImageData")?.GetValue(info) as byte[];
                if (bytes == null || bytes.Length == 0) { Info($"empty: slot picture {when}: none"); return null; }
                var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(bytes));
                var ext = bytes[0] == 0x89 ? "png" : bytes[0] == 0xFF ? "jpg" : "bin";
                var dir = Path.Combine(BepInEx.Paths.GameRootPath, "ToolkitSelfTest-shots");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, $"slot-{when}.{ext}"), bytes);
                Info($"empty: slot picture {when}: {bytes.Length} bytes {ext}, {(_e9Picture == null ? "first read" : _e9Picture == hash ? "same as the one before" : "changed")}");
                _e9Picture = hash;
                return hash;
            }
            catch (Exception e) { Info($"empty: slot picture {when}: not read ({e.GetType().Name}: {e.Message})"); return null; }
        }

        private static Dictionary<string, string> SaveContents090()
        {
            var into = new Dictionary<string, string>();
            string dir = SlotDir090();
            if (!Directory.Exists(dir)) return into;
            foreach (var file in Directory.GetFiles(dir, "*.sav"))
            {
                var name = Path.GetFileName(file);
                try
                {
                    var bytes = File.ReadAllBytes(file);
                    if (bytes.Length > 0 && (bytes[0] == '{' || bytes[0] == 0xEF)) into[name + "/json"] = File.ReadAllText(file);
                    else using (var stream = new MemoryStream(bytes)) Walk090(new BinaryFormatter().Deserialize(stream), name + "/", into, new HashSet<object>(), 0);
                }
                catch (Exception e) { into[name + "/unread"] = e.GetType().Name + ": " + e.Message; Check("empty: " + name + " can be read", false, e.Message); }
            }
            var mods = dir + "/Mods";
            if (Directory.Exists(mods))
                foreach (var file in Directory.GetFiles(mods)) ReadModFile090(file, into);
            return into;
        }

        // A world settings file goes in value by value, so one value can be told apart; any other file as a whole.
        private static void ReadModFile090(string file, Dictionary<string, string> into)
        {
            var name = "Mods/" + Path.GetFileName(file);
            if (!name.EndsWith(".cfg", StringComparison.Ordinal)) { into[name] = File.ReadAllText(file); return; }
            string section = "";
            foreach (var line in File.ReadAllLines(file))
            {
                var t = line.Trim();
                if (t.Length == 0 || t[0] == '#') continue;
                if (t[0] == '[') { section = t; continue; }
                int eq = t.IndexOf('=');
                if (eq < 0) into[name + ":" + section + t] = "";
                else into[name + ":" + section + t.Substring(0, eq).Trim()] = t.Substring(eq + 1).Trim();
            }
        }

        private static void Walk090(object o, string path, Dictionary<string, string> into, HashSet<object> above, int depth)
        {
            if (o == null) { into[path] = "null"; return; }
            var type = o.GetType();
            if (o is DateTime date) { into[path] = "date:" + date.ToString("o", CultureInfo.InvariantCulture); return; }
            if (type.IsPrimitive || type.IsEnum || o is string || o is decimal || o is Guid) { into[path] = Convert.ToString(o, CultureInfo.InvariantCulture); return; }
            if (o is byte[] raw) { into[path] = raw.Length + " bytes " + Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(raw)); return; }
            if (depth > 24) { into[path] = "(too deep)"; return; }
            if (!type.IsValueType && !above.Add(o)) { into[path] = "(loop)"; return; }
            if (o is IDictionary map)
            {
                into[path + "#"] = map.Count.ToString();
                foreach (DictionaryEntry e in map) Walk090(e.Value, path + "[" + Convert.ToString(e.Key, CultureInfo.InvariantCulture) + "]", into, above, depth + 1);
            }
            else if (o is IEnumerable list)
            {
                var items = list.Cast<object>().ToList();
                into[path + "#"] = items.Count.ToString();
                // A set has no order of its own.
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>)) items = items.OrderBy(x => Convert.ToString(x, CultureInfo.InvariantCulture), StringComparer.Ordinal).ToList();
                for (int i = 0; i < items.Count; i++) Walk090(items[i], path + "[" + i + "]", into, above, depth + 1);
            }
            else
                for (var t = type; t != null && t != typeof(object); t = t.BaseType)
                    foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (!f.IsNotSerialized) Walk090(f.GetValue(o), path + "." + f.Name, into, above, depth + 1);
            above.Remove(o);
        }
    }
}
