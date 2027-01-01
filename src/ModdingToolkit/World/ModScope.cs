using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Everything a mod added to the world for one purpose (an event, a feature switched on), undone together. Add objects and
    /// undo actions as you go; when the scope ends, the undos run newest first and the objects are destroyed. A scope ends on
    /// <see cref="End"/>, when the world unloads (<see cref="ModWorld.Unloading"/>), and for a scope begun with a
    /// <see cref="WorldConfigFile"/>, when the mod stops being active here (<see cref="WorldConfigFile.ActiveHere"/>).
    /// Main thread only.
    /// </summary>
    /// <example><code>
    /// // In your plugin; cloudPrefab is a GameObject of yours.
    /// var storm = ModScope.Begin(this, "storm");
    /// storm.Add(UnityEngine.Object.Instantiate(cloudPrefab));
    /// var old = RenderSettings.fogDensity; RenderSettings.fogDensity = 0.05f; storm.OnEnd(() => RenderSettings.fogDensity = old);
    /// // later, or automatically on unload:
    /// storm.End();
    /// </code></example>
    public sealed class ModScope : IDisposable
    {
        private static readonly List<ModScope> Open = new List<ModScope>();

        private readonly List<Action> undo = new List<Action>();
        private readonly WorldConfigFile file;

        private ModScope(PluginBase mod, string name, WorldConfigFile file)
        { Mod = mod; Name = name ?? ""; this.file = file; }

        /// <summary>The mod that began the scope.</summary>
        public PluginBase Mod { get; }

        /// <summary>The name given to Begin, for logs.</summary>
        public string Name { get; }

        /// <summary>True once the scope has ended. Anything added to an ended scope is undone at once.</summary>
        public bool Ended { get; private set; }

        /// <summary>A scope that ends on <see cref="End"/> or when the world unloads.</summary>
        public static ModScope Begin(PluginBase mod, string name)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            var s = new ModScope(mod, name, null);
            lock (Open) Open.Add(s);
            return s;
        }

        /// <summary>
        /// A scope that also ends when the mod stops being active here: the world's settings unload, the mod is switched off
        /// in this world, or the player leaves free roam. If it isn't active here now, the scope starts out ended.
        /// </summary>
        public static ModScope Begin(WorldConfigFile file, string name)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            var s = new ModScope(file.Owner, name, file);
            if (!file.ActiveHere) { s.Ended = true; return s; }
            lock (Open) Open.Add(s);
            return s;
        }

        /// <summary>Destroys <paramref name="obj"/> when the scope ends (at once if it already has). Returns it.</summary>
        public T Add<T>(T obj) where T : UnityEngine.Object
        {
            if (obj == null) return obj;
            OnEnd(() => { if (obj != null) UnityEngine.Object.Destroy(obj); });
            return obj;
        }

        /// <summary>Runs <paramref name="action"/> when the scope ends (at once if it already has). Undos run newest first.</summary>
        public void OnEnd(Action action)
        {
            if (action == null) return;
            if (Ended) { Run(action); return; }
            undo.Add(action);
        }

        /// <summary>Ends the scope: runs its undos newest first, each guarded. Calling it again does nothing.</summary>
        public void End()
        {
            if (Ended) return;
            Ended = true;
            lock (Open) Open.Remove(this);
            for (int i = undo.Count - 1; i >= 0; i--) Run(undo[i]);
            undo.Clear();
        }

        /// <summary>Same as <see cref="End"/>, for <c>using</c> blocks.</summary>
        public void Dispose() => End();

        private void Run(Action a) => Callbacks.Guard(Mod, "scope '" + Name + "' undo", a);

        internal static void EndAllForUnload()
        {
            List<ModScope> all;
            lock (Open) { all = new List<ModScope>(Open); }
            for (int i = all.Count - 1; i >= 0; i--) all[i].End();
        }

        /// <summary>Ends the scopes tied to a file that is no longer active here.</summary>
        internal static void EndInactive()
        {
            List<ModScope> ending = null;
            lock (Open)
                foreach (var s in Open)
                    if (s.file != null && !s.file.ActiveHere) (ending ?? (ending = new List<ModScope>())).Add(s);
            if (ending == null) return;
            for (int i = ending.Count - 1; i >= 0; i--) ending[i].End();
        }
    }

    /// <summary>Tracks <see cref="WorldConfigFile.ActiveHere"/> per file and raises its change event.</summary>
    internal static class Here
    {
        private static readonly Dictionary<WorldConfigFile, bool> Last = new Dictionary<WorldConfigFile, bool>();
        private static float next;

        internal static bool Compute(WorldConfigFile f) => WorldFeature.IsActivated(f) && ModWorld.IsFreeRoam && !WorldFeature.SteppedBack(f);

        internal static void Tick(float now)
        {
            if (now < next) return;
            next = now + 0.25f;
            GameModeFeature.Tick();
            Check();
        }

        /// <summary>
        /// Compares every file's ActiveHere with the last value seen, raises the changes, and ends scopes that lost it. Returns
        /// the files that went off.
        /// </summary>
        internal static List<WorldConfigFile> Check()
        {
            var changed = new List<KeyValuePair<WorldConfigFile, bool>>();
            foreach (var f in WorldFeature.AllFiles())
            {
                bool now = Compute(f);
                if (Last.TryGetValue(f, out var was) && was == now) continue;
                bool first = !Last.ContainsKey(f);
                Last[f] = now;
                if (!first || now) changed.Add(new KeyValuePair<WorldConfigFile, bool>(f, now));
            }
            // An undo or a handler that loads a scene gets its Unloading after every handler here has run (an undo too, so the
            // changes below aren't raised after the world has ended).
            WorldEvents.EnterDispatch();
            GameModeFeature.Enter();
            try
            {
                ModScope.EndInactive();
                foreach (var kv in changed) kv.Key.RaiseActiveHereChanged(kv.Value);
            }
            finally
            {
                try { WorldEvents.ExitDispatch(); }
                finally { GameModeFeature.Leave(); }
            }
            var off = new List<WorldConfigFile>();   // those that went from true to false
            foreach (var kv in changed) if (!kv.Value) off.Add(kv.Key);
            return off;
        }
    }
}
