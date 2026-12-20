// Game Pass: no direct IP yet. The same members as Net/Mono/DirectIpGame.Mono.cs; Install says why, and DirectIpFeature
// never calls the rest (its commands refuse while Off is set).
using System;

namespace ModdingToolkit
{
    internal static class DirectIpGame
    {
        internal static bool Accepted;

        internal static string Install(ModdingToolkitPlugin plugin)
            => "Direct IP works on the Steam exe (Wobbly Life.exe) only for now; Game Pass plays over EOS.";

        private static Exception No() => new NotSupportedException("direct IP isn't available on Game Pass");

        internal static bool IsDirect() => false;
        internal static string NotOurs() => "direct IP isn't available on Game Pass";
        internal static int BindFailures() => 0;
        internal static DirectIpFeature.Spot Where(out string why) { why = "direct IP isn't available on Game Pass"; return DirectIpFeature.Spot.Busy; }
        internal static string Settled() => "direct IP isn't available on Game Pass";
        internal static string Switch(bool direct, string by, out string report) { report = null; return "direct IP isn't available on Game Pass"; }
        internal static void LeaveToMenu() => throw No();
        internal static void Disconnect() => throw No();
        internal static int CurrentSlot() => 1;
        internal static void SetActiveSlot(int slot, Action done) => throw No();
        internal static void CheckTutorial(Action yes, Action no) => throw No();
        internal static void PlayTutorialOffline() => throw No();
        internal static void SetPort(int port) => throw No();
        internal static void Host(int port, bool tutorial) => throw No();
        internal static void Join(string ip, int port) => throw No();
        internal static bool Hosting() => false;
        internal static bool InGame() => false;
        internal static void Prompt(string title, string text) { }
        internal static string Describe() => "Transport: the game's own (EOS); direct IP isn't available on Game Pass";
        internal static string Fingerprint() => "none";
    }
}
