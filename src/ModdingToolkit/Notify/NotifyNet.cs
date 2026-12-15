using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// <see cref="ModNotify"/> for another machine's player: the host sends typed messages on the toolkit's own channel
    /// (never the world channel, whose reader logs unknown messages on 0.3.x clients), marked for the player with ToPlayer.
    /// <list type="bullet">
    /// <item>1 Show: seq, place, text, seconds, colour (flag then RGBA), mod GUID.</item>
    /// <item>2 Clear: seq, place, mod GUID.</item>
    /// <item>3 Prompt: seq, id, title, text, choice count (0: the game's OK), choices, timeout.</item>
    /// <item>4 PromptClose: seq, id (the host closed it or it timed out).</item>
    /// <item>5 PromptAnswer, client to host: id, choice, how.</item>
    /// </list>
    /// Later toolkits append fields: readers ignore bytes they don't know and read a trailing field only when bytes remain.
    /// With ordered delivery off the EOS exe can reorder, so every host message carries a sequence number (see
    /// <see cref="NotifyFeature.Apply"/>), and a client remembers the last 64 closed prompt ids so a PromptClose that overtakes
    /// its Prompt still wins. Only Show is flood-limited (bursts of 30, then 10 a second): dropping a Clear or a prompt
    /// message would leave stale text or a stuck prompt.
    /// </summary>
    internal static class NotifyNet
    {
        internal static bool Ready;
        internal const string ChannelName = "cwan.moddingtoolkit.notify";
        private const byte TShow = 1, TClear = 2, TPrompt = 3, TClose = 4, TAnswer = 5;
        private const float Burst = 30f, PerSecond = 10f;

        private static ModChannel chan;
        private static ModdingToolkitPlugin owner;
        private static uint nextSeq, nextId;
        private static readonly Dictionary<uint, NotifyPrompts.Job> Pending = new Dictionary<uint, NotifyPrompts.Job>();
        private static readonly Queue<uint> ClosedOrder = new Queue<uint>();
        private static readonly HashSet<uint> Closed = new HashSet<uint>();
        private static float tokens = Burst, tokensAt;
        private static int dropped;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            owner = plugin;
            chan = NetFeature.Channel(plugin, ChannelName);
            chan.On(TShow, OnShow);
            chan.On(TClear, OnClear);
            chan.On(TPrompt, OnPrompt);
            chan.On(TClose, OnClose);
            chan.On(TAnswer, OnAnswer);
            NetFeature.SessionChanged += OnSession;
            Ready = true;
        }

        // ---- host: sending ----

        internal static ModSendResult SendShow(ModPlayer player, ModNotifyPlace place, string text, float seconds, Color color, string guid)
        {
            if (!Ready) return ModSendResult.Failed;
            uint seq = ++nextSeq;
            return Result(chan.ToPlayer(player, TShow, w =>
            {
                w.Write(seq); w.Write((byte)place); w.Write(text); w.Write(seconds);
                w.Write(true); w.Write(color.r); w.Write(color.g); w.Write(color.b); w.Write(color.a);
                w.Write(guid ?? "");
            }));
        }

        internal static ModSendResult SendClear(ModPlayer player, ModNotifyPlace place, string guid)
        {
            if (!Ready) return ModSendResult.Failed;
            uint seq = ++nextSeq;
            return Result(chan.ToPlayer(player, TClear, w => { w.Write(seq); w.Write((byte)place); w.Write(guid ?? ""); }));
        }

        internal static ModSendResult SendPrompt(NotifyPrompts.Job job, float timeout)
        {
            if (!Ready) return ModSendResult.Failed;
            uint seq = ++nextSeq, id = ++nextId;
            // A full prompt is ~750 bytes in plain letters, but accented or other scripts take 2 to 3 bytes a character and
            // can pass the 1000-byte frame. Then the text is cut (keeping title and choices) until it fits.
            string text = job.Text ?? "";
            ModSendResult raw;
            while (true)
            {
                string t = text;
                raw = chan.ToPlayer(job.Player, TPrompt, w =>
                {
                    w.Write(seq); w.Write(id); w.Write(job.Title ?? ""); w.Write(t);
                    var labels = job.OkOnly ? new string[0] : job.Labels;
                    w.Write((byte)labels.Length);
                    foreach (var l in labels) w.Write(l ?? "");
                    w.Write(timeout);
                });
                if ((raw != ModSendResult.TooLarge && raw != ModSendResult.PeerTooOld) || text.Length <= 20) break;
                text = text.Substring(0, text.Length * 2 / 3) + "…";
                NotifyFeature.Once("prompt-cut", "[notify] a prompt's text was cut to fit one network message");
            }
            var r = Result(raw);
            if (r == ModSendResult.Queued) { job.RemoteId = id; Pending[id] = job; }
            return r;
        }

        internal static void ClosePrompt(NotifyPrompts.Job job)
        {
            if (!Ready || !Pending.Remove(job.RemoteId)) return;
            uint seq = ++nextSeq, id = job.RemoteId;
            try { chan.ToPlayer(job.Player, TClose, w => { w.Write(seq); w.Write(id); }); } catch { }
        }

        /// <summary>A notify channel missing over there means a toolkit before 0.4.5.</summary>
        private static ModSendResult Result(ModSendResult r) => r == ModSendResult.NoChannel ? ModSendResult.PeerTooOld : r;

        // ---- client: answering ----

        internal static void SendAnswer(NotifyPrompts.Job job, int choice, ModPromptEnd how)
        {
            if (!Ready) return;
            uint id = job.RemoteId;
            try { chan.ToHost(TAnswer, w => { w.Write(id); w.Write(choice); w.Write((byte)how); }); }
            catch (Exception e) { NotifyFeature.Fail("answering the host's prompt", e); }
        }

        // ---- receiving ----

        private static bool FromHostFor(ModMessage m, out ModPlayer target)
        {
            target = null;
            if (m.From == null || !m.IsFromHost) return false;   // only another machine's host; the host shows its own players directly
            target = m.Target;
            return target != null && target.IsLocal && target.IsValid;
        }

        private static void OnShow(ModMessage m)
        {
            if (!FromHostFor(m, out var target)) return;
            if (!Take()) { if (dropped++ % 50 == 0) ModdingToolkitPlugin.LogSource?.LogWarning("[notify] the host sends text faster than 10 a second; some was skipped"); return; }
            var r = m.Reader;
            uint seq = r.ReadUInt32();
            var place = (ModNotifyPlace)r.ReadByte();
            string text = Clip(r.ReadString(), NotifyFeature.MaxText);
            float seconds = r.ReadSingle();
            var color = Color.white;
            if (r.ReadBoolean()) color = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            string guid = r.ReadString();
            if (!NotifyFeature.Valid(place) || text.Length == 0) return;
            if (float.IsNaN(seconds) || float.IsInfinity(seconds)) seconds = NotifyFeature.DefaultSeconds(place);
            NotifyFeature.Apply(target.GameController, place, text, Mathf.Min(seconds, 3600f), color, guid, seq);
            try { ConsoleFeature.Print($"[host] P{target.LocalPlayerId + 1} {place}: {text}"); } catch { }
        }

        private static void OnClear(ModMessage m)
        {
            if (!FromHostFor(m, out var target)) return;
            var r = m.Reader;
            uint seq = r.ReadUInt32();
            var place = (ModNotifyPlace)r.ReadByte();
            string guid = r.ReadString();
            if (NotifyFeature.Valid(place)) NotifyFeature.ApplyClear(target.GameController, place, guid, seq);
        }

        private static void OnPrompt(ModMessage m)
        {
            if (!FromHostFor(m, out var target)) return;
            var r = m.Reader;
            r.ReadUInt32();   // seq: prompts are ordered by their ids and the closed list instead
            uint id = r.ReadUInt32();
            string title = Clip(r.ReadString(), NotifyPrompts.MaxTitle), text = Clip(r.ReadString(), NotifyPrompts.MaxText);
            int n = r.ReadByte();
            var labels = new string[n];
            for (int i = 0; i < n; i++) labels[i] = Clip(r.ReadString(), NotifyPrompts.MaxChoiceText);
            var job = new NotifyPrompts.Job
            {
                Mod = owner, Player = target, Controller = target.GameController, Title = title, Text = text,
                OkOnly = n == 0, Labels = n == 0 ? null : labels, FromHost = true, RemoteId = id,
            };
            if (Closed.Contains(id)) return;   // its PromptClose came first
            if (n > NotifyPrompts.MaxChoices || !NotifyPrompts.Ready || !NotifyPrompts.Enqueue(job)) { SendAnswer(job, -1, ModPromptEnd.NotShown); job.Ended = true; }
        }

        private static void OnClose(ModMessage m)
        {
            if (!FromHostFor(m, out _)) return;
            var r = m.Reader;
            r.ReadUInt32();
            uint id = r.ReadUInt32();
            Remember(id);
            var job = NotifyPrompts.FromHostById(id);
            if (job != null) NotifyPrompts.CloseFromHost(job);
        }

        private static void OnAnswer(ModMessage m)
        {
            if (m.From == null || !Net.IsAuthority) return;
            var r = m.Reader;
            uint id = r.ReadUInt32();
            int choice = r.ReadInt32();
            var how = (ModPromptEnd)r.ReadByte();
            if (!Pending.TryGetValue(id, out var job)) return;
            var peer = Net.PeerOf(job.Player);
            if (peer == null || peer.ConnectionId != m.From.ConnectionId) return;   // only that player's machine answers
            Pending.Remove(id);
            int count = job.OkOnly ? 1 : job.Labels?.Length ?? 0;
            if (how == ModPromptEnd.Chosen && (choice < 0 || choice >= count)) how = ModPromptEnd.Failed;
            NotifyPrompts.End(job, how, choice);
        }

        // ---- upkeep ----

        internal static void Tick()
        {
            if (!Ready || Pending.Count == 0) return;
            float now = Time.unscaledTime;
            foreach (var kv in Pending.ToList())
            {
                var job = kv.Value;
                if (job.Ended) { Pending.Remove(kv.Key); continue; }
                if (job.Player == null || !job.Player.IsValid) { Pending.Remove(kv.Key); NotifyPrompts.End(job, WorldEvents.Loading ? ModPromptEnd.WorldUnloaded : ModPromptEnd.PlayerLeft, -1); continue; }
                if (now > job.Deadline) { ClosePrompt(job); NotifyPrompts.End(job, ModPromptEnd.TimedOut, -1); }
            }
        }

        /// <summary>The host's world unloads: its prompts on other machines end (those machines close them too).</summary>
        internal static void EndAllRemote(ModPromptEnd how)
        {
            if (!Ready || Pending.Count == 0) return;
            var all = Pending.Values.ToList();
            foreach (var job in all) ClosePrompt(job);   // takes each out of Pending first
            foreach (var job in all) NotifyPrompts.End(job, how, -1);
        }

        private static void OnSession()
        {
            var all = Pending.Values.ToList();
            Pending.Clear();   // first: a done that asks again starts afresh
            foreach (var job in all) NotifyPrompts.End(job, ModPromptEnd.WorldUnloaded, -1);
            NotifyPrompts.CloseAllFromHost();
            Closed.Clear(); ClosedOrder.Clear();
            nextSeq = 0; nextId = 0;
            tokens = Burst;
            NotifyFeature.ResetSequences();
        }

        private static void Remember(uint id)
        {
            if (!Closed.Add(id)) return;
            ClosedOrder.Enqueue(id);
            while (ClosedOrder.Count > 64) Closed.Remove(ClosedOrder.Dequeue());
        }

        private static bool Take()
        {
            float now = Time.unscaledTime;
            tokens = Mathf.Min(Burst, tokens + (now - tokensAt) * PerSecond);
            tokensAt = now;
            if (tokens < 1f) return false;
            tokens -= 1f;
            return true;
        }

        private static string Clip(string s, int max)
        {
            s = NotifyFeature.CleanText(s);
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }
    }
}
