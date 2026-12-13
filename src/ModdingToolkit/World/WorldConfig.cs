using System;
using BepInEx;
using BepInEx.Configuration;

namespace ModdingToolkit
{
    /// <summary>
    /// Settings that belong to one world (save slot) rather than to the PC. Stored in the slot's folder
    /// (GameSaves/SaveSlot_N/Mods/&lt;mod GUID&gt;.cfg), so they're deleted and backed up with the world.
    /// A world that has no file yet takes each setting's default.
    /// On the authority (host or offline) values come from the slot's file and can be changed. On an online client they are the
    /// host's values, which the toolkit sends to clients that have the toolkit; there they are read-only.
    /// Players edit them on the mod's world settings page (pause menu, "Mods", "This world"; see ModSettings.AddWorldPage).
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

        /// <summary>
        /// Opts the mod into per-world activation: an on/off switch (Toolkit.Active in the file) that is off in every world until a
        /// player turns it on. It's shown first on the mod's world settings page, and the in-game mods menu lists the mod only while
        /// it's on. Calling it again returns the same switch.
        /// </summary>
        public WorldSetting<bool> UseActivation(string label = "Active in this world") => WorldFeature.UseActivation(this, label, null);

        /// <summary>
        /// Like <see cref="UseActivation(string)"/>, but switching the mod on in a world asks first: the Mods window shows
        /// <paramref name="confirmOn"/> with "Turn on" and "Cancel" when Apply would switch it on, and the console's
        /// <c>config</c> command needs a trailing <c>confirm</c>. Use it when switching on has a lasting effect, such as
        /// <see cref="Achievements.SwitchOffInThisWorld"/>.
        /// </summary>
        public WorldSetting<bool> UseActivation(string label, string confirmOn) => WorldFeature.UseActivation(this, label, confirmOn);

        /// <summary>
        /// Ask before changing this mod's world settings: when Apply in the Mods window would change any of them (other than
        /// the activation switch, see <see cref="UseActivation(string, string)"/>), it shows <paramref name="text"/> with
        /// "Apply" and "Cancel" first, and the console's <c>config</c> command needs a trailing <c>confirm</c>. Use it for
        /// settings that are costly to change by accident, e.g. by controller drift. Null or empty switches it off.
        /// </summary>
        public void ConfirmChanges(string text) => WorldFeature.ConfirmChanges(this, text);

        /// <summary>The activation switch, or null if the mod didn't call <see cref="UseActivation(string)"/>.</summary>
        public WorldSetting<bool> Activation => WorldFeature.Activation(this);

        /// <summary>True while this world's values are here: loaded from the slot on the authority, or received from the host on a client.</summary>
        public bool IsLoaded => WorldFeature.IsLoaded(this);

        /// <summary>True when the mod is on in this world: values are loaded and the activation switch, if the mod uses one, is on.</summary>
        public bool IsActivated => WorldFeature.IsActivated(this);

        /// <summary>True when values can be changed on this machine: loaded, on the authority. On a client, setting a value is ignored.</summary>
        public bool CanEdit => WorldFeature.CanEdit(this);

        /// <summary>The loaded world's save slot (1-5), or 0.</summary>
        public int Slot => WorldFeature.Slot(this);

        /// <summary>A world's values were loaded or unloaded. Every setting's Changed fires too when its value differs.</summary>
        public event Action WorldChanged;
        internal void RaiseWorldChanged() => Callbacks.Guard(Owner, "WorldConfig.WorldChanged", () => WorldChanged?.Invoke());
    }

    /// <summary>Untyped access for the toolkit's settings pages.</summary>
    internal interface IWorldSetting
    {
        WorldConfigFile File { get; }
        Type ValueType { get; }
        object BoxedValue { get; set; }
        object BoxedDefault { get; }
        string Section { get; }
        string Key { get; }
        string Description { get; }
    }

    public sealed class WorldSetting<T> : IWorldSetting
    {
        internal WorldSetting(WorldConfigFile file, string section, string key, Func<T> defaultValue, string description)
        { File = file; Section = section; Key = key; DefaultValue = defaultValue; Description = description; }
        internal WorldConfigFile File { get; }
        internal Func<T> DefaultValue { get; }
        internal T Current;
        public string Section { get; }
        public string Key { get; }
        public string Description { get; }

        /// <summary>The value for this world; outside a world, the default. Setting it on the authority saves the world's file (and the toolkit sends it to clients); on a client it's ignored.</summary>
        public T Value { get => WorldFeature.Get(this); set => WorldFeature.Set(this, value); }

        WorldConfigFile IWorldSetting.File => File;
        Type IWorldSetting.ValueType => typeof(T);
        object IWorldSetting.BoxedValue { get => Value; set => Value = (T)value; }
        object IWorldSetting.BoxedDefault => DefaultValue();

        /// <summary>The value changed: set by code or a player, a different world loaded, or (on a client) the host sent a new value.</summary>
        public event Action<T> Changed;
        internal void RaiseChanged(T v) => Callbacks.Guard(File.Owner, "WorldSetting " + Key, () => Changed?.Invoke(v));
    }
}
