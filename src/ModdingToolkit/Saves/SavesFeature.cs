using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// ModSaves. SaveNow queues a request; a pump on the main thread asks the game to save (SaveAll) and watches what happens.
    /// A request is done when a save started after it (SaveGameManager.onPreSave fired) and that save rewrote the request's
    /// slot (SaveSlot_N/SlotInfo.sav, which the game writes last, changed since the request). The game writes synchronously
    /// inside SaveAll, so the files are on disk then; onPostSave (1.1 and later) only comes 1 to 10 s later and adds nothing.
    /// SaveAll returns early, silently, during a loading screen, while IsSaving (1.1 and later), within 10 s of the last save
    /// (0.9 and 1.0), while quitting, and when Steam or the settings aren't ready; the pump tries again until 30 s have passed.
    /// One save covers every request waiting at the time.
    /// Game Pass saves into the Xbox cloud, not into SlotInfo.sav, and its save ends later, at onPostSave: there a request is
    /// done once a save that started after it has ended, wrote the request's slot and finished every part (CloudSaves).
    /// </summary>
    internal static class SavesFeature
    {
        private sealed class Request
        {
            internal PluginBase Mod; internal Action<bool> Done;
            internal int Slot; internal int Seq; internal string SlotInfo; internal DateTime SlotInfoTime;
            internal float Asked, Deadline; internal string Waiting;
        }

        private const float Timeout = 30f, RetryExplained = 0.5f, RetryUnexplained = 2f;

        private static ModdingToolkitPlugin plugin;
        private static bool ready;
        private static int saves;   // onPreSave count since start
        // Game Pass: the slot the running save writes (0: none, with the game's reason), and the last save that ended
        private static int savingSlot; private static string savingSkip;
        private static int ended; private static int endedSlot; private static string endedSkip, endedWhy;
        private static float nextTry;
        private static readonly List<Request> Pending = new List<Request>();
        private static readonly HashSet<string> Warned = new HashSet<string>();

        /// <summary>True while the toolkit counts the game's saves.</summary>
        internal static bool Ready => ready;

        /// <summary>How many saves the game has started since the toolkit loaded (onPreSave). Only meaningful while <see cref="Ready"/>.</summary>
        internal static int SaveCount => saves;

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[saves] " + s);
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[saves] " + s);

        internal static void Init(ModdingToolkitPlugin p)
        {
            plugin = p;
            GameSaves.Init(OnPreSave);
            if (CloudSaves.On) CloudSaves.Init(OnPostSave);
            ready = true;
            p.StartCoroutine(Pump());
            Log("on: SaveNow " + (GameSaves.HasIsSaving ? "waits while the game finishes a save" : "waits out the game's 10 s between saves")
                + (CloudSaves.On ? "; a save is done at the game's onPostSave (Game Pass saves to the Xbox cloud)" : ""));
        }

        // Runs inside the game's SaveAll, before it writes anything. Never throws: a throw here would stop the game's save.
        private static void OnPreSave()
        {
            unchecked { saves++; }
            if (!CloudSaves.On) return;
            try { savingSlot = CloudSaves.SlotToSave(out savingSkip); }
            catch (Exception e) { savingSlot = 0; savingSkip = "the toolkit couldn't read the game's active slot: " + e.Message; }
        }

        // Game Pass: the save that onPreSave last counted has ended. Never throws, as above.
        private static void OnPostSave()
        {
            try { endedWhy = CloudSaves.Unfinished(); }
            catch (Exception e) { endedWhy = "the toolkit couldn't read the game's save state: " + e.Message; }
            endedSlot = savingSlot; endedSkip = savingSkip;
            ended = saves;
        }

        // ---- API ----

        internal static string Backup(PluginBase mod, string reason)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            var who = Callbacks.Name(mod) + (string.IsNullOrEmpty(reason) ? "" : " (" + OneLine(reason) + ")");
            int slot;
            try { slot = GameWorld.ActiveSlot(); }
            catch (Exception e) { Warn(who + " asked for a backup of this machine's world, which couldn't be found: " + e.Message); return null; }
            if (slot < 1) { Warn(who + " asked for a backup of this machine's world, but no save slot is active; nothing was copied"); return null; }
            return SlotBackup.Make(slot, "saves", who + ": backed up slot " + slot, who + ": the backup of slot " + slot + " failed");
        }

        internal static void SaveNow(PluginBase mod, Action<bool> done)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            var r = new Request { Mod = mod, Done = done, Asked = Time.realtimeSinceStartup };
            r.Deadline = r.Asked + Timeout;
            if (!ready)
            {
                if (Warned.Add("off")) Warn("the save feature is off on this game, so SaveNow always reports false");
                if (plugin != null) plugin.StartCoroutine(FailNextFrame(r));
                else Finish(r, false);
                return;
            }
            try
            {
                r.Seq = saves;
                r.Slot = GameWorld.ActiveSlot();
                var root = r.Slot < 1 ? null : GameWorld.SaveRoot();
                if (root != null)
                {
                    r.SlotInfo = root + "GameSaves/SaveSlot_" + r.Slot + "/SlotInfo.sav";
                    r.SlotInfoTime = File.GetLastWriteTimeUtc(r.SlotInfo);
                }
            }
            catch (Exception e) { r.Slot = 0; r.SlotInfo = null; Warn(Callbacks.Name(mod) + ": SaveNow couldn't find this machine's world: " + e.Message); }
            Pending.Add(r);
        }

        // ---- pump ----

        private static IEnumerator FailNextFrame(Request r) { yield return null; Finish(r, false); }

        private static IEnumerator Pump()
        {
            while (true)
            {
                yield return null;
                if (Pending.Count == 0) continue;
                List<KeyValuePair<Request, bool>> finished;
                try { finished = Step(); }
                catch (Exception e)
                {
                    // Never leave a request hanging: everything waiting reports false.
                    ModdingToolkitPlugin.LogSource?.LogError("[saves] SaveNow failed, reporting false to every waiting mod: " + e);
                    finished = new List<KeyValuePair<Request, bool>>();
                    foreach (var r in Pending) finished.Add(new KeyValuePair<Request, bool>(r, false));
                    Pending.Clear();
                }
                // Callbacks run after the list is settled: a callback may call SaveNow again.
                foreach (var f in finished) Finish(f.Key, f.Value);
            }
        }

        private static List<KeyValuePair<Request, bool>> Step()
        {
            var finished = new List<KeyValuePair<Request, bool>>();
            float now = Time.realtimeSinceStartup;
            int active = 0;
            try { active = GameWorld.ActiveSlot(); } catch (Exception) { }
            foreach (var r in Pending.ToArray())
            {
                bool? ok = null; string why = null;
                if (r.Slot < 1 || r.SlotInfo == null) { ok = false; why = "no save slot is active, so there's no world to save"; }
                else if (saves != r.Seq && CloudSaves.On)
                {
                    // A save started after the request; on Game Pass it's done when the game says so (onPostSave).
                    if (ended - r.Seq > 0)
                    {
                        if (endedSlot != r.Slot) why = endedSkip ?? "the game's save wrote slot " + endedSlot + ", not slot " + r.Slot;
                        else why = endedWhy;
                        ok = why == null;
                    }
                    else if (now >= r.Deadline) { ok = false; why = "the game started a save but didn't finish it within " + Timeout + " s"; }
                }
                else if (saves != r.Seq)
                {
                    // A save started after the request. It ran to the end inside SaveAll, so its files are on disk now.
                    bool wrote = File.Exists(r.SlotInfo) && File.GetLastWriteTimeUtc(r.SlotInfo) != r.SlotInfoTime;
                    ok = wrote;
                    if (!wrote) why = "the game's save ran but didn't write slot " + r.Slot + " (no player character selected in it?)";
                }
                else if (active != r.Slot) { ok = false; why = "the active save slot changed from " + r.Slot + " to " + active + " before the game saved"; }
                else if (now >= r.Deadline) { ok = false; why = "the game didn't save within " + Timeout + " s" + (r.Waiting == null ? "" : " (last: " + r.Waiting + ")"); }
                if (!ok.HasValue) continue;
                Pending.Remove(r);
                finished.Add(new KeyValuePair<Request, bool>(r, ok.Value));
                if (ok.Value) Log($"{Callbacks.Name(r.Mod)}: saved slot {r.Slot} ({now - r.Asked:0.0} s)");
                else Warn($"{Callbacks.Name(r.Mod)}: SaveNow reports false: {why}");
            }

            // Game Pass: the save's progress, for its end (CloudSaves.Unfinished).
            if (CloudSaves.On && ended != saves) CloudSaves.Sample();

            // A request still waiting for a save to start needs one (on Game Pass the others wait for theirs to end).
            if (Pending.Exists(r => r.Seq == saves) && now >= nextTry)
            {
                var reason = GameSaves.SkipReason();
                int before = saves;
                bool called = false;
                try { called = GameSaves.SaveAll(); }
                catch (Exception e) { Warn("the game's SaveAll threw: " + e.GetType().Name + ": " + e.Message); }
                if (saves != before) nextTry = now;   // started; the next step checks what it wrote
                else
                {
                    var waiting = !called ? "the game's save manager isn't there" : reason ?? "the game didn't start a save (Steam or its settings not ready, or it's quitting)";
                    nextTry = now + (reason != null ? RetryExplained : RetryUnexplained);
                    foreach (var r in Pending)
                    {
                        if (r.Waiting == waiting) continue;
                        r.Waiting = waiting;
                        Log($"{Callbacks.Name(r.Mod)}: SaveNow waits: {waiting}");
                    }
                }
            }
            return finished;
        }

        private static void Finish(Request r, bool ok)
        {
            if (r.Done == null) return;
            Callbacks.Guard(r.Mod, "ModSaves.SaveNow callback", () => r.Done(ok));
        }

        private static string OneLine(string s) => s.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }
}
