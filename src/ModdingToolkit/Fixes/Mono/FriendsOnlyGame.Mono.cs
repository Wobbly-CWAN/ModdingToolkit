// Steam and Crossplay exe: the transport is SteamP2PNetworkManager, and OnLobbyCreated makes every new Steam lobby public.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;

namespace ModdingToolkit
{
    internal static class FriendsOnlyGame
    {
        private static FieldInfo joining;   // the Crossplay exe's only
        private static int lobbyCalls;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static MethodBase HostTarget(PatchGroup g) =>
            g.Need(AccessTools.DeclaredMethod(typeof(SteamP2PNetworkManager), "HostServer", new[] { typeof(int) }), "SteamP2PNetworkManager.HostServer(int)");

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Busy(HawkNetworkManager manager) =>
            manager.IsConnected() || manager is SteamP2PNetworkManager steam && steam.IsConnecting();

        internal static bool Joining(object manager) => joining != null && (bool)joining.GetValue(manager);

        // lobby.SetPublic() -> StartsClosed(this) ? lobby.SetFriendsOnly() : lobby.SetPublic()
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void PatchLobby(PatchGroup g)
        {
            var target = g.Need(AccessTools.DeclaredMethod(typeof(SteamP2PNetworkManager), "OnLobbyCreated"), "SteamP2PNetworkManager.OnLobbyCreated");
            var calls = PatchProcessor.GetOriginalInstructions(target).Where(IsSetPublic).ToList();
            if (calls.Count != 1) throw new InvalidOperationException($"OnLobbyCreated has {calls.Count} SetPublic calls, expected 1");
            if (FriendsOnlyCall((MethodInfo)calls[0].operand) == null) throw new MissingMethodException("Lobby", "SetFriendsOnly");
#pragma warning disable CWAN006   // Steam (Mono) only
            joining = typeof(SteamP2PNetworkManager).GetField("isJoiningLobby", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
#pragma warning restore CWAN006
            g.Check(target);
            lobbyCalls = 0;
#pragma warning disable CWAN002   // Steam (Mono) only
            g.Harmony.Patch(target, transpiler: new HarmonyMethod(typeof(FriendsOnlyGame), nameof(LobbyCreatedTranspiler)) { priority = Priority.Low });
#pragma warning restore CWAN002
            if (lobbyCalls < 1) throw new InvalidOperationException("another mod removed OnLobbyCreated's SetPublic call");
        }

        private static bool IsSetPublic(CodeInstruction c) => c.operand is MethodInfo m && m.Name == "SetPublic" && m.DeclaringType?.Name == "Lobby";

        private static MethodInfo FriendsOnlyCall(MethodInfo setPublic) => setPublic.DeclaringType.GetMethod("SetFriendsOnly", Type.EmptyTypes);

        // Never throws: Harmony runs it again whenever another mod patches the method, and a throw would fail that mod's patch.
        private static IEnumerable<CodeInstruction> LobbyCreatedTranspiler(IEnumerable<CodeInstruction> code, ILGenerator il)
        {
            var original = code.ToList();
            var list = new List<CodeInstruction>();
            int found = 0;
            try
            {
                foreach (var o in original)
                {
                    var c = new CodeInstruction(o);   // a copy: a throw part way returns the originals with their labels
                    var friendsOnly = IsSetPublic(c) ? FriendsOnlyCall((MethodInfo)c.operand) : null;
                    if (friendsOnly == null) { list.Add(c); continue; }
                    found++;
                    Label close = il.DefineLabel(), done = il.DefineLabel();
                    list.Add(new CodeInstruction(OpCodes.Ldarg_0) { labels = c.ExtractLabels() });
                    list.Add(new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(FriendsOnlyFix), nameof(FriendsOnlyFix.StartsClosed))));
                    list.Add(new CodeInstruction(OpCodes.Brtrue, close));
                    list.Add(c);
                    list.Add(new CodeInstruction(OpCodes.Br, done));
                    list.Add(new CodeInstruction(OpCodes.Call, friendsOnly) { labels = new List<Label> { close } });
                    list.Add(new CodeInstruction(OpCodes.Nop) { labels = new List<Label> { done } });
                }
                lobbyCalls = found;
                var fix = GameFixes.FriendsOnly;
                if (found == 0 && fix != null && fix.Installed && !fix.SelfOff)
                    fix.SwitchOff("another mod or a game update removed the lobby call", "see the log");
            }
            catch (Exception e)
            {
                lobbyCalls = 0;
                ModdingToolkitPlugin.LogSource?.LogError("[game fixes] friends-only from the start: " + e);
                return original;
            }
            return found == 0 ? original : list;
        }
    }
}
