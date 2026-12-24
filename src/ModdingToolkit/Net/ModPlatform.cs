// No Unity or game types: the offline tests compile this file.
using System;

namespace ModdingToolkit
{
    /// <summary>
    /// Which kind of ID <see cref="ModPlayer.PlatformId"/> is. The numbers and names never change in a later version, and a new
    /// value comes only for a new transport. Anything learned later about the account behind an ID (such as the Steam or Xbox
    /// account behind an Epic ID) comes as a new member, never as a different Platform or Id, so stored IDs (ban lists) keep matching.
    /// </summary>
    public enum ModPlatform { Unknown = 0, Steam = 1, Epic = 2, DirectIp = 3 }

    /// <summary>
    /// A machine's ID as its network transport carries it (Steam ID, Epic product user ID, IP address). Split-screen players share
    /// their machine's. For a given transport the Id text never changes in a later version: a Steam ID in decimal, an Epic ID as
    /// EOS prints it, an IP address normalised (IPv4-mapped IPv6 as IPv4, no port, no scope). ToString never shows the ID: use
    /// <see cref="Key"/> to store one, and keep IDs out of logs and screens. Two Unknown IDs are Equal, so check
    /// <see cref="Known"/> first. Key keeps an Epic ID's case as it came: compare keys without case.
    /// </summary>
    public readonly struct ModPlatformId : IEquatable<ModPlatformId>
    {
        /// <summary>Which kind of ID this is.</summary>
        public ModPlatform Platform { get; }
        /// <summary>The ID text, or null when unknown.</summary>
        public string Id { get; }
        /// <summary>True when there is an ID.</summary>
        public bool Known => Platform != ModPlatform.Unknown && !string.IsNullOrEmpty(Id);
        /// <summary>"Steam:76561198...", "Epic:0002...", "DirectIp:10.0.0.177"; "" when unknown. Always "&lt;Platform&gt;:&lt;Id&gt;". For storing and comparing.</summary>
        public string Key => Known ? Platform + ":" + Id : "";
        /// <summary>The same kind and ID text, without case.</summary>
        public bool Equals(ModPlatformId o) => Platform == o.Platform && string.Equals(Id, o.Id, StringComparison.OrdinalIgnoreCase);
        /// <summary>The same kind and ID text, without case.</summary>
        public override bool Equals(object o) => o is ModPlatformId p && Equals(p);
        /// <summary>Matches <see cref="Equals(ModPlatformId)"/>.</summary>
        public override int GetHashCode() => Key.ToLowerInvariant().GetHashCode();
        /// <summary>"Steam ID", "Epic ID", "IP address" or "unknown": never the ID.</summary>
        public override string ToString() => IdentityRules.Describe(Known ? Platform : ModPlatform.Unknown);

        /// <summary>
        /// An ID from stored or typed text, with the same rules as the live reads (the IP normalised, the shape checked). Unknown
        /// when the text isn't a valid ID of that kind, or for ModPlatform.Unknown. Never throws.
        /// </summary>
        public static ModPlatformId From(ModPlatform platform, string id) => IdentityRules.From(platform, id);

        /// <summary>
        /// "Steam:7656...", "Epic:0002...", "DirectIp:10.0.0.5" (a <see cref="Key"/>) back into an ID: the platform name without
        /// case, then <see cref="From"/>. False, with Unknown, for anything else. Never throws.
        /// </summary>
        public static bool TryParseKey(string key, out ModPlatformId id) => IdentityRules.TryParseKey(key, out id);

        internal ModPlatformId(ModPlatform platform, string id)
        {
            bool known = platform != ModPlatform.Unknown && !string.IsNullOrEmpty(id);
            Platform = known ? platform : ModPlatform.Unknown;
            Id = known ? id : null;
        }
    }
}
