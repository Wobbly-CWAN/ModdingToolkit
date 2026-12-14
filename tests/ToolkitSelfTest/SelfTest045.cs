// ToolkitSelfTest: checks for ModdingToolkit 0.4.5's typed messages (toolkit-0.4.md, "Typed messages"). In a single-player
// world this machine is the authority, so ToHost and ToPlayer(local player) run here: the API, the payload format, the
// results and the handler rules are checked without a second machine. The wire is the offline NetLayerTests and the
// two-PC test.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private IEnumerator TypedChecks045()
        {
            var ch = Net.Channel(this, "cwan.selftest.typed");
            var p1 = Net.LocalPlayers.FirstOrDefault();
            Check("typed: in a session, as the authority", Net.InSession && Net.IsAuthority, $"session {Net.InSession}, authority {Net.IsAuthority}");
            if (p1 == null) { Check("typed: a local player", false); yield break; }

            var got = new List<(byte type, string text, int n, bool here, bool host, ModPlayer target)>();
            ch.On(1, m => got.Add((m.Type, m.Reader.ReadString(), m.Reader.ReadInt32(), m.IsFromThisMachine, m.IsFromHost, m.Target)));
            var r = ch.ToHost(1, w => { w.Write("hello ✓"); w.Write(42); });
            Check("typed: ToHost on the authority runs here, at once on the main thread", r == ModSendResult.RanHere && got.Count == 1, $"{r}, {got.Count} handled");
            if (got.Count == 1)
                Check("typed: the handler reads what write wrote (UTF-8), from this machine and the host, no target",
                    got[0].type == 1 && got[0].text == "hello ✓" && got[0].n == 42 && got[0].here && got[0].host && got[0].target == null,
                    $"{got[0].type} \"{got[0].text}\" {got[0].n} here {got[0].here} host {got[0].host} target {got[0].target}");

            ModPlayer targeted = null, own = null; uint? targetId = null;
            ch.On(2, m => { targeted = m.Target; targetId = m.TargetId; own = m.ReadOwnPlayer(); });
            r = ch.ToPlayer(p1, 2, w => w.Write(p1.NetworkId));
            Check("typed: ToPlayer(a local player) runs here, with Target and TargetId that player; ReadOwnPlayer accepts this machine's own player",
                r == ModSendResult.RanHere && targeted != null && targeted.Equals(p1) && targetId == p1.NetworkId && own != null && own.Equals(p1),
                $"{r}, target {targeted}, id {targetId}, own {own}");

            Check("typed: a null peer or player is NoPeer, never this machine", ch.To(null, 1, null) == ModSendResult.NoPeer && ch.ToPlayer(null, 1, null) == ModSendResult.NoPeer);
            Check("typed: ToClients with no clients queues to none", ch.ToClients(1, w => { w.Write("x"); w.Write(1); }) == 0);

            // Reply from a message that ran here runs here too.
            bool replied = false;
            ch.On(3, m => replied = true);
            ch.On(4, m => m.Reply(3, null));
            ch.ToHost(4, null);
            bool atOnce = replied;
            yield return Frames(2);
            Check("typed: Reply to a message that ran here runs here, by the next frame (a send from inside a handler never recurses)", !atOnce && replied, $"at once {atOnce}, later {replied}");

            // Two handlers that answer each other: one step a frame, no stack overflow, no frozen frame.
            int ping = 0, pong = 0;
            ch.On(8, m => { ping++; if (ping < 1000) m.Reply(9, null); });
            ch.On(9, m => { pong++; ch.ToHost(8, null); });
            ch.ToHost(8, null);
            int after0 = ping + pong;
            yield return Frames(10);
            int after10 = ping + pong;
            ch.On(8, null); ch.On(9, null);
            Check("typed: two handlers that answer each other here go one step a frame", after0 == 1 && after10 >= 5 && after10 <= 12, $"at once {after0}, after 10 frames {after10}");

            // MaxMessageSize holds here too, so a mod sees the limit before it plays online.
            int big = 0;
            ch.On(10, m => big++);
            ch.MaxMessageSize = 1000;
            r = ch.ToHost(10, w => w.Write(new byte[2000]));
            ch.MaxMessageSize = 64 * 1024;
            Check("typed: a message over the channel's MaxMessageSize is TooLarge and doesn't run, even here", r == ModSendResult.TooLarge && big == 0, $"{r}, handled {big}");
            ch.On(10, null);

            // One handler per type; null removes it.
            int first = 0, second = 0;
            ch.On(5, m => first++);
            ch.On(5, m => second++);
            ch.ToHost(5, null);
            ch.On(5, null);
            ch.ToHost(5, null);
            Check("typed: a second handler replaces the first; null removes it", first == 0 && second == 1, $"first {first}, second {second}");

            // A throwing handler doesn't reach the sender, and the next message is handled.
            int after = 0;
            ch.On(6, m => { if (after++ == 0) throw new InvalidOperationException("selftest: a throwing handler"); });
            bool threw = false;
            try { ch.ToHost(6, null); ch.ToHost(6, null); } catch { threw = true; }
            Check("typed: a handler that throws doesn't throw into the sender, and the next message is handled", !threw && after == 2, $"threw {threw}, handled {after}");

            // A message type with no handler is fine.
            Check("typed: a type with no handler runs nothing and still returns RanHere", ch.ToHost(200, null) == ModSendResult.RanHere);

            // MaxMessageSize: 1000 bytes to 1 MB, 64 KB by default.
            int def = ch.MaxMessageSize;
            ch.MaxMessageSize = 10; int low = ch.MaxMessageSize;
            ch.MaxMessageSize = 5_000_000; int high = ch.MaxMessageSize;
            ch.MaxMessageSize = def;
            Check("typed: MaxMessageSize is 64 KB by default and stays within 1000 bytes to 1 MB", def == 64 * 1024 && low == 1000 && high == 1024 * 1024, $"default {def}, low {low}, high {high}");

            // From another thread: write runs there, the handler on the main thread.
            int mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId, writeThread = 0, handlerThread = 0;
            ch.On(7, m => handlerThread = System.Threading.Thread.CurrentThread.ManagedThreadId);
            var t = new System.Threading.Thread(() => ch.ToHost(7, w => writeThread = System.Threading.Thread.CurrentThread.ManagedThreadId));
            t.Start();
            yield return WaitFor(() => handlerThread != 0, 3f);
            Check("typed: from another thread, write runs on that thread and the handler on the main thread",
                writeThread != 0 && writeThread != mainThread && handlerThread == mainThread, $"main {mainThread}, write {writeThread}, handler {handlerThread}");
            for (byte b = 1; b <= 10; b++) ch.On(b, null);
        }
    }
}
