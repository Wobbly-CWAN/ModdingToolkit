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
        private static Dictionary<string, string> SaveContents090()
        {
            var into = new Dictionary<string, string>();
            string dir = SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\') + "/GameSaves/SaveSlot_" + ModWorld.SaveSlot;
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
                foreach (var file in Directory.GetFiles(mods)) into["Mods/" + Path.GetFileName(file)] = File.ReadAllText(file);
            return into;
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
