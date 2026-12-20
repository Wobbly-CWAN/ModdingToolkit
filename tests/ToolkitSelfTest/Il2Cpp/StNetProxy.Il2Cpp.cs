// Game Pass: the toolkit's network manager isn't there (it refuses), so the net-proxy section only checks the refusal and
// never calls these.
using System;
using System.Collections.Generic;

namespace ToolkitSelfTest
{
    internal static class StNetProxy
    {
        internal static bool SteamOnline() => false;
        internal static void Host(int slot, int port) => throw new NotSupportedException("not on Game Pass");
        internal static void WatchServerCreated(Action<bool> a) { }
        internal static void UnwatchServerCreated(Action<bool> a) { }
        internal static bool LobbyValid() => false;
        internal static int CapThroughSteamField(int cap) => -1;
        internal static int MaxPlayers() => -1;
        internal sealed class AuthKnock : IDisposable
        {
            internal int Connected = 0, Disconnected = 0, Packets = 0;
            internal string Reason = "", RejectVersion = null, Error = null;
            internal readonly List<int> Ids = new List<int>();
            internal AuthKnock(int port) => throw new NotSupportedException("not on Game Pass");
            internal bool Saw(int id) => false;
            internal void AnswerWrongly(string version) { }
            internal void Poll() { }
            public void Dispose() { }
        }
    }
}
