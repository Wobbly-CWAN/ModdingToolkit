using System;
using System.Text;
using BepInEx.Bootstrap;

namespace ModdingToolkit
{
    /// <summary>The toolkit's own console commands: pos, mods, scene, slot, net, debug, config (help is replaced in ConsoleFeature).</summary>
    internal static class BuiltinCommands
    {
        internal static void Register(ModdingToolkitPlugin p)
        {
            ConsoleFeature.Add(p, "pos", "Prints the player's position and a tp line (add p2..p4 for another local player)", Pos);
            ConsoleFeature.Add(p, "mods", "Lists the loaded BepInEx plugins", Mods);
            ConsoleFeature.Add(p, "scene", "Prints the load scene, Unity scene and gamemode", Scene);
            ConsoleFeature.Add(p, "slot", "Prints the active save slot", Slot);
            ConsoleFeature.Add(p, "net", "Prints the session and its players", NetInfo);
            ConsoleFeature.Add(p, "debug", "Shows or hides the debug screen (debug on|off)", Debug);
            ConfigCommand.Register(p);
            ConsoleFeature.AddWords(p, "cheats", "cheats shows whether cheats are on in this world and what you may do; cheats on, cheats confirm and cheats off switch them (the host's player 1).", CheatsSwitch.Command, forwardable: true);
            MoneyCommand.Register(p);
            GameFixes.RegisterCommand(p);
            PipelinePage.RegisterCommand(p);
            BindsFeature.Register(p);
        }

        private static void Pos(ConsoleCall c)
        {
            if (c.Player == null) { c.Error("No player in the world yet"); return; }
            string pos = DebugInfo.Safe("cmd-pos", () => DebugInfo.TpLine(c.Player.GameController));
            if (pos == null) c.Error("Player has no character"); else c.Reply(pos);
        }

        private static void Mods(ConsoleCall c)
        {
            var sb = new StringBuilder();
            int n = 0;
            foreach (var kv in PluginTable.ByGuid)
            {
                var m = kv.Value.Metadata;
                bool toolkit = kv.Value.Instance is ToolkitMod;
                sb.Append("\n  ").Append(m.Name).Append(' ').Append(m.Version).Append("  ").Append(m.GUID).Append(toolkit ? "  (ToolkitMod)" : "");
                if (PluginTable.Instance(kv.Value) != null)
                    foreach (var g in ModPatches.Of(PluginTable.Instance(kv.Value)))
                        if (!g.Active) sb.Append("\n      off: ").Append(g.FullName).Append(" (").Append(g.Error).Append(')');
                n++;
            }
            c.Reply(n + " plugins:" + sb);
        }

        private static void Scene(ConsoleCall c)
        {
            c.Reply(DebugInfo.Safe("cmd-scene", DebugInfo.LoadSceneText) ?? "scene unknown");
            c.Reply(DebugInfo.Safe("cmd-gamemode", () => DebugInfo.GamemodeText()) ?? "gamemode unknown");
            c.Reply(ModWorld.Available ? $"ModWorld: {ModWorld.Kind}, free roam {ModWorld.IsFreeRoam}, freemode {ModWorld.IsFreemode}, save slot {ModWorld.SaveSlot}" : "ModWorld: off on this game version");
        }

        private static void Slot(ConsoleCall c) => c.Reply(DebugInfo.Safe("cmd-slot", DebugInfo.SaveSlotText) ?? "save slot unknown");

        private static void NetInfo(ConsoleCall c)
        {
            c.Reply(DebugInfo.SessionText());
            foreach (var p in Net.Players) c.Reply("  " + p);
            if (Net.IsOnlineClient) c.Reply("host has ModdingToolkit: " + Net.HostToolkit);
            foreach (var peer in Net.Peers) c.Reply("  peer " + peer + ", mods " + peer.ModVersions.Count);
        }

        private static void Debug(ConsoleCall c)
        {
            if (c.Args.Count > 0)
            {
                var a = c.Args[0].ToLowerInvariant();
                if (a == "on" || a == "1" || a == "true") DebugFeature.Visible = true;
                else if (a == "off" || a == "0" || a == "false") DebugFeature.Visible = false;
                else { c.Error("Use: debug, debug on or debug off"); return; }
            }
            else DebugFeature.Visible = !DebugFeature.Visible;
            c.Reply("debug screen " + (DebugFeature.Visible ? "on" : "off"));
        }
    }
}
