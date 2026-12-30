// Steam build of ModInterop's edition part (Runtime/Il2Cpp/Interop.Il2Cpp.cs has the same names for Game Pass). On Mono the
// game's events are .NET events, its delegates .NET delegates, its collections .NET collections, and Unity sees every C#
// reference, so most of this is the plain call.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;

namespace ModdingToolkit
{
    /// <summary>Where ModInterop.Hook puts a handler: an event, a delegate field, a UnityEvent's listeners.</summary>
    internal static class GameHookSites
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        internal static HookSite Find(object owner, Type type, string member, out string error)
        {
            error = null;
            bool isStatic = owner == null;
            var flags = Any | (isStatic ? BindingFlags.Static : BindingFlags.Instance);
            var start = isStatic ? type : owner.GetType();
            for (var t = start; t != null; t = t.BaseType)
            {
                var ev = t.GetEvent(member, flags);
                if (ev != null)
                {
                    var add = ev.GetAddMethod(true);
                    var remove = ev.GetRemoveMethod(true);
                    if (add != null && remove != null) return new MethodSite(owner, ev.EventHandlerType, add, remove);
                }
                var f = t.GetField(member, flags);
                if (f != null)
                {
                    if (typeof(Delegate).IsAssignableFrom(f.FieldType)) return new FieldSite(owner, f);
                    error = $"{t.Name}.{member} is a field of type {DelegateAdapter.TypeName(f.FieldType)}, not an event or a delegate";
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

        // AddListener(UnityAction) on UnityEvent, AddListener(UnityAction<T0>) on UnityEvent<T0>, and so on.
        private static MethodInfo Listener(Type t, string name) =>
            t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
             .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == 1 && typeof(Delegate).IsAssignableFrom(m.GetParameters()[0].ParameterType));

        private sealed class MethodSite : HookSite
        {
            private readonly object owner;
            private readonly MethodInfo add, remove;
            internal MethodSite(object owner, Type delegateType, MethodInfo add, MethodInfo remove) : base(delegateType)
            { this.owner = owner; this.add = add; this.remove = remove; }
            internal override void Add(object d) => add.Invoke(owner, new[] { d });
            internal override void Remove(object d) => remove.Invoke(owner, new[] { d });
        }

        private sealed class FieldSite : HookSite
        {
            private readonly object owner;
            private readonly FieldInfo field;
            internal FieldSite(object owner, FieldInfo field) : base(field.FieldType) { this.owner = owner; this.field = field; }
            internal override void Add(object d) { lock (this) field.SetValue(owner, Delegate.Combine((Delegate)field.GetValue(owner), (Delegate)d)); }
            internal override void Remove(object d) { lock (this) field.SetValue(owner, Delegate.Remove((Delegate)field.GetValue(owner), (Delegate)d)); }
        }
    }

    /// <summary>A mod's .NET delegate as the game's delegate type. Mono: the game's delegate types are .NET delegates.</summary>
    internal static class GameDelegateTypes
    {
        /// <summary>Only on Game Pass do the game's delegates differ from .NET's.</summary>
        internal static bool IsGameDelegate(Type t) => false;

        internal static object Convert(Type gameDelegate, Delegate handler, Action<Exception> onError, out string error)
            => DelegateAdapter.Build(gameDelegate, handler, onError, out error);
    }

    /// <summary>The mod's own components: plain Unity calls on Mono.</summary>
    internal static class GameComponents
    {
        internal static bool Register(Type type, Type[] interfaces) => type != null;

        internal static T Add<T>(GameObject go) where T : Component
        {
            if (!go) return null;
            try { return go.AddComponent<T>(); }
            catch (Exception e) { Failed(typeof(T), e.Message); return null; }
        }

        internal static Component Add(GameObject go, Type type)
        {
            if (!go || type == null) return null;
            if (!typeof(Component).IsAssignableFrom(type)) { Failed(type, "it isn't a component"); return null; }
            try { return go.AddComponent(type); }
            catch (Exception e) { Failed(type, e.Message); return null; }
        }

        private static void Failed(Type t, string why) =>
            ModLog.LogOnce(ModdingToolkitPlugin.LogSource, "addcomponent:" + t.FullName, $"ModInterop.AddComponent: {t.Name} couldn't be added: {why}");
    }

    /// <summary>Parameter types written as on Steam: on Mono they are the game's own.</summary>
    internal static class GameMethodMatch
    {
        internal static bool Same(Type steamStyle, Type game) => steamStyle == game;

        /// <summary>Whether the game runs this method's own code (always on Mono).</summary>
        internal static bool Native(MethodInfo m) => true;

        /// <summary>PatchGroup.Method's lookup with parameter types: exactly as before (AccessTools).</summary>
        internal static MethodInfo ForPatch(Type type, string name, Type[] args) => HarmonyLib.AccessTools.Method(type, name, args);
    }

    /// <summary>ModInterop.Call on Mono: reflection, with delegates converted and numbers widened.</summary>
    internal static class GameInvoke
    {
        internal static object Call(MethodInfo m, object instance, object[] args) => CallArgs.InvokeManaged(m, instance, args);
    }

    /// <summary>Casts: plain C# on Mono.</summary>
    internal static class GameCasts
    {
        internal static T As<T>(object o) where T : class => o as T;
        /// <summary>The object's own class with its namespace.</summary>
        internal static string ClassName(object o) => o?.GetType().FullName ?? "";
        /// <summary>Whether both are one and the same game object. Null is never the same.</summary>
        internal static bool SameObject(object a, object b) => a != null && ReferenceEquals(a, b);
        internal static bool IsA(object o, Type t) => t != null && t.IsInstanceOfType(o);
    }

    /// <summary>The game's collections and component queries.</summary>
    internal static class GameCollections
    {
        internal static IReadOnlyList<T> Items<T>(object c)
        {
            if (c == null) return new List<T>();
            if (c is IEnumerable<T> typed) return new List<T>(typed);
            var r = new List<T>();
            if (c is IEnumerable plain) foreach (var e in plain) r.Add(e is T t ? t : default(T));
            return r;
        }

        internal static IReadOnlyList<Component> Components(GameObject go, Type type, bool includeInactive)
        {
            var r = new List<Component>();
            if (!go || type == null) return r;
            foreach (var c in go.GetComponentsInChildren<Component>(includeInactive))
                if (c != null && type.IsInstanceOfType(c)) r.Add(c);
            return r;
        }
    }

    /// <summary>Patch targets whose native code other methods share: only IL2CPP folds bodies, so never on Mono.</summary>
    internal static class GameCode
    {
        /// <summary>Why patching <paramref name="m"/> would also patch other methods, or null. Mono: always null.</summary>
        internal static string Refuse(MethodBase m) => null;

        /// <summary>After a group's setup: logs patches on shared code. Nothing to check on Mono.</summary>
        internal static void Audit(PatchGroup g) { }
    }
}
