using System;

namespace ModdingToolkit
{
    /// <summary>Starts the toolkit's features. Each starts on its own: one that fails (an older game without the types it needs) is logged and off, the rest work.</summary>
    internal static class Features
    {
        internal static void Init(ModdingToolkitPlugin plugin)
        {
            // First: the game makes its network manager the first time anything asks for it, and with [Network]
            // TransportProxy on, the type must be the toolkit's by then.
            Start("transport proxy", () => TransportProxy.Init(plugin));
            Start("network", () => NetFeature.Init(plugin));
            Start("per-world settings", () => WorldFeature.Init(plugin));
            Start("world events", () => WorldEvents.Init(plugin));
            Start("physics claims", () => PhysicsFeature.Init(plugin));
            Start("vehicle pipelines", () => PipelineEngine.Init(plugin));
            Start("trips between worlds", () => TravelFeature.Init(plugin));
            Start("empty world", () => EmptyWorld.Init(plugin));
            Start("slot picture", () => SlotPicture.Init());
            Start("cameras", () => CamerasFeature.Init(plugin));
            Start("game fixes", () => GameFixes.Init(plugin));
            Start("graphics options", () => GraphicsFeature.Init(plugin));
            Start("post-processing", () => PostFxFeature.Init(plugin));
            Start("time of day", () => TimeFeature.Init(plugin));
            Start("interact", () => InteractFeature.Init(plugin));
            Start("map icons", () => MapFeature.Init(plugin));
            Start("map icon list and filters", () => MapEntries.Init(plugin));
            Start("on-screen text", () => NotifyFeature.Init(plugin));
            Start("Mods window", () => SettingsFeature.Init(plugin));
            Start("in-game mods menu", () => MenuFeature.Init(plugin));
            Start("kit windows", () => KitWindows.Install(plugin));
            Start("custom multiplayer game", () => HostSetupFeature.Init(plugin));
            Start("debug screen", () => DebugFeature.Init(plugin));
            Start("achievements switch-off", () => AchievementsFeature.Init(plugin));
            Start("game modes", () => GameModeFeature.Init(plugin));
            Start("cheats switch", () => CheatsSwitch.Init(plugin));
            Start("permissions", () => PermissionsFeature.Init(plugin));
            Start("money", () => PlayerMoney.Init(plugin));
            Start("player moves", () => PlayerMoves.Init(plugin));
            Start("saves", () => SavesFeature.Init(plugin));
            Start("console commands", () => ConsoleFeature.Init(plugin));
            Start("direct IP commands", () => DirectIpFeature.Init(plugin));
            Start("world stores", () => ModWorldStore.Init(plugin));
            Start("squares going", () => SquareWatch.Init(plugin));
            Start("world objects", () => WorldObjectsFeature.Init(plugin));
            Start("race markers", () => ModRaceMarkers.Init(RaceMarkerGame.AreaAt, Callbacks.Name,
                s => ModdingToolkitPlugin.LogSource?.LogWarning("[race markers] " + s), s => ModdingToolkitPlugin.LogSource?.LogError("[race markers] " + LogPaths.Short(s))));
            Start("fly camera", () => FlyCameraFeature.Init(plugin));
            Start("respawn places", () => RespawnFeature.Init(plugin));
            Start("hint bar", () => HintsFeature.Init());
            Start("game mode display", () => HudFeature.Init(plugin));
        }

        // Each Init is a separate method so a missing game type fails only that feature's JIT, inside this try.
        private static void Start(string name, Action init)
        {
            try { init(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource.LogWarning($"The {name} feature is off: {e.GetType().Name}: {e.Message}"); }
        }
    }
}
