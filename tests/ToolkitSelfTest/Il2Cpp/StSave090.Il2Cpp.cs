// Game Pass: the save's contents aren't read (run 1 does that on Steam); the slot's picture is read from the game's object.
using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using ModdingToolkit;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private static string _e9Picture;

        private static Dictionary<string, string> SaveContents090() => null;

        private static DateTime? SlotInfoWritten090() => null;

        private void KeepSlot090(string name) { }

        /// <summary>The picture the active slot's object holds: says whether it changed since the last call, and keeps a copy beside the
        /// screenshots. Its hash, null when there's none.</summary>
        private string SlotPicture090(string when)
        {
            try
            {
                var toolkit = typeof(Achievements).Assembly;
                var world = AccessTools.Method(toolkit.GetType("ModdingToolkit.GameWorld"), "ActiveWorld").Invoke(null, null);
                var picture = world == null ? null : AccessTools.Method(toolkit.GetType("ModdingToolkit.GameCalls"), "SlotPicture").Invoke(null, new[] { world }) as Il2CppStructArray<byte>;
                if (picture == null || picture.Length == 0) { Info($"empty: slot picture {when}: none"); return null; }
                byte[] bytes = picture;
                var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(bytes));
                var dir = Path.Combine(BepInEx.Paths.GameRootPath, "ToolkitSelfTest-shots");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, $"slot-{when}.bin"), bytes);
                Info($"empty: slot picture {when}: {bytes.Length} bytes, {(_e9Picture == null ? "first read" : _e9Picture == hash ? "same as the one before" : "changed")}");
                _e9Picture = hash;
                return hash;
            }
            catch (Exception e) { Info($"empty: slot picture {when}: not read ({e.GetType().Name}: {e.Message})"); return null; }
        }
    }
}
