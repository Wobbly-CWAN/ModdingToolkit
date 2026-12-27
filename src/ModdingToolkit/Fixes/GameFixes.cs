// Fixes to the game itself (D116): few, each with its own setting and self-off.
using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;

namespace ModdingToolkit
{
    internal sealed class GameFix
    {
        internal string Id, Name, LabelKey, Label;
        internal ConfigEntry<bool> Setting;
        internal bool Installed, SelfOff;
        internal string OffReason;
        /// <summary>What applies again once the fix has switched itself off: the warning ends with it.</summary>
        internal string OwnText;
        /// <summary>Why this edition of the game has no use for the fix, or null.</summary>
        internal string NotNeeded;

        internal bool On => Setting != null && Setting.Value && Installed && !SelfOff;

        internal string State => NotNeeded != null ? "not needed: " + NotNeeded : SelfOff || (Setting.Value && !Installed) ? "off: " + OffReason : Setting.Value ? "on" : "off (setting)";

        internal void SwitchOff(string reason, string labelNote)
        {
            SelfOff = true;
            OffReason = reason;
            SettingsFeature.ToolkitLabels[LabelKey] = Label + " (off: " + labelNote + ")";
            ModdingToolkitPlugin.LogSource?.LogWarning($"[game fixes] {Name}: off, {reason}. {OwnText}");
        }

        internal void ClearSelfOff()
        {
            SelfOff = false;
            if (Installed) OffReason = null;
            SettingsFeature.ToolkitLabels[LabelKey] = Label;
        }
    }

    internal static class GameFixes
    {
        internal static GameFix Camera { get; private set; }
        internal static GameFix EpicCrash { get; set; }
        internal static GameFix FriendsOnly { get; set; }

        /// <summary>The fixes there are, in the order they're listed.</summary>
        internal static IEnumerable<GameFix> All => new[] { Camera, EpicCrash, FriendsOnly }.Where(f => f != null);
        private static ModdingToolkitPlugin plugin;
        private static bool cameraTried;

        internal static void Init(ModdingToolkitPlugin p)
        {
            plugin = p;
            const string label = "Fix the vehicle camera at high frame rates";
            Camera = new GameFix { Id = "vehiclecamera", Name = "vehicle camera", LabelKey = "Game fixes/VehicleCamera", Label = label,
                OwnText = "The game's own camera is used until the game restarts." };
            Camera.Setting = p.Config.Bind("Game fixes", "VehicleCamera", true,
                "Fixes the game's vehicle camera, which stops following the vehicle at high frame rates (at 144 fps, below about 32 mph). On by default. Switch it off to get the game's own camera.");
            Camera.Setting.SettingChanged += (s, e) => { if (Camera.Setting.Value) InstallCamera(); };
            if (Camera.Setting.Value) InstallCamera();
            // Installed whatever the switch says: their patches ask each time, so switching on later works at once.
            Start("Epic hosting crash", () => EpicHostingFix.Init(p));
            Start("friends-only from the start", () => FriendsOnlyFix.Init(p));
        }

        // Each on its own, so one that fails can't take another down.
        private static void Start(string name, Action init)
        {
            try { init(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning($"[game fixes] {name}: off, {e.GetType().Name}: {e.Message}"); }
        }

        private static void InstallCamera()
        {
            if (cameraTried) return;
            cameraTried = true;
            var group = ModPatches.Group(plugin, "game fix: vehicle camera", VehicleCameraFix.Install);
            Camera.Installed = group.Active;
            if (group.Active) return;
            Camera.OffReason = group.Error;
            SettingsFeature.ToolkitLabels[Camera.LabelKey] = Camera.Label + " (off: not on this game version)";
            ModdingToolkitPlugin.LogSource?.LogWarning($"[game fixes] {Camera.Name}: off, {group.Error}. The game's own camera is used.");
        }

        internal static GameFix Find(string id) => All.FirstOrDefault(f => string.Equals(id, f.Id, StringComparison.OrdinalIgnoreCase));

        internal static IEnumerable<string> Lines()
        {
            foreach (var f in All) yield return f.Name + ": " + f.State;
        }

        internal static void RegisterCommand(ModdingToolkitPlugin p) =>
            ConsoleFeature.Add(p, "fixes", "Lists the toolkit's fixes to the game (fixes <name> on|off)", Command);

        private static void Command(ConsoleCall c)
        {
            if (Camera == null) { c.Error("Game fixes aren't available on this game version"); return; }
            if (c.Args.Count == 0)
            {
                foreach (var line in Lines()) c.Reply(line);
                return;
            }
            var fix = Find(c.Args[0]);
            string value = c.Args.Count == 2 ? c.Args[1].ToLowerInvariant() : null;
            if (fix == null || (value != "on" && value != "off")) { c.Error("Use: fixes, or fixes vehiclecamera|epiccrash|friendsonly on|off"); return; }
            fix.Setting.Value = value == "on";
            // Logged every time, changed or not: test tools count these lines.
            ModdingToolkitPlugin.LogSource?.LogInfo($"[game fixes] {fix.Name}: {value} (console)");
            c.Reply(fix.Name + ": " + fix.State);
        }
    }
}
