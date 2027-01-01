// A save slot's contents as the game stores them (BinaryFormatter, or JSON), flattened to one value per line, so two reads
// can be compared as contents and not as file bytes. The toolkit's per-world files are included. Linked into
// ToolkitSelfTest, TwoPcTest and NetPartner: nothing from the game or the toolkit here.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Formatters.Binary;

namespace CwanTestShared
{
    internal static class SaveContents
    {
        internal const string DateKey = "SlotInfo.sav/.dateTime", PictureKey = "SlotInfo.sav/.smallImageData";

        internal static DateTime? SlotInfoWritten(string dir)
        {
            var file = dir + "/SlotInfo.sav";
            return File.Exists(file) ? File.GetLastWriteTimeUtc(file) : (DateTime?)null;
        }

        /// <summary>Empty when there's no such folder. <paramref name="unread"/> gets a file that couldn't be read and why.</summary>
        internal static Dictionary<string, string> Read(string dir, Action<string, string> unread)
        {
            var into = new Dictionary<string, string>();
            if (!Directory.Exists(dir)) return into;
            foreach (var file in Directory.GetFiles(dir, "*.sav"))
            {
                var name = Path.GetFileName(file);
                try
                {
                    var bytes = File.ReadAllBytes(file);
                    if (bytes.Length > 0 && (bytes[0] == '{' || bytes[0] == 0xEF)) into[name + "/json"] = File.ReadAllText(file);
                    else using (var stream = new MemoryStream(bytes)) Walk(new BinaryFormatter().Deserialize(stream), name + "/", into, new HashSet<object>(), 0);
                }
                catch (Exception e) { into[name + "/unread"] = e.GetType().Name + ": " + e.Message; unread(name, e.Message); }
            }
            var mods = dir + "/Mods";
            if (Directory.Exists(mods))
                foreach (var file in Directory.GetFiles(mods)) ReadModFile(file, into);
            return into;
        }

        /// <summary>The keys that differ, SlotInfo's date aside (every save renews it).</summary>
        internal static List<string> Changed(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            var diff = new List<string>();
            foreach (var key in a.Keys.Union(b.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                a.TryGetValue(key, out var x);
                b.TryGetValue(key, out var y);
                if (x == y || key == DateKey && x != null && y != null) continue;
                diff.Add(key);
            }
            return diff;
        }

        // A world settings file goes in value by value, so one value can be told apart; any other file as a whole.
        private static void ReadModFile(string file, Dictionary<string, string> into)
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

        private static void Walk(object o, string path, Dictionary<string, string> into, HashSet<object> above, int depth)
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
                foreach (DictionaryEntry e in map) Walk(e.Value, path + "[" + Convert.ToString(e.Key, CultureInfo.InvariantCulture) + "]", into, above, depth + 1);
            }
            else if (o is IEnumerable list)
            {
                var items = list.Cast<object>().ToList();
                into[path + "#"] = items.Count.ToString();
                // A set has no order of its own.
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>)) items = items.OrderBy(x => Convert.ToString(x, CultureInfo.InvariantCulture), StringComparer.Ordinal).ToList();
                for (int i = 0; i < items.Count; i++) Walk(items[i], path + "[" + i + "]", into, above, depth + 1);
            }
            else
                for (var t = type; t != null && t != typeof(object); t = t.BaseType)
                    foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (!f.IsNotSerialized) Walk(f.GetValue(o), path + "." + f.Name, into, above, depth + 1);
            above.Remove(o);
        }
    }
}
