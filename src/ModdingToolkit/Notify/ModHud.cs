using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// One display per player at the top of their view: a clock that counts by itself, a text, and a smaller line below.
    /// Text only, in the game's font. Main thread only. Nothing throws into the mod.
    /// </summary>
    /// <remarks>
    /// Text over 200 characters and details over 80 are cut with "…"; tags like &lt;color&gt; show as plain letters and
    /// characters the font lacks as '?'. A card without text, with both clocks, or with a number that isn't finite or is
    /// over 24 hours answers <see cref="ModSendResult.Failed"/> and what was there stays. Negative seconds count as 0.
    /// The last call wins between mods. At most 4 changes a second per player go out to another PC; of faster ones the newest
    /// is sent. A world change, the end of the session and the player's leaving take the display away: show it again in the new
    /// world. The clock at 0:00 does nothing by itself. Players without ModdingToolkit see none of it, so put nothing in it
    /// that a player needs and can't learn another way. (0.9.0)
    /// </remarks>
    public static class ModHud
    {
        /// <summary>False when this game version lacks what it draws on. Then <see cref="CanShow"/> is No and <see cref="Show"/> answers Failed.</summary>
        public static bool Available => HudFeature.Ready;

        /// <summary>
        /// Whether this player's PC can show the display. Ask before the first <see cref="Show"/> and again while it is up:
        /// a PC that stops answering turns from Yes to No, and back to Yes when it answers again.
        /// The card comes back by itself then; call Clear if it shouldn't.
        /// </summary>
        public static ModHudReach CanShow(ModPlayer player) => HudFeature.CanShow(player);

        /// <summary>
        /// Shows the card, or replaces what this player has.
        /// Calling it again with the same text and the seconds that are left (or passed) at that moment changes nothing, so a
        /// loop may call it. A fixed number of seconds starts the clock again at each call.
        /// Host: any player. Joined PC or offline: this PC's players only.
        /// RanHere: a local player. Queued: on its way to another PC; the toolkit repeats it until that PC answers.
        /// Failed: also a local player the display can't be drawn for, as <see cref="CanShow"/> says.
        /// </summary>
        public static ModSendResult Show(PluginBase mod, ModPlayer player, ModHudCard card) => HudFeature.Show(mod, player, card);

        /// <summary>Takes this mod's card away. Another mod's card stays.</summary>
        public static ModSendResult Clear(PluginBase mod, ModPlayer player) => HudFeature.Clear(mod, player);
    }

    /// <summary>What <see cref="ModHud.Show"/> puts up. Copied when it's shown. (0.9.0)</summary>
    public sealed class ModHudCard
    {
        /// <summary>The text beside the clock, up to 200 characters, needed; line breaks become spaces.</summary>
        public string Text { get; set; }

        /// <summary>The smaller line below, up to 80 characters, or null.</summary>
        public string Details { get; set; }

        /// <summary>A clock that counts down from here and stays at 0:00. Not together with <see cref="SecondsPassed"/>.</summary>
        public float? SecondsLeft { get; set; }

        /// <summary>A clock that counts up from here. Not together with <see cref="SecondsLeft"/>.</summary>
        public float? SecondsPassed { get; set; }
    }
}
