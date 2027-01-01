// Modded saves as local files (0.4.9): the save folder on both editions, and on Game Pass that the Xbox cloud is never used.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private LogCapture _gpLog;
        private string _gpBase;                // the modded save root, with a trailing slash
        private List<string> _gpUnmodded;       // the unmodded game's local saves, as found on the main menu

        // What the game writes to Player.log for every use of an Xbox container (case-sensitive; the runner uses the same).
        private static readonly Regex ContainerUse = new Regex(
            @"Container \S+ obtained or created|^(Loading|Saving) \S+\. Container: |Saved data succesfully on container|Update process submitted");

        private static List<string> ContainerLines()
        {
            var lines = new List<string>();
            using (var fs = new FileStream(Application.consoleLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(fs))
                for (string line; (line = r.ReadLine()) != null;)
                    if (ContainerUse.IsMatch(line)) lines.Add(line);
            return lines;
        }

        private static List<string> HashList(string dir)
        {
            if (!Directory.Exists(dir)) return new List<string>();
            using (var sha = SHA256.Create())
                return Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
                    .Select(f => f.Substring(dir.Length).Replace('\\', '/') + " " + new FileInfo(f).Length + " " + Convert.ToBase64String(sha.ComputeHash(File.ReadAllBytes(f))))
                    .OrderBy(x => x, StringComparer.Ordinal).ToList();
        }

        private static string Unmodded => Application.persistentDataPath + "/Save/";

        private IEnumerator GpSavesMenuChecks()
        {
            _gpLog = new LogCapture(false);
            string root = Path.GetFullPath(SaveGameManager.Instance.GetFullSavePath());
            _gpBase = Path.GetFullPath(Application.persistentDataPath + "/CWAN/" + (GameInfo.InstanceId ?? "GamePass") + "/Save/");
            Check("saves: the save folder is the copy's own", root.StartsWith(_gpBase, StringComparison.OrdinalIgnoreCase), root);
            var rest = ModdingToolkit.Testing.KitProbe.SaveGateProbe(applyThrows: false);
            Check("saves: a throwing startup step leaves the redirect in place", rest.threw && !rest.told && !rest.quit
                && Path.GetFullPath(SaveGameManager.Instance.GetFullSavePath()) == root, rest.ToString());
            var apply = ModdingToolkit.Testing.KitProbe.SaveGateProbe(applyThrows: true);
            Check("saves: a throwing redirect takes the quit path (stubbed)", !apply.threw && apply.told && apply.quit && !apply.ran, apply.ToString());
            if (!StGame.GamePass)
            {
                foreach (var what in new[] { "GetUserPath is /DEVELOPER/", "the unmodded display settings were copied", "the one-time note was handled",
                                             "the unmodded local saves recorded", "no Xbox container before sign-in" })
                    Skip("gp saves: " + what, "Game Pass only");
                yield break;
            }
            Check("gp saves: GetUserPath is /DEVELOPER/ (the Graphics copy's assumption)", StGame.UserPath() == "/DEVELOPER/", StGame.UserPath());
            if (File.Exists(Unmodded + "DEVELOPER/Settings/Graphics.sav"))
                Check("gp saves: the unmodded display settings were copied", File.Exists(Path.Combine(_gpBase, "DEVELOPER", "Settings", "Graphics.sav")));
            else Skip("gp saves: the unmodded display settings were copied", "there is no unmodded Graphics.sav");
            yield return WaitFor(() => File.Exists(_gpBase + "CWAN-gp-note.txt"), 5f);   // the plugin's menu check polls once a second
            string log = ReadLog() ?? "";
            bool earlier = log.Contains("one-time note already shown");
            bool shown = log.Contains("showed the one-time note"), skipped = log.Contains("one-time note skipped");
            bool marker = File.Exists(_gpBase + "CWAN-gp-note.txt");
            Check("gp saves: the one-time note was handled", marker && (shown || skipped || earlier), $"marker {marker}, shown {shown}, skipped {skipped}, shown in an earlier start {earlier}");
            Info("gp saves: the one-time note was " + (shown ? "shown this session" : skipped ? "skipped (the folder already has worlds)" : earlier ? "already shown in an earlier start" : "not mentioned in the log"));
            _gpUnmodded = HashList(Unmodded);
            var early = ContainerLines();
            Check("gp saves: no Xbox container before sign-in", early.Count == 0, string.Join(" | ", early.Take(5)));
        }

        private IEnumerator GpSavesWorldChecks()
        {
            try
            {
                string root = Path.GetFullPath(SaveGameManager.Instance.GetFullSavePath());
                string backupDir = _gpBase == null ? null : _gpBase + "DEVELOPER_Backups/";
                Func<string[]> zips = () => backupDir != null && Directory.Exists(backupDir) ? Directory.GetFiles(backupDir, "Save_*.zip") : new string[0];
                var before = new HashSet<string>(zips());

                // W1
                DateTime asked = DateTime.UtcNow;
                bool? saved = null;
                ModSaves.SaveNow(this, ok => saved = ok);
                yield return WaitFor(() => saved.HasValue, 35f);
                Check("saves: SaveNow for the save folder check reports true", saved == true, saved?.ToString() ?? "no callback");
                string slotDir = "GameSaves/SaveSlot_" + _wc.Slot + "/";
                var want = new[] { "Settings/Options.sav", "GameSaves/SaveInfo.sav", slotDir + "SlotInfo.sav",
                                   slotDir + "MissionData.sav", slotDir + "WorldData.sav" };
                var bad = want.Where(f => !File.Exists(Path.Combine(root, f)) || File.GetLastWriteTimeUtc(Path.Combine(root, f)) < asked.AddSeconds(-2)).ToList();
                // the game rewrites only the selected character's PlayerData_N
                string slotPath = Path.Combine(root, slotDir);
                var players = Directory.Exists(slotPath)
                    ? Directory.GetFiles(slotPath, "PlayerData_*.sav").Where(f => Regex.IsMatch(Path.GetFileName(f), @"^PlayerData_\d+\.sav$")).ToList()
                    : new List<string>();
                var fresh = players.Where(f => File.GetLastWriteTimeUtc(f) >= asked.AddSeconds(-2)).Select(Path.GetFileName).ToList();
                if (fresh.Count == 0) bad.Add(slotDir + "PlayerData_N.sav (none of " + players.Count + " rewritten)");
                else Info("saves: the save rewrote " + string.Join(", ", fresh));
                Check("saves: the save wrote its files under the save folder", bad.Count == 0, "missing or old: " + string.Join(", ", bad));
                if (Directory.Exists(root))
                    Info("saves: .sav files under " + root + ": " + string.Join(", ", Directory.GetFiles(root, "*.sav", SearchOption.AllDirectories)
                        .Select(f => f.Substring(root.Length).TrimStart('/', '\\').Replace('\\', '/')).OrderBy(x => x, StringComparer.Ordinal)));

                if (!StGame.GamePass)
                {
                    foreach (var what in new[] { "no Xbox container was used", "nothing tripped the guards", "the routing is on",
                                                 "the unmodded local saves are untouched", "a rolling backup was made" })
                        Skip("gp saves: " + what, "Game Pass only");
                    yield break;
                }

                // W2
                var used = ContainerLines();
                Check("gp saves: no Xbox container was used", used.Count == 0, string.Join(" | ", used.Take(5)));
                var tripped = _gpLog == null ? null : _gpLog.Lines.Where(l => l.Contains("!!! the game asked for the Xbox save container") || l.Contains("couldn't be routed")).ToList();
                Check("gp saves: nothing tripped the guards", tripped != null && tripped.Count == 0, tripped == null ? "the main-menu part didn't run" : string.Join(" | ", tripped.Take(5)));

                // W3
                string log = ReadLog() ?? "";
                var line = log.Split('\n').FirstOrDefault(l => l.Contains("saves go to "));
                // Where the toolkit sends saves, from the toolkit itself; the line leaves the user name out, so only its end is compared.
                string redirect = ModdingToolkit.Testing.KitProbe.IsolationRoot();
                string full = redirect == null ? null : Path.GetFullPath(redirect);
                string tail = redirect == null ? null : redirect.Replace('\\', '/');
                tail = tail == null || tail.LastIndexOf("/CWAN/", StringComparison.Ordinal) < 0 ? null : tail.Substring(tail.LastIndexOf("/CWAN/", StringComparison.Ordinal));
                bool said = tail != null && line != null && line.Replace('\\', '/').TrimEnd().EndsWith(tail, StringComparison.Ordinal);
                Check("gp saves: the routing is on", !log.Contains("Game Pass local saves failed") && full != null
                    && string.Equals(full, _gpBase, StringComparison.OrdinalIgnoreCase) && root.StartsWith(full, StringComparison.OrdinalIgnoreCase) && said,
                    $"the toolkit sends saves to {full ?? "nowhere"}, the game saves to {root}; " + (line?.Trim() ?? "no \"saves go to\" line"));

                // W4
                var after = HashList(Unmodded);
                Check("gp saves: the unmodded local saves are untouched", _gpUnmodded != null && after.SequenceEqual(_gpUnmodded),
                    _gpUnmodded == null ? "the main-menu part didn't run" : string.Join(", ", after.Except(_gpUnmodded).Concat(_gpUnmodded.Except(after)).Take(5)));

                // W6
                yield return WaitFor(() => zips().Any(z => !before.Contains(z)), 10f);
                var made = zips().Where(z => !before.Contains(z)).OrderBy(File.GetCreationTimeUtc).ToList();
                bool listed = false;
                string why = made.Count == 0 ? "no new Save_*.zip in " + backupDir : "";
                if (made.Count > 0)
                    try { listed = StGame.ZipEntries(made[made.Count - 1]).Contains(slotDir + "SlotInfo.sav"); why = made[made.Count - 1]; }
                    catch (Exception e) { why = e.Message; }
                Check("gp saves: a rolling backup was made", listed && zips().Length <= 20, $"{why}; {zips().Length} zips");
            }
            finally
            {
                _gpLog?.Dispose();
                _gpLog = null;
            }
        }
    }
}
