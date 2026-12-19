using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace ModdingToolkit
{
    /// <summary>
    /// A delegate of a given type that calls a mod's handler, for ModInterop.Hook and ModInterop.Call. The target type is the
    /// game's delegate type on Steam, and a System.Action or Func over the interop's parameter types on Game Pass (which the
    /// edition then converts to the IL2CPP delegate). The handler may take System.Guid where the target passes the game's
    /// Guid, and any type the target's parameter is assignable to (object, a base class). Its result is dropped when the
    /// target returns nothing; when the target returns something and the handler doesn't, the target returns the default.
    /// Guarded adapters catch the handler's exception and hand it to the error callback, returning the default.
    /// One adapter factory is compiled per (target type, handler type, guarded) with System.Linq.Expressions and cached.
    /// </summary>
    internal static class DelegateAdapter
    {
        private static readonly Dictionary<(Type, Type, bool), Func<Delegate, Action<Exception>, Delegate>> Factories
            = new Dictionary<(Type, Type, bool), Func<Delegate, Action<Exception>, Delegate>>();

        private static readonly MethodInfo ToGuid = typeof(GameGuids).GetMethod(nameof(GameGuids.ToGuid), BindingFlags.Static | BindingFlags.NonPublic);

        /// <summary>
        /// A <paramref name="target"/> delegate calling <paramref name="handler"/>, guarded when <paramref name="onError"/> isn't
        /// null. Null with <paramref name="error"/> set when the handler doesn't fit the target.
        /// </summary>
        internal static Delegate Build(Type target, Delegate handler, Action<Exception> onError, out string error)
        {
            error = null;
            if (handler == null) { error = "the handler is null"; return null; }
            var key = (target, handler.GetType(), onError != null);
            Func<Delegate, Action<Exception>, Delegate> f;
            lock (Factories) Factories.TryGetValue(key, out f);
            if (f == null)
            {
                f = Make(target, handler.GetType(), onError != null, out error);
                if (f == null) return null;
                lock (Factories) Factories[key] = f;
            }
            return f(handler, onError);
        }

        /// <summary>"(PlayerController, SavePlayerPersistentData)", for messages.</summary>
        internal static string Signature(Type delegateType)
        {
            var inv = delegateType?.GetMethod("Invoke");
            return inv == null ? "?" : "(" + string.Join(", ", inv.GetParameters().Select(p => TypeName(p.ParameterType))) + ")";
        }

        internal static string TypeName(Type t)
        {
            if (t == null) return "?";
            if (!t.IsGenericType) return t.Name;
            var n = t.Name;
            int tick = n.IndexOf('`');
            return (tick > 0 ? n.Substring(0, tick) : n) + "<" + string.Join(", ", t.GetGenericArguments().Select(TypeName)) + ">";
        }

        private static Func<Delegate, Action<Exception>, Delegate> Make(Type target, Type handlerType, bool guarded, out string error)
        {
            error = null;
            var ti = target.GetMethod("Invoke");
            var hi = handlerType.GetMethod("Invoke");
            if (ti == null || hi == null) { error = "not a delegate type"; return null; }
            var tps = ti.GetParameters();
            var hps = hi.GetParameters();
            if (tps.Any(p => p.ParameterType.IsByRef))
            {
                error = "the game's delegate " + Signature(target) + " has ref or out parameters, which a mod handler can't take; patch the method that raises it instead";
                return null;
            }
            if (hps.Any(p => p.ParameterType.IsByRef)) { error = "the handler has ref or out parameters"; return null; }
            if (hps.Length != tps.Length)
            {
                error = $"the game passes {tps.Length} parameter{(tps.Length == 1 ? "" : "s")} {Signature(target)}; the handler takes {hps.Length} {Signature(handlerType)}";
                return null;
            }

            var h = Expression.Parameter(typeof(Delegate), "handler");
            var err = Expression.Parameter(typeof(Action<Exception>), "onError");
            var ps = tps.Select(p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
            var args = new Expression[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                args[i] = Arg(ps[i], hps[i].ParameterType);
                if (args[i] == null)
                {
                    error = $"parameter {i + 1} is {TypeName(ps[i].Type)} in the game's delegate {Signature(target)}; the handler takes {TypeName(hps[i].ParameterType)}";
                    return null;
                }
            }

            Expression call = Expression.Invoke(Expression.Convert(h, handlerType), args);
            Type r = ti.ReturnType, hr = hi.ReturnType;
            Expression body;
            if (r == typeof(void)) body = Expression.Block(typeof(void), call);
            else if (hr == typeof(void)) body = Expression.Block(call, Expression.Default(r));
            else if (r == hr) body = call;
            else if (r.IsAssignableFrom(hr)) body = Expression.Convert(call, r);
            else { error = $"the handler returns {TypeName(hr)}; the game's delegate returns {TypeName(r)}"; return null; }

            if (guarded)
            {
                var ex = Expression.Variable(typeof(Exception), "e");
                Expression fallback = r == typeof(void) ? (Expression)Expression.Empty() : Expression.Default(r);
                body = Expression.TryCatch(body, Expression.Catch(ex, Expression.Block(r, Expression.Invoke(err, ex), fallback)));
            }

            var inner = Expression.Lambda(target, body, ps);
            var outer = Expression.Lambda<Func<Delegate, Action<Exception>, Delegate>>(Expression.Convert(inner, typeof(Delegate)), h, err);
            return outer.Compile();
        }

        // The game's argument as the handler's parameter type, or null when it can't be.
        private static Expression Arg(ParameterExpression p, Type to)
        {
            if (p.Type == to) return p;
            if (to == typeof(Guid) && p.Type == typeof(GameGuid)) return Expression.Call(ToGuid, p);
            if (to.IsAssignableFrom(p.Type)) return Expression.Convert(p, to);
            return null;
        }
    }
}
