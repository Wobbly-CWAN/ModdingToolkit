// Game Pass build of GameMembers (see Runtime/Mono/GameMembers.Mono.cs). Il2CppInterop turns every game field into a
// property of the same name, so a field lookup finds nothing there; these find the property and present it as the field.
using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace ModdingToolkit
{
    internal static class GameMembers
    {
        private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary>As AccessTools.Field (the type and its bases, any visibility), the interop property first.</summary>
        internal static FieldInfo Field(Type type, string name) => Find(type, name, false);
        /// <summary>As AccessTools.DeclaredField (the type itself), the interop property first.</summary>
        internal static FieldInfo DeclaredField(Type type, string name) => Find(type, name, true);

        // Level by level, the interop property, then a real field (a managed type's own). Plain reflection: HarmonyX's
        // AccessTools logs a warning for every miss, and on Game Pass the field lookup always misses on a game type.
        private static FieldInfo Find(Type type, string name, bool declaredOnly)
        {
            if (name == null) return null;
            for (var t = type; t != null; t = declaredOnly ? null : t.BaseType)
            {
                PropertyInfo p;
                try { p = t.GetProperty(name, All); } catch (AmbiguousMatchException) { p = null; }
                var w = Wrap(p);
                if (w != null) return w;
                var f = t.GetField(name, All);
                if (f != null) return f;
            }
            return null;
        }
        internal static FieldInfo Field(Type type, string name, BindingFlags flags)
        {
            if (type == null) return null;
            // Interop properties are public even where the game's field is private.
            return type.GetField(name, flags) ?? Wrap(type.GetProperty(name, flags | BindingFlags.Public));
        }

        // Only an interop type's own field properties: readable, writable, not indexed.
        private static FieldInfo Wrap(PropertyInfo p)
            => p != null && typeof(Il2CppObjectBase).IsAssignableFrom(p.DeclaringType) && p.CanRead && p.GetIndexParameters().Length == 0
                ? new InteropField(p) : null;

        /// <summary>
        /// An interop property as a FieldInfo. An IL2CPP array (Il2CppArrayBase&lt;T&gt;) reads as a managed copy, T[], and its
        /// FieldType says T[], as on Mono; writing a T[] writes a new IL2CPP array. Other values pass as they are.
        /// </summary>
        private sealed class InteropField : FieldInfo
        {
            private readonly PropertyInfo p;
            private readonly Type element;   // the T of an IL2CPP array property, else null

            internal InteropField(PropertyInfo p)
            {
                this.p = p;
                for (var t = p.PropertyType; t != null && t != typeof(object); t = t.BaseType)
                    if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Il2CppArrayBase<>)) { element = t.GetGenericArguments()[0]; break; }
            }

            public override string Name => p.Name;
            public override Type DeclaringType => p.DeclaringType;
            public override Type ReflectedType => p.ReflectedType;
            public override Type FieldType => element != null ? element.MakeArrayType() : p.PropertyType;
            public override FieldAttributes Attributes => FieldAttributes.Public | (p.GetGetMethod(true)?.IsStatic == true ? FieldAttributes.Static : 0);
            public override RuntimeFieldHandle FieldHandle => throw new NotSupportedException("an interop property has no field handle");
            public override object[] GetCustomAttributes(bool inherit) => p.GetCustomAttributes(inherit);
            public override object[] GetCustomAttributes(Type attributeType, bool inherit) => p.GetCustomAttributes(attributeType, inherit);
            public override bool IsDefined(Type attributeType, bool inherit) => p.IsDefined(attributeType, inherit);

            public override object GetValue(object obj)
            {
                var v = p.GetValue(obj);
                if (element == null || v == null) return v;
                var list = ((System.Collections.IEnumerable)v).Cast<object>().ToArray();
                var arr = Array.CreateInstance(element, list.Length);
                for (int i = 0; i < list.Length; i++) arr.SetValue(list[i], i);
                return arr;
            }

            public override void SetValue(object obj, object value, BindingFlags invokeAttr, Binder binder, CultureInfo culture)
            {
                if (element != null && value is Array a)
                {
                    var made = Activator.CreateInstance(p.PropertyType, new object[] { a.Length });
                    var indexer = p.PropertyType.GetProperty("Item");
                    for (int i = 0; i < a.Length; i++) indexer.SetValue(made, a.GetValue(i), new object[] { i });
                    value = made;
                }
                p.SetValue(obj, value, invokeAttr, binder, null, culture);
            }
        }
    }

    /// <summary>A game field read and written as <c>field[owner]</c>: the interop property of that name.</summary>
    internal sealed class GameField<TOwner, T> where TOwner : class
    {
        private readonly Func<TOwner, T> get;
        private readonly Action<TOwner, T> set;

        internal GameField(string name)
        {
            var p = typeof(TOwner).GetProperty(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (p == null || p.PropertyType != typeof(T) || p.GetGetMethod(true) == null) throw new MissingFieldException(typeof(TOwner).Name, name);
            get = (Func<TOwner, T>)Delegate.CreateDelegate(typeof(Func<TOwner, T>), p.GetGetMethod(true));
            var s = p.GetSetMethod(true);
            if (s != null) set = (Action<TOwner, T>)Delegate.CreateDelegate(typeof(Action<TOwner, T>), s);
        }

        internal T this[TOwner owner]
        {
            get => get(owner);
            set { if (set == null) throw new MissingFieldException(typeof(TOwner).Name, "(read-only) " + typeof(T).Name); set(owner, value); }
        }
    }
}
