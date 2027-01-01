using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The per-world cheats switch: the bool setting Cheats.On in the toolkit's own per-world file, beside the achievements
    /// mark. The host (or offline play) changes it; clients get the host's value with the other per-world settings.
    /// </summary>
    internal static class CheatsSwitch
    {
        // Shown by the Mods window dialog (Turn on / Cancel) and by config; the console adds how to confirm by typing.
        private const string Warning = "Turning cheats on switches achievements off in this world for good, even if you turn cheats off later. The world is backed up first.";
        private const string ConsoleConfirm = Warning + " Type cheats confirm to go ahead.";

        /// <summary>How long cheats confirm stays valid, in seconds.</summary>
        internal static float ConfirmSeconds = 60f;

        private static ModdingToolkitPlugin toolkit;
        private static WorldConfigFile file;
        private static WorldSetting<bool> cheatsOn;
        private static bool lastRaised;
        private static int worldLoadCount;

        private sealed class Pending { internal uint Actor; internal string Name; internal int Slot, Load; internal float Until; }
        private static Pending pending;

        private static readonly List<WorldConfigFile> Switches = new List<WorldConfigFile>();   // UseCheatsSwitch mods
        internal static bool CarryPending;

        internal static bool On => cheatsOn != null && file.IsLoaded && cheatsOn.Value;
        internal static event Action Changed;

        /// <summary>What switching on asks first in a world that still earns achievements; null when there is nothing to ask.</summary>
        internal static string ConfirmTextNow => Achievements.Available && !Achievements.OffInThisWorld ? Warning : null;

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[cheats] " + s);

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!NetFeature.Ready) throw new InvalidOperationException("the network feature is off, so the per-world file can't load");
            toolkit = plugin;
            file = WorldConfig.For(plugin);
            var setting = file.Bind("Cheats", "On", false, "Whether cheats are on in this world (console: cheats on, cheats off). Set by the toolkit only.");
            setting.ReadOnly = true;   // config shows it, never writes it: the confirm can't be skipped
            setting.Changed += _ => RaiseIfChanged();
            file.WorldChanged += () => { worldLoadCount++; CarryPending = true; RaiseIfChanged(); };
            cheatsOn = setting;
            Changed += PermissionsFeature.MarkDirty;
            WorldFeature.SettingSet += OnSettingSet;
            DebugScreen.AddSection(plugin, "Cheats", () => new[] { "cheats: " + (On ? "on" : "off") });
        }

        private static void RaiseIfChanged()
        {
            bool on = On;
            if (on == lastRaised) return;
            lastRaised = on;
            Callbacks.Guard(null, "ModCheats.Changed", () => Changed?.Invoke());
        }

        /// <summary>Switches cheats in the loaded world. On the authority only; the only writer of the setting.</summary>
        internal static bool SetOn(bool on, string why)
        {
            if (cheatsOn == null || !file.CanEdit) return false;
            if (on && Achievements.Available && !Achievements.OffInThisWorld)
                Achievements.SwitchOffInThisWorld(toolkit, "cheats were turned on");   // backs the slot up first
            cheatsOn.Value = on;
            pending = null;
            // Write-through: each switch mod's own Toolkit.Active says the same, for clients with an older version of the mod.
            foreach (var f in Switches.ToArray())
                if (f.IsLoaded && f.Activation.Value != on) f.Activation.Value = on;
            Log((on ? "on" : "off") + " in this world (" + why + ")");
            return true;
        }

        /// <summary>For tests: the toolkit's per-world achievements mark, in the same file.</summary>
        internal static WorldSetting<string> MarkSetting => file.Bind("Achievements", "OffBy", "", "");

        /// <summary>For tests: the value alone, without the write-through or the mark.</summary>
        internal static void SetRaw(bool on) { if (cheatsOn != null && file.CanEdit) cheatsOn.Value = on; }

        /// <summary>A mod called UseCheatsSwitch. Safe when the cheats switch is off.</summary>
        internal static void Register(WorldConfigFile f)
        {
            if (!Switches.Contains(f)) Switches.Add(f);
        }

        // A mod's switch was flipped by its code, the Mods window or config: the cheats switch follows.
        private static void OnSettingSet(IWorldSetting s)
        {
            PermissionsFeature.MarkDirty();
            if (!NetFeature.IsAuthority()) return;
            var f = s.File;
            if (!Switches.Contains(f) || !ReferenceEquals(s, f.Activation)) return;
            bool value = f.Activation.Value;
            if (value != On) SetOn(value, Callbacks.Name(f.Owner) + "'s switch");
        }

        /// <summary>Every frame: once per world load on the authority, a switch that was on before the toolkit had this one carries over.</summary>
        internal static void Tick()
        {
            if (!CarryPending || cheatsOn == null) return;
            if (NetFeature.IsOnlineClient()) { CarryPending = false; return; }
            if (!NetFeature.IsAuthority() || !file.CanEdit) return;   // waits in the empty world
            foreach (var f in Switches) if (!f.IsLoaded) return;
            CarryPending = false;
            if (!On)
            {
                foreach (var f in Switches)
                {
                    if (!f.Activation.Value) continue;
                    var name = Callbacks.Name(f.Owner);
                    bool markedByAnother = MarkedByAnother(f.Owner);
                    if (!SetOn(true, "carried over from " + name + "'s switch")) return;
                    Log("cheats carried over from " + name + "'s switch" + (markedByAnother
                        ? "; this world was already marked, so if cheats off was typed while " + name + " was uninstalled, this is its old switch"
                        : ""));
                    break;
                }
            }
            if (On)
                foreach (var f in Switches.ToArray())
                    if (!f.Activation.Value) f.Activation.Value = true;
        }

        private static bool MarkedByAnother(PluginBase mod)
        {
            string guid;
            try { guid = mod.Info.Metadata.GUID; } catch { return false; }
            foreach (var entry in Achievements.OffReason.Split(new[] { "; " }, StringSplitOptions.RemoveEmptyEntries))
                if (!entry.StartsWith(guid + ":", StringComparison.Ordinal)) return true;
            return false;
        }

        // ---- the cheats command ----

        private const string CannotSwitch = "Cheats can't be switched on this game version (see the log).";

        internal static void Command(ConsoleCall c)
        {
            var word = c.Words.Count > 0 ? c.Words[0].ToLowerInvariant() : null;
            if (word == null && !c.Confirmed) { State(c); return; }
            if (word != null && word != "on" && word != "off" && word != "confirm") { c.Error("Use: cheats, cheats on, cheats confirm or cheats off."); return; }

            if (cheatsOn == null) { c.Error(CannotSwitch); return; }
            if (c.ForwardToHost()) return;
            if (file == null || !file.CanEdit) { c.Error("Cheats are switched per world: load a world first."); return; }
            if (!c.Require("moddingtoolkit.cheats")) return;

            if (word == "off")
            {
                pending = null;
                if (!On) { c.Reply("Cheats are already off in this world."); return; }
                if (!SetOn(false, "cheats off by " + c.Player.Name)) return;
                c.Reply("Cheats are off in this world." + (Achievements.OffInThisWorld ? " Achievements stay off here (the mark is for good)." : ""));
                return;
            }
            if (word == "on")
            {
                if (On) { c.Reply(AlreadyOn); return; }
                if (!Achievements.Available || Achievements.OffInThisWorld || c.Confirmed) { TurnOn(c); return; }
                pending = new Pending { Actor = c.Player.NetworkId, Name = c.Player.Name, Slot = file.Slot, Load = worldLoadCount, Until = Time.unscaledTime + ConfirmSeconds };
                c.Reply(ConsoleConfirm);
                return;
            }

            // confirm
            if (On) { pending = null; c.Reply(AlreadyOn); return; }
            if (pending == null) { c.Error("Nothing to confirm: type cheats on first."); return; }
            if (pending.Slot != file.Slot || pending.Load != worldLoadCount || Time.unscaledTime > pending.Until)
            {
                pending = null;
                c.Error("That was too long ago or in another world: type cheats on again.");
                return;
            }
            if (pending.Actor != c.Player.NetworkId) { c.Error("cheats confirm must come from " + pending.Name + ", who typed cheats on."); return; }
            TurnOn(c);
        }

        private static void TurnOn(ConsoleCall c)
        {
            pending = null;
            bool marked = Achievements.OffInThisWorld;
            if (!SetOn(true, "cheats on by " + c.Player.Name)) return;
            var mode = GameModeFeature.State;
            var reply = mode == null ? "Cheats are on in this world." : GameModeTexts.CheatsOnLater(mode.Name);
            if (!Achievements.Available) reply += " This game version's achievements can't be blocked, so they're left alone.";
            else if (!marked && Achievements.OffInThisWorld) reply += " Achievements are off here for good; the world was backed up first.";
            c.Reply(reply);
        }

        private static string AlreadyOn
        {
            get
            {
                var mode = GameModeFeature.State;
                return mode == null ? "Cheats are already on in this world." : GameModeTexts.CheatsOnLater(mode.Name);
            }
        }

        private static void State(ConsoleCall c)
        {
            if (cheatsOn == null) { c.Error(CannotSwitch); return; }
            var mode = GameModeFeature.State;
            bool joined = Net.IsOnlineClient;
            if (file == null || !file.IsLoaded)
            {
                // The mode's line and nothing else: the lines per player need the host's settings.
                if (joined && mode != null) { c.Reply(GameModeTexts.CheatsOff(mode.Name)); return; }
                if (Net.IsOnlineClient && c.Player != null)
                {
                    var can = ModPermissions.Can(c.Player, "moddingtoolkit.money");
                    if (can.State != ModPermissionState.Yes && PermissionsFeature.IsHostReason(can.Reason)) { c.Reply(can.Reason); return; }
                }
                c.Reply("Cheats are switched per world: load a world first.");
                return;
            }
            var host = joined ? " (the host's setting)" : "";
            var marked = Achievements.OffInThisWorld ? " Achievements are off here for good (" + Achievements.OffReason + ")." : "";
            var line = On
                ? "Cheats are on in this world" + host + "." + marked
                : "Cheats are off in this world" + host + ". The host's player 1 turns them on with cheats on.";
            if (mode != null)
                line = joined ? GameModeTexts.CheatsOff(mode.Name)
                    : On ? GameModeTexts.CheatsOnHost(mode.Name, mode.OwnerName) + marked
                    : line + " " + GameModeTexts.RunningLine(mode.Name, mode.OwnerName);
            c.Reply(line);
            foreach (var p in Net.LocalPlayers)
            {
                var parts = new List<string>();
                foreach (var cap in PermissionsFeature.Declared)
                {
                    var a = ModPermissions.Can(p, cap.Name);
                    parts.Add(cap.Label + (a.State == ModPermissionState.Yes ? " yes" : a.State == ModPermissionState.No ? " no (" + a.Reason + ")" : " waiting for the host"));
                }
                c.Reply(p.Name + " (p" + (p.LocalIndex + 1) + "): " + string.Join("; ", parts.ToArray()));
            }
        }
    }
}
