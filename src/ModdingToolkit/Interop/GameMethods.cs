using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace ModdingToolkit
{
    /// <summary>
    /// Game methods by name with parameter types written as on Steam (ModInterop.Method, and PatchGroup.Method on Game Pass).
    /// Runtime/*/Methods.*.cs has the edition's type match (<see cref="GameMethodMatch.Same"/>).
    /// </summary>
    internal static class GameMethods
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        /// <summary>ModInterop.Method: never throws; a miss logs once and returns null.</summary>
        internal static MethodInfo Lookup(Type type, string name, Type[] parameters)
        {
            string why;
            MethodInfo m;
            try { m = Find(type, name, parameters, true, out why); }
            catch (Exception e) { m = null; why = e.GetType().Name + ": " + e.Message; }
            if (m == null)
                ModLog.LogOnce(ModdingToolkitPlugin.LogSource, "method:" + Describe(type, name, parameters),
                    $"ModInterop.Method: {Describe(type, name, parameters)} {why}; whatever uses it is off.");
            return m;
        }

        /// <summary>
        /// The method named <paramref name="name"/> on <paramref name="type"/> or the nearest base type that has a fitting one.
        /// With no parameter types, the name must be unique there. With them, they match the method's leading parameters
        /// (<paramref name="prefix"/>; the rest must be optional, and the shortest fit wins) or all of them.
        /// </summary>
        internal static MethodInfo Find(Type type, string name, Type[] parameters, bool prefix, out string why)
        {
            why = null;
            if (type == null) { why = "has no type"; return null; }
            if (string.IsNullOrEmpty(name)) { why = "has no name"; return null; }
            bool any = parameters == null || parameters.Length == 0;
            for (var t = type; t != null; t = t.BaseType)
            {
                var named = t.GetMethods(All).Where(m => m.Name == name && !m.IsGenericMethodDefinition).ToList();
                if (named.Count == 0) continue;
                if (any)
                {
                    if (named.Count == 1) return named[0];
                    why = $"has {named.Count} overloads on {t.Name}; give its parameter types";
                    return null;
                }
                // A game method IL2CPP has comes before the interop's managed convenience overloads (Mathf.Max(params float[])
                // beside Max(Il2CppStructArray<float>)): a patch on one of those would never run, and Call goes through it anyway.
                var fit = named.Where(m => Fits(m, parameters, prefix))
                    .OrderBy(m => GameMethodMatch.Native(m) ? 0 : 1).ThenBy(m => m.GetParameters().Length).ToList();
                if (fit.Count == 0) continue;
                if (fit.Count > 1 && GameMethodMatch.Native(fit[0]) == GameMethodMatch.Native(fit[1]) && fit[0].GetParameters().Length == fit[1].GetParameters().Length)
                    ModLog.LogOnce(ModdingToolkitPlugin.LogSource, "method-overloads:" + Describe(type, name, parameters),
                        $"ModInterop.Method: {fit.Count} overloads of {t.Name}.{name} fit {Describe(type, name, parameters)}; using {Describe(fit[0])}.",
                        BepInEx.Logging.LogLevel.Info);
                return fit[0];
            }
            why = "isn't on this game version";
            return null;
        }

        private static bool Fits(MethodInfo m, Type[] ps, bool prefix)
        {
            var mp = m.GetParameters();
            if (mp.Length < ps.Length || (!prefix && mp.Length != ps.Length)) return false;
            for (int i = 0; i < ps.Length; i++)
                if (ps[i] == null || !GameMethodMatch.Same(ps[i], mp[i].ParameterType)) return false;
            for (int i = ps.Length; i < mp.Length; i++)
                if (!mp[i].IsOptional && !mp[i].HasDefaultValue) return false;
            return true;
        }

        internal static string Describe(Type type, string name, Type[] ps) =>
            (type == null ? "?" : type.Name) + "." + (name ?? "?") + (ps == null || ps.Length == 0 ? "" : "(" + string.Join(", ", ps.Select(DelegateAdapter.TypeName)) + ")");

        internal static string Describe(MethodBase m) =>
            (m.DeclaringType?.Name ?? "?") + "." + m.Name + "(" + string.Join(", ", m.GetParameters().Select(p => DelegateAdapter.TypeName(p.ParameterType))) + ")";
    }

    /// <summary>ModInterop.Call's shared part: argument checks, defaults, widening, and the plain reflection call.</summary>
    internal static class CallArgs
    {
        internal static ArgumentException Bad(MethodBase m, string why) =>
            new ArgumentException("ModInterop.Call(" + GameMethods.Describe(m) + "): " + why);

        internal static ArgumentException Bad(MethodBase m, ParameterInfo p, string why) =>
            Bad(m, "parameter " + (p.Position + 1) + " (" + p.Name + ") " + why);

        /// <summary>Throws ArgumentException for what Call never supports, the same on both editions.</summary>
        internal static void CheckShape(MethodInfo m, ParameterInfo[] ps, object instance, object[] args)
        {
            if (m.ContainsGenericParameters) throw Bad(m, "an open generic method can't be called; make it with MakeGenericMethod first");
            foreach (var p in ps) if (p.ParameterType.IsByRef) throw Bad(m, p, "is ref or out, which Call doesn't support");
            if (args.Length > ps.Length) throw Bad(m, $"got {args.Length} arguments for {ps.Length} parameters");
            if (!m.IsStatic)
            {
                if (instance == null) throw Bad(m, "it's an instance method, and the instance is null");
                if (!m.DeclaringType.IsInstanceOfType(instance) && !GameCasts.IsA(instance, m.DeclaringType))
                    throw Bad(m, $"the instance is a {instance.GetType().Name}, not a {m.DeclaringType.Name}");
            }
        }

        /// <summary>The argument given for <paramref name="p"/>, or its default when it's left out and optional.</summary>
        internal static object ArgOrDefault(MethodBase m, ParameterInfo p, object[] args)
        {
            int i = p.Position;
            if (i < args.Length) return args[i];
            if (p.HasDefaultValue)
            {
                var v = p.DefaultValue;
                if (v == null && p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) == null) return Activator.CreateInstance(p.ParameterType);
                return v;
            }
            if (p.IsOptional) return p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null;
            throw Bad(m, p, "isn't optional and wasn't given");
        }

        private static readonly Dictionary<TypeCode, TypeCode[]> Widening = new Dictionary<TypeCode, TypeCode[]>
        {
            { TypeCode.Byte, new[] { TypeCode.Int16, TypeCode.UInt16, TypeCode.Int32, TypeCode.UInt32, TypeCode.Int64, TypeCode.UInt64, TypeCode.Single, TypeCode.Double } },
            { TypeCode.SByte, new[] { TypeCode.Int16, TypeCode.Int32, TypeCode.Int64, TypeCode.Single, TypeCode.Double } },
            { TypeCode.Int16, new[] { TypeCode.Int32, TypeCode.Int64, TypeCode.Single, TypeCode.Double } },
            { TypeCode.UInt16, new[] { TypeCode.Int32, TypeCode.UInt32, TypeCode.Int64, TypeCode.UInt64, TypeCode.Single, TypeCode.Double } },
            { TypeCode.Char, new[] { TypeCode.UInt16, TypeCode.Int32, TypeCode.UInt32, TypeCode.Int64, TypeCode.UInt64, TypeCode.Single, TypeCode.Double } },
            { TypeCode.Int32, new[] { TypeCode.Int64, TypeCode.Single, TypeCode.Double } },
            { TypeCode.UInt32, new[] { TypeCode.Int64, TypeCode.UInt64, TypeCode.Single, TypeCode.Double } },
            { TypeCode.Int64, new[] { TypeCode.Single, TypeCode.Double } },
            { TypeCode.UInt64, new[] { TypeCode.Single, TypeCode.Double } },
            { TypeCode.Single, new[] { TypeCode.Double } },
        };

        /// <summary>
        /// A number as a wider number type (an int for a float), or an integer as an enum, or null when that isn't such a
        /// conversion. The same rule on both editions (Steam's reflection widens these too).
        /// </summary>
        internal static object Widen(object a, Type to)
        {
            if (a == null || to == null) return null;
            if (to.IsInstanceOfType(a)) return a;
            var from = a.GetType();
            if (!from.IsPrimitive) return null;
            if (to.IsEnum)
            {
                var tc = Type.GetTypeCode(from);
                return tc >= TypeCode.SByte && tc <= TypeCode.UInt64 ? Enum.ToObject(to, a) : null;
            }
            if (!to.IsPrimitive) return null;
            return Widening.TryGetValue(Type.GetTypeCode(from), out var ok) && ok.Contains(Type.GetTypeCode(to))
                ? Convert.ChangeType(a, to, CultureInfo.InvariantCulture) : null;
        }

        /// <summary>
        /// The call through reflection, with .NET delegates converted, numbers widened, and the method's own exception thrown
        /// as itself. Steam's whole Call; Game Pass's for methods with no IL2CPP code of their own (a mod's injected class).
        /// </summary>
        internal static object InvokeManaged(MethodInfo m, object instance, object[] args)
        {
            var ps = m.GetParameters();
            CheckShape(m, ps, instance, args);
            var conv = new object[ps.Length];
            for (int i = 0; i < ps.Length; i++) conv[i] = Managed(m, ps[i], ArgOrDefault(m, ps[i], args));
            try { return m.Invoke(m.IsStatic ? null : instance, conv); }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        private static object Managed(MethodInfo m, ParameterInfo p, object a)
        {
            var t = p.ParameterType;
            if (a == null || t.IsInstanceOfType(a)) return a;
            var u = Nullable.GetUnderlyingType(t) ?? t;
            if (u.IsInstanceOfType(a)) return a;
            if (a is Delegate d)
            {
                string why;
                object x = typeof(Delegate).IsAssignableFrom(u) ? DelegateAdapter.Build(u, d, null, out why)
                    : GameDelegateTypes.IsGameDelegate(u) ? GameDelegateTypes.Convert(u, d, null, out why)
                    : null;
                if (x != null) return x;
                throw Bad(m, p, "is " + DelegateAdapter.TypeName(t) + DelegateAdapter.Signature(u) + "; the delegate given takes " + DelegateAdapter.Signature(d.GetType()));
            }
            if (u == typeof(GameGuid) && a is Guid g) return GameGuids.ToGame(g);
            var w = Widen(a, u);
            if (w != null) return w;
            throw Bad(m, p, "takes " + DelegateAdapter.TypeName(t) + "; got a " + DelegateAdapter.TypeName(a.GetType()));
        }
    }
}
