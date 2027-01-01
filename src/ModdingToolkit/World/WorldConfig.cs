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

        /// <summary>Creates a setting that is stored with the world, with a fixed default.</summary>
        /// <remarks>
        /// <para>
        /// Call it in <c>Awake</c>, on every PC: the same calls let a client receive the host's values.
        /// The host and offline play read the world's file, within about a second of entering the world. A client gets the host's value and can't change it.
        /// If the host sends none, for example because it doesn't have your mod, the client reads the default.
        /// </para>
        /// <para>
        /// The file only holds values that were changed. A world with no stored value uses the default each time it is loaded,
        /// and setting a value equal to the current one stores nothing.
        /// </para>
        /// <para>
        /// The file is in the world's save folder on the host's PC. On Game Pass, worlds played with mods are local files that never go to the Xbox cloud, and the same is true of this file.
        /// </para>
        /// <para>Binding the same section and key again returns the same setting; the first default and description stay.</para>
        /// </remarks>
        /// <param name="section">The group in the file. Not empty, and without <c>= [ ]</c> or line breaks.</param>
        /// <param name="key">The setting's name in that group. Same rules.</param>
        /// <param name="defaultValue">The value where nothing is stored. Also what <see cref="WorldSetting{T}.Value"/> gives outside a world.</param>
        /// <param name="description">What the setting does. It is written above the value in the file and shown by the console's <c>config</c> command. Null leaves it out.</param>
        /// <returns>The setting. Read it through <see cref="WorldSetting{T}.Value"/>.</returns>
        /// <exception cref="System.ArgumentException">A name breaks the rules, or the type can't be stored in a config file.</exception>
        /// <exception cref="System.InvalidOperationException">The same section and key were bound with another type.</exception>
        /// <example><code>
        /// var enabled = WorldConfig.For(this).Bind("Rules", "DoubleJump", false, "Lets players jump twice in this world.");
        /// enabled.Changed += value =&gt; Logger.LogInfo("Double jump: " + value);
        /// </code></example>
        public WorldSetting<T> Bind<T>(string section, string key, T defaultValue, string description) => WorldFeature.Bind(this, section, key, () => defaultValue, description);

        /// <summary>Creates a setting that is stored with the world, whose default comes from a setting of this PC.</summary>
        /// <remarks>
        /// <para>
        /// Use it so the host can choose once what new worlds start with. A world with no stored value follows <paramref name="defaultsFrom"/>:
        /// the entry is read when the world loads, and each time <see cref="WorldSetting{T}.Value"/> is read outside a world.
        /// Changing the entry later therefore also changes worlds where the value was never changed, the next time they load.
        /// </para>
        /// <para>Everything else is as for <see cref="Bind{T}(string, string, T, string)"/>.</para>
        /// </remarks>
        /// <param name="section">The group in the file.</param>
        /// <param name="key">The setting's name in that group.</param>
        /// <param name="defaultsFrom">A config entry of this PC. Don't pass null.</param>
        /// <param name="description">What the setting does. Null leaves it out.</param>
        /// <returns>The setting.</returns>
        /// <example><code>
        /// var startWith = BindConfig("New worlds", "Lives", 3, "Lives in a new world.");
        /// var lives = WorldConfig.For(this).Bind("Rules", "Lives", startWith, "Lives in this world.");
        /// </code></example>
        public WorldSetting<T> Bind<T>(string section, string key, ConfigEntry<T> defaultsFrom, string description) => WorldFeature.Bind(this, section, key, () => defaultsFrom.Value, description);

        /// <summary>Like <see cref="Bind{T}(string, string, T, string)"/>, with the values the setting accepts.</summary>
        /// <remarks>
        /// The console's <c>config</c> command refuses other values, and a value set by code is moved to an accepted one.
        /// A value in the world's file, or one from the host, that isn't accepted counts as unreadable: the setting uses its default and the file stays as it is.
        /// </remarks>
        /// <param name="section">The group in the file.</param>
        /// <param name="key">The setting's name in that group.</param>
        /// <param name="defaultValue">The value where nothing is stored.</param>
        /// <param name="description">What the setting does. Null leaves it out.</param>
        /// <param name="acceptableValues">For example <c>new AcceptableValueRange&lt;float&gt;(495f, 5000f)</c>. Null accepts any value of the type.</param>
        /// <returns>The setting.</returns>
        /// <example><code>
        /// var speed = WorldConfig.For(this).Bind("Rules", "Speed", 1f, "Game speed for the mod's objects.", new AcceptableValueRange&lt;float&gt;(0.5f, 2f));
        /// </code></example>
        public WorldSetting<T> Bind<T>(string section, string key, T defaultValue, string description, AcceptableValueBase acceptableValues)
        {
            return WorldFeature.Bind(this, section, key, () => defaultValue, description, acceptableValues);
        }

        /// <summary>Like <see cref="Bind{T}(string, string, ConfigEntry{T}, string)"/>, with the values the setting accepts.</summary>
        /// <param name="section">The group in the file.</param>
        /// <param name="key">The setting's name in that group.</param>
        /// <param name="defaultsFrom">A config entry of this PC. Don't pass null.</param>
        /// <param name="description">What the setting does. Null leaves it out.</param>
        /// <param name="acceptableValues">The values the setting accepts, as in <see cref="Bind{T}(string, string, T, string, AcceptableValueBase)"/>. Null accepts any value of the type.</param>
        /// <returns>The setting.</returns>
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
        /// <see cref="ActiveHere"/> is then false while a game mode is in control, unless the mode leaves
        /// <paramref name="feature"/> on (see <see cref="ModGameMode"/>). Nothing saved changes. A name such as "disasters",
        /// or your own like "super-jump": 1 to 32 characters of A-Z a-z 0-9 _ . : -, otherwise an ArgumentException.
        /// </summary>
        public void StepBackInGameModes(string feature) => WorldFeature.StepBackInGameModes(this, feature);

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

        /// <summary>True when the mod is on in this world: values are loaded and the activation switch, if the mod uses one, is on. Game modes
        /// don't change it on the host (on a joined PC a cheats switch reads off during one): <see cref="ActiveHere"/> is the check for acting.</summary>
        public bool IsActivated => WorldFeature.IsActivated(this);

        /// <summary>True when a value set here is stored: a world's values are loaded and this PC is the host or plays offline.</summary>
        /// <remarks>
        /// False on the main menu, during the first moment in a world before the file is loaded, always on a client, and in the empty
        /// world (<see cref="WorldKind.Empty"/>), where the loaded values can only be read. A setting with
        /// <see cref="WorldSetting{T}.AllowChangesInEmptyWorld"/> has its own <see cref="WorldSetting{T}.CanEdit"/>.
        /// It is the same for every split-screen player on the PC; to let only player 1 change rules, check <see cref="ModPlayer.CanChangeHostRules"/>.
        /// </remarks>
        /// <example><code>
        /// var file = WorldConfig.For(this);
        /// var hard = file.Bind("Rules", "Hard", false, "Hard mode in this world.");
        /// ModConsole.Add(this, "hard", "Turns hard mode on", call =&gt;
        /// {
        ///     if (!file.CanEdit) { call.Error("Only the host can change this, inside a world."); return; }
        ///     hard.Value = true;
        ///     call.Reply("Hard mode is on");
        /// });
        /// </code></example>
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
        /// False during a game mode (<see cref="ModGameMode"/>) for a file that calls <see cref="UseCheatsSwitch"/> or
        /// <see cref="StepBackInGameModes"/> with a feature the mode doesn't leave on.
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
        bool CanEdit { get; }
        /// <summary>The value is one for the empty world only.</summary>
        bool InMemory { get; }
    }

    /// <summary>A setting that belongs to one world, made with <see cref="WorldConfigFile.Bind{T}(string, string, T, string)"/>.</summary>
    /// <remarks>
    /// Keep the object and read <see cref="Value"/> when you need it, or follow <see cref="Changed"/>.
    /// The host owns the value. Clients with your mod and ModdingToolkit receive it.
    /// </remarks>
    /// <typeparam name="T">A type the config file can store: a bool, a number, a string, an enum and a few more.</typeparam>
    /// <example><code>
    /// private WorldSetting&lt;int&gt; lives;
    ///
    /// private void Awake()
    /// {
    ///     lives = WorldConfig.For(this).Bind("Rules", "Lives", 3, "Lives in this world.");
    ///     lives.Changed += value =&gt; Logger.LogInfo("Lives: " + value);
    /// }
    /// </code></example>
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

        // Opted in to changes in the empty world; InMemory while such a change is there, with the world's own value in Kept.
        internal bool Allowed, InMemory;
        internal T Kept;
        bool IWorldSetting.InMemory => InMemory;

        /// <summary>
        /// In the empty world this setting can be changed for the visit: everybody gets the value, it's never saved, and the
        /// island's value is back on leaving.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Call it where you call <c>Bind</c>; it returns the same setting, and calling it twice is harmless. Players who joined get
        /// the value if they have your mod and ModdingToolkit.
        /// </para>
        /// <para>
        /// On the host, leaving goes in this order: every mod's <see cref="ModWorld.Unloading"/> handlers have finished, also when
        /// one of them throws, then the island's value is back and <see cref="Changed"/> fires, and only then the island loads. A
        /// value set from that point until <see cref="ModWorld.Loaded"/> is ignored. On a joined player the host's value can arrive
        /// shortly before or after their own <see cref="ModWorld.Unloading"/>, so don't rely on the order there.
        /// </para>
        /// </remarks>
        /// <example><code>
        /// mode = WorldConfig.For(this).Bind("Rules", "Mode", "none", "The game mode in this world.").AllowChangesInEmptyWorld();
        /// </code></example>
        /// <exception cref="InvalidOperationException">A setting that ModdingToolkit keeps: one in its own file, one it only
        /// shows, or the switch of <see cref="WorldConfigFile.UseCheatsSwitch"/>.</exception>
        public WorldSetting<T> AllowChangesInEmptyWorld()
        {
            if (WorldFeature.KeptByToolkit(this)) throw new InvalidOperationException($"{Section}.{Key} is kept by ModdingToolkit: it can't be changed in the empty world");
            Allowed = true;
            return this;
        }

        /// <summary>A value set now takes effect.</summary>
        /// <remarks>
        /// As <see cref="WorldConfigFile.CanEdit"/>, and also true in the empty world for a setting with
        /// <see cref="AllowChangesInEmptyWorld"/>, on the host or when playing offline.
        /// </remarks>
        public bool CanEdit => WorldFeature.CanEdit(this);

        /// <summary>The value in the loaded world. Outside a world it is the default.</summary>
        /// <remarks>
        /// <para>
        /// On the host and offline, setting it in a loaded world saves it to the world's file, sends it to clients and raises <see cref="Changed"/>.
        /// Setting the value it already has does nothing. Set it from the main thread.
        /// </para>
        /// <para>
        /// On a client, and outside a world, setting it does nothing except for a warning in the log, written once. The same in the
        /// empty world (<see cref="WorldKind.Empty"/>), where it still reads the island's value, unless the setting has
        /// <see cref="AllowChangesInEmptyWorld"/>: then the value set there is used until the host leaves, and never saved.
        /// Check <see cref="CanEdit"/> first when the player should get an answer.
        /// A value outside <see cref="AcceptableValues"/> is moved to an accepted one.
        /// </para>
        /// </remarks>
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
        /// <remarks>
        /// Leaving the empty world, it fires on the host for a value that was changed there, after every mod's
        /// <see cref="ModWorld.Unloading"/> handlers and before <see cref="ModWorld.Loaded"/>, also when a handler throws. A joined
        /// player can get it shortly before or after their own <see cref="ModWorld.Unloading"/>.
        /// </remarks>
        public event Action<T> Changed;
        internal void RaiseChanged(T v) => Callbacks.Guard(File.Owner, "WorldSetting " + Key, () => Changed?.Invoke(v));
    }
}
