using System;

namespace ModdingToolkit
{
    /// <summary>
    /// A handler added with <see cref="ModInterop.Hook(PluginBase, object, string, Delegate)"/>. Keep it to remove the handler
    /// later; <see cref="Dispose"/> removes it (twice is harmless). To end it with a world or a feature, hand
    /// <c>hook.Dispose</c> to an existing <see cref="ModScope"/>'s OnEnd.
    /// </summary>
    public sealed class ModHook : IDisposable
    {
        private readonly object sync = new object();
        private HookSite site;
        private object added;

        internal ModHook(string member) { Member = member ?? ""; }

        /// <summary>True while the handler is added.</summary>
        public bool Active { get; private set; }

        /// <summary>Why the hook is off ("PlayerController has no event or delegate field onFoo on this game version"), or null.</summary>
        public string Error { get; private set; }

        /// <summary>What it hooks, for logs: "PlayerController.onPersistentDataLoaded", or the UnityEvent's type.</summary>
        public string Member { get; }

        /// <summary>Removes the handler. Twice is harmless; never throws (a failure is logged once).</summary>
        public void Dispose()
        {
            HookSite s;
            object d;
            lock (sync)
            {
                s = site; d = added;
                site = null; added = null;
                Active = false;
            }
            if (s == null) return;
            try { s.Remove(d); }
            catch (Exception e)
            {
                ModLog.LogOnce(ModdingToolkitPlugin.LogSource, "hook-remove:" + Member + ":" + e.GetType().Name,
                    $"ModInterop.Hook: removing the handler from {Member} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        internal void On(HookSite s, object gameDelegate)
        {
            lock (sync) { site = s; added = gameDelegate; Active = true; Error = null; }
        }

        internal void Off(string error)
        {
            lock (sync) { Active = false; Error = error; }
        }

        /// <inheritdoc/>
        public override string ToString() => Member + (Active ? " (on)" : " (off" + (Error == null ? ")" : ": " + Error + ")"));
    }

    /// <summary>Where a hook's handler goes: an event's add and remove, a delegate field, a UnityEvent's listeners. Per edition.</summary>
    internal abstract class HookSite
    {
        protected HookSite(Type delegateType) { DelegateType = delegateType; }

        /// <summary>The game's delegate type (an IL2CPP delegate class on Game Pass).</summary>
        internal Type DelegateType { get; }

        internal abstract void Add(object gameDelegate);
        internal abstract void Remove(object gameDelegate);
    }

    /// <summary>ModInterop.Hook's shared part: arguments, the off state and its log line. Runtime/*/Hooks.*.cs find the site.</summary>
    internal static class HookSites
    {
        internal static ModHook Hook(PluginBase mod, object owner, Type type, string member, Delegate handler)
        {
            var on = owner != null ? SafeName(owner) : type?.Name ?? "?";
            var hook = new ModHook(on + "." + (member ?? "?"));
            string error;
            if (owner == null && type == null) error = "the owner is null";
            else if (string.IsNullOrEmpty(member)) error = "no member name was given";
            else
            {
                HookSite site = null;
                try { site = GameHookSites.Find(owner, type, member, out error); }
                catch (Exception e) { error = e.GetType().Name + ": " + e.Message; }
                if (site != null) error = Attach(mod, hook, site, handler);
            }
            if (error != null) Fail(mod, hook, error);
            return hook;
        }

        internal static ModHook HookUnityEvent(PluginBase mod, UnityEngine.Events.UnityEventBase unityEvent, Delegate handler)
        {
            var hook = new ModHook(unityEvent == null ? "UnityEvent" : SafeName(unityEvent));
            string error;
            if (unityEvent == null) error = "the UnityEvent is null";
            else
            {
                HookSite site = null;
                try { site = GameHookSites.ForUnityEvent(unityEvent, out error); }
                catch (Exception e) { error = e.GetType().Name + ": " + e.Message; }
                if (site != null) error = Attach(mod, hook, site, handler);
            }
            if (error != null) Fail(mod, hook, error);
            return hook;
        }

        private static string Attach(PluginBase mod, ModHook hook, HookSite site, Delegate handler)
        {
            if (handler == null) return "the handler is null";
            try
            {
                string what = hook.Member;
                var d = GameDelegateTypes.Convert(site.DelegateType, handler, e => ModSafe.Report(mod, what, e), out var error);
                if (d == null) return error ?? "the handler couldn't be converted";
                site.Add(d);
                hook.On(site, d);
                return null;
            }
            catch (Exception e)
            {
                var inner = e is System.Reflection.TargetInvocationException t && t.InnerException != null ? t.InnerException : e;
                return inner.GetType().Name + ": " + inner.Message;
            }
        }

        private static void Fail(PluginBase mod, ModHook hook, string error)
        {
            hook.Off(error);
            ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(mod)}] ModInterop.Hook on {hook.Member} is off: {error}");
        }

        private static string SafeName(object o)
        {
            try { return o.GetType().Name; } catch { return "?"; }
        }
    }
}
