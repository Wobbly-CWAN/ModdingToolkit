// Game Pass: no direct IP (the toolkit refuses there), so the direct-IP section only checks the refusal and never calls these.
using System;

namespace ToolkitSelfTest
{
    internal static class StDirectIp
    {
        internal static object Transport() => null;
        internal static bool Destroyed(object o) => false;
        internal static bool Hosting() => false;
        internal static string MyName() => null;
        internal static int Connections() => -1;
        internal static bool PortTaken(int port) => false;
        internal static int FreePort() => 27015;
        internal sealed class Knock : IDisposable
        {
            internal int Packets = 0, Connected = 0, Disconnected = 0;
            internal string Reason = "";
            internal Knock(int port) => throw new NotSupportedException("no direct IP on Game Pass");
            internal void Poll() { }
            public void Dispose() { }
        }
        internal static string FakeSteamInvite() => "no Steam on Game Pass";
    }
}
