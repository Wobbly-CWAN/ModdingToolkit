using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// What an icon on the map is, as the toolkit reads it. <see cref="Other"/> when it can't tell. More kinds may be added in
    /// later versions, so treat unknown values like <see cref="Other"/>. For finer choices use <see cref="ModMapEntry.GameId"/>.
    /// </summary>
    public enum ModMapIconKind
    {
        /// <summary>Not one of the kinds below.</summary>
        Other = 0,
        /// <summary>Added by a mod through <see cref="ModMap.Add"/>; see <see cref="ModMapEntry.ModIcon"/>.</summary>
        Mod,
        /// <summary>A player's marker, local or remote.</summary>
        Player,
        /// <summary>A waypoint a player set.</summary>
        Waypoint,
        /// <summary>A vehicle: a player's personal vehicle, the train.</summary>
        Vehicle,
        /// <summary>A house a local player owns.</summary>
        House,
        /// <summary>A house or mansion for sale.</summary>
        HouseForSale,
        /// <summary>A shop: clothes, hair, dye, pets, vehicles, repairs, paint, parachutes and the like.</summary>
        Shop,
        /// <summary>A cash machine.</summary>
        Atm,
        /// <summary>A wardrobe in a house.</summary>
        Wardrobe,
        /// <summary>Where a job starts: a job office, a race, a treasure hunt.</summary>
        Job,
        /// <summary>The current job's targets (deliveries, pick-ups and the like), shown only during the job.</summary>
        ActiveJob,
        /// <summary>A mission marker or a mission's area circle.</summary>
        Mission,
        /// <summary>A present to find.</summary>
        Present,
        /// <summary>A treasure dig area.</summary>
        Treasure,
        /// <summary>A pet.</summary>
        Pet,
        /// <summary>The museum.</summary>
        Museum,
        /// <summary>A way to another place, such as the rocket to Space.</summary>
        Travel,
    }

    /// <summary>
    /// One icon on the current world's map, the game's own or a mod's (<see cref="ModMap.Entries"/>). The same object stands
    /// for the icon as long as it's on the map; <see cref="Active"/> turns false once it's gone. Read it on the main thread.
    /// </summary>
    public sealed class ModMapEntry
    {
        internal readonly Component Icon;
        internal readonly GameObject Go;
        internal int GameCategory;                  // the game's MinimapCategory flags
        internal Texture Texture; internal Vector4 SpriteUv;
        internal Sprite SpriteRef;
        internal ModMapIconKind KindValue;
        internal string GameIdValue, KeyValue;
        internal ModMapIcon ModIconValue;
        internal bool Live = true, Announced;
        internal int HiddenLocal;                   // bit n: hidden from local player id n
        internal int GameHideMask;                  // the same, as the game's PlayerVisibility bits
        internal bool AllHidden;                    // every current local player is hidden
        internal readonly Dictionary<ModMapFilter, int> ByFilter = new Dictionary<ModMapFilter, int>();

        internal ModMapEntry(Component icon) { Icon = icon; Go = icon.gameObject; }

        /// <summary>True while the icon is on the map.</summary>
        public bool Active => Live && Icon != null;

        /// <summary>The icon's category. An icon in several categories (the train) gives the first of them in
        /// <see cref="ModMapCategory"/>'s order; <see cref="InCategory"/> answers for each.</summary>
        public ModMapCategory Category => MapEntries.PrimaryCategory(GameCategory);

        /// <summary>True when the icon is in that category (the game shows an icon when any of its categories is shown).</summary>
        public bool InCategory(ModMapCategory category) => MapEntries.InCategory(GameCategory, category);

        /// <summary>What the toolkit reads the icon as.</summary>
        public ModMapIconKind Kind => KindValue;

        /// <summary>
        /// The game's own name for what the icon is: its map-popup asset without the "_MinimapIconMapInfoData" ending
        /// (<c>Atm</c>, <c>Taxi_Job</c>, <c>HouseForSale</c>), else its sprite without the "Minimap Icons_" start. It comes
        /// from the game's data, so a game update can rename it. Null for mod icons.
        /// </summary>
        public string GameId => GameIdValue;

        /// <summary>The sprite the icon draws.</summary>
        public Sprite Sprite => SpriteRef;

        /// <summary>The sprite's name, or null.</summary>
        public string SpriteName => SpriteRef != null ? SpriteRef.name : null;

        /// <summary>The title its map popup shows, in the game's language; null when the icon has no popup.</summary>
        public string Title => Active ? MapEntries.TitleOf(this) : null;

        /// <summary>
        /// An id for saving a player's choice. For icons placed in the scene (most of the island's) it stays the same across
        /// sessions on the same game version; a game update may change it. Icons the game makes while playing (players,
        /// jobs, waypoints, presents) get one too, which may differ next time.
        /// </summary>
        public string Key => KeyValue;

        /// <summary>Where the icon is in the world.</summary>
        public Vector3 Position => Active ? MapEntries.PositionOf(this) : Vector3.zero;

        /// <summary>The mod's handle when a mod added the icon through <see cref="ModMap.Add"/>; null for the game's own.</summary>
        public ModMapIcon ModIcon => ModIconValue;

        /// <summary>
        /// Whether the game alone would show the icon to that local player now: their visibility, the categories their job
        /// or the tutorial shows, and the icon's own switch. Filters aren't counted, and neither are interiors.
        /// </summary>
        public bool GameShows(ModPlayer player) => Active && player != null && player.IsLocal && MapEntries.GameShows(this, player);

        /// <summary>True when a mod's filter hides the icon from that local player.</summary>
        public bool IsFiltered(ModPlayer player) =>
            Active && player != null && player.IsLocal && player.LocalPlayerId >= 0 && player.LocalPlayerId <= 3 && (HiddenLocal & (1 << player.LocalPlayerId)) != 0;

        /// <inheritdoc/>
        public override string ToString() => $"{Kind} {GameId ?? SpriteName ?? "?"} ({Category}){(Active ? "" : ", gone")}";
    }

    /// <summary>
    /// A mod's rule that hides map icons from local players (<see cref="ModMap.AddFilter"/>). Dispose it to bring the
    /// icons back.
    /// </summary>
    public sealed class ModMapFilter : IDisposable
    {
        internal readonly Func<ModMapEntry, ModPlayer, bool> Rule;
        internal bool Added;

        internal ModMapFilter(BaseUnityPlugin mod, string name, Func<ModMapEntry, ModPlayer, bool> rule)
        {
            Mod = mod; Name = string.IsNullOrEmpty(name) ? "filter" : name; Rule = rule;
        }

        /// <summary>The mod that added the filter.</summary>
        public BaseUnityPlugin Mod { get; }
        /// <summary>The name given to <see cref="ModMap.AddFilter"/>, used in log lines.</summary>
        public string Name { get; }
        /// <summary>True while the filter is in force.</summary>
        public bool Active => Added;
        /// <summary>Why the filter isn't in force: not available on this game version, or its rule threw. Null otherwise.</summary>
        public string Error { get; internal set; }

        /// <summary>
        /// Asks the rule again for every icon and local player: call it after whatever the rule reads has changed (a
        /// setting the player switched). On the main thread.
        /// </summary>
        public void Refresh() { if (Added) MapEntries.Refresh(this); }

        /// <summary>Ends the filter: the icons it hid come back.</summary>
        public void Dispose() { if (Added) MapEntries.RemoveFilter(this); }

        /// <inheritdoc/>
        public override string ToString() => $"{Callbacks.Name(Mod)} {Name} ({(Active ? "on" : "off" + (Error != null ? ": " + Error : ""))})";
    }
}
