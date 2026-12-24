// Game Pass build of ModInterop's edition part (Runtime/Mono/Interop.Mono.cs has the same names for Steam). The game's
// events are add_X/remove_X methods or interop properties over IL2CPP delegate fields, its delegates IL2CPP delegate classes,
// its collections IL2CPP objects, and a mod's own components have to be registered with IL2CPP.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppInterop.Runtime.Runtime;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;

namespace ModdingToolkit
{
    /// <summary>Where ModInterop.Hook puts a handler on Game Pass.</summary>
    internal static class GameHookSites
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        internal static HookSite Find(object owner, Type type, string member, out string error)
        {
            error = null;
            bool isStatic = owner == null;
            if (!isStatic)
            {
                if (!(owner is Il2CppObjectBase b) || b.Pointer == IntPtr.Zero) { error = "the owner isn't a game object"; return null; }
                // An injected class registered without the has-references repair is allocated as memory IL2CPP's collector
                // never scans: a delegate only its fields hold gets freed, and the event then calls freed memory.
                var klass = IL2CPP.il2cpp_object_get_class(b.Pointer);
                if (!IL2CPP.il2cpp_class_has_references(klass))
                {
                    error = $"{IL2CPP.il2cpp_class_get_name_(klass)} is a mod-made class IL2CPP doesn't scan, so a handler on it would be freed; register the class with ModInterop.Register or AddComponent";
                    return null;
                }
            }
            var flags = Any | (isStatic ? BindingFlags.Static : BindingFlags.Instance);
            var start = isStatic ? type : owner.GetType();
            for (var t = start; t != null; t = t.BaseType)
            {
                var add = DelegateMethod(t, "add_" + member, flags);
                var remove = DelegateMethod(t, "remove_" + member, flags);
                if (add != null && remove != null) return new MethodSite(owner, add.GetParameters()[0].ParameterType, add, remove);
                var p = t.GetProperty(member, flags);
                if (p != null)
                {
                    if (typeof(Il2CppSystem.Delegate).IsAssignableFrom(p.PropertyType) && p.CanRead && p.CanWrite) return new PropertySite(owner, p);
                    error = $"{t.Name}.{member} is a field of type {DelegateAdapter.TypeName(p.PropertyType)}, not an event or a delegate";
                    return null;
                }
            }
            error = $"{start.Name} has no {(isStatic ? "static " : "")}event or delegate field {member} on this game version";
            return null;
        }

        internal static HookSite ForUnityEvent(UnityEventBase ev, out string error)
        {
            error = null;
            var t = ev.GetType();
            var add = Listener(t, "AddListener");
            var remove = Listener(t, "RemoveListener");
            if (add == null || remove == null) { error = t.Name + " has no AddListener taking one UnityAction"; return null; }
            return new MethodSite(ev, add.GetParameters()[0].ParameterType, add, remove);
        }

        private static MethodInfo DelegateMethod(Type t, string name, BindingFlags flags) =>
            t.GetMethods(flags).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == 1
                && typeof(Il2CppSystem.Delegate).IsAssignableFrom(m.GetParameters()[0].ParameterType));

        private static MethodInfo Listener(Type t, string name) =>
            t.GetMethods(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == 1
                && typeof(Il2CppSystem.Delegate).IsAssignableFrom(m.GetParameters()[0].ParameterType));

        private sealed class MethodSite : HookSite
        {
            private readonly object owner;
            private readonly MethodInfo add, remove;
            internal MethodSite(object owner, Type delegateType, MethodInfo add, MethodInfo remove) : base(delegateType)
            { this.owner = owner; this.add = add; this.remove = remove; }
            internal override void Add(object d) => add.Invoke(owner, new[] { d });
            internal override void Remove(object d) => remove.Invoke(owner, new[] { d });
        }

        // A game field of a delegate type: the interop property over it, combined with IL2CPP's own Delegate.Combine.
        private sealed class PropertySite : HookSite
        {
            private readonly object owner;
            private readonly PropertyInfo prop;
            internal PropertySite(object owner, PropertyInfo prop) : base(prop.PropertyType) { this.owner = owner; this.prop = prop; }

            internal override void Add(object d)
            {
                lock (this)
                {
                    var now = prop.GetValue(owner) as Il2CppSystem.Delegate;
                    var all = Il2CppSystem.Delegate.Combine(now, (Il2CppSystem.Delegate)d);
                    prop.SetValue(owner, all == null ? null : GameCasts.CastTo(prop.PropertyType, all));
                }
            }

            internal override void Remove(object d)
            {
                lock (this)
                {
                    var now = prop.GetValue(owner) as Il2CppSystem.Delegate;
                    if (now == null) return;
                    var left = Il2CppSystem.Delegate.Remove(now, (Il2CppSystem.Delegate)d);
                    prop.SetValue(owner, left == null ? null : GameCasts.CastTo(prop.PropertyType, left));
                }
            }
        }
    }

    /// <summary>A mod's .NET delegate as an IL2CPP delegate of the game's type.</summary>
    internal static class GameDelegateTypes
    {
        private static readonly MethodInfo ConvertDelegate = typeof(DelegateSupport).GetMethod(nameof(DelegateSupport.ConvertDelegate));
        private static readonly Dictionary<Type, Func<Delegate, object>> Converters = new Dictionary<Type, Func<Delegate, object>>();

        internal static bool IsGameDelegate(Type t) => t != null && typeof(Il2CppSystem.Delegate).IsAssignableFrom(t);

        /// <summary>
        /// The handler wrapped in a System.Action or Func over the game delegate's interop parameter types (guarded when
        /// <paramref name="onError"/> isn't null), converted with DelegateSupport.ConvertDelegate. Null with an error when the
        /// handler doesn't fit or Il2CppInterop can't pass a parameter.
        /// </summary>
        internal static object Convert(Type gameDelegate, Delegate handler, Action<Exception> onError, out string error)
        {
            error = null;
            if (!IsGameDelegate(gameDelegate)) { error = DelegateAdapter.TypeName(gameDelegate) + " isn't a game delegate type"; return null; }
            var inv = gameDelegate.GetMethod("Invoke", BindingFlags.Public | BindingFlags.Instance);
            if (inv == null) { error = DelegateAdapter.TypeName(gameDelegate) + " has no Invoke"; return null; }
            var ps = inv.GetParameters().Select(p => p.ParameterType).ToArray();
            foreach (var p in ps)
                if (p.BaseType == typeof(Il2CppSystem.ValueType) || p.IsByRef)
                {
                    error = $"the game's delegate {DelegateAdapter.TypeName(gameDelegate)}{DelegateAdapter.Signature(gameDelegate)} passes {DelegateAdapter.TypeName(p)}, which Il2CppInterop can't hand to a mod handler; patch the method that raises it instead";
                    return null;
                }
            var managed = Expression.GetDelegateType(ps.Concat(new[] { inv.ReturnType }).ToArray());
            var adapter = handler.GetType() == managed && onError == null ? handler : DelegateAdapter.Build(managed, handler, onError, out error);
            if (adapter == null) return null;
            Func<Delegate, object> f;
            lock (Converters)
                if (!Converters.TryGetValue(gameDelegate, out f))
                    Converters[gameDelegate] = f = (Func<Delegate, object>)Delegate.CreateDelegate(typeof(Func<Delegate, object>), ConvertDelegate.MakeGenericMethod(gameDelegate));
            return f(adapter);
        }
    }

    /// <summary>The mod's own components: registered with IL2CPP, with the has-references repair, then added.</summary>
    internal static class GameComponents
    {
        internal static bool Register(Type type, Type[] interfaces)
        {
            if (type == null) return false;
            try
            {
                if (!ClassInjector.IsTypeRegisteredInIl2Cpp(type))
                {
                    if (interfaces == null || interfaces.Length == 0) ClassInjector.RegisterTypeInIl2Cpp(type);
                    else
                    {
                        // ExecuteEvents finds a UI handler through IEventSystemHandler, so it comes with any interface.
                        var all = new List<Type> { typeof(IEventSystemHandler) };
                        foreach (var i in interfaces) if (i != null && !all.Contains(i)) all.Add(i);
                        ClassInjector.RegisterTypeInIl2Cpp(type, new RegisterTypeOptions { Interfaces = all.ToArray() });
                    }
                }
                GameClasses.MarkReferences(type);
                return true;
            }
            catch (Exception e)
            {
                Failed(type, "registering it with IL2CPP failed: " + e.Message);
                return false;
            }
        }

        internal static T Add<T>(GameObject go) where T : Component
        {
            if (!go || !Register(typeof(T), null)) return null;
            try { return go.AddComponent<T>(); }
            catch (Exception e) { Failed(typeof(T), e.Message); return null; }
        }

        internal static Component Add(GameObject go, Type type)
        {
            if (!go || type == null) return null;
            if (!typeof(Component).IsAssignableFrom(type)) { Failed(type, "it isn't a component"); return null; }
            if (!Register(type, null)) return null;
            try
            {
                var c = go.AddComponent(Il2CppType.From(type));
                return c == null ? null : GameCast.Real(c) as Component ?? c;
            }
            catch (Exception e) { Failed(type, e.Message); return null; }
        }

        private static void Failed(Type t, string why) =>
            ModLog.LogOnce(ModdingToolkitPlugin.LogSource, "addcomponent:" + t.FullName, $"ModInterop: the component {t.Name} can't be used: {why}");
    }

    /// <summary>
    /// The has-references repair. Il2CppInterop builds an injected class without IL2CPP's has_references flag, so IL2CPP
    /// allocates its objects as memory the collector never scans: a game object held only in such an object's fields (a
    /// delegate in a game event it inherits, say) is freed under it. Object::New reads the flag on every allocation, so
    /// setting it right after registration fixes every object made after that. gc_desc stays null: the objects are then
    /// scanned conservatively.
    /// </summary>
    internal static class GameClasses
    {
        /// <summary>Sets has_references on <paramref name="t"/>'s injected class and its injected base classes (game classes are left alone).</summary>
        internal static unsafe void MarkReferences(Type t)
        {
            var k = Il2CppClassPointerStore.GetNativeClassPointer(t);
            for (int depth = 0; k != IntPtr.Zero && depth < 64; depth++, k = IL2CPP.il2cpp_class_get_parent(k))
            {
                if (!RuntimeSpecificsStore.IsInjected(k)) break;
                var c = UnityVersionHandler.Wrap((Il2CppInterop.Runtime.Runtime.Il2CppClass*)k);
                if (!c.HasReferences) c.HasReferences = true;
            }
        }
    }

    /// <summary>Parameter types written as on Steam, matched to the interop's.</summary>
    internal static class GameMethodMatch
    {
        /// <summary>
        /// True when <paramref name="steamStyle"/> (a type as the Steam build has it) is <paramref name="game"/> in the interop:
        /// System types become Il2CppSystem ones (object, Guid, Type, Nullable, Action, Func, List), arrays become
        /// Il2CppReferenceArray, Il2CppStructArray or Il2CppStringArray, string stays string, and game types are the same.
        /// </summary>
        internal static bool Same(Type steamStyle, Type game)
        {
            if (steamStyle == game) return true;
            if (steamStyle == null || game == null) return false;
            if (steamStyle.IsByRef) return game.IsByRef && Same(steamStyle.GetElementType(), game.GetElementType());
            if (steamStyle.IsArray)
            {
                if (steamStyle == typeof(string[])) return game == typeof(Il2CppStringArray);
                if (!game.IsGenericType) return false;
                var def = game.GetGenericTypeDefinition();
                return (def == typeof(Il2CppReferenceArray<>) || def == typeof(Il2CppStructArray<>)) && Same(steamStyle.GetElementType(), game.GetGenericArguments()[0]);
            }
            if (steamStyle.IsGenericType)
            {
                if (!game.IsGenericType) return false;
                var sa = steamStyle.GetGenericArguments();
                var ga = game.GetGenericArguments();
                if (sa.Length != ga.Length || !SameName(steamStyle.GetGenericTypeDefinition(), game.GetGenericTypeDefinition())) return false;
                for (int i = 0; i < sa.Length; i++) if (!Same(sa[i], ga[i])) return false;
                return true;
            }
            return SameName(steamStyle, game);
        }

        private static bool SameName(Type s, Type g) =>
            s.Name == g.Name && s.Namespace != null && g.Namespace != null
            && (s.Namespace == "System" || s.Namespace.StartsWith("System.", StringComparison.Ordinal))
            && g.Namespace == "Il2Cpp" + s.Namespace;

        private static readonly Dictionary<MethodInfo, bool> native = new Dictionary<MethodInfo, bool>();

        /// <summary>
        /// Whether this is one of IL2CPP's own methods (the interop's generated wrapper of one), not a managed convenience
        /// overload the generator added or a mod's own method.
        /// </summary>
        internal static bool Native(MethodInfo m)
        {
            lock (native)
                if (native.TryGetValue(m, out var known)) return known;
            bool r;
            try { r = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m) != null; }
            catch (Exception) { r = false; }
            lock (native) native[m] = r;
            return r;
        }

        /// <summary>PatchGroup.Method's lookup with parameter types: all of them, matched as <see cref="Same"/>.</summary>
        internal static MethodInfo ForPatch(Type type, string name, Type[] args) => GameMethods.Find(type, name, args, false, out _);
    }

    /// <summary>Casts by IL2CPP class.</summary>
    internal static class GameCasts
    {
        /// <summary>Whether both are one and the same game object, through any wrapper. Null is never the same.</summary>
        internal static bool SameObject(object a, object b) =>
            a is Il2CppObjectBase x && b is Il2CppObjectBase y && x.Pointer != IntPtr.Zero && x.Pointer == y.Pointer;
        private static readonly MethodInfo TryCast = typeof(Il2CppObjectBase).GetMethod(nameof(Il2CppObjectBase.TryCast));
        private static readonly Dictionary<Type, Func<Il2CppObjectBase, object>> Casts = new Dictionary<Type, Func<Il2CppObjectBase, object>>();

        internal static T As<T>(object o) where T : class
        {
            if (o == null) return null;
            if (o is T t) return t;
            if (!(o is Il2CppObjectBase b) || !typeof(Il2CppObjectBase).IsAssignableFrom(typeof(T))) return null;
            try { return b.Pointer == IntPtr.Zero ? null : CastTo(typeof(T), b) as T; }
            catch (Exception) { return null; }
        }

        /// <summary>The object's own IL2CPP class with its namespace, whatever wrapper it comes in; empty when it can't be read.</summary>
        internal static string ClassName(object o)
        {
            if (!(o is Il2CppObjectBase b) || b.Pointer == IntPtr.Zero) return "";
            var k = IL2CPP.il2cpp_object_get_class(b.Pointer);
            string ns = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_namespace(k)), name = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(k));
            return string.IsNullOrEmpty(ns) ? name ?? "" : ns + "." + name;
        }

        internal static bool IsA(object o, Type t)
        {
            if (t == null || o == null) return false;
            if (t.IsInstanceOfType(o)) return true;
            if (!(o is Il2CppObjectBase b) || b.Pointer == IntPtr.Zero) return false;
            try
            {
                var k = Il2CppClassPointerStore.GetNativeClassPointer(t);
                return k != IntPtr.Zero && IL2CPP.il2cpp_class_is_assignable_from(k, IL2CPP.il2cpp_object_get_class(b.Pointer));
            }
            catch (Exception) { return false; }
        }

        /// <summary>TryCast&lt;t&gt;() on <paramref name="o"/>, through a delegate made once per type.</summary>
        internal static object CastTo(Type t, Il2CppObjectBase o)
        {
            Func<Il2CppObjectBase, object> f;
            lock (Casts)
                if (!Casts.TryGetValue(t, out f))
                    Casts[t] = f = (Func<Il2CppObjectBase, object>)Delegate.CreateDelegate(typeof(Func<Il2CppObjectBase, object>), TryCast.MakeGenericMethod(t));
            return f(o);
        }
    }

    /// <summary>The game's collections and component queries, read through IL2CPP.</summary>
    internal static class GameCollections
    {
        internal static IReadOnlyList<T> Items<T>(object c)
        {
            var r = new List<T>();
            if (c == null) return r;
            // An interop array is a managed IList of its wrappers or values (the analyzer takes its base class for a game interface).
            if (typeof(Il2CppArrayBase).IsInstanceOfType(c) && c is IEnumerable arr)
            {
                foreach (var e in arr) r.Add(Element<T>(e));
                return r;
            }
            if (c is Il2CppObjectBase b)
            {
                if (b.Pointer == IntPtr.Zero) return r;
                // The collection's own GetEnumerator first. Through the IEnumerable interface, List<T>'s struct enumerator
                // comes back boxed, and its MoveNext threw "Collection was modified" on a list nothing touched (Game Pass,
                // 2026-12-19); the concrete wrapper's enumerator is the struct's own wrapper.
                var ge = c.GetType().GetMethod("GetEnumerator", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                var own = ge?.Invoke(c, null);
                var moveNext = own?.GetType().GetMethod("MoveNext", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                var current = own?.GetType().GetProperty("Current", BindingFlags.Public | BindingFlags.Instance);
                if (moveNext != null && current != null)
                {
                    while ((bool)moveNext.Invoke(own, null)) r.Add(Element<T>(current.GetValue(own)));
                    return r;
                }
                var en = b.TryCast<Il2CppSystem.Collections.IEnumerable>();
                if (en == null) return r;
                var it = en.GetEnumerator();
                while (it.MoveNext()) r.Add(Element<T>(it.Current));
                return r;
            }
            if (c is IEnumerable<T> typed) return new List<T>(typed);
            if (c is IEnumerable plain) foreach (var e in plain) r.Add(Element<T>(e));
            return r;
        }

        // One item as T: a game Guid as System.Guid, an IL2CPP box as its value, a string, or a wrapper cast by class.
        private static T Element<T>(object e)
        {
            if (e == null) return default(T);
            if (e is T t) return t;
            if (typeof(T) == typeof(Guid) && e is GameGuid g) return (T)(object)GameGuids.ToGuid(g);
            if (!(e is Il2CppObjectBase b) || b.Pointer == IntPtr.Zero) return default(T);
            try
            {
                if (typeof(T) == typeof(Guid)) return (T)(object)GameGuids.ToGuid((GameGuid)GameValues.Unbox(b.Pointer, typeof(GameGuid)));
                if (typeof(T) == typeof(string)) return (T)(object)IL2CPP.Il2CppStringToManaged(b.Pointer);
                if (typeof(T).IsValueType) return GameValues.IsBoxOf(b.Pointer, typeof(T)) ? (T)GameValues.Unbox(b.Pointer, typeof(T)) : default(T);
                return GameCasts.CastTo(typeof(T), b) is T x ? x : default(T);
            }
            catch (Exception) { return default(T); }
        }

        internal static IReadOnlyList<Component> Components(GameObject go, Type type, bool includeInactive)
        {
            var r = new List<Component>();
            if (!go || type == null) return r;
            try
            {
                foreach (var c in go.GetComponentsInChildren(Il2CppType.From(type), includeInactive))
                    if (c != null) r.Add(GameCast.Real(c) as Component ?? c);
            }
            catch (Exception e)
            {
                ModLog.LogOnce(ModdingToolkitPlugin.LogSource, "components:" + type.FullName,
                    $"ModInterop.Components: {type.Name} can't be looked up: {e.GetType().Name}: {e.Message}");
            }
            return r;
        }
    }
}
