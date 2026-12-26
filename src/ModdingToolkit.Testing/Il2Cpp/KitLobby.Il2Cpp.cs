// Game Pass build of the kit's lobby privacy: there's no Steam lobby on Game Pass, so there's nothing to replace.
// Mono/KitLobby.Mono.cs has the same names for the Steam exe and the Crossplay exe.
namespace ModdingToolkit.Testing
{
    internal static class KitLobby
    {
        /// <summary>Always 0: no Steam lobby is made here.</summary>
        internal static int Closed => 0;

        internal static string Close() => null;
    }
}
