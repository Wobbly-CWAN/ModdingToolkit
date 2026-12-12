using System;
using BepInEx;
using BepInEx.Configuration;

namespace ModdingToolkit
{
    /// <summary>
    /// Settings that belong to one world (save slot) rather than to the PC. Stored in the slot's folder
    /// (GameSaves/SaveSlot_N/Mods/&lt;mod GUID&gt;.cfg), so they're deleted and backed up with the world.
    /// A world that has no file yet takes each setting's default, usually from a global "defaults for new worlds" entry.
    /// On an online client the local file is ignored: the host decides (the mod syncs its own values over its channel).
    /// </summary>
    public static class WorldConfig
    {
        /// <summary>The per-world settings file of a mod.</summary>
        public static WorldConfigFile For(BaseUnityPlugin mod) => WorldFeature.For(mod);
    }

    public sealed class WorldConfigFile
    {
        internal WorldConfigFile(BaseUnityPlugin owner) { Owner = owner; }
        internal BaseUnityPlugin Owner { get; }

        /// <summary>A per-world setting whose default for new worlds is a fixed value.</summary>
        public WorldSetting<T> Bind<T>(string section, string key, T defaultValue, string description) => WorldFeature.Bind(this, section, key, () => defaultValue, description);

        /// <summary>A per-world setting whose default for new worlds comes from a global config entry (read when a world without a file loads).</summary>
        public WorldSetting<T> Bind<T>(string section, string key, ConfigEntry<T> defaultsFrom, string description) => WorldFeature.Bind(this, section, key, () => defaultsFrom.Value, description);

        /// <summary>True while a world's values are loaded (in a world, on the authority).</summary>
        public bool IsActive => WorldFeature.IsActive(this);

        /// <summary>The loaded world's save slot (1-5), or 0.</summary>
        public int Slot => WorldFeature.Slot(this);

        /// <summary>A world's values were loaded or unloaded. Every setting's Changed fires too when its value differs.</summary>
        public event Action WorldChanged;
        internal void RaiseWorldChanged() => Callbacks.Guard(Owner, "WorldConfig.WorldChanged", () => WorldChanged?.Invoke());
    }

    public sealed class WorldSetting<T>
    {
        internal WorldSetting(WorldConfigFile file, string section, string key, Func<T> defaultValue, string description)
        { File = file; Section = section; Key = key; DefaultValue = defaultValue; Description = description; }
        internal WorldConfigFile File { get; }
        internal Func<T> DefaultValue { get; }
        internal T Current;
        public string Section { get; }
        public string Key { get; }
        public string Description { get; }

        /// <summary>The value for the loaded world; outside a world, the default. Setting it saves the world's file.</summary>
        public T Value { get => WorldFeature.Get(this); set => WorldFeature.Set(this, value); }

        /// <summary>The value changed: set by code, or a different world loaded.</summary>
        public event Action<T> Changed;
        internal void RaiseChanged(T v) => Callbacks.Guard(File.Owner, "WorldSetting " + Key, () => Changed?.Invoke(v));
    }
}
