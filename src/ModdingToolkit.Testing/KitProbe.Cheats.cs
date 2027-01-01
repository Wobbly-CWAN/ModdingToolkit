using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace ModdingToolkit.Testing
{
    // Cheats, permissions and money: what tests can't reach through the public API.
    public static partial class KitProbe
    {
        /// <summary>Makes the Mods menu act as if the host does (true) or doesn't (false) lack the toolkit; null for the real answer.</summary>
        public static void ForceHostLacksToolkit(bool? lacks) => ToolkitMenuPage.ForceHostLacksToolkit = lacks;

        /// <summary>How long "cheats confirm" stays valid, in seconds (60).</summary>
        public static float CheatsConfirmSeconds
        {
            get => CheatsSwitch.ConfirmSeconds;
            set => CheatsSwitch.ConfirmSeconds = value;
        }

        /// <summary>Sets the world's cheats value alone: no mod switches written through, no achievements mark.</summary>
        public static void CheatsSetRaw(bool on) => CheatsSwitch.SetRaw(on);

        /// <summary>Runs the carry-over from the mods' switches again, as after a world load.</summary>
        public static void CheatsCarryOverNow() => CheatsSwitch.CarryPending = true;

        /// <summary>What switching that mod on in this world asks first, or null when it asks nothing.</summary>
        public static string ActivationConfirmText(WorldConfigFile f) => WorldFeature.ActivationConfirm(f);

        /// <summary>The loaded world's achievements mark (the toolkit's Achievements.OffBy), for tests that clear it and put it back.</summary>
        public static WorldSetting<string> AchievementsMark() => CheatsSwitch.MarkSetting;

        /// <summary>The host leaves out its next sends of the cheats values during and after a game mode, as a lost message would.</summary>
        public static void GameModeSkipCheats(int sends) => GameModeNet.SkipCheats = sends;

        /// <summary>The lines of the debug screen's section with this title, as drawn; empty without one.</summary>
        public static IReadOnlyList<string> DebugSection(string title)
        {
            foreach (var s in DebugFeature.SnapshotSections())
                if (s.Title == title && s.Lines != null) return DebugFeature.Run(s, null);
            return new string[0];
        }

        /// <summary>The online client's own slot's Achievements.OffBy read from disk ("" when unmarked); null when unknown.</summary>
        public static string MyWorldMark()
        {
            try
            {
                if (!NetFeature.IsOnlineClient()) return null;
                int slot = GameWorld.ActiveSlot();
                string root = GameWorld.SaveRoot();
                if (slot < 1 || root == null) return null;
                return WorldFeature.ReadDirect(root + "GameSaves/SaveSlot_" + slot, ModdingToolkitPlugin.PluginGuid, "Achievements", "OffBy") ?? "";
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// The money of a slot's last selected character (its PlayerData_n.sav), read from disk without changing the active slot;
        /// null when it can't be read. LoadSlot reads SlotInfo.sav alone, so the slot's player files are loaded after it.
        /// </summary>
        public static void SlotMoneyOnDisk(int slot, Action<int?> done)
        {
            try { LoadSlotMoney(slot, done); }
            catch (Exception) { done(null); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LoadSlotMoney(int slot, Action<int?> done)
        {
            // Through System delegates: on Game Pass the game takes the interop's Action, which converts from them.
            Action<SaveSlotInfoData> files = y =>
            {
                int? money = null;
                try { money = y?.GetPlayerPersistentData(y.lastSelectedPlayerSlot)?.MiscData?.money; }
                catch (Exception) { }
                done(money);
            };
            Action<SaveSlotInfoData> info = x =>
            {
                try { if (x == null) done(null); else x.Load_Internal(files); }
                catch (Exception) { done(null); }
            };
            SaveGameManager.Instance.LoadSlot(info, slot);
        }

        /// <summary>Checks the permission list's encoding and a client's handling of its parts, without a network. "ok" or the first failure.</summary>
        public static string GrantsSelfCheck()
        {
            try
            {
                var yes = new ModPermission(ModPermissionState.Yes, "");
                var one = new ModPermission(ModPermissionState.No, "reason one");
                var two = new ModPermission(ModPermissionState.No, "reason two");
                var list = new GrantList { Players = new uint[] { 11, 22 } };
                list.Rows.Add(new GrantList.Row { Capability = "st.capability.one", Answers = new[] { yes, one } });
                list.Rows.Add(new GrantList.Row { Capability = "st.capability.two", Answers = new[] { one, two } });
                list.Rows.Add(new GrantList.Row { Capability = "st.capability.six", Answers = new[] { yes, two } });

                var whole = GrantsNet.Encode(list);
                if (whole.Count != 1) return "3 capabilities took " + whole.Count + " parts";
                var box = new GrantsInbox();
                if (!Feed(box, 1, whole[0])) return "a one-part list didn't apply";
                var bad = Differs(box, list);
                if (bad != null) return "one part: " + bad;

                var parts = GrantsNet.Encode(list, 60);
                if (parts.Count < 2) return "a 60 byte limit gave one part";
                box = new GrantsInbox();
                for (int i = 0; i < parts.Count; i++)
                {
                    bool done = Feed(box, 1, parts[i]);
                    if (done != (i == parts.Count - 1)) return "in order: part " + i + " applied " + done;
                    if (!done && box.Row(11) != null) return "in order: a row before all parts were in";
                }
                bad = Differs(box, list);
                if (bad != null) return "in order: " + bad;

                box = new GrantsInbox();
                for (int i = parts.Count - 1; i >= 0; i--)
                    if (Feed(box, 1, parts[i]) != (i == 0)) return "reverse order: wrong at part " + i;
                bad = Differs(box, list);
                if (bad != null) return "reverse order: " + bad;

                box = new GrantsInbox();
                Feed(box, 5, whole[0]);
                if (Feed(box, 3, whole[0]) || box.Applied != 5) return "a lower seq after a higher one wasn't dropped";

                box = new GrantsInbox();
                Feed(box, 7, parts[0]);
                Feed(box, 9, parts[0]);
                for (int i = 1; i < parts.Count; i++) if (Feed(box, 7, parts[i])) return "the replaced buffer applied";
                for (int i = 1; i < parts.Count; i++)
                    if (Feed(box, 9, parts[i]) != (i == parts.Count - 1)) return "the newer list didn't apply at its last part";
                if (box.Applied != 9) return "applied " + box.Applied + ", not 9";

                var cut = new byte[whole[0].Length - 3];
                Array.Copy(whole[0], cut, cut.Length);
                bool threw = false;
                try { if (Feed(box, 10, cut)) return "a truncated part applied"; }
                catch (Exception) { threw = true; }
                if (!threw) return "a truncated part didn't throw";
                if (box.Applied != 9 || box.Row(11) == null) return "a truncated part changed the inbox";
                return "ok";
            }
            catch (Exception e) { return e.ToString(); }
        }

        private static bool Feed(GrantsInbox box, uint seq, byte[] body)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms, new UTF8Encoding(false));
            w.Write(seq);
            w.Write(body);
            w.Flush();
            ms.Position = 0;
            return box.Receive(new BinaryReader(ms, new UTF8Encoding(false)));
        }

        private static string Differs(GrantsInbox box, GrantList list)
        {
            for (int p = 0; p < list.Players.Length; p++)
            {
                var row = box.Row(list.Players[p]);
                if (row == null) return "no row for " + list.Players[p];
                if (row.Count != list.Rows.Count) return "a row has " + row.Count + " capabilities";
                foreach (var r in list.Rows)
                {
                    var want = r.Answers[p];
                    if (!row.TryGetValue(r.Capability, out var got) || got.State != want.State || got.Reason != want.Reason)
                        return r.Capability + " for " + list.Players[p] + " differs";
                }
            }
            return box.Row(33) == null ? null : "a row for a player nobody sent";
        }
    }
}
