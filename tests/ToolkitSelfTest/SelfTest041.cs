// ToolkitSelfTest: checks for ModdingToolkit 0.4.1. The world settings sync, wire version 2: a client fed the host's messages
// in any order ends in the newest state. Runs on the main menu (no world of its own loaded), straight into the client
// handler, so it needs no second machine; the wire itself is the two-PC test.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using ModdingToolkit;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private static readonly Type WF = AccessTools.TypeByName("ModdingToolkit.WorldFeature");

        private IEnumerator SyncChecks041()
        {
            var handle = AccessTools.Method(WF, "Handle");
            var reset = AccessTools.Method(WF, "ClientSessionReset");
            var snap2 = AccessTools.Method(WF, "Snap2");
            var entryType = AccessTools.Inner(WF, "Entry");
            var loadedField = AccessTools.Field(WF, "clientLoaded");
            var peerCtor = AccessTools.Constructor(typeof(ModPeer), new[] { typeof(uint), typeof(string), typeof(bool) });
            if (handle == null || reset == null || snap2 == null || entryType == null || loadedField == null || peerCtor == null)
            {
                Check("sync v2: the toolkit's internals are where the test expects", false);
                yield break;
            }
            var host = (ModPeer)peerCtor.Invoke(new object[] { 4242u, "ST host", true });
            void Feed(byte[] m) => handle.Invoke(null, new object[] { host, m });
            bool Loaded() => (bool)loadedField.GetValue(null);
            int def = _cfgLevel.Value;
            string id = "SelfTest\u0001Level";

            reset.Invoke(null, null);
            yield return null;
            Check("sync v2: starts with no host values", !Loaded() && _wsLevel.Value == def, $"loaded {Loaded()}, level {_wsLevel.Value}");

            // A snapshot in two parts, the second first: nothing until both are in, then one world load.
            int wc0 = _worldChanged;
            var p0 = Snap(5, 1, 0, 2, (Guid, "SelfTest\u0001Flag", "true"));
            var p1 = Snap(5, 1, 1, 2, (Guid, id, "7"));
            Feed(p1);
            Check("sync v2: half a snapshot changes nothing", !Loaded() && _wsLevel.Value == def, $"level {_wsLevel.Value}");
            int lcDup = _levelChanged;
            Feed(p1);
            Check("sync v2: a repeated part before the snapshot completes is ignored", !Loaded() && _levelChanged == lcDup && _worldChanged == wc0);
            Feed(p0);
            Check("sync v2: parts out of order make one snapshot", Loaded() && _wsLevel.Value == 7 && _wsFlag.Value, $"level {_wsLevel.Value}, flag {_wsFlag.Value}");
            Check("sync v2: a first snapshot is a world load (WorldChanged)", _worldChanged == wc0 + 1, $"{_worldChanged - wc0}");

            // An older snapshot arriving late is dropped.
            Feed(Snap(4, 1, 0, 1, (Guid, id, "3")));
            Check("sync v2: an older snapshot is dropped", _wsLevel.Value == 7, $"level {_wsLevel.Value}");

            // A change on the same world: Changed, no WorldChanged. A value missing from the snapshot goes back to its default.
            int lc0 = _levelChanged, wc1 = _worldChanged;
            Feed(Snap(6, 1, 0, 1, (Guid, id, "8")));
            Check("sync v2: a newer snapshot of the same world applies as a change", _wsLevel.Value == 8 && _levelChanged == lc0 + 1 && _worldChanged == wc1,
                $"level {_wsLevel.Value}, Changed {_levelChanged - lc0}, WorldChanged {_worldChanged - wc1}");
            Check("sync v2: a value the newer snapshot lacks is back to its default", !_wsFlag.Value);

            // The host loaded another world, and its snapshot overtook the clear sent before it: the clear is dropped.
            // The EOS case: part 1 of seq 7 is late; all of seq 8 (a change) arrives; then that late part. Seq 8 must stay.
            Feed(Snap(7, 1, 0, 2, (Guid, "SelfTest\u0001Flag", "true")));
            Feed(Snap(8, 1, 0, 1, (Guid, id, "5")));
            Feed(Snap(7, 1, 1, 2, (Guid, id, "2")));
            Check("sync v2: a late part of an older snapshot doesn't undo a newer one", _wsLevel.Value == 5 && !_wsFlag.Value, $"level {_wsLevel.Value}, flag {_wsFlag.Value}");

            // Bad parts change nothing.
            Feed(Snap(20, 1, 3, 2, (Guid, id, "1")));
            Feed(Snap(21, 1, 0, 2, (Guid, id, "1"))); Feed(Snap(21, 1, 1, 3, (Guid, id, "1")));
            Check("sync v2: invalid or disagreeing parts change nothing", _wsLevel.Value == 5, $"level {_wsLevel.Value}");

            // The host loaded another world (epoch 2): unload, then load, as on the host, even though its clear is late.
            int wc2 = _worldChanged;
            Feed(Snap(30, 2, 0, 1, (Guid, id, "9")));
            Check("sync v2: another world's snapshot unloads, then loads (WorldChanged twice)", _wsLevel.Value == 9 && _worldChanged == wc2 + 2, $"level {_wsLevel.Value}, WorldChanged {_worldChanged - wc2}");
            Feed(Clear(29));
            Check("sync v2: a clear older than the snapshot is dropped", Loaded() && _wsLevel.Value == 9, $"loaded {Loaded()}, level {_wsLevel.Value}");

            // An empty snapshot: loaded, every value at its default.
            Feed(Snap(31, 2, 0, 1));
            Check("sync v2: an empty snapshot leaves the world loaded with defaults", Loaded() && _wsLevel.Value == def, $"loaded {Loaded()}, level {_wsLevel.Value}");

            // A newer clear unloads; a snapshot older than it is dropped.
            Feed(Clear(32));
            Check("sync v2: a newer clear unloads", !Loaded() && _wsLevel.Value == def, $"loaded {Loaded()}, level {_wsLevel.Value}");
            Feed(Snap(31, 2, 0, 1, (Guid, id, "9")));
            Check("sync v2: a snapshot older than the clear stays dropped", !Loaded());

            // The 4 MB cap: an older snapshot still arriving is dropped to make room for a newer one, which completes.
            var pad = new string('y', 940);
            for (ushort k = 0; k < 400; k++) Feed(Snap(40, 2, k, 401, (Guid, "SelfTest\u0001Big" + k, pad)));
            for (ushort k = 0; k < 4000; k++) Feed(Snap(41, 2, k, 4000, k == 3999 ? (Guid, id, "2") : (Guid, "SelfTest\u0001Big" + k, pad)));
            Feed(Snap(40, 2, 400, 401, (Guid, id, "8")));
            Check("sync v2: over the cap, the older snapshot makes room and the newer one applies", Loaded() && _wsLevel.Value == 2, $"loaded {Loaded()}, level {_wsLevel.Value}");

            // The host picks version 2 only for peers that announced 0.4.1 or later.
            var speaks = AccessTools.Method(WF, "Speaks2", new[] { typeof(string) });
            var cases = new[] { ("", false), ("0.4.0", false), ("0.3.1", false), ("x", false), ("0.4.1", true), ("0.4.1.0", true), ("0.4.1-rc1", true), ("0.5.0", true), ("1.0", true) };
            var wrong = cases.Where(c => (bool)speaks.Invoke(null, new object[] { c.Item1 }) != c.Item2).Select(c => c.Item1).ToList();
            Check("sync v2: the host speaks version 2 to 0.4.1 and later only", wrong.Count == 0, string.Join(", ", wrong));

            // The host's own encoder, split over several parts (values near the 1000-byte limit), fed back to front.
            var entries = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(entryType));
            void Add(string g, string i, string v)
            {
                var e = Activator.CreateInstance(entryType, true);
                AccessTools.Field(entryType, "Guid").SetValue(e, g); AccessTools.Field(entryType, "Id").SetValue(e, i); AccessTools.Field(entryType, "Value").SetValue(e, v);
                entries.Add(e);
            }
            for (int k = 0; k < 3; k++) Add(Guid, "SelfTest\u0001Pad" + k, new string('x', 900));
            Add(Guid, id, "6");
            var msgs = ((IEnumerable<byte[]>)snap2.Invoke(null, new object[] { entries })).ToList();
            Check("sync v2: the host splits a large snapshot into parts that fit", msgs.Count >= 3 && msgs.All(m => m.Length <= ModChannel.MaxPayload), $"{msgs.Count} parts");
            uint seq = BitConverter.ToUInt32(msgs[0], 2);
            Check("sync v2: every part of one snapshot has the same seq", msgs.All(m => BitConverter.ToUInt32(m, 2) == seq));
            ForgetApplied();   // the host's counter starts low: let this client take it
            for (int k = msgs.Count - 1; k >= 0; k--) Feed(msgs[k]);
            Check("sync v2: the host's parts, fed back to front, apply", Loaded() && _wsLevel.Value == 6, $"loaded {Loaded()}, level {_wsLevel.Value}");

            // Head: the host's note of the last seq it sent. At or below what's applied: nothing. Newer: one Want for it.
            var wants = AccessTools.Field(WF, "wantsSent"); var lastWant = AccessTools.Field(WF, "lastWant");
            int w0 = (int)wants.GetValue(null);
            Feed(Head(seq));
            Check("sync v2: a Head for what the client has asks for nothing", (int)wants.GetValue(null) == w0);
            Feed(Head(seq + 5));
            Check("sync v2: a Head for a newer seq makes the client ask for it once", (int)wants.GetValue(null) == w0 + 1 && (uint)lastWant.GetValue(null) == seq + 5,
                $"wants {(int)wants.GetValue(null) - w0}, last {lastWant.GetValue(null)}");
            var refused = (HashSet<uint>)AccessTools.Field(WF, "Refused").GetValue(null);
            refused.Add(seq + 50);
            Feed(Head(seq + 50));
            refused.Remove(seq + 50);
            Check("sync v2: a Head for a snapshot refused for size asks for nothing", (int)wants.GetValue(null) == w0 + 1);

            // Host side, with version 2 sending switched on for the test: a large snapshot to one client goes out paced, and a
            // Want gets the last one again, once per interval.
            var sendV2 = AccessTools.Field(WF, "SendV2");
            var queue2 = AccessTools.Method(WF, "Queue2"); var pump = AccessTools.Method(WF, "PumpOutboxes"); var hostRx = AccessTools.Method(WF, "HostReceived");
            var outboxes = (System.Collections.IDictionary)AccessTools.Field(WF, "Outboxes").GetValue(null);
            var client = (ModPeer)peerCtor.Invoke(new object[] { 4243u, "ST client", false });
            AccessTools.Field(typeof(ModPeer), "ToolkitVersion").SetValue(client, "0.4.1");   // its hello said 0.4.1
            int Waiting() { var ob = outboxes[4243u]; return ob == null ? -1 : ((System.Collections.ICollection)AccessTools.Field(ob.GetType(), "Queue").GetValue(ob)).Count; }
            bool was = (bool)sendV2.GetValue(null);
            sendV2.SetValue(null, true);
            try
            {
                var big = Enumerable.Range(0, 6).Select(k => Snap(900, 3, (ushort)k, 6, (Guid, "SelfTest\u0001Pace" + k, new string('z', 940)))).ToList();
                queue2.Invoke(null, new object[] { client, big });
                Check("sync v2 host: a snapshot for a client waits in its outbox", Waiting() == 6, Waiting().ToString());
                pump.Invoke(null, new object[] { UnityEngine.Time.realtimeSinceStartup });
                int after1 = Waiting();
                Check("sync v2 host: one frame sends about 2 KB, not the whole snapshot", after1 >= 1 && after1 <= 5, $"{6 - after1} of 6 sent");
                for (int k = 0; k < 6 && Waiting() > 0; k++) pump.Invoke(null, new object[] { UnityEngine.Time.realtimeSinceStartup });
                Check("sync v2 host: later frames send the rest", Waiting() == 0, Waiting().ToString());
                var obx = outboxes[4243u];
                float nextHead = (float)AccessTools.Field(obx.GetType(), "NextHead").GetValue(obx);
                Check("sync v2 host: the Head waits 5 s after the last part", nextHead >= UnityEngine.Time.realtimeSinceStartup + 4.5f, $"in {nextHead - UnityEngine.Time.realtimeSinceStartup:0.0} s");
                var want = new byte[] { 2, 8, 0, 0, 0, 0 }; BitConverter.GetBytes(900u).CopyTo(want, 2);
                hostRx.Invoke(null, new object[] { client, want });
                Check("sync v2 host: a Want gets the last snapshot again", Waiting() == 6, Waiting().ToString());
                for (int k = 0; k < 8 && Waiting() > 0; k++) pump.Invoke(null, new object[] { UnityEngine.Time.realtimeSinceStartup });
                hostRx.Invoke(null, new object[] { client, want });
                Check("sync v2 host: a second Want right away is ignored", Waiting() == 0, Waiting().ToString());
                queue2.Invoke(null, new object[] { client, big });
                queue2.Invoke(null, new object[] { client, new List<byte[]> { Clear(901) } });
                Check("sync v2 host: a clear replaces what of a snapshot hasn't gone", Waiting() == 1, Waiting().ToString());

                // A same-world change while a snapshot is going: that snapshot finishes, then one fresh snapshot follows.
                var flushTo2 = AccessTools.Method(WF, "FlushTo2"); var slot = AccessTools.Field(WF, "loadedSlot");
                var dirty = AccessTools.Field(obx.GetType(), "Dirty"); var lastSeqF = AccessTools.Field(obx.GetType(), "LastSeq");
                int slotWas = (int)slot.GetValue(null);
                try
                {
                    slot.SetValue(null, 1);
                    queue2.Invoke(null, new object[] { client, big });
                    pump.Invoke(null, new object[] { UnityEngine.Time.realtimeSinceStartup });
                    int left = Waiting();
                    flushTo2.Invoke(null, new object[] { new List<ModPeer> { client } });
                    flushTo2.Invoke(null, new object[] { new List<ModPeer> { client } });
                    obx = outboxes[4243u];
                    Check("sync v2 host: a change during a send doesn't replace it", Waiting() == left && (bool)dirty.GetValue(obx), $"{Waiting()} waiting of {left}");
                    for (int k = 0; k < 8 && Waiting() > 0 && (uint)lastSeqF.GetValue(obx) == 900u; k++) pump.Invoke(null, new object[] { UnityEngine.Time.realtimeSinceStartup });
                    obx = outboxes[4243u];
                    uint after = (uint)lastSeqF.GetValue(obx);
                    Check("sync v2 host: then one fresh snapshot follows", after != 900u && !(bool)dirty.GetValue(obx) && Waiting() >= 1, $"seq {after}, {Waiting()} waiting");
                }
                finally { slot.SetValue(null, slotWas); }
            }
            finally { sendV2.SetValue(null, was); outboxes.Clear(); }

            // Version 1 still works in the same session (a 0.4.0 host).
            reset.Invoke(null, null);
            Feed(new byte[] { 1, 1 });
            Feed(V1(2, (Guid, id, "4")));
            Feed(new byte[] { 1, 3 });
            Check("sync v1: Begin, Values, End still apply", Loaded() && _wsLevel.Value == 4, $"loaded {Loaded()}, level {_wsLevel.Value}");

            reset.Invoke(null, null);
            yield return null;
            Check("sync: back to no host values after the session reset", !Loaded() && _wsLevel.Value == def, $"loaded {Loaded()}, level {_wsLevel.Value}");
        }

        private static void ForgetApplied() => AccessTools.Method(WF, "ForgetV2").Invoke(null, null);

        private static byte[] Snap(uint seq, uint epoch, ushort part, ushort parts, params (string g, string id, string v)[] entries)
        {
            var b = new List<byte> { 2, 6 };
            b.AddRange(BitConverter.GetBytes(seq)); b.AddRange(BitConverter.GetBytes(epoch));
            b.AddRange(BitConverter.GetBytes(part)); b.AddRange(BitConverter.GetBytes(parts));
            foreach (var e in entries) { Str(b, e.g); Str(b, e.id); Str(b, e.v); }
            return b.ToArray();
        }

        private static byte[] Head(uint seq)
        {
            var b = new List<byte> { 2, 7 };
            b.AddRange(BitConverter.GetBytes(seq));
            return b.ToArray();
        }

        private static byte[] Clear(uint seq)
        {
            var b = new List<byte> { 2, 5 };
            b.AddRange(BitConverter.GetBytes(seq));
            return b.ToArray();
        }

        private static byte[] V1(byte type, params (string g, string id, string v)[] entries)
        {
            var b = new List<byte> { 1, type };
            foreach (var e in entries) { Str(b, e.g); Str(b, e.id); Str(b, e.v); }
            return b.ToArray();
        }

        private static void Str(List<byte> b, string s)
        {
            var u = Encoding.UTF8.GetBytes(s);
            b.Add((byte)(u.Length & 0xFF)); b.Add((byte)(u.Length >> 8));
            b.AddRange(u);
        }
    }
}
