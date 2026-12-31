using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// Base class for Wobbly Life mods. Derive from it, put [BepInPlugin], [BepInDependency("cwan.moddingtoolkit")]
    /// and optionally [TestedGameVersions] on the concrete class.
    /// Setup runs in the constructor, so a subclass may declare its own Awake without breaking anything.
    /// </summary>
    public abstract partial class ToolkitMod : PluginBase
    {
        private static readonly List<ToolkitMod> Registry = new List<ToolkitMod>();
        private bool _loadedRaised;
        private bool _autoPatch;
        private PatchGroup _defaultPatches;

        /// <summary>The Harmony instance of this mod (null if setup failed).</summary>
        protected Harmony Harmony { get; private set; }

        /// <summary>
        /// True when the automatic patches (<see cref="ApplyPatches"/>) all went in, and also when <see cref="AutoPatch"/> is off.
        /// The automatic patches are all-or-nothing: if one fails (a game update renamed what it patches), every one of them is
        /// removed, so the mod never runs half-patched. Mods that patch in parts use <see cref="ModPatches.Group"/> instead.
        /// </summary>
        public bool PatchesActive => !_autoPatch || (_defaultPatches != null && _defaultPatches.Active);

        /// <summary>Return false to skip the automatic PatchAll. Read from the base constructor, so return a constant.</summary>
        protected virtual bool AutoPatch => true;

        /// <summary>
        /// Applies patches. Default: PatchAll on the assembly of the concrete class. Called from the base
        /// constructor, so subclass fields are not initialised yet.
        /// </summary>
        protected virtual void ApplyPatches(Harmony harmony) => harmony.PatchAll(GetType().Assembly);

        protected ToolkitMod()
        {
            try
            {
                lock (Registry) Registry.Add(this);
                ModdingToolkitPlugin.NotifyRegistered(this);
                CheckTestedVersions();
                _autoPatch = AutoPatch;
                if (_autoPatch)
                {
                    // Keeps the GUID as the Harmony id: released mods read Harmony.GetPatchedMethods(), which filters by it.
                    Harmony = new Harmony(Info.Metadata.GUID);
                    _defaultPatches = ModPatches.Default(this, Harmony, ApplyPatches);
                }
            }
            catch (Exception e)
            {
                try { Logger.LogError("ToolkitMod setup failed: " + e); }
                catch (Exception) { UnityEngine.Debug.LogError("[ModdingToolkit] setup of " + GetType().Name + " failed: " + e); }
            }
        }

        /// <summary>Called once, on the first frame after all plugins were constructed.</summary>
        protected virtual void OnModLoaded() { }

        /// <summary>Called after every scene load.</summary>
        protected virtual void OnSceneLoaded(Scene scene, LoadSceneMode mode) { }

        /// <summary>Creates or reads a setting of this PC in your mod's config file, <c>BepInEx/config/&lt;your GUID&gt;.cfg</c>.</summary>
        /// <remarks>
        /// <para>
        /// Call it in <c>Awake</c>. A value already in the file wins over the default. Each PC has its own value, also in an online game;
        /// for a value the host sets for a world, use <see cref="WorldConfig"/>.
        /// </para>
        /// <para>
        /// Players can read <paramref name="description"/> in the config file and with the console's <c>config</c> command.
        /// Binding does not add a row to the Mods window: see <see cref="ModSettings.AddPage"/> and <see cref="ModSettings.AddConfig"/>.
        /// </para>
        /// </remarks>
        /// <param name="section">The group in the file, for example "General". No spaces at the start or end, and no <c>= \ " ' [ ]</c>, tabs or line breaks.</param>
        /// <param name="key">The setting's name in that group. Same character rules.</param>
        /// <param name="defaultValue">The value when the file has none. It can be a bool, a number, a string, an enum or a key shortcut, among others.</param>
        /// <param name="description">What the setting does. Don't pass null.</param>
        /// <returns>The entry. Read and write <c>Value</c>; writing saves the file. Binding the same section and key again returns the same entry.</returns>
        /// <exception cref="System.ArgumentException">A name has a character that isn't allowed, or the config file can't store this type.</exception>
        /// <example><code>
        /// var greeting = BindConfig("General", "Greeting", "Hello", "What the mod says when it starts.");
        /// Logger.LogInfo(greeting.Value);
        /// </code></example>
        protected ConfigEntry<T> BindConfig<T>(string section, string key, T defaultValue, string description)
            => Config.Bind(section, key, defaultValue, description);

        /// <summary>Like the other <c>BindConfig</c>, with the range or list of values the setting accepts.</summary>
        /// <remarks>
        /// A number outside a range is moved to the nearest limit, and a value that isn't in a list becomes the first one in the list.
        /// This happens both when the file is read and when code sets the value.
        /// </remarks>
        /// <param name="section">The group in the file.</param>
        /// <param name="key">The setting's name in that group.</param>
        /// <param name="defaultValue">The value when the file has none.</param>
        /// <param name="description">What the setting does. Don't pass null.</param>
        /// <param name="acceptable">For example <c>new AcceptableValueRange&lt;float&gt;(0f, 1f)</c> or an <c>AcceptableValueList&lt;T&gt;</c>. Null accepts any value.</param>
        /// <returns>The entry.</returns>
        /// <example><code>
        /// var volume = BindConfig("General", "Volume", 0.8f, "How loud the sounds are.", new AcceptableValueRange&lt;float&gt;(0f, 1f));
        /// </code></example>
        protected ConfigEntry<T> BindConfig<T>(string section, string key, T defaultValue, string description, AcceptableValueBase acceptable)
            => Config.Bind(section, key, defaultValue, new ConfigDescription(description, acceptable));

        // Dispatch helpers used by ModdingToolkitPlugin.
        internal static List<ToolkitMod> Snapshot() { lock (Registry) return new List<ToolkitMod>(Registry); }

        internal void RaiseLoaded()
        {
            if (_loadedRaised) return;
            _loadedRaised = true;
            try { OnModLoaded(); }
            catch (Exception e) { Logger.LogError("OnModLoaded threw: " + e); }
        }

        internal void RaiseSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            try { OnSceneLoaded(scene, mode); }
            catch (Exception e) { Logger.LogError("OnSceneLoaded threw: " + e); }
        }

        private void CheckTestedVersions()
        {
            var attrs = (TestedGameVersionsAttribute[])GetType().GetCustomAttributes(typeof(TestedGameVersionsAttribute), true);
            if (attrs.Length == 0) return;
            var running = GameInfo.Version;
            if (running == null)
            {
                Logger.LogWarning("Game version unknown (version.txt unreadable); cannot check TestedGameVersions.");
                return;
            }
            foreach (var a in attrs) if (a.Matches(running)) return;
            var tested = new List<string>();
            foreach (var a in attrs) tested.AddRange(a.Versions);
            Logger.LogWarning($"Running game {running} is not in the tested versions ({string.Join(", ", tested)}). This mod may misbehave.");
        }
    }
}
