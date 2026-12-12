using System;

namespace ModdingToolkit
{
    /// <summary>
    /// One player in the current session, as the toolkit's menus, commands and channel see them. On every machine
    /// the local players are listed in <see cref="Net.LocalPlayers"/>; on the authority (host or offline) every
    /// player is in <see cref="Net.Players"/>. Never holds a game type in public: mods that want the game's
    /// PlayerController use <see cref="GameController"/> and cast it themselves.
    /// </summary>
    public sealed class ModPlayer : IEquatable<ModPlayer>
    {
        internal ModPlayer(object controller, int localIndex, bool isLocal, uint connectionId, int localPlayerId, string name)
        {
            GameController = controller; LocalIndex = localIndex; IsLocal = isLocal;
            ConnectionId = connectionId; LocalPlayerId = localPlayerId; Name = name ?? "";
        }

        /// <summary>The game's PlayerController, typed object so toolkit-only mods don't need the game DLLs.</summary>
        public object GameController { get; }

        /// <summary>0 for the first local player on this PC, 1 for the second split-screen player, and so on; -1 for remote players.</summary>
        public int LocalIndex { get; }

        /// <summary>True when this player plays on this PC.</summary>
        public bool IsLocal { get; }

        /// <summary>The first local player on this PC (the one who started the game).</summary>
        public bool IsPrimary => IsLocal && LocalIndex == 0;

        /// <summary>True for the primary player on the authority machine: the one person allowed to change host rules.</summary>
        public bool CanChangeHostRules => IsPrimary && Net.IsAuthority;

        /// <summary>Display name, as the game shows it.</summary>
        public string Name { get; }

        /// <summary>The game's connection id of this player's machine. Players on one PC share it.</summary>
        public uint ConnectionId { get; }

        /// <summary>The game's local player id on that machine.</summary>
        public int LocalPlayerId { get; }

        /// <summary>Stable for the session: "connection:localPlayerId". Key per-player state on this, never on LocalIndex.</summary>
        public string Id => ConnectionId + ":" + LocalPlayerId;

        /// <summary>False once the game has destroyed this player's controller (left, dropped out, scene change).</summary>
        public bool IsValid => GameController is UnityEngine.Object o && o != null;

        public bool Equals(ModPlayer other) => other != null && other.ConnectionId == ConnectionId && other.LocalPlayerId == LocalPlayerId;
        public override bool Equals(object obj) => Equals(obj as ModPlayer);
        public override int GetHashCode() => unchecked((int)ConnectionId * 31 + LocalPlayerId);
        public override string ToString() => $"{Name} ({Id}{(IsLocal ? ", local " + LocalIndex : "")})";
    }
}
