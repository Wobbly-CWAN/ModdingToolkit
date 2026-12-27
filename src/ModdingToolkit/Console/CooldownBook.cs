using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>
    /// When each player may run each command again. A call with no player has its own entry, apart from player 0's.
    /// No Unity types: NetLayerTests links this file.
    /// </summary>
    internal sealed class CooldownBook
    {
        private readonly Dictionary<(uint? Player, string Command), float> next = new Dictionary<(uint? Player, string Command), float>();

        /// <summary>
        /// True when the command may run now, and then its cooldown starts. False while it's still cooling down, with the
        /// seconds left in <paramref name="wait"/>.
        /// </summary>
        internal bool Take(uint? player, string command, float now, float cooldown, out float wait)
        {
            var key = (player, command.ToLowerInvariant());
            if (next.TryGetValue(key, out var at) && now < at) { wait = at - now; return false; }
            next[key] = now + cooldown;
            wait = 0f;
            return true;
        }

        internal void Clear() => next.Clear();
    }
}
