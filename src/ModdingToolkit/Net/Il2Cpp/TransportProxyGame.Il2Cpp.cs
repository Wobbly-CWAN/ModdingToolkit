// Game Pass: the toolkit's network manager isn't there yet (it needs an injected GameCoreNetworkManager subclass, a later
// phase of D97). The same members as Net/Mono/TransportProxyGame.Mono.cs; Install says why, and nothing else is called while
// TransportProxy.Off is set.
namespace ModdingToolkit
{
    internal static class TransportProxyGame
    {
        internal static string Install()
            => "Game Pass keeps the game's own network manager for now; the toolkit's runs on the Steam exe (Wobbly Life.exe) only";

        internal static bool IsOurs() => false;
        internal static TransportProxy.Mode CurrentMode() => TransportProxy.Mode.Native;
        internal static string SetMode(TransportProxy.Mode mode, string why) => "not on Game Pass";
        internal static string Describe() => "type=none";
        internal static string InviteForTest() => "not on Game Pass";
        internal static bool InvitePatched() => false;
    }
}
