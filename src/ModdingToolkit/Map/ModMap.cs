using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Icons on the game's map and minimap. One icon shows on both: the full map (where tapping it shows its title and
    /// description) and the minimap in the corner, for each local player you show it to. The game draws the island and
    /// Space this way; other places have no map. While a player is inside a building, the game shows only that building's
    /// own icons, so mod icons disappear for them until they step out: for something indoors, put the icon at the
    /// building's entrance.
    /// <para>
    /// Local only: an icon shows on this PC's screens. A remote player sees it only if their own machine adds it (send the
    /// position in your channel message). <see cref="ModMapIcon.Show"/>, <see cref="ModMapIcon.Hide"/> and
    /// <see cref="ModMapIconOptions.ShowTo"/> are about this PC's players and stay that way: if showing icons to remote
    /// players comes, it will be a separate option a mod turns on.
    /// </para>
    /// Icons end when the world unloads (<see cref="ModWorld.Unloading"/>): add them again after <see cref="ModWorld.Loaded"/>.
    /// Works on every game version the toolkit supports; <see cref="Available"/> is false only if a game update moved what it
    /// uses, and then <see cref="Add"/> returns an inert handle.
    /// </summary>
    public static class ModMap
    {
        /// <summary>False when this game version lacks what the toolkit uses; then nothing can be added.</summary>
        public static bool Available => MapFeature.Ready;

        /// <summary>
        /// The loaded world draws a map and minimap now (the island and Space do; the main menu, loading screens and the
        /// arcade don't). An icon added while it's false waits: during a loading screen it appears once the new world's map
        /// is there. In a world with no map it never shows, and it ends with that world like every icon.
        /// </summary>
        public static bool HasMap => MapFeature.HasMap();

        /// <summary>Puts an icon on the map and minimap of this PC's players.</summary>
        /// <remarks>
        /// <para>
        /// Call it on the main thread, after <see cref="ModWorld.Loaded"/>: the icon ends when the world unloads.
        /// Remote players don't see it; to show it to them, send the position in a channel message and add the icon on their PC.
        /// </para>
        /// <para>Remove it by disposing the handle, or tie it to a <see cref="ModScope"/>: <c>scope.OnEnd(icon.Dispose)</c>.</para>
        /// </remarks>
        /// <param name="mod">Your plugin.</param>
        /// <param name="name">A name for log lines. Players don't see it; for their text set <see cref="ModMapIconOptions.Title"/>.</param>
        /// <param name="position">Where, in world coordinates in metres. x and z place the icon; y only greys it on the minimap when the player is 15 m or more above or below.</param>
        /// <param name="sprite">The picture, for example from <see cref="GameSprite"/> or from <see cref="ModIcon.Sprite"/>. Null adds nothing.</param>
        /// <param name="options">Title, category, who sees it and what it follows; copied here. Null shows it to every local player, also ones who join later.</param>
        /// <returns>A handle, never null. When the icon couldn't be added, <see cref="ModMapIcon.Active"/> is false and <see cref="ModMapIcon.Error"/> says why.</returns>
        /// <example><code>
        /// private ModIcon treasure;
        ///
        /// private void Awake()
        /// {
        ///     treasure = ModIcon.FromFile(GetType().Assembly, "treasure.png");
        ///     ModWorld.Loaded += kind =&gt;
        ///     {
        ///         if (kind != WorldKind.Island) return;
        ///         var icon = ModMap.Add(this, "treasure", new Vector3(10f, 0f, 20f), treasure.Sprite,
        ///             new ModMapIconOptions { Title = "Treasure" });
        ///         if (!icon.Active) Logger.LogWarning(icon.Error);
        ///     };
        /// }
        /// </code></example>
        public static ModMapIcon Add(PluginBase mod, string name, Vector3 position, Sprite sprite, ModMapIconOptions options = null) =>
            MapFeature.Add(mod, name, position, sprite, options);

        /// <summary>
        /// One of the game's own map icons, for mods that want to match it: "present" (the wizard's missing-present icon),
        /// "waypoint" (the player's own waypoint pin) and "player" (the player marker). Case doesn't matter. Null for any other
        /// name, outside a world, or where the game hasn't loaded that icon (the present icon comes from the island's wizard
        /// tent; once found it stays available, Space included).
        /// </summary>
        public static Sprite GameSprite(string name) => MapFeature.GameSprite(name);

        // ---- the map's icons, the game's and every mod's (0.4.4) ----

        /// <summary>True when listing and filtering the map's icons work on this game version.</summary>
        public static bool EntriesAvailable => MapEntries.Ready;

        /// <summary>
        /// Every icon on the current world's map: the game's own (shops, jobs, missions, players and the rest) and every mod's,
        /// yours included. A snapshot, brought up to date at most once a frame; empty where there's no map. Read it on the
        /// main thread.
        /// </summary>
        public static IReadOnlyList<ModMapEntry> Entries => MapEntries.Entries();

        /// <summary>An icon appeared on the map. Raised on the main thread, within half a second.</summary>
        public static event Action<ModMapEntry> EntryAdded
        {
            add => MapEntries.Subscribe(true, value, false);
            remove => MapEntries.Subscribe(false, value, false);
        }

        /// <summary>An icon left the map, or its world unloaded. Raised on the main thread.</summary>
        public static event Action<ModMapEntry> EntryRemoved
        {
            add => MapEntries.Subscribe(true, value, true);
            remove => MapEntries.Subscribe(false, value, true);
        }

        /// <summary>
        /// Hides map icons from local players, on the minimap and the full map (where they can't be tapped either). The rule
        /// gets each icon and each local player and returns true to hide it from them. It's asked once and the answer kept;
        /// it's asked again when an icon appears, when its category or sprite changes, when a local player joins, and when
        /// you call <see cref="ModMapFilter.Refresh"/>. Keep it quick and only read in it.
        /// <para>
        /// Hiding wins: an icon any mod's filter hides stays hidden, whatever the game or other filters do. Filters see every
        /// icon, mods' included (skip your own with <c>entry.ModIcon?.Mod == this</c>). Remote players never see a change.
        /// The filter lasts across worlds until you dispose it; tie it to a <see cref="ModScope"/> to end it with a world.
        /// A rule that throws ends its filter (<see cref="ModMapFilter.Error"/>, logged once) and the icons come back.
        /// </para>
        /// </summary>
        public static ModMapFilter AddFilter(PluginBase mod, string name, Func<ModMapEntry, ModPlayer, bool> hide) =>
            MapEntries.AddFilter(mod, name, hide);
    }

    /// <summary>
    /// What an icon is, for the game's per-player filters. The game hides some kinds during jobs and the tutorial. Defaults
    /// to <see cref="Gameplay"/>, which only the tutorial hides.
    /// </summary>
    public enum ModMapCategory
    {
        /// <summary>The default: never hidden by jobs.</summary>
        Gameplay = 0,
        /// <summary>Like player markers.</summary>
        Player = 1,
        /// <summary>Like job boards: hidden while the player is on a job.</summary>
        Jobs = 2,
        /// <summary>Like a job's own targets: shown only while the player is on a job.</summary>
        ActiveJob = 3,
        /// <summary>Like shops: hidden while the player is on a job.</summary>
        Shop = 4,
        /// <summary>Like the waypoint pin.</summary>
        Waypoint = 5,
        /// <summary>Like missions and the game's missing-present icons: hidden while the player is on a job.</summary>
        Mission = 6,
    }

    /// <summary>How a <see cref="ModMap"/> icon looks and who sees it. Copied when it's added.</summary>
    public sealed class ModMapIconOptions
    {
        /// <summary>Shown when a player taps the icon on the full map. With no title and no description the icon can't be tapped.</summary>
        public string Title { get; set; }

        /// <summary>Shown under the title when a player taps the icon.</summary>
        public string Description { get; set; }

        /// <summary>Which of the game's filters applies. Defaults to <see cref="ModMapCategory.Gameplay"/>.</summary>
        public ModMapCategory Category { get; set; } = ModMapCategory.Gameplay;

        /// <summary>
        /// The local players who see it at first. Null (the default): every local player, now and later. Remote players in
        /// the list are ignored (see <see cref="ModMap"/>). Change it per player afterwards with <see cref="ModMapIcon.Show"/>
        /// and <see cref="ModMapIcon.Hide"/>.
        /// </summary>
        public IEnumerable<ModPlayer> ShowTo { get; set; }

        /// <summary>
        /// Keep the icon on this object (a vehicle, an NPC). The icon ends when the object is destroyed (within half a second),
        /// and hides while the object is switched off. Null (the default): the icon stays where it was put.
        /// </summary>
        public Transform Follow { get; set; }

        /// <summary>
        /// Pin the icon to the minimap's edge when it's out of range, as the game does for the waypoint. Off by default, as for
        /// the game's other icons: with many icons the edge fills up.
        /// </summary>
        public bool ClampToMinimapEdge { get; set; }
    }

    /// <summary>A mod's map icon. Dispose it to remove it.</summary>
    public sealed class ModMapIcon : IDisposable
    {
        internal readonly Sprite Sprite;
        internal readonly string Title, Description;
        internal readonly bool Clamp;
        internal readonly bool AllLocal;
        internal readonly HashSet<ModPlayer> Shown = new HashSet<ModPlayer>();
        internal readonly HashSet<ModPlayer> Hidden = new HashSet<ModPlayer>();
        internal Transform FollowTarget;
        internal bool FollowShown;     // the followed object was active at the last check
        internal Vector3 Where;
        internal GameObject Go;        // the game's icon object, once there's a map to put it on
        internal Component Icon;       // its MinimapIcon
        internal bool Built;           // Go was made: if it's gone now, something destroyed it (the followed object)
        internal bool Added;

        internal ModMapIcon(PluginBase mod, string name, Vector3 position, Sprite sprite, ModMapIconOptions o)
        {
            Mod = mod; Name = name ?? ""; Where = position; Sprite = sprite;
            Title = o.Title; Description = o.Description; Category = o.Category; Clamp = o.ClampToMinimapEdge;
            FollowTarget = o.Follow;
            AllLocal = o.ShowTo == null;   // the list itself is read by MapFeature.Add, inside a try
        }

        /// <summary>The mod that added it.</summary>
        public PluginBase Mod { get; }

        /// <summary>The name it was added with (used in its log lines).</summary>
        public string Name { get; }

        /// <summary>Its category, from the options.</summary>
        public ModMapCategory Category { get; }

        /// <summary>True until disposed, the world unloads, or the object it follows is destroyed. False from the start when it couldn't be added (see <see cref="Error"/>).</summary>
        public bool Active => Added;

        /// <summary>Why it doesn't work, or null.</summary>
        public string Error { get; internal set; }

        /// <summary>
        /// Where it is. Setting it moves the icon, and stops following an object. While it follows one, this reads that
        /// object's position.
        /// </summary>
        public Vector3 Position
        {
            get => MapFeature.PositionOf(this);
            set => MapFeature.Move(this, value);
        }

        /// <summary>
        /// Shows it to this local player. Returns false, and does nothing, for a remote player (see <see cref="ModMap"/>), for
        /// null, and once the icon has ended.
        /// </summary>
        public bool Show(ModPlayer player) => MapFeature.SetShown(this, player, true);

        /// <summary>Hides it from this local player. Returns false for a remote player, for null, and once the icon has ended.</summary>
        public bool Hide(ModPlayer player) => MapFeature.SetShown(this, player, false);

        /// <summary>Whether this local player sees it (when the game's filters allow its category). False for remote players.</summary>
        public bool IsShownTo(ModPlayer player) => MapFeature.IsShownTo(this, player);

        /// <summary>Removes it. Safe to call more than once.</summary>
        public void Dispose()
        {
            if (!Added) return;
            MapFeature.Remove(this);
        }

        /// <inheritdoc/>
        public override string ToString() => $"{Callbacks.Name(Mod)} {Name} ({(Active ? "on" : "off")}{(Error != null ? ": " + Error : "")})";
    }
}
