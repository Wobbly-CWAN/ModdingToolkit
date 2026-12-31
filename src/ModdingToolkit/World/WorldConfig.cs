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
        public static WorldConfigFile For(PluginBase mod) => WorldFeature.For(mod);
    }

    public sealed class WorldConfigFile
    {
        internal WorldConfigFile(PluginBase owner) { Owner = owner; }
        internal PluginBase Owner { get; }

        /// <summary>A per-world setting whose default for new worlds is a fixed value. The type has to be one BepInEx can write as
        /// text, as numbers, bool, string and enums are; any other throws <see cref="System.ArgumentException"/>.</summary>
        public WorldSetting<T> Bind<T>(string section, string key, T defaultValue, string description) => WorldFeature.Bind(this, section, key, () => defaultValue, description);

        /// <summary>A per-world setting whose default for new worlds comes from a global config entry (read when a world without a file loads).</summary>
        public WorldSetting<T> Bind<T>(string section, string key, ConfigEntry<T> defaultsFrom, string description) => WorldFeature.Bind(this, section, key, () => defaultsFrom.Value, description);

        /// <summary>
        /// As <see cref="Bind{T}(string, string, T, string)"/>, with the values the setting accepts (for example
        /// <c>new AcceptableValueRange&lt;float&gt;(495f, 5000f)</c>). The console's <c>config</c> command refuses others; values set
        /// by code are clamped; a value read from the world's file or received from the host that it doesn't accept counts as unreadable,
        /// so the setting uses its default (the file is left as it is). Without it, <c>config</c> takes any value of the type.
        /// </summary>
        public WorldSetting<T> Bind<T>(string section, string key, T defaultValue, string description, AcceptableValueBase acceptableValues)
        {
            return WorldFeature.Bind(this, section, key, () => defaultValue, description, acceptableValues);
        }

        /// <summary>As <see cref="Bind{T}(string, string, ConfigEntry{T}, string)"/>, with the values the setting accepts.</summary>
        public WorldSetting<T> Bind<T>(string section, string key, ConfigEntry<T> defaultsFrom, string description, AcceptableValueBase acceptableValues)
        {
            return WorldFeature.Bind(this, section, key, () => defaultsFrom.Value, description, acceptableValues);
        }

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
        /// Makes the toolkit's per-world cheats switch this mod's activation (instead of <see cref="UseActivation(string)"/>): the
        /// switch is shown first on the mod's world settings page ("Cheats on in this world"); turning it on in a world that still
        /// earns achievements asks first and then switches achievements off there for good, so cheating can't earn them; <see cref="IsActivated"/> and
        /// <see cref="ActiveHere"/> follow it, and so does <see cref="Activation"/> (the mod's own Toolkit.Active, kept in step on the
        /// host so clients with an older version of the mod see the same). The switch is also the console's <c>cheats on</c> / <c>cheats off</c>.
        /// Calling it again is harmless; calling it after <see cref="UseActivation(string)"/> throws InvalidOperationException.
        /// </summary>
        public void UseCheatsSwitch() => WorldFeature.UseCheatsSwitch(this);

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

        /// <summary>
        /// The mod should be doing its thing here and now: this world's settings are loaded, the mod is switched on in it (when
        /// it uses <see cref="UseActivation(string)"/>), and the player is in free roam (<see cref="ModWorld.IsFreeRoam"/>). The
        /// one check most mods need before acting. Never true on a client whose host lacks the toolkit, since no settings arrive.
        /// </summary>
        public bool ActiveHere => Here.Compute(this);

        /// <summary>
        /// <see cref="ActiveHere"/> changed (checked four times a second and at every world change). The first value raised is
        /// true; a mod starts out inactive. <see cref="ModScope"/>s begun with this file end just before it's raised with false.
        /// </summary>
        public event Action<bool> ActiveHereChanged;
        internal void RaiseActiveHereChanged(bool v) => Callbacks.Guard(Owner, "WorldConfig.ActiveHereChanged", () => ActiveHereChanged?.Invoke(v));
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
        bool ReadOnly { get; }
        AcceptableValueBase AcceptableValues { get; }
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

        /// <summary>The values this setting accepts, or null for any. Given to Bind; the console's config command checks it.</summary>
        public AcceptableValueBase AcceptableValues { get; internal set; }

        /// <summary>The toolkit's own bookkeeping (the achievements mark): shown by config, never written by it.</summary>
        internal bool ReadOnly;

        /// <summary>The value for this world; outside a world, the default. Setting it on the authority saves the world's file (and the toolkit sends it to clients); on a client it's ignored.</summary>
        public T Value
        {
            get => WorldFeature.Get(this);
            set
            {
                var a = AcceptableValues;
                if (a != null && a.ValueType == typeof(T) && !a.IsValid(value)) value = (T)a.Clamp(value);
                WorldFeature.Set(this, value);
            }
        }

        WorldConfigFile IWorldSetting.File => File;
        Type IWorldSetting.ValueType => typeof(T);
        object IWorldSetting.BoxedValue { get => Value; set => Value = (T)value; }
        object IWorldSetting.BoxedDefault => DefaultValue();
        bool IWorldSetting.ReadOnly => ReadOnly;

        /// <summary>The value changed: set by code or a player, a different world loaded, or (on a client) the host sent a new value.</summary>
        public event Action<T> Changed;
        internal void RaiseChanged(T v) => Callbacks.Guard(File.Owner, "WorldSetting " + Key, () => Changed?.Invoke(v));
    }
}
