// TwoPcTest against an old peer: the client runs the released toolkit 0.4.4 and uses only the raw channel (bytes in
// Cheats Menu's [type][BinaryWriter payload] layout), the way a 0.4.4 mod talks. The host (current toolkit) uses the
// typed API and ModNotify, and must fall back: version 1 frames up to 1000 bytes, PeerTooOld for what can't travel.
// The kit's network mode drives the steps over its own raw channel, which 0.4.4 has, so the old client answers them with
// the kit too. The old-client methods touch nothing newer than 0.4.4, so they JIT on it; the rest never runs there.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using ModdingToolkit;
using UnityEngine;

namespace TwoPcTest
{
    public partial class TwoPc
    {
#if OLDCLIENT
        private const byte THello = 3, TPing = 10, TPong = 11, TToPlayer = 13;
#endif
        private ModChannel _raw;
        private WorldConfigFile _oldWc;
        private WorldSetting<int> _oldWs;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void OldClientSetUp()
        {
            _raw = Net.Channel(this, "twopc");
            _raw.Received += (peer, bytes) => OldClientRaw(bytes);
            Net.Channel(this, "order"); Net.Channel(this, "big"); Net.Channel(this, "cap");   // the same channel list as the host
            _oldWc = WorldConfig.For(this);
            _oldWs = _oldWc.Bind("TwoPc", "Value", 0, "A per-world value the host changes.", new BepInEx.Configuration.AcceptableValueRange<int>(0, 100));
        }

        /// <summary>The host's typed messages, read as raw bytes: answer the pings, note the rest.</summary>
        private void OldClientRaw(byte[] b)
        {
            if (b == null || b.Length == 0) return;
            var r = new BinaryReader(new MemoryStream(b, 1, b.Length - 1), Encoding.UTF8);
            switch (b[0])
            {
                case TPing: { int n = r.ReadInt32(); RawToHost(TPong, w => w.Write(n)); break; }
                case TToPlayer: Info($"old client: got a ToPlayer message as plain bytes ({b.Length} bytes)"); break;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RawToHost(byte type, Action<BinaryWriter> write)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(type); write(w); w.Flush();
                _raw.SendToHost(ms.ToArray());
            }
        }

        /// <summary>The old client's part of a step. Steps it doesn't know pass: the host sends only these.</summary>
        private IEnumerator OldClientStep(string name, string arg)
        {
            if (name == "peers")
            {
                RawToHost(THello, w => w.Write(1));   // the host checks that its typed handler gets this raw message
                Check("old client peers: the host's toolkit is present", Net.HostToolkit == PeerState.Present && Net.HostHasMod(Guid), $"{Net.HostToolkit}");
            }
            else if (name == "world")
            {
                int v = int.Parse(arg); float t0 = Time.realtimeSinceStartup;
                while (_oldWs.Value != v && Time.realtimeSinceStartup - t0 < 10f) yield return null;
                Check("old client world: the host's per-world value arrives", _oldWs.Value == v, $"{_oldWs.Value}");
            }
        }

        private IEnumerator ClientLeaveOld()
        {
            yield return Wait(1f);
            WobblyNetworkManager.Instance?.Disconnect();
            UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu);
            var o = new Outcome();
            yield return Until(() => OnMainMenu, 120f, o);
            Check("old client leave: back on the main menu", o.Ok, $"{o.Seconds:F0} s");
        }

#if !OLDCLIENT
        // ================================================================== host side, current toolkit

        private IEnumerator HostRunOld()
        {
            var r = Remote; var peer = r.Peer;
            Info($"old peer: {peer}, mods {string.Join(", ", peer.ModVersions.Select(kv => kv.Key + " " + kv.Value))}");
            yield return Step("peers");
            yield return WaitFor(() => _clientReady, 10f);
            if (!_clientReady) Check("old peer: the client's raw hello reaches the host's typed handler", false, "nothing in 10 s after 'peers'");

            _pingSent.Clear(); _rtt.Clear();
            var res = new List<ModSendResult>();
            for (int n = 0; n < 10; n++) { int k = n; _pingSent[k] = Time.realtimeSinceStartup; res.Add(_ctl.To(peer, TPing, w => w.Write(k))); yield return Wait(0.1f); }
            yield return WaitFor(() => _rtt.Count == 10, 10f);
            Check("old peer: typed sends to a 0.4.4 peer are queued, and its raw replies reach typed handlers", res.All(x => x == ModSendResult.Queued) && _rtt.Count == 10,
                $"{string.Join(",", res.Distinct())}; {_rtt.Count} back");

            var big = _big.To(peer, TBig, w => w.Write(new byte[4000]));
            Check("old peer: a message over 1000 bytes returns PeerTooOld", big == ModSendResult.PeerTooOld, $"{big}");
            var tp = _ctl.ToPlayer(r, TToPlayer, w => w.Write("old"));
            Info($"old peer: ToPlayer to a 0.4.4 player returns {tp}");
            var sh = ModNotify.Show(this, r, ModNotifyPlace.Feed, "to an old peer");
            Check("old peer: ModNotify.Show to a 0.4.4 player returns PeerTooOld", sh == ModSendResult.PeerTooOld, $"{sh}");
            ModPromptAnswer ans = null;
            var pr = ModNotify.Prompt(this, r, "Old", "Old peer", new[] { "A" }, a => ans = a);
            yield return WaitFor(() => ans != null, 3f);
            Check("old peer: a prompt to a 0.4.4 player isn't shown and says why", pr.Result == ModSendResult.PeerTooOld && ans != null && ans.How == ModPromptEnd.NotShown,
                $"{pr.Result}, {ans}");

            if (Want("world"))
            {
                int v = UnityEngine.Random.Range(1, 100); if (v == _ws.Value) v = v % 99 + 1;
                _ws.Value = v;
                yield return Step("world", v.ToString());
            }
            int leftBefore = _peerLeft;
            yield return Step("leave", "", 20f);
            yield return WaitFor(() => Net.Players.Count == 1, 30f);
            Check("old peer: the host is alone after the old client leaves", Net.Players.Count == 1 && Net.Peers.Count == 0 && _peerLeft > leftBefore);
        }
#endif
    }
}
