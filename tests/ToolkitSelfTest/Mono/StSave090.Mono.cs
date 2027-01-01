// The save slot's contents (read by ../SaveContents090.cs) and its picture.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Formatters.Binary;
using ModdingToolkit;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private static string _e9Dir;   // taken on the island, before the first trip
        private static string _e9Picture;

        private static string SlotDir090() => _e9Dir ?? (_e9Dir = SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\') + "/GameSaves/SaveSlot_" + ModWorld.SaveSlot);

        private static DateTime? SlotInfoWritten090()
        {
            var file = SlotDir090() + "/SlotInfo.sav";
            return File.Exists(file) ? File.GetLastWriteTimeUtc(file) : (DateTime?)null;
        }

        /// <summary>A copy of the slot's files beside the screenshots, which the runner keeps with the run.</summary>
        private void KeepSlot090(string name)
        {
            try
            {
                var from = SlotDir090();
                var to = Path.Combine(BepInEx.Paths.GameRootPath, "ToolkitSelfTest-shots", "slot-files-" + name);
                foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                {
                    var target = to + file.Substring(from.Length);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(file, target, true);
                }
            }
            catch (Exception e) { Info($"empty: the slot's files couldn't be copied ({name}): {e.Message}"); }
        }

        /// <summary>Records the slot's picture: says whether it changed since the last call, and keeps a copy beside the screenshots. The
        /// picture's hash, null when there's none to compare.</summary>
        private string SlotPicture090(string when)
        {
            try
            {
                var file = SlotDir090() + "/SlotInfo.sav";
                object info;
                using (var stream = File.OpenRead(file)) info = new BinaryFormatter().Deserialize(stream);
                var bytes = info.GetType().GetField("smallImageData")?.GetValue(info) as byte[];
                if (bytes == null || bytes.Length == 0) { Info($"empty: slot picture {when}: none"); return null; }
                var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(bytes));
                var ext = bytes[0] == 0x89 ? "png" : bytes[0] == 0xFF ? "jpg" : "bin";
                var dir = Path.Combine(BepInEx.Paths.GameRootPath, "ToolkitSelfTest-shots");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, $"slot-{when}.{ext}"), bytes);
                Info($"empty: slot picture {when}: {bytes.Length} bytes {ext}, {(_e9Picture == null ? "first read" : _e9Picture == hash ? "same as the one before" : "changed")}");
                _e9Picture = hash;
                return hash;
            }
            catch (Exception e) { Info($"empty: slot picture {when}: not read ({e.GetType().Name}: {e.Message})"); return null; }
        }

        private static Dictionary<string, string> SaveContents090() =>
            CwanTestShared.SaveContents.Read(SlotDir090(), (name, why) => Check("empty: " + name + " can be read", false, why));
    }
}
