using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The BepInEx 5 <c>BaseUnityPlugin</c> surface on BepInEx 6 IL2CPP, where a plugin is a plain <c>BasePlugin</c> and not a
    /// MonoBehaviour. Mods built with WobblyCWAN.Sdk name it <c>BaseUnityPlugin</c>, so one source builds for both editions.
    /// <para>One shared component on BepInEx's manager object forwards the Unity messages a plugin declares: <c>Awake</c>
    /// (from <see cref="Load"/>), <c>Start</c> (a <c>void</c> one, or an <c>IEnumerator</c> one started as a coroutine),
    /// <c>Update</c>, <c>LateUpdate</c>, <c>FixedUpdate</c>, <c>OnGUI</c>, <c>OnEnable</c>, <c>OnDisable</c>, <c>OnDestroy</c> and
    /// <c>OnApplicationQuit</c>. Other Unity messages are not forwarded; a plugin that declares one gets a warning.
    /// Coroutines run on that component; <see cref="StopAllCoroutines"/> stops only this plugin's.</para>
    /// </summary>
    public abstract class UnityPlugin : BasePlugin
    {
        internal PluginHost.Entry Messages;
        private PluginInfo info;
        private bool enabledFlag = true;
        private readonly HashSet<Coroutine> running = new HashSet<Coroutine>();

        /// <summary>This plugin's log source (BepInEx 5 code calls it Logger; BepInEx 6's own name is <see cref="BasePlugin.Log"/>).</summary>
        protected ManualLogSource Logger => Log;

        /// <summary>This plugin's entry in the chainloader (BepInEx 5's BaseUnityPlugin.Info). Set from the constructor on.</summary>
        public PluginInfo Info => info ??= PluginTable.TryGet(MetadataHelper.GetMetadata(this).GUID, out var i) ? i : null;

        /// <summary>The GameObject of the shared host component: BepInEx's manager object, which every plugin shares.</summary>
        public GameObject gameObject => PluginHost.Instance.gameObject;
        /// <summary>The transform of <see cref="gameObject"/>.</summary>
        public Transform transform => PluginHost.Instance.transform;

        /// <summary>
        /// While false, this plugin's Update, LateUpdate, FixedUpdate and OnGUI aren't called, as for a disabled MonoBehaviour.
        /// Setting it calls OnEnable or OnDisable when the plugin declares them.
        /// </summary>
        public bool enabled
        {
            get => enabledFlag;
            set
            {
                if (enabledFlag == value) return;
                enabledFlag = value;
                Messages?.Call(value ? Messages.OnEnable : Messages.OnDisable, value ? "OnEnable" : "OnDisable");
            }
        }

        /// <summary>A component on <see cref="gameObject"/>.</summary>
        public T GetComponent<T>() where T : Component => PluginHost.Instance.GetComponent<T>();

        /// <summary>Starts a managed coroutine on the shared host (wrapped for IL2CPP).</summary>
        public Coroutine StartCoroutine(IEnumerator routine)
        {
            if (routine == null) throw new ArgumentNullException(nameof(routine));
            Coroutine c = null;
            bool done = false;
            c = PluginHost.Instance.StartCoroutine(Track(routine, () => { done = true; if (c != null) running.Remove(c); }).WrapToIl2Cpp());
            if (c != null && !done) running.Add(c);
            return c;
        }

        /// <summary>Stops a coroutine this plugin started.</summary>
        public void StopCoroutine(Coroutine routine)
        {
            if (routine == null) return;
            running.Remove(routine);
            PluginHost.Instance.StopCoroutine(routine);
        }

        /// <summary>Stops every coroutine this plugin started (not other plugins').</summary>
        public void StopAllCoroutines()
        {
            var all = new List<Coroutine>(running);
            running.Clear();
            foreach (var c in all) PluginHost.Instance.StopCoroutine(c);
        }

        private static IEnumerator Track(IEnumerator routine, Action done)
        {
            try { while (routine.MoveNext()) yield return routine.Current; }
            finally { done(); }
        }

        /// <summary>Binds this plugin's Unity messages to the shared host, then calls its Awake.</summary>
        public sealed override void Load()
        {
            Messages = PluginHost.Add(this);
            Messages.Call(Messages.Awake, "Awake");
            if (enabledFlag) Messages.Call(Messages.OnEnable, "OnEnable");
        }
    }

    /// <summary>
    /// The one component that forwards Unity messages to every <see cref="UnityPlugin"/>: per message, the plugins that
    /// declare it, in load order. Thin: Unity messages only; the binding lives in <see cref="Entry"/>.
    /// </summary>
    internal sealed partial class PluginHost : MonoBehaviour
    {
        internal static PluginHost Instance;
        private static readonly List<Entry> Entries = new List<Entry>();
        private static readonly string[] Forwarded = { "Awake", "Start", "Update", "LateUpdate", "FixedUpdate", "OnGUI", "OnEnable", "OnDisable", "OnDestroy", "OnApplicationQuit" };
        private static readonly string[] Unforwarded = { "OnApplicationFocus", "OnApplicationPause", "OnPreRender", "OnPostRender", "OnRenderObject", "OnRenderImage", "OnValidate", "Reset", "OnTriggerEnter", "OnCollisionEnter", "OnBecameVisible", "OnTransformParentChanged" };

        public PluginHost(IntPtr ptr) : base(ptr) { }

        internal static Entry Add(UnityPlugin plugin)
        {
            if (Instance == null) Instance = IL2CPPChainloader.AddUnityComponent<PluginHost>();
            var e = new Entry(plugin);
            Entries.Add(e);
            return e;
        }

        private void Start() { foreach (var e in Snapshot()) e.StartOnce(); }
        private void Update() { foreach (var e in Snapshot()) { e.StartOnce(); if (e.Plugin.enabled) e.Call(e.Update, "Update"); } }
        private void LateUpdate() { foreach (var e in Snapshot()) if (e.Plugin.enabled) e.Call(e.LateUpdate, "LateUpdate"); }
        private void FixedUpdate() { PhysicsTick.Before(); foreach (var e in Snapshot()) if (e.Plugin.enabled) e.Call(e.FixedUpdate, "FixedUpdate"); }
        private void OnGUI() { foreach (var e in Snapshot()) if (e.Plugin.enabled) e.Call(e.OnGUI, "OnGUI"); }
        private void OnDestroy() { foreach (var e in Snapshot()) e.Call(e.OnDestroy, "OnDestroy"); }
        private void OnApplicationQuit() { foreach (var e in Snapshot()) e.Call(e.OnApplicationQuit, "OnApplicationQuit"); }

        private static Entry[] Snapshot() => Entries.ToArray();

        /// <summary>One plugin's bound messages.</summary>
        internal sealed class Entry
        {
            internal readonly UnityPlugin Plugin;
            internal readonly Action Awake, Start, Update, LateUpdate, FixedUpdate, OnGUI, OnEnable, OnDisable, OnDestroy, OnApplicationQuit;
            private bool started;

            internal Entry(UnityPlugin plugin)
            {
                Plugin = plugin;
                Awake = Bind("Awake"); Start = Bind("Start"); Update = Bind("Update"); LateUpdate = Bind("LateUpdate");
                FixedUpdate = Bind("FixedUpdate"); OnGUI = Bind("OnGUI"); OnEnable = Bind("OnEnable"); OnDisable = Bind("OnDisable");
                OnDestroy = Bind("OnDestroy"); OnApplicationQuit = Bind("OnApplicationQuit");
                foreach (var m in Unforwarded)
                    if (Find(m) != null) plugin.Log.LogWarning($"{m} isn't called on Game Pass (BepInEx 6): plugins get " + string.Join(", ", Forwarded));
            }

            /// <summary>Start runs once, before the plugin's first Update (a plugin loaded after the host's Start still gets it).</summary>
            internal void StartOnce()
            {
                if (started) return;
                started = true;
                Call(Start, "Start");
            }

            internal void Call(Action a, string what)
            {
                if (a == null) return;
                try { a(); }
                catch (Exception e) { Plugin.Log.LogError(what + " threw: " + e); }
            }

            // The most derived parameterless instance method of that name, any visibility, as Unity finds a MonoBehaviour's.
            private MethodInfo Find(string message)
            {
                for (var t = Plugin.GetType(); t != null && t != typeof(UnityPlugin); t = t.BaseType)
                {
                    var m = t.GetMethod(message, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    if (m != null) return m;
                }
                return null;
            }

            // void binds as an Action; an IEnumerator (Start, as Unity allows) starts as a coroutine on the host.
            private Action Bind(string message)
            {
                var m = Find(message);
                if (m == null) return null;
                if (m.ReturnType == typeof(void)) return (Action)Delegate.CreateDelegate(typeof(Action), Plugin, m);
                if (typeof(IEnumerator).IsAssignableFrom(m.ReturnType))
                {
                    var routine = (Func<IEnumerator>)Delegate.CreateDelegate(typeof(Func<IEnumerator>), Plugin, m);
                    var plugin = Plugin;
                    return () => plugin.StartCoroutine(routine());
                }
                Plugin.Log.LogWarning($"{message} returns {m.ReturnType.Name}; it isn't called");
                return null;
            }
        }
    }
}
