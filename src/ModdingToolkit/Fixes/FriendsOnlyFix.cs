// The game opens every lobby to everyone and applies the player's "Friends Only" a moment later. Part A hands the manager
// that choice before the transport hosts; part B (Steam exes, Fixes/Mono) makes the new Steam lobby friends-only instead of
// public. The fix only ever closes a lobby, it never opens one.
using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;

namespace ModdingToolkit
{
    internal static class FriendsOnlyFix
    {
        private const string Name = "friends-only from the start";

        /// <summary>Steam lobbies this fix has made friends-only at creation.</summary>
        internal static int LobbiesClosed;
        private static GameField<HawkNetworkManager, HawkPublicType> publicType;
        private static bool optionsLogged;

        internal static void Init(ModdingToolkitPlugin p)
        {
            var fix = new GameFix { Id = "friendsonly", Name = Name, LabelKey = "Game fixes/FriendsOnlyFromStart", Label = "Keep strangers out of friends-only games from the start",
                OwnText = "The game's own way of opening a lobby is used until the game restarts." };
            fix.Setting = p.Config.Bind("Game fixes", "FriendsOnlyFromStart", true,
                "The game opens a friends-only game to everyone for a moment when you start hosting. This keeps it friends-only from the start. It does nothing when Friends Only isn't ticked. On by default. Switch it off to get the game's own behaviour.");
            GameFixes.FriendsOnly = fix;
            var group = ModPatches.Group(p, "game fix: " + Name, Install);
            fix.Installed = group.Active;
            if (group.Active) { ModdingToolkitPlugin.LogSource?.LogInfo($"[game fixes] {Name}: {fix.State}"); return; }
            fix.OffReason = group.Error;
            SettingsFeature.ToolkitLabels[fix.LabelKey] = fix.Label + " (off: not on this game version)";
            ModdingToolkitPlugin.LogSource?.LogWarning($"[game fixes] {Name}: off, {group.Error}. The game's own way of opening a lobby is used.");
        }

        // Both parts in one group: on Steam, half the fix would still leave the lobby public for a moment.
        internal static void Install(PatchGroup g)
        {
            var host = FriendsOnlyGame.HostTarget(g);
            publicType = new GameField<HawkNetworkManager, HawkPublicType>("publicType");
            g.Patch(host, prefix: new HarmonyMethod(typeof(FriendsOnlyFix), nameof(Prefix)));
            FriendsOnlyGame.PatchLobby(g);
        }

        private static void Prefix(object __instance)
        {
            var fix = GameFixes.FriendsOnly;
            if (fix == null || !fix.On) return;
            try { Close(__instance); }
            catch (Exception e) { Fail(e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Close(object instance)
        {
            var manager = ModInterop.As<HawkNetworkManager>(instance);
            if (manager == null || FriendsOnlyGame.Busy(manager)) return;
            var options = SaveGameManager.InstanceExists ? SaveGameManager.InstanceRaw.GetOptionsData() : null;
            if (options == null)
            {
                if (!optionsLogged) ModdingToolkitPlugin.LogSource?.LogInfo($"[game fixes] {Name}: the game's options can't be read, so nothing was changed");
                optionsLogged = true;
                return;
            }
            if (!options.bOnlyFriends || publicType[manager] != HawkPublicType.Public) return;
            manager.SetPublicType(HawkPublicType.FriendsOnly);
            if (publicType[manager] == HawkPublicType.Public)
                GameFixes.FriendsOnly.SwitchOff("the network manager didn't take friends-only", "the game changed");
            else ModdingToolkitPlugin.LogSource?.LogInfo($"[game fixes] {Name}: the game would have opened this lobby to everyone first; it starts friends-only");
        }

        /// <summary>Asked where the game would make a new Steam lobby public: true makes it friends-only instead.</summary>
        internal static bool StartsClosed(object manager)
        {
            var fix = GameFixes.FriendsOnly;
            if (fix == null || !fix.On) return false;
            try
            {
                if (!Closes(manager)) return false;
                LobbiesClosed++;
                return true;
            }
            catch (Exception e) { Fail(e); return false; }
        }

        // A lobby a client makes while joining stays the game's own.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Closes(object manager) =>
            !FriendsOnlyGame.Joining(manager) && publicType[ModInterop.As<HawkNetworkManager>(manager)] != HawkPublicType.Public;

        private static void Fail(Exception e)
        {
            var fix = GameFixes.FriendsOnly;
            if (fix.SelfOff) return;
            ModdingToolkitPlugin.LogSource?.LogError($"[game fixes] {Name}: {e}");
            fix.SwitchOff($"internal error: {e.GetType().Name}: {e.Message}", "an error, see the log");
        }
    }
}
