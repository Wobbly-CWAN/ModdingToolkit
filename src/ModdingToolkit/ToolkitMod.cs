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

        /// <summary>Binds a config entry in this mod's config file. The type has to be one BepInEx can write as text, as numbers,
        /// bool, string and enums are; any other throws <see cref="System.ArgumentException"/>.</summary>
        protected ConfigEntry<T> BindConfig<T>(string section, string key, T defaultValue, string description)
            => Config.Bind(section, key, defaultValue, description);

        /// <summary>Binds a config entry with an acceptable value range or list.</summary>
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
