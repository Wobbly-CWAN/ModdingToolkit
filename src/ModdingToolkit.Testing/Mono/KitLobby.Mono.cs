// Steam build of the kit's lobby privacy (SelfTestPlugin.Eos.cs): the game always makes a new Steam lobby public in
// SteamP2PNetworkManager.OnLobbyCreated (hosting on both exes, and the carrier lobby a Crossplay client makes to join), so
// that call becomes SetFriendsOnly. Il2Cpp/KitLobby.Il2Cpp.cs has the same names for Game Pass, which has no Steam lobby.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace ModdingToolkit.Testing
{
    internal static class KitLobby
    {
        /// <summary>How many lobbies the replaced call has made friends-only in this process.</summary>
        internal static int Closed;
        private static bool _patched;

        private static void Note() => Closed++;

        /// <summary>Makes every Steam lobby from now on friends-only at creation. Null when it does, else why it can't.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Close()
        {
            if (_patched) return null;
            try
            {
                var type = AccessTools.TypeByName("SteamP2PNetworkManager");
                var target = type == null ? null : AccessTools.DeclaredMethod(type, "OnLobbyCreated");
                if (target == null) return "SteamP2PNetworkManager.OnLobbyCreated isn't there";
                // Last: HostTools' transpiler on the same method wants to find the one SetPublic first, and keeps it in a branch.
                var transpiler = new HarmonyMethod(typeof(KitLobby), nameof(LobbyCreatedTranspiler)) { priority = Priority.Last };
#pragma warning disable CWAN002   // Steam (Mono) only
                new Harmony("cwan.moddingtoolkit.testing.lobby").Patch(target, transpiler: transpiler);
#pragma warning restore CWAN002
                _patched = true;
                return null;
            }
            catch (Exception e) { return e.GetBaseException().Message; }
        }

        // lobby.SetPublic() -> lobby.SetFriendsOnly(); Note()
        private static IEnumerable<CodeInstruction> LobbyCreatedTranspiler(IEnumerable<CodeInstruction> code)
        {
            var list = new List<CodeInstruction>();
            int found = 0;
            foreach (var c in code)
            {
                list.Add(c);
                if (!(c.operand is MethodInfo m) || m.Name != "SetPublic" || m.DeclaringType?.Name != "Lobby") continue;
                found++;
                c.operand = AccessTools.Method(m.DeclaringType, "SetFriendsOnly") ?? throw new MissingMethodException("Lobby.SetFriendsOnly");
                list.Add(new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(KitLobby), nameof(Note))));
            }
            if (found != 1) throw new InvalidOperationException($"OnLobbyCreated has {found} SetPublic calls, expected 1");
            return list;
        }
    }
}
