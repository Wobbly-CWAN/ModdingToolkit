// Resolves every type and member reference a mod DLL makes into game assemblies against another game build's
// Managed folder, and checks named reflection targets given in a list file. Prints what doesn't resolve.
// Usage: RefCheck <mod.dll> <Managed dir> [extra search dir...] [--reflect file]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;

class P
{
    static int Main(string[] a)
    {
        string reflect = null;
        var args = new List<string>();
        for (int i = 0; i < a.Length; i++) { if (a[i] == "--reflect") reflect = a[++i]; else args.Add(a[i]); }
        var managed = args[1];
        var res = new DefaultAssemblyResolver();
        foreach (var d in res.GetSearchDirectories().ToArray()) res.RemoveSearchDirectory(d);
        res.AddSearchDirectory(managed);
        foreach (var d in args.Skip(2)) res.AddSearchDirectory(d);
        var mod = ModuleDefinition.ReadModule(args[0], new ReaderParameters { AssemblyResolver = res });
        var gameAsms = new HashSet<string>(Directory.GetFiles(managed, "*.dll").Select(Path.GetFileNameWithoutExtension));
        var bad = new SortedSet<string>();
        var missingAsm = new SortedSet<string>();
        string Scope(TypeReference t)
        {
            while (t.IsNested) t = t.DeclaringType;
            return t.Scope is AssemblyNameReference an ? an.Name : t.Scope?.Name;
        }
        bool IsGame(TypeReference t)
        {
            var s = Scope(t);
            return s != null && s != "mscorlib" && s != "netstandard" && !s.StartsWith("System") && s != "ModdingToolkit"
                && s != "BepInEx" && s != "0Harmony";
        }
        foreach (var r in mod.AssemblyReferences)
            if (!gameAsms.Contains(r.Name) && r.Name != "mscorlib" && !r.Name.StartsWith("System") && r.Name != "netstandard"
                && r.Name != "ModdingToolkit" && r.Name != "BepInEx" && r.Name != "0Harmony")
                missingAsm.Add("assembly " + r.Name);
        foreach (var t in mod.GetTypeReferences())
        {
            if (!IsGame(t)) continue;
            try { if (t.Resolve() == null) bad.Add("type   " + t.FullName + "  [" + Scope(t) + "]"); }
            catch (Exception e) { bad.Add("type   " + t.FullName + "  [" + Scope(t) + "] " + e.GetType().Name); }
        }
        foreach (var m in mod.GetMemberReferences())
        {
            var dt = m.DeclaringType;
            if (dt is TypeSpecification ts) dt = ts.GetElementType();
            if (dt == null || !IsGame(dt)) continue;
            try
            {
                var ok = m is MethodReference mr ? mr.Resolve() != null : m is FieldReference fr ? fr.Resolve() != null : true;
                if (!ok) bad.Add((m is MethodReference ? "method " : "field  ") + m.FullName);
            }
            catch (Exception e) { bad.Add("member " + m.FullName + " " + e.GetType().Name); }
        }
        if (reflect != null)
        {
            // lines: Assembly|Type.Full.Name|kind(method/field/type)|name|paramtypes comma-separated (or * for any)
            foreach (var line in File.ReadAllLines(reflect))
            {
                if (line.Trim().Length == 0 || line.StartsWith("#")) continue;
                var p = line.Split('|');
                var path = Path.Combine(managed, p[0] + ".dll");
                if (!File.Exists(path)) { bad.Add("reflect " + line + "  (no " + p[0] + ".dll)"); continue; }
                var asm = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { AssemblyResolver = res });
                var type = asm.MainModule.GetType(p[1]);
                if (type == null) { bad.Add("reflect " + line + "  (no type)"); continue; }
                if (p[2] == "type") continue;
                if (p[2] == "field") { if (!type.Fields.Any(f => f.Name == p[3])) bad.Add("reflect " + line + "  (no field)"); continue; }
                var ms = type.Methods.Where(x => x.Name == p[3]).ToList();
                if (Environment.GetEnvironmentVariable("DUMP") == "1")
                    foreach (var x in ms) Console.WriteLine("SIG " + p[1] + "." + x.Name + "(" + string.Join(",", x.Parameters.Select(q => q.ParameterType.FullName)) + ") : " + x.ReturnType.FullName + (x.IsVirtual ? " virtual" : "") + (x.IsStatic ? " static" : "") + (x.IsPublic ? " public" : x.IsFamily ? " protected" : " private"));
                if (p[4] != "*")
                {
                    var want = p[4].Length == 0 ? new string[0] : p[4].Split(',');
                    ms = ms.Where(x => x.Parameters.Select(q => q.ParameterType.FullName).SequenceEqual(want)).ToList();
                }
                if (ms.Count == 0)
                    bad.Add("reflect " + line + "  (have: " + string.Join("; ", type.Methods.Where(x => x.Name == p[3])
                        .Select(x => "(" + string.Join(",", x.Parameters.Select(q => q.ParameterType.FullName)) + ")")) + ")");
            }
        }
        foreach (var s in missingAsm) Console.WriteLine("MISSING " + s);
        foreach (var s in bad) Console.WriteLine("MISSING " + s);
        Console.WriteLine($"-- {missingAsm.Count + bad.Count} unresolved");
        return 0;
    }
}
