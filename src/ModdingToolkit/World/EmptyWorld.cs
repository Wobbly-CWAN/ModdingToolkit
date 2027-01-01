namespace ModdingToolkit
{
    /// <summary>The game's empty sandbox scene (<see cref="WorldKind.Empty"/>).</summary>
    internal static partial class EmptyWorld
    {
        /// <summary>The loaded scene is the empty world, on any PC, also while it loads. False when that can't be read.</summary>
        internal static bool IsHere()
        {
            try { return EmptyWorldGame.IsHere(); }
            catch { return false; }
        }
    }
}
