// RefCheck: checks a mod DLL's references to game code against another game build's Managed folder.
//
// It checks three kinds of reference:
//   1. Compiled references: every type, method and field the DLL references in a game assembly must resolve.
//   2. String targets it can read from the DLL: [HarmonyPatch] attributes, and AccessTools / PatchGroup lookups whose
//      type and name are constants in the IL. A name built at runtime is listed under "NOT CHECKED" (information only).
//   3. A hand-written list (--reflect) for reflection the first two can't see (a lookup through a helper, a variable).
//
// Usage: RefCheck <mod.dll> <Managed dir> [extra search dir...] [--reflect file]... [--allow file]... [--list out file]
//   --reflect file   lines: Assembly|Type.Full.Name|kind|name|params|ignored...   kind is method, field, property or type;
//                    params are type full names, comma-separated (empty = none, * = any); # starts a comment.
//   --allow file     references the mod may lack on some builds, because it reaches them behind a version guard (a
//                    fallback for older games, a feature that switches off). One per line, matched as text inside the
//                    MISSING line (for example "SandboxManager::GetCategories()" or "assembly Space"); # starts a comment.
//                    A matching entry prints as ALLOWED and doesn't fail the check.
//   --list out       writes the mod's direct game references, sorted, one per line: Type, Type::Member or
//                    Type::Member(argtypes). Written even when the check fails.
// Exit code: 0 everything resolves, 1 something doesn't, 2 bad usage or unreadable input.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class UsageException : Exception { public UsageException(string m) : base(m) { } }

class Val
{
    public char K;                       // S string, T type, A type array, N null, ? unknown
    public string S;
    public TypeReference T;
    public List<TypeReference> A;
}

class P
{
    static string managed;
    static DefaultAssemblyResolver res;
    static HashSet<string> managedNames;
    static string modAsm;
    static readonly Dictionary<string, AssemblyDefinition> asmCache = new Dictionary<string, AssemblyDefinition>();
    static readonly SortedSet<string> bad = new SortedSet<string>(StringComparer.Ordinal);
    static readonly SortedSet<string> notChecked = new SortedSet<string>(StringComparer.Ordinal);
    static readonly SortedSet<string> list = new SortedSet<string>(StringComparer.Ordinal);
    static readonly HashSet<string> seen = new HashSet<string>();
    static int resolved;

    static int Main(string[] a)
    {
        try { return Run(a); }
        catch (UsageException e) { Console.Error.WriteLine("RefCheck: " + e.Message); return 2; }
        catch (Exception e) { Console.Error.WriteLine("RefCheck failed: " + e); return 2; }
    }

    static int Run(string[] a)
    {
        var reflects = new List<string>();
        var allows = new List<string>();
        string listOut = null;
        var args = new List<string>();
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] == "--reflect" || a[i] == "--list" || a[i] == "--allow")
            {
                if (i + 1 >= a.Length) throw new UsageException(a[i] + " needs a file");
                if (a[i] == "--reflect") reflects.Add(a[++i]); else if (a[i] == "--allow") allows.Add(a[++i]); else listOut = a[++i];
            }
            else if (a[i].StartsWith("--")) throw new UsageException("unknown option " + a[i]);
            else args.Add(a[i]);
        }
        if (args.Count < 2)
            throw new UsageException("usage: RefCheck <mod.dll> <Managed dir> [extra search dir...] [--reflect file] [--allow file] [--list out file]");
        if (!File.Exists(args[0])) throw new UsageException("no such file: " + args[0]);
        managed = args[1];
        if (!Directory.Exists(managed)) throw new UsageException("no such directory: " + managed);
        foreach (var r in reflects.Concat(allows)) if (!File.Exists(r)) throw new UsageException("no such file: " + r);
        var allowed = new List<(string text, string where)>();
        foreach (var f in allows)
        {
            var lines = File.ReadAllLines(f);
            for (int n = 0; n < lines.Length; n++)
            {
                var t = lines[n]; int h = t.IndexOf('#'); if (h >= 0) t = t.Substring(0, h); t = t.Trim();
                if (t.Length > 0) allowed.Add((t, Path.GetFileName(f) + ":" + (n + 1)));
            }
        }

        res = new DefaultAssemblyResolver();
        foreach (var d in res.GetSearchDirectories().ToArray()) res.RemoveSearchDirectory(d);
        res.AddSearchDirectory(managed);
        foreach (var d in args.Skip(2)) res.AddSearchDirectory(d);
        res.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));   // Harmony's enums are needed to read attributes
        ModuleDefinition mod;
        try { mod = ModuleDefinition.ReadModule(args[0], new ReaderParameters { AssemblyResolver = res }); }
        catch (Exception e) { throw new UsageException("cannot read " + args[0] + ": " + e.Message); }
        modAsm = mod.Assembly.Name.Name;
        managedNames = new HashSet<string>(Directory.GetFiles(managed, "*.dll").Select(Path.GetFileNameWithoutExtension));

        var missingAsm = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var r in mod.AssemblyReferences)
            if (!managedNames.Contains(r.Name) && IsGame(r.Name)) missingAsm.Add("assembly " + r.Name);

        CheckCompiled(mod);
        ScanHarmonyAttributes(mod);
        ScanIl(mod);
        foreach (var r in reflects) CheckHandList(r);

        int unresolved = 0, allowedCount = 0;
        foreach (var s in missingAsm.Concat(bad))
        {
            var hit = allowed.FirstOrDefault(x => s.Contains(x.text));
            if (hit.text != null) { allowedCount++; Console.WriteLine("ALLOWED " + s + "  (" + hit.where + ")"); }
            else { unresolved++; Console.WriteLine("MISSING " + s); }
        }
        foreach (var s in notChecked) Console.WriteLine("NOT CHECKED " + s);
        Console.WriteLine($"-- {unresolved} unresolved, {allowedCount} allowed missing, {resolved} resolved, {notChecked.Count} not checked");
        if (listOut != null)
        {
            try { File.WriteAllLines(listOut, list); }
            catch (Exception e) { throw new UsageException("cannot write " + listOut + ": " + e.Message); }
        }
        return unresolved > 0 ? 1 : 0;
    }

    // ---- which references count -------------------------------------------------------------------------------

    // Compiled references: everything but the runtime, BepInEx, Harmony and the toolkit (Unity is checked too).
    static bool IsGame(string s) =>
        s != null && s != modAsm && s != "mscorlib" && s != "netstandard" && !s.StartsWith("System") && s != "ModdingToolkit"
        && !s.StartsWith("BepInEx") && s != "0Harmony";

    // The game's own assemblies, for --list and string targets (the same set make-gamelibs.sh publicizes).
    static bool IsGameOwn(string s) =>
        IsGame(s) && !s.StartsWith("UnityEngine") && !s.StartsWith("Unity.") && !s.StartsWith("Mono.") && !s.StartsWith("MonoMod")
        && s != "Accessibility";

    static TypeReference Elem(TypeReference t)
    {
        while (t is TypeSpecification ts && !(t is GenericParameter)) t = ts.ElementType;
        return t;
    }

    static string Scope(TypeReference t)
    {
        t = Elem(t);
        if (t == null || t is GenericParameter) return null;
        while (t.IsNested) t = t.DeclaringType;
        return t.Scope is AssemblyNameReference an ? an.Name : null;   // null: this module's own type
    }

    static bool GameType(TypeReference t) => IsGameOwn(Scope(t));

    static string Sig(IEnumerable<string> types) => string.Join(",", types);
    static IEnumerable<string> ParamTypes(MethodReference m) => m.Parameters.Select(q => q.ParameterType.FullName);

    static void Ok(string key) { if (seen.Add(key)) resolved++; }
    static void Bad(string key, string msg) { if (seen.Add(key)) bad.Add(msg); }

    // ---- 1. compiled references -------------------------------------------------------------------------------

    static void CheckCompiled(ModuleDefinition mod)
    {
        foreach (var t in mod.GetTypeReferences())
        {
            var s = Scope(t);
            if (!IsGame(s)) continue;
            if (IsGameOwn(s)) list.Add(t.FullName);
            var key = "type " + t.FullName;
            try { if (t.Resolve() == null) Bad(key, "type   " + t.FullName + "  [" + s + "]"); else Ok(key); }
            catch (Exception e) { Bad(key, "type   " + t.FullName + "  [" + s + "] " + e.GetType().Name); }
        }
        foreach (var m in mod.GetMemberReferences())
        {
            var dt = m.DeclaringType;
            if (dt is TypeSpecification ts) dt = ts.GetElementType();
            if (dt == null || !IsGame(Scope(dt))) continue;
            if (IsGameOwn(Scope(dt)))
                list.Add(Elem(dt).FullName + "::" + m.Name + (m is MethodReference lm ? "(" + Sig(ParamTypes(lm)) + ")" : ""));
            var key = "member " + m.FullName;
            try
            {
                var ok = m is MethodReference mr ? mr.Resolve() != null : m is FieldReference fr ? fr.Resolve() != null : true;
                if (ok) Ok(key); else Bad(key, (m is MethodReference ? "method " : "field  ") + m.FullName);
            }
            catch (Exception e) { Bad(key, "member " + m.FullName + " " + e.GetType().Name); }
        }
    }

    // ---- looking things up in the game ------------------------------------------------------------------------

    static AssemblyDefinition Load(string name)
    {
        if (asmCache.TryGetValue(name, out var a)) return a;
        var path = Path.Combine(managed, name + ".dll");
        try { a = File.Exists(path) ? AssemblyDefinition.ReadAssembly(path, new ReaderParameters { AssemblyResolver = res }) : null; }
        catch { a = null; }
        asmCache[name] = a;
        return a;
    }

    // A type by name in the game's assemblies. found: some Managed assembly has it; game: it is in a game-own one (or nowhere).
    static TypeDefinition FindByName(string name, out bool game)
    {
        name = name.Replace('+', '/');
        TypeDefinition hit = null; bool inGame = false;
        foreach (var n in managedNames.OrderBy(x => x, StringComparer.Ordinal))
        {
            var own = IsGameOwn(n);
            if (!own && hit == null && inGame) continue;
            var t = Load(n)?.MainModule.GetType(name);
            if (t != null && (hit == null || own && !inGame)) { hit = t; inGame = own; }
            if (inGame) break;
        }
        if (hit == null)   // TypeByName also accepts the short name
            foreach (var n in managedNames.Where(IsGameOwn).OrderBy(x => x, StringComparer.Ordinal))
            {
                var t = Load(n)?.MainModule.Types.FirstOrDefault(x => x.Name == name);
                if (t != null) { hit = t; inGame = true; break; }
            }
        game = hit == null || inGame;
        return hit;
    }

    static IEnumerable<TypeDefinition> Chain(TypeDefinition t, bool declared)
    {
        for (int i = 0; t != null && i < 32; i++)
        {
            yield return t;
            if (declared || t.BaseType == null) yield break;
            try { t = t.BaseType.Resolve(); } catch { yield break; }
        }
    }

    // kind: method, field, property, getter, setter, ctor. wanted: parameter type full names, or null for any.
    static string Find(TypeDefinition td, string kind, string name, string[] wanted, bool declared)
    {
        switch (kind)
        {
            case "field":
                return Chain(td, declared).Any(t => t.Fields.Any(f => f.Name == name)) ? null : "no field";
            case "property":
                return Chain(td, declared).Any(t => t.Properties.Any(p => p.Name == name)) ? null : "no property";
            case "getter":
                return Chain(td, declared).Any(t => t.Properties.Any(p => p.Name == name && p.GetMethod != null)) ? null : "no property getter";
            case "setter":
                return Chain(td, declared).Any(t => t.Properties.Any(p => p.Name == name && p.SetMethod != null)) ? null : "no property setter";
        }
        var ms = Chain(td, declared).SelectMany(t => t.Methods).Where(m => m.Name == name).ToList();
        var have = "(have: " + string.Join("; ", ms.Select(m => "(" + Sig(ParamTypes(m)) + ")")) + ")";
        if (wanted != null) ms = ms.Where(m => ParamTypes(m).SequenceEqual(wanted)).ToList();
        return ms.Count > 0 ? null : (kind == "ctor" ? "no constructor " : "no method ") + have;
    }

    static string ListKey(string typeName, string kind, string name, string[] args)
    {
        if (kind == "type") return typeName;
        if (kind == "getter") name = "get_" + name;
        if (kind == "setter") name = "set_" + name;
        var k = typeName + "::" + name;
        if (args != null && (kind == "method" || kind == "ctor" || kind == "getter" || kind == "setter")) k += "(" + Sig(args) + ")";
        return k;
    }

    // One string target: look it up, record it for --list, count it resolved or not.
    static void CheckTarget(string origin, TypeReference tr, string typeName, string kind, string name, string[] args, bool declared)
    {
        TypeDefinition td = null;
        string tn = typeName;
        if (tr != null)
        {
            tn = Elem(tr).FullName;
            try { td = tr is TypeDefinition d ? d : Elem(tr).Resolve(); } catch { }
        }
        else td = FindByName(typeName, out _);
        var lk = ListKey(tn, kind, name, args);
        list.Add(lk);
        var key = "target " + lk + "|" + declared;
        if (td == null) { Bad(key, "target " + lk + "  (no type)  <- " + origin); return; }
        if (kind == "type") { Ok(key); return; }
        var err = Find(td, kind, name, args, declared);
        if (err == null) Ok(key); else Bad(key, "target " + lk + "  (" + err + ")  <- " + origin);
    }

    // ---- 2a. [HarmonyPatch] attributes ------------------------------------------------------------------------

    class HP
    {
        public TypeReference Type; public string TypeName, Method; public int? MethodType; public string[] Args; public bool Any, Failed;
        public void Merge(HP o)
        {
            if (o.Type != null || o.TypeName != null) { Type = o.Type; TypeName = o.TypeName; }
            if (o.Method != null) Method = o.Method;
            if (o.MethodType != null) MethodType = o.MethodType;
            if (o.Args != null) Args = o.Args;
            Any |= o.Any; Failed |= o.Failed;
        }
    }

    static HP Read(CustomAttribute ca)
    {
        var h = new HP { Any = true };
        try
        {
            var ps = ca.Constructor.Parameters;
            int strings = 0, nstr = ps.Count(p => p.ParameterType.FullName == "System.String");
            for (int i = 0; i < ca.ConstructorArguments.Count && i < ps.Count; i++)
            {
                var pt = ps[i].ParameterType.FullName; var v = ca.ConstructorArguments[i].Value;
                if (pt == "System.Type") h.Type = v as TypeReference;
                else if (pt == "System.String")
                {
                    if (nstr == 2 && strings++ == 0) h.TypeName = v as string; else h.Method = v as string;
                }
                else if (pt == "HarmonyLib.MethodType") h.MethodType = Convert.ToInt32(v);
                else if (pt == "System.Type[]" && v is CustomAttributeArgument[] arr)
                    h.Args = arr.Select(x => ((TypeReference)x.Value).FullName).ToArray();
            }
        }
        catch { h.Failed = true; }
        return h;
    }

    static List<HP> HarmonyAttrs(ICustomAttributeProvider p) =>
        p.CustomAttributes.Where(c => c.AttributeType.FullName == "HarmonyLib.HarmonyPatch").Select(Read).ToList();

    static void ScanHarmonyAttributes(ModuleDefinition mod)
    {
        foreach (var type in mod.GetTypes())
        {
            var cls = HarmonyAttrs(type);
            var withOwn = type.Methods.Select(m => (m, HarmonyAttrs(m))).Where(x => x.Item2.Count > 0).ToList();
            if (cls.Count == 0 && withOwn.Count == 0) continue;
            var dynamic = type.Methods.Any(m => m.Name == "TargetMethod" || m.Name == "TargetMethods");
            var baseHp = new HP();
            foreach (var h in cls) baseHp.Merge(h);
            if (cls.Count > 0 && (withOwn.Count == 0 || baseHp.Method != null || baseHp.MethodType != null))
                Patch(type.FullName, baseHp, dynamic);
            foreach (var (m, own) in withOwn)
            {
                var h = new HP(); h.Merge(baseHp);
                foreach (var o in own) h.Merge(o);
                Patch(type.FullName + "::" + m.Name, h, dynamic);
            }
        }
    }

    static void Patch(string origin, HP h, bool dynamic)
    {
        if (h.Failed)
        {
            notChecked.Add("[HarmonyPatch] unreadable (is 0Harmony.dll next to the mod or in a search dir?)  in " + origin);
            return;
        }
        if (h.Type == null && h.TypeName == null)
        {
            notChecked.Add("[HarmonyPatch] without a type  in " + origin);
            return;
        }
        if (h.Type != null && !GameType(h.Type)) return;
        if (h.Method == null && h.MethodType == null && dynamic)
        {
            if (h.Type != null) CheckTarget(origin, h.Type, null, "type", null, null, true);
            notChecked.Add("[HarmonyPatch] target chosen by TargetMethod  in " + origin);
            return;
        }
        if (h.TypeName != null && h.Type == null)
        {
            var f = FindByName(h.TypeName, out var g);
            if (!g) return;
            if (f != null) h.Type = f; else { CheckTarget(origin, null, h.TypeName, "type", null, null, true); return; }
        }
        int mt = h.MethodType ?? 0;   // Normal, Getter, Setter, Constructor, StaticConstructor, Enumerator
        if (h.Method == null && mt == 0) { CheckTarget(origin, h.Type, null, "type", null, null, true); return; }
        switch (mt)
        {
            case 0: CheckTarget(origin, h.Type, null, "method", h.Method, h.Args, true); break;
            case 1: CheckTarget(origin, h.Type, null, "getter", h.Method, null, true); break;
            case 2: CheckTarget(origin, h.Type, null, "setter", h.Method, null, true); break;
            case 3: CheckTarget(origin, h.Type, null, "ctor", ".ctor", h.Args, true); break;
            case 4: CheckTarget(origin, h.Type, null, "ctor", ".cctor", null, true); break;
            default:
                CheckTarget(origin, h.Type, null, "type", null, null, true);
                notChecked.Add("[HarmonyPatch] MethodType.Enumerator on " + h.Type.FullName + "  in " + origin);
                break;
        }
    }

    // ---- 2b. IL patterns --------------------------------------------------------------------------------------

    static int Pops(StackBehaviour b)
    {
        switch (b)
        {
            case StackBehaviour.Pop0: return 0;
            case StackBehaviour.Pop1: case StackBehaviour.Popi: case StackBehaviour.Popref: return 1;
            case StackBehaviour.Pop1_pop1: case StackBehaviour.Popi_pop1: case StackBehaviour.Popi_popi: case StackBehaviour.Popi_popi8:
            case StackBehaviour.Popi_popr4: case StackBehaviour.Popi_popr8: case StackBehaviour.Popref_pop1: case StackBehaviour.Popref_popi:
                return 2;
            case StackBehaviour.Popi_popi_popi: case StackBehaviour.Popref_popi_popi: case StackBehaviour.Popref_popi_popi8:
            case StackBehaviour.Popref_popi_popr4: case StackBehaviour.Popref_popi_popr8: case StackBehaviour.Popref_popi_popref:
                return 3;
        }
        return -1;
    }

    static int Pushes(StackBehaviour b)
    {
        switch (b)
        {
            case StackBehaviour.Push0: return 0;
            case StackBehaviour.Push1: case StackBehaviour.Pushi: case StackBehaviour.Pushi8: case StackBehaviour.Pushr4:
            case StackBehaviour.Pushr8: case StackBehaviour.Pushref: return 1;
            case StackBehaviour.Push1_push1: return 2;
        }
        return -1;
    }

    // Stack effect of one instruction, or false if it can't be told (branches are refused by the caller).
    static bool Effect(Instruction i, out int pop, out int push)
    {
        pop = push = 0;
        var c = i.OpCode.Code;
        if (c == Code.Call || c == Code.Callvirt || c == Code.Newobj)
        {
            var m = (MethodReference)i.Operand;
            pop = m.Parameters.Count + (m.HasThis && !m.ExplicitThis && c != Code.Newobj ? 1 : 0);
            push = c == Code.Newobj || m.ReturnType.FullName != "System.Void" ? 1 : 0;
            return true;
        }
        pop = Pops(i.OpCode.StackBehaviourPop); push = Pushes(i.OpCode.StackBehaviourPush);
        return pop >= 0 && push >= 0;
    }

    // The instruction ranges (start, end) that produced the top `n` stack values just before instrs[callIdx], or null.
    static (int s, int e)[] ArgRanges(IList<Instruction> ins, int callIdx, int n)
    {
        var r = new (int s, int e)[n];
        int pos = callIdx;
        for (int k = n - 1; k >= 0; k--)
        {
            int end = pos - 1, need = 1, i = end;
            while (need > 0)
            {
                if (i < 0) return null;
                var x = ins[i];
                var fc = x.OpCode.FlowControl;
                if (fc != FlowControl.Next && fc != FlowControl.Call) return null;
                if (!Effect(x, out var pop, out var push)) return null;
                need = need - push + pop;
                i--;
            }
            if (need < 0) return null;
            r[k] = (i + 1, end);
            pos = i + 1;
        }
        return r;
    }

    static bool IsGetTypeFromHandle(Instruction i) =>
        i.OpCode.Code == Code.Call && i.Operand is MethodReference m && m.Name == "GetTypeFromHandle" && m.DeclaringType.FullName == "System.Type";

    static int? LdcInt(Instruction i)
    {
        switch (i.OpCode.Code)
        {
            case Code.Ldc_I4_0: return 0; case Code.Ldc_I4_1: return 1; case Code.Ldc_I4_2: return 2; case Code.Ldc_I4_3: return 3;
            case Code.Ldc_I4_4: return 4; case Code.Ldc_I4_5: return 5; case Code.Ldc_I4_6: return 6; case Code.Ldc_I4_7: return 7;
            case Code.Ldc_I4_8: return 8;
            case Code.Ldc_I4_S: return (sbyte)i.Operand;
            case Code.Ldc_I4: return (int)i.Operand;
        }
        return null;
    }

    static readonly Val Unknown = new Val { K = '?' };

    static Val Classify(IList<Instruction> ins, int s, int e)
    {
        int len = e - s + 1;
        var f = ins[s];
        if (len == 1)
        {
            if (f.OpCode.Code == Code.Ldstr) return new Val { K = 'S', S = (string)f.Operand };
            if (f.OpCode.Code == Code.Ldnull) return new Val { K = 'N' };
            if (f.OpCode.Code == Code.Ldsfld && f.Operand is FieldReference fr && fr.Name == "EmptyTypes" && fr.DeclaringType.FullName == "System.Type")
                return new Val { K = 'A', A = new List<TypeReference>() };
            if (f.OpCode.Code == Code.Call && f.Operand is GenericInstanceMethod gm && gm.Name == "Empty" && gm.DeclaringType.FullName == "System.Array")
                return new Val { K = 'A', A = new List<TypeReference>() };
        }
        if (len == 2 && f.OpCode.Code == Code.Ldtoken && f.Operand is TypeReference t && !(Elem(t) is GenericParameter) && !(t is GenericParameter)
            && IsGetTypeFromHandle(ins[e]))
            return new Val { K = 'T', T = t };
        if (len >= 2 && LdcInt(f) is int n && ins[s + 1].OpCode.Code == Code.Newarr && ((TypeReference)ins[s + 1].Operand).FullName == "System.Type")
        {
            var a = new List<TypeReference>();
            int pos = s + 2;
            for (int j = 0; j < n; j++)
            {
                if (pos + 4 > e) return Unknown;
                if (ins[pos].OpCode.Code != Code.Dup || LdcInt(ins[pos + 1]) != j || ins[pos + 2].OpCode.Code != Code.Ldtoken
                    || !IsGetTypeFromHandle(ins[pos + 3]) || ins[pos + 4].OpCode.Code != Code.Stelem_Ref) return Unknown;
                if (!(ins[pos + 2].Operand is TypeReference at) || at is GenericParameter || Elem(at) is GenericParameter) return Unknown;
                a.Add(at);
                pos += 5;
            }
            if (pos != e + 1) return Unknown;
            return new Val { K = 'A', A = a };
        }
        return Unknown;
    }

    static void ScanIl(ModuleDefinition mod)
    {
        foreach (var type in mod.GetTypes())
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                var ins = method.Body.Instructions;
                for (int i = 0; i < ins.Count; i++)
                {
                    if ((ins[i].OpCode.Code != Code.Call && ins[i].OpCode.Code != Code.Callvirt) || !(ins[i].Operand is MethodReference callee)) continue;
                    var dt = callee.DeclaringType?.FullName;
                    if (dt == "HarmonyLib.AccessTools" || dt == "ModdingToolkit.PatchGroup" || dt == "ModdingToolkit.GameTypes")
                        try { Call(method, ins, i, callee, dt); }
                        catch (Exception e) { notChecked.Add(callee.Name + " could not be read (" + e.GetType().Name + ")  in " + method.DeclaringType.Name + "::" + method.Name); }
                }
            }
    }

    static void Call(MethodDefinition from, IList<Instruction> ins, int idx, MethodReference callee, string dt)
    {
        var name = callee.Name;
        bool access = dt == "HarmonyLib.AccessTools";
        string kind; bool declared = false, exactNoArgs = false, typeOnly = false, anyWhenEmpty = false;
        switch (name)
        {
            case "Method": kind = "method"; anyWhenEmpty = !access; break;
            case "DeclaredMethod": kind = "method"; declared = true; break;
            case "MethodNoArgs": kind = "method"; exactNoArgs = true; break;
            case "Field": kind = "field"; break;
            case "DeclaredField": kind = "field"; break;
            case "Property": kind = "property"; break;
            case "DeclaredProperty": kind = "property"; declared = true; break;
            case "PropertyGetter": kind = "getter"; break;
            case "DeclaredPropertyGetter": kind = "getter"; declared = true; break;
            case "PropertySetter": kind = "setter"; break;
            case "DeclaredPropertySetter": kind = "setter"; declared = true; break;
            case "TypeByName": kind = "type"; typeOnly = true; break;
            case "ByName": if (dt != "ModdingToolkit.GameTypes") return; kind = "type"; typeOnly = true; break;   // the toolkit's quiet TypeByName
            case "Type": if (access) return; kind = "type"; typeOnly = true; break;
            case "FieldRefAccess": case "StaticFieldRefAccess": if (!access) return; kind = "field"; break;
            default: return;
        }
        int total = callee.Parameters.Count + (callee.HasThis ? 1 : 0);
        var r = ArgRanges(ins, idx, total);
        var where = from.DeclaringType.Name + "::" + from.Name;
        var what = (access ? "AccessTools." : dt == "ModdingToolkit.GameTypes" ? "GameTypes." : "PatchGroup.") + name;
        if (r == null) { notChecked.Add(what + "  (arguments too complex)  in " + where); return; }
        int off = callee.HasThis ? 1 : 0;

        Val typeV = null, nameV = null, argsV = null; int strs = 0; Val first = null, second = null; bool seenArr = false;
        for (int p = 0; p < callee.Parameters.Count; p++)
        {
            var pt = callee.Parameters[p].ParameterType.FullName;
            var v = Classify(ins, r[p + off].s, r[p + off].e);
            if (pt == "System.Type" && typeV == null) typeV = v;
            else if (pt == "System.String") { if (strs++ == 0) first = v; else second = v; }
            else if (pt == "System.Type[]" && !seenArr) { argsV = v; seenArr = true; }
        }
        // Generic field refs carry the type as a generic argument: AccessTools.FieldRefAccess<T, F>("name").
        if (kind == "field" && (name == "FieldRefAccess" || name == "StaticFieldRefAccess") && typeV == null)
        {
            if (!(callee is GenericInstanceMethod g) || g.GenericArguments.Count == 0 || first == null) return;
            var ga = g.GenericArguments[0];
            typeV = ga is GenericParameter || Elem(ga) is GenericParameter ? Unknown : new Val { K = 'T', T = ga };
        }

        string typeName = null; TypeReference tr = null; string member = null;
        if (typeOnly || (typeV == null && second == null))
        {
            // A type given by name ("UIMainMenu"), or "Type:Member" in one string.
            if (first == null) return;
            if (first.K != 'S') { notChecked.Add(what + "  (name built at runtime)  in " + where); return; }
            if (typeOnly) typeName = first.S;
            else
            {
                var parts = first.S.Split(new[] { ':' }, 2);
                if (parts.Length != 2) { notChecked.Add(what + "(\"" + first.S + "\")  (no Type:Member form)  in " + where); return; }
                typeName = parts[0]; member = parts[1];
            }
        }
        else if (typeV == null)
        {
            // PatchGroup.Method(string typeName, string name, Type[]): both strings.
            if (first.K != 'S') { notChecked.Add(what + "  (type name built at runtime)  in " + where); return; }
            typeName = first.S; nameV = second;
        }
        else
        {
            if (typeV.K != 'T') { notChecked.Add(what + "  (type not a constant)  in " + where); return; }
            tr = typeV.T; nameV = first;
        }
        if (tr != null && !GameType(tr)) return;
        if (typeName != null)
        {
            var found = FindByName(typeName, out var isGame);
            if (!isGame) return;
            if (found != null) tr = found;
        }
        if (typeOnly) { CheckTarget(where, tr, typeName, "type", null, null, true); return; }
        if (member == null)
        {
            if (nameV == null || nameV.K != 'S') { notChecked.Add(what + " on " + (tr != null ? Elem(tr).FullName : typeName) + "  (member name built at runtime)  in " + where); return; }
            member = nameV.S;
        }
        string[] want = null;
        if (exactNoArgs) want = new string[0];
        else if (argsV != null && argsV.K == 'A' && !(anyWhenEmpty && argsV.A.Count == 0)) want = argsV.A.Select(x => x.FullName).ToArray();
        else if (argsV != null && argsV.K == '?') { notChecked.Add(what + " on " + (tr != null ? Elem(tr).FullName : typeName) + "." + member + "  (parameter types built at runtime)  in " + where); want = null; }
        CheckTarget(where, tr, typeName, kind, member, want, declared);
    }

    // ---- 3. the hand-written list -----------------------------------------------------------------------------

    static void CheckHandList(string file)
    {
        // lines: Assembly|Type.Full.Name|kind(method/field/property/type)|name|paramtypes comma-separated (or * for any)|ignored...
        var lines = File.ReadAllLines(file);
        for (int n = 0; n < lines.Length; n++)
        {
            var line = lines[n];
            if (line.Trim().Length == 0 || line.StartsWith("#")) continue;
            var p = line.Split('|');
            if (p.Length < 3 || p[2] != "type" && p.Length < 4)
                throw new UsageException(file + ":" + (n + 1) + ": expected Assembly|Type|kind|name|params, got: " + line);
            var path = Path.Combine(managed, p[0] + ".dll");
            var key = "reflect " + p[0] + "|" + p[1] + "|" + p[2] + "|" + (p.Length > 3 ? p[3] : "") + "|" + (p.Length > 4 ? p[4] : "");
            if (!File.Exists(path)) { Bad(key, "reflect " + line + "  (no " + p[0] + ".dll)"); continue; }
            var type = Load(p[0])?.MainModule.GetType(p[1]);
            if (type == null) { Bad(key, "reflect " + line + "  (no type)"); continue; }
            if (p[2] == "type") { Ok(key); continue; }
            if (p[2] == "field") { if (type.Fields.Any(f => f.Name == p[3])) Ok(key); else Bad(key, "reflect " + line + "  (no field)"); continue; }
            if (p[2] == "property") { if (type.Properties.Any(f => f.Name == p[3])) Ok(key); else Bad(key, "reflect " + line + "  (no property)"); continue; }
            var ms = type.Methods.Where(x => x.Name == p[3]).ToList();
            if (Environment.GetEnvironmentVariable("DUMP") == "1")
                foreach (var x in ms) Console.WriteLine("SIG " + p[1] + "." + x.Name + "(" + Sig(ParamTypes(x)) + ") : " + x.ReturnType.FullName + (x.IsVirtual ? " virtual" : "") + (x.IsStatic ? " static" : "") + (x.IsPublic ? " public" : x.IsFamily ? " protected" : " private"));
            var pa = p.Length > 4 ? p[4] : "*";
            if (pa != "*")
            {
                var want = pa.Length == 0 ? new string[0] : pa.Split(',');
                ms = ms.Where(x => ParamTypes(x).SequenceEqual(want)).ToList();
            }
            if (ms.Count > 0) Ok(key);
            else Bad(key, "reflect " + line + "  (have: " + string.Join("; ", type.Methods.Where(x => x.Name == p[3]).Select(x => "(" + Sig(ParamTypes(x)) + ")")) + ")");
        }
    }
}
