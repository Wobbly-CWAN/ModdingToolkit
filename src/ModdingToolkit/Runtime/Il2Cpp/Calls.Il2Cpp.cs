// Game Pass build: ModInterop.Call on IL2CPP's own argument converter, and the patch check for shared native code
// (Runtime/Mono/Interop.Mono.cs has the same names for Steam).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Il2CppInterop.Common;
using Il2CppInterop.Common.Maps;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppInterop.Runtime.Runtime;

namespace ModdingToolkit
{
    /// <summary>Unmanaged values in and out of IL2CPP boxes, through a generic method made once per type.</summary>
    internal static unsafe class GameValues
    {
        private static readonly Dictionary<Type, Func<object, IntPtr, IntPtr>> Boxers = new Dictionary<Type, Func<object, IntPtr, IntPtr>>();
        private static readonly Dictionary<Type, Func<IntPtr, object>> Unboxers = new Dictionary<Type, Func<IntPtr, object>>();

        /// <summary>An IL2CPP box of <paramref name="v"/>, which must be a <paramref name="t"/> (an unmanaged value type).</summary>
        internal static IntPtr Box(object v, Type t, IntPtr klass)
        {
            Func<object, IntPtr, IntPtr> f;
            lock (Boxers)
                if (!Boxers.TryGetValue(t, out f))
                    Boxers[t] = f = (Func<object, IntPtr, IntPtr>)Delegate.CreateDelegate(typeof(Func<object, IntPtr, IntPtr>),
                        typeof(GameValues).GetMethod(nameof(BoxAs), BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(t));
            return f(v, klass);
        }

        /// <summary>The value in an IL2CPP box, as a <paramref name="t"/>.</summary>
        internal static object Unbox(IntPtr boxed, Type t)
        {
            Func<IntPtr, object> f;
            lock (Unboxers)
                if (!Unboxers.TryGetValue(t, out f))
                    Unboxers[t] = f = (Func<IntPtr, object>)Delegate.CreateDelegate(typeof(Func<IntPtr, object>),
                        typeof(GameValues).GetMethod(nameof(UnboxAs), BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(t));
            return f(boxed);
        }

        internal static bool IsBoxOf(IntPtr boxed, Type t)
        {
            var k = Il2CppClassPointerStore.GetNativeClassPointer(t);
            return k != IntPtr.Zero && IL2CPP.il2cpp_object_get_class(boxed) == k;
        }

        private static IntPtr BoxAs<T>(object v, IntPtr klass) where T : unmanaged
        {
            T x = (T)v;
            return IL2CPP.il2cpp_value_box(klass, (IntPtr)(&x));
        }

        private static object UnboxAs<T>(IntPtr boxed) where T : unmanaged => *(T*)IL2CPP.il2cpp_object_unbox(boxed);
    }

    /// <summary>
    /// ModInterop.Call on Game Pass. The interop passes a Nullable&lt;T&gt; argument as a box of T it has written past (#240), and
    /// throws on null. il2cpp_runtime_invoke_convert_args takes one boxed object (or null) per parameter and unboxes it per the
    /// parameter's own type, building the {hasValue, value} of a nullable from a null or a box of T. So each argument is only
    /// boxed here: nullables and other values with il2cpp_value_box, strings, delegates, types and arrays converted to their
    /// IL2CPP objects, game objects as they are. The pointer array is on the stack, where IL2CPP's collector sees it, like the
    /// interop's own calls.
    /// </summary>
    internal static unsafe class GameInvoke
    {
        private sealed class Plan
        {
            internal IntPtr Native;     // Il2CppMethodInfo*, or zero for a method with no IL2CPP code of its own
            internal IntPtr Declaring;  // its class
            internal bool Virtual;
            internal ParameterInfo[] Params;
        }

        private static readonly Dictionary<MethodInfo, Plan> Plans = new Dictionary<MethodInfo, Plan>();
        private static readonly MethodInfo PoolGet = typeof(Il2CppObjectPool).GetMethod(nameof(Il2CppObjectPool.Get));
        private static readonly Dictionary<Type, Func<IntPtr, object>> Wrappers = new Dictionary<Type, Func<IntPtr, object>>();
        private const uint MethodAttributeVirtual = 0x0040;

        internal static object Call(MethodInfo m, object instance, object[] args)
        {
            var plan = PlanFor(m);
            if (plan.Native == IntPtr.Zero) return CallArgs.InvokeManaged(m, instance, args);
            var ps = plan.Params;
            CallArgs.CheckShape(m, ps, instance, args);
            IntPtr self = IntPtr.Zero;
            if (!m.IsStatic)
            {
                self = instance is Il2CppObjectBase ib ? ib.Pointer : IntPtr.Zero;
                if (self == IntPtr.Zero) throw CallArgs.Bad(m, "the instance isn't a live game object");
                if (plan.Declaring != IntPtr.Zero && !IL2CPP.il2cpp_class_is_assignable_from(plan.Declaring, IL2CPP.il2cpp_object_get_class(self)))
                    throw CallArgs.Bad(m, $"the instance is a {IL2CPP.il2cpp_class_get_name_(IL2CPP.il2cpp_object_get_class(self))}, not a {m.DeclaringType.Name}");
            }
            var keep = new List<object>();
            IntPtr* natives = stackalloc IntPtr[ps.Length == 0 ? 1 : ps.Length];
            for (int i = 0; i < ps.Length; i++) natives[i] = ToNative(m, ps[i], CallArgs.ArgOrDefault(m, ps[i], args), keep);
            var method = plan.Native;
            if (plan.Virtual && self != IntPtr.Zero)
            {
                var v = IL2CPP.il2cpp_object_get_virtual_method(self, method);
                if (v != IntPtr.Zero) method = v;
            }
            IntPtr exc = IntPtr.Zero;
            var r = IL2CPP.il2cpp_runtime_invoke_convert_args(method, self, (void**)natives, ps.Length, ref exc);
            GC.KeepAlive(keep);
            GC.KeepAlive(instance);
            Il2CppInterop.Runtime.Il2CppException.RaiseExceptionIfNecessary(exc);
            return FromNative(r, m.ReturnType);
        }

        private static Plan PlanFor(MethodInfo m)
        {
            lock (Plans) if (Plans.TryGetValue(m, out var known)) return known;
            var p = new Plan { Params = m.GetParameters() };
            if (!m.IsStatic && m.DeclaringType != null && m.DeclaringType.IsValueType) throw CallArgs.Bad(m, "instance methods of value types aren't supported");
            try
            {
                var f = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m);
                p.Native = f == null ? IntPtr.Zero : (IntPtr)f.GetValue(null);
            }
            catch (Exception) { p.Native = IntPtr.Zero; }
            if (p.Native != IntPtr.Zero)
            {
                uint iflags = 0;
                p.Virtual = (IL2CPP.il2cpp_method_get_flags(p.Native, ref iflags) & MethodAttributeVirtual) != 0;
                try { p.Declaring = Il2CppClassPointerStore.GetNativeClassPointer(m.DeclaringType); } catch (Exception) { p.Declaring = IntPtr.Zero; }
            }
            lock (Plans) Plans[m] = p;
            return p;
        }

        private static bool IsNullable(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Il2CppSystem.Nullable<>);

        // One argument as the IL2CPP object convert_args expects for parameter p (null is IntPtr.Zero).
        private static IntPtr ToNative(MethodInfo m, ParameterInfo p, object a, List<object> keep)
        {
            var t = p.ParameterType;
            if (IsNullable(t))
            {
                if (a == null) return IntPtr.Zero;
                if (a is Il2CppObjectBase nb) return nb.Pointer;
                return Box(m, p, a, t.GetGenericArguments()[0]);
            }
            if (t == typeof(string))
            {
                if (a == null) return IntPtr.Zero;
                if (a is string s) return IL2CPP.ManagedStringToIl2Cpp(s);
                throw CallArgs.Bad(m, p, "takes a string; got a " + DelegateAdapter.TypeName(a.GetType()));
            }
            if (t.IsValueType) return Box(m, p, a, t);
            if (a == null) return IntPtr.Zero;
            if (a is Delegate d && GameDelegateTypes.IsGameDelegate(t))
            {
                var g = GameDelegateTypes.Convert(t, d, null, out var why);
                if (g == null) throw CallArgs.Bad(m, p, "is " + DelegateAdapter.TypeName(t) + DelegateAdapter.Signature(t) + ": " + why);
                keep.Add(g);
                return ((Il2CppObjectBase)g).Pointer;
            }
            if (t == typeof(Il2CppSystem.Type) && a is Type st)
            {
                var it = Il2CppType.From(st);
                keep.Add(it);
                return it.Pointer;
            }
            if (typeof(Il2CppArrayBase).IsAssignableFrom(t) && a is Array arr)
            {
                object made;
                try { made = Activator.CreateInstance(t, arr); }
                catch (Exception) { throw CallArgs.Bad(m, p, "is " + DelegateAdapter.TypeName(t) + "; a " + DelegateAdapter.TypeName(a.GetType()) + " can't be copied into it"); }
                keep.Add(made);
                return ((Il2CppObjectBase)made).Pointer;
            }
            if (a is Il2CppObjectBase o)
            {
                if (o.Pointer == IntPtr.Zero) return IntPtr.Zero;
                var k = Il2CppClassPointerStore.GetNativeClassPointer(t);
                var own = IL2CPP.il2cpp_object_get_class(o.Pointer);
                if (k != IntPtr.Zero && !IL2CPP.il2cpp_class_is_assignable_from(k, own))
                    throw CallArgs.Bad(m, p, "takes " + DelegateAdapter.TypeName(t) + "; got a " + IL2CPP.il2cpp_class_get_name_(own));
                return o.Pointer;
            }
            if (t == typeof(Il2CppSystem.Object))
            {
                if (a is string s2) return IL2CPP.ManagedStringToIl2Cpp(s2);
                if (a is Guid guid) return Box(m, p, GameGuids.ToGame(guid), typeof(GameGuid));
                if (a.GetType().IsValueType) return Box(m, p, a, a.GetType());
            }
            throw CallArgs.Bad(m, p, "takes " + DelegateAdapter.TypeName(t) + "; got a " + DelegateAdapter.TypeName(a.GetType()));
        }

        // A value as an IL2CPP box of vt. Null boxes the default, as a reflection call on Steam passes it.
        private static IntPtr Box(MethodInfo m, ParameterInfo p, object a, Type vt)
        {
            if (a == null) a = Activator.CreateInstance(vt);
            if (vt == typeof(GameGuid) && a is Guid g) a = GameGuids.ToGame(g);
            if (!vt.IsInstanceOfType(a))
            {
                var w = CallArgs.Widen(a, vt);
                if (w == null) throw CallArgs.Bad(m, p, "takes " + DelegateAdapter.TypeName(vt) + "; got a " + DelegateAdapter.TypeName(a.GetType()));
                a = w;
            }
            var klass = Il2CppClassPointerStore.GetNativeClassPointer(vt);
            if (klass == IntPtr.Zero) throw CallArgs.Bad(m, p, "is " + DelegateAdapter.TypeName(vt) + ", which has no IL2CPP class");
            try { return GameValues.Box(a, vt, klass); }
            catch (ArgumentException) { throw CallArgs.Bad(m, p, "is " + DelegateAdapter.TypeName(vt) + ", a struct Call can't box"); }
        }

        // The result as .NET sees it: null or the value for a nullable, System.Guid for the game's Guid, the pooled wrapper
        // (of the object's own class) for a game object.
        private static object FromNative(IntPtr r, Type rt)
        {
            if (rt == typeof(void) || r == IntPtr.Zero) return null;
            if (rt == typeof(string)) return IL2CPP.Il2CppStringToManaged(r);
            if (IsNullable(rt)) rt = rt.GetGenericArguments()[0];
            if (rt == typeof(GameGuid)) return GameGuids.ToGuid((GameGuid)GameValues.Unbox(r, typeof(GameGuid)));
            if (rt.IsValueType) return GameValues.Unbox(r, rt);
            Func<IntPtr, object> f;
            lock (Wrappers)
                if (!Wrappers.TryGetValue(rt, out f))
                    Wrappers[rt] = f = (Func<IntPtr, object>)Delegate.CreateDelegate(typeof(Func<IntPtr, object>), PoolGet.MakeGenericMethod(rt));
            return f(r);
        }
    }

    /// <summary>
    /// Patch targets whose native code other methods share. IL2CPP folds identical bodies into one function: every empty
    /// method shares one `ret`, thousands of one-line getters share theirs. A detour on one of them runs for all (a prefix on
    /// an empty UpdateAchievementToken crashed Instantiate). BepInEx's Il2CppInterop writes MethodAddressToToken.db, every
    /// method's native address and its token, sorted by address; more than one method at an address means shared code.
    /// Read here with the header and constants of Il2CppInterop.Common's own reader (its Lookup returns only one method).
    /// </summary>
    internal static class GameCode
    {
        private static readonly object Sync = new object();
        private static bool loaded;
        private static long[] addresses;   // RVAs, sorted
        private static int[] tokens;       // (token, assembly index) per address
        private static long gameAssembly;

        /// <summary>Why patching <paramref name="m"/> would also patch other methods, or null.</summary>
        internal static string Refuse(MethodBase m)
        {
            IntPtr code;
            try
            {
                var f = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m);
                var info = f == null ? IntPtr.Zero : (IntPtr)f.GetValue(null);
                if (info == IntPtr.Zero) return null;   // not a game method (a mod's own, injected): nothing shared
                code = System.Runtime.InteropServices.Marshal.ReadIntPtr(info);   // Il2CppMethodInfo.methodPointer
            }
            catch (Exception) { return null; }
            if (code == IntPtr.Zero) return null;
            int sharers = Sharers(code);
            string what = GameMethods.Describe(m);
            if (sharers > 1)
                return $"{what} can't be patched on Game Pass: IL2CPP shares its native code with {sharers - 1} other method{(sharers == 2 ? "" : "s")} (identical bodies are folded into one: every empty method shares one `ret`, and many one-line getters and setters share theirs), so a patch on it would run for all of them. Patch a caller, or a method with its own code.";
            if (sharers < 0 && m is MethodInfo mi && GameCalls.NativeBodyEmpty(mi))
                return $"{what} can't be patched on Game Pass: its native code is an empty body, which IL2CPP shares with every other empty method, so a patch on it would run for all of them. Patch a caller instead.";
            return null;
        }

        /// <summary>After a group's setup: logs each patched method whose native code is shared (the group stays on).</summary>
        internal static void Audit(PatchGroup g)
        {
            try
            {
                foreach (var m in g.Harmony.GetPatchedMethods())
                {
                    var why = Refuse(m);
                    if (why != null)
                        ModdingToolkitPlugin.LogSource?.LogError($"[{Callbacks.Name(g.Mod)}] {g.FullName}: a patch on shared native code runs for every method that shares it. {why} Use the group's Patch, which refuses such a target.");
                }
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(g.Mod)}] {g.FullName}: checking its patch targets failed: {e.Message}"); }
        }

        internal static int CodeSharers(IntPtr code) => Sharers(code);

        // How many distinct methods have this native code: 0 when none is listed, -1 when the map isn't available.
        private static int Sharers(IntPtr code)
        {
            if (!Load()) return -1;
            long rva = (long)code - gameAssembly;
            int lo = 0, hi = addresses.Length;
            while (lo < hi) { int mid = (lo + hi) >> 1; if (addresses[mid] < rva) lo = mid + 1; else hi = mid; }
            var seen = new HashSet<long>();
            for (int i = lo; i < addresses.Length && addresses[i] == rva; i++)
                seen.Add(((long)tokens[i * 2] << 32) | (uint)tokens[i * 2 + 1]);
            return seen.Count;
        }

        private static bool Load()
        {
            lock (Sync)
            {
                if (loaded) return addresses != null;
                loaded = true;
                string path = null;
                try
                {
                    foreach (ProcessModule module in Process.GetCurrentProcess().Modules)
                        if (string.Equals(module.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase)) { gameAssembly = (long)module.BaseAddress; break; }
                    if (gameAssembly == 0) throw new InvalidOperationException("GameAssembly.dll isn't loaded");
                    path = DbPath();
                    if (path == null) throw new FileNotFoundException(MethodAddressToTokenMap.FileName + " not found");
                    using (var r = new BinaryReader(File.OpenRead(path)))
                    {
                        int magic = r.ReadInt32(), version = r.ReadInt32(), asm = r.ReadInt32(), n = r.ReadInt32(), data = r.ReadInt32();
                        if (magic != MethodAddressToTokenMap.Magic || version != MethodAddressToTokenMap.Version)
                            throw new InvalidDataException($"magic {magic:X} version {version}, expected {MethodAddressToTokenMap.Magic:X} version {MethodAddressToTokenMap.Version}");
                        if (n < 0 || data < 20) throw new InvalidDataException("bad header");
                        r.BaseStream.Position = data;
                        var a = new long[n];
                        for (int i = 0; i < n; i++) a[i] = r.ReadInt64();
                        var t = new int[n * 2];
                        for (int i = 0; i < t.Length; i++) t[i] = r.ReadInt32();
                        addresses = a; tokens = t;
                    }
                    ModdingToolkitPlugin.LogSource?.LogInfo($"Patch checks: {addresses.Length} method addresses read from {path}.");
                    return true;
                }
                catch (Exception e)
                {
                    ModdingToolkitPlugin.LogSource?.LogWarning($"Patch checks: the IL2CPP method map can't be read ({e.Message}); only patches on empty methods are refused.");
                    return false;
                }
            }
        }

        // Where BepInEx writes the interop's databases: its IL2CPP_INTEROP_DATABASES_LOCATION, else BepInEx/interop, else
        // next to Il2CppInterop.Common (what Il2CppInterop itself falls back to).
        private static string DbPath()
        {
            var dirs = new List<string>();
            var env = Environment.GetEnvironmentVariable("IL2CPP_INTEROP_DATABASES_LOCATION");
            if (!string.IsNullOrEmpty(env)) dirs.Add(env);
            try { dirs.Add(Path.Combine(BepInEx.Paths.BepInExRootPath, "interop")); } catch (Exception) { }
            try { dirs.Add(Path.GetDirectoryName(typeof(MethodAddressToTokenMap).Assembly.Location)); } catch (Exception) { }
            foreach (var d in dirs)
            {
                var p = Path.Combine(d ?? "", MethodAddressToTokenMap.FileName);
                if (File.Exists(p)) return p;
            }
            return null;
        }
    }
}
