using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Money for a player on another PC, on the cwan.moddingtoolkit.money channel. The host sends the change (Apply); her PC
    /// decides it, because only her PC knows whether her save is marked and what her balance is: a raise on an unmarked save is
    /// a gift she accepts or turns down, everything else applies at once. It answers with a Result. Readers ignore trailing bytes.
    /// An all-or-nothing take has a channel of its own, so that a peer's having it says who can do it: an older toolkit, given a
    /// take as an ordinary Apply, would take a part of it.
    /// </summary>
    internal static class MoneyNet
    {
        internal const string ChannelName = "cwan.moddingtoolkit.money";
        internal const string TakeChannelName = "cwan.moddingtoolkit.money.take";
        private const byte TypeApply = 1, TypeResult = 2, TypeTake = 1;
        private const int DetailBytes = 200, MinPrompt = 5, MaxPrompt = 300;
        private const float TakeWait = 10f, LogEvery = 60f;

        /// <summary>The receiver's prompt, in seconds. Only the host's value counts: it goes out with each Apply.</summary>
        internal static float PromptSeconds = 60f;
        /// <summary>How long a PC that turned a gift down refuses the next one.</summary>
        internal static float QuietSeconds = 30f;
        // KitProbe only.
        internal static bool ForceGamePath, ForceUnmarked, DropNextApply, ForceNoTake;

        private static ModChannel channel, takes;
        private static ModdingToolkitPlugin toolkit;
        internal static PluginBase Toolkit => toolkit;

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[money] " + s);
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[money] " + s);

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            toolkit = plugin;
            channel = NetFeature.Channel(plugin, ChannelName);
            channel.MaxMessageSize = 1000;
            channel.On(TypeApply, OnApply);
            channel.On(TypeResult, OnResult);
            takes = NetFeature.Channel(plugin, TakeChannelName);
            takes.MaxMessageSize = 1000;
            takes.On(TypeTake, OnTake);
            takes.On(TypeResult, OnResult);
            NetFeature.PeerLeft += OnPeerLeft;
            NetFeature.SessionChanged += OnSessionChanged;
            WorldEvents.UnloadingHandlers += _ => FailAll();
        }

        private static string N(long v) => v.ToString("N0", CultureInfo.InvariantCulture);

        // ---- the host ----

        private sealed class Sent
        {
            internal ModPlayer Player;
            internal string Name;
            internal uint ConnectionId;
            internal PluginBase Mod;
            internal Action<ModMoneyResult> Done;
            internal Action<ModCommandResult, string> Release;
            internal float Deadline;
            internal int PromptSeconds;
            internal int Take;   // the amount of an all-or-nothing take; 0 for a change
        }

        // Takes that got TimedOut or TargetLeft: if the money went after all, the host's log says so.
        private static readonly Dictionary<uint, Sent> Late = new Dictionary<uint, Sent>();

        private static readonly Dictionary<uint, Sent> Pending = new Dictionary<uint, Sent>();
        private static readonly Dictionary<uint, float> UnknownLogged = new Dictionary<uint, float>();   // by ConnectionId
        private static readonly HashSet<uint> WrongSender = new HashSet<uint>();
        private static readonly HashSet<uint> BadFrame = new HashSet<uint>();
        private static uint nextId;

        internal static int PendingCount => Pending.Count;

        /// <summary>How long the host waits for an answer: a raise may sit behind her prompt.</summary>
        internal static float HostWait(bool set, int amount) => set || amount > 0 ? PromptSeconds + 15f : TakeWait;

        internal static void SendApply(ModPlayer player, PluginBase mod, bool set, int amount, string actorName, Action<ModMoneyResult> done)
        {
            uint id = ++nextId;
            float wait = HostWait(set, amount);
            int prompt = (int)Math.Min(ushort.MaxValue, Math.Ceiling((double)PromptSeconds));
            var sent = new Sent
            {
                Player = player, Name = player.Name, ConnectionId = player.ConnectionId, Mod = mod, Done = done,
                Release = ConsoleFeature.HoldCurrent(wait), Deadline = Time.unscaledTime + wait, PromptSeconds = prompt,
            };
            Pending[id] = sent;
            var result = channel.ToPlayer(player, TypeApply, w =>
            {
                w.Write(id);
                w.Write(set);
                w.Write(amount);
                w.Write((ushort)prompt);
                w.Write(CutBytes(actorName ?? "", 120));
                w.Write(mod.Info.Metadata.GUID);
                w.Write(CutBytes(mod.Info.Metadata.Name ?? "", 120));
            });
            if (result == ModSendResult.Queued) return;
            Pending.Remove(id);
            Complete(sent, ModMoneyStatus.Failed, ModMoneyOutcome.Failed, null, null, sent.Name + "'s PC couldn't be reached (" + result + ").");
        }

        internal static void SendTake(ModPlayer player, PluginBase mod, int amount, string actorName, Action<ModMoneyResult> done)
        {
            uint id = ++nextId;
            var sent = new Sent
            {
                Player = player, Name = player.Name, ConnectionId = player.ConnectionId, Mod = mod, Done = done, Take = amount,
                Release = ConsoleFeature.HoldCurrent(TakeWait), Deadline = Time.unscaledTime + TakeWait,
            };
            Pending[id] = sent;
            var result = takes.ToPlayer(player, TypeTake, w =>
            {
                w.Write(id);
                w.Write(amount);
                w.Write(CutBytes(actorName ?? "", 120));
                w.Write(mod.Info.Metadata.GUID);
                w.Write(CutBytes(mod.Info.Metadata.Name ?? "", 120));
            });
            if (result == ModSendResult.Queued) return;
            Pending.Remove(id);
            Complete(sent, ModMoneyStatus.Failed, ModMoneyOutcome.Failed, null, null, sent.Name + "'s PC couldn't be reached (" + result + ").");
        }

        private static void Complete(Sent s, ModMoneyStatus status, ModMoneyOutcome outcome, int? before, int? after, string reason)
        {
            var result = new ModMoneyResult(s.Player, status, before, after, outcome, false, reason);
            if (s.Done != null) Callbacks.Guard(s.Mod, "money result", () => s.Done(result));
            s.Release?.Invoke(PlayerMoney.KindOf(result), result.Reason);
        }

        private static void OnResult(ModMessage msg)
        {
            if (!Net.IsAuthority || msg.From == null) return;
            uint id; byte status, outcome; int? before = null, after = null; string detail;
            try
            {
                var r = msg.Reader;
                id = r.ReadUInt32();
                status = r.ReadByte();
                outcome = r.ReadByte();
                bool has = r.ReadBoolean(); int v = r.ReadInt32(); if (has) before = v;
                has = r.ReadBoolean(); v = r.ReadInt32(); if (has) after = v;
                detail = r.ReadString();
            }
            catch (Exception e)
            {
                if (BadFrame.Add(msg.From.ConnectionId)) Warn("an answer from " + msg.From.Name + " couldn't be read (logged once a session): " + e.Message);
                return;
            }
            uint from = msg.From.ConnectionId;
            if (!Pending.TryGetValue(id, out var s))
            {
                if (Late.TryGetValue(id, out var late) && late.ConnectionId == from)
                {
                    Late.Remove(id);
                    bool fell = before.HasValue && after.HasValue && after.Value < before.Value;
                    if (status == (byte)ModMoneyStatus.Done || fell)
                    {
                        Log(string.Format(CultureInfo.InvariantCulture, "{0} took {1:N0} from {2} (player {3}) after the answer had been given up: the money is gone ({4} -> {5})",
                            late.Mod.Info.Metadata.GUID, fell ? (long)before.Value - after.Value : late.Take, late.Name, late.Player.Id, before, after));
                        return;
                    }
                }
                float now = Time.realtimeSinceStartup;
                if (!UnknownLogged.TryGetValue(from, out var at) || now - at >= LogEvery)
                {
                    UnknownLogged[from] = now;
                    Log($"an answer nobody waits for from {msg.From.Name}: id {id}, status {status}, outcome {outcome}, {before?.ToString() ?? "?"} -> {after?.ToString() ?? "?"}");
                }
                return;
            }
            if (from != s.ConnectionId)
            {
                if (WrongSender.Add(from)) Warn(msg.From.Name + " answered for another player's money; ignored (logged once a session)");
                return;
            }
            // The sender's bytes: only known values, and one short line of detail.
            var st = (ModMoneyStatus)status;
            var what = (ModMoneyOutcome)outcome;
            if (!Enum.IsDefined(typeof(ModMoneyStatus), st) || !Enum.IsDefined(typeof(ModMoneyOutcome), what) || what == ModMoneyOutcome.NoToolkit)
            {
                st = ModMoneyStatus.Failed;
                what = ModMoneyOutcome.Failed;
                detail = "";
            }
            detail = CutBytes((detail ?? "").Replace('\r', ' ').Replace('\n', ' '), DetailBytes);
            Pending.Remove(id);
            Complete(s, st, what, before, after, ReasonFor(s, st, what, detail));
        }

        private static string ReasonFor(Sent s, ModMoneyStatus status, ModMoneyOutcome outcome, string detail)
        {
            if (status == ModMoneyStatus.NotEnough) return PlayerMoney.NotEnough(s.Name);
            if (s.Take > 0 && status == ModMoneyStatus.Unchanged) return PlayerMoney.Held(s.Name);
            switch (outcome)
            {
                case ModMoneyOutcome.Applied:
                case ModMoneyOutcome.Accepted: return null;
                case ModMoneyOutcome.Refused: return s.Name + " said no to the gift.";
                case ModMoneyOutcome.TimedOut: return s.Name + " didn't answer within " + s.PromptSeconds.ToString(CultureInfo.InvariantCulture) + " s, so nothing changed.";
                case ModMoneyOutcome.GiftPending: return s.Name + " already has a gift waiting.";
                case ModMoneyOutcome.RecentlyRefused: return s.Name + " just turned a gift down; try again in a moment.";
                case ModMoneyOutcome.TargetLeft: return s.Name + " left before answering.";
                default:
                    return string.IsNullOrEmpty(detail) ? "That didn't work on " + s.Name + "'s PC (see their log)." : s.Name + "'s PC: " + detail;
            }
        }

        private static void OnPeerLeft(ModPeer peer)
        {
            UnknownLogged.Remove(peer.ConnectionId);
            WrongSender.Remove(peer.ConnectionId);
            BadFrame.Remove(peer.ConnectionId);
            foreach (var kv in new List<KeyValuePair<uint, Sent>>(Pending))
                if (kv.Value.ConnectionId == peer.ConnectionId && Pending.Remove(kv.Key))
                    GiveUp(kv.Key, kv.Value, ModMoneyOutcome.TargetLeft, kv.Value.Name + " left before answering.");
        }

        private static void FailAll()
        {
            var all = new List<Sent>(Pending.Values);
            var ids = new List<uint>(Pending.Keys);
            Pending.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                var s = all[i];
                // A take may still go through on their PC: a late answer is logged.
                if (s.Take > 0) Late[ids[i]] = s;
                Complete(s, ModMoneyStatus.NotInWorld, ModMoneyOutcome.Failed, null, null,
                    "The world changed before " + s.Name + " answered" + (s.Take > 0 ? "; the money may still change." : "."));
            }
        }

        internal static void Tick()
        {
            if (Pending.Count == 0) return;
            float now = Time.unscaledTime;
            foreach (var kv in new List<KeyValuePair<uint, Sent>>(Pending))
            {
                var s = kv.Value;
                if (!s.Player.IsValid)
                {
                    if (Pending.Remove(kv.Key)) GiveUp(kv.Key, s, ModMoneyOutcome.TargetLeft, s.Name + " left before answering.");
                }
                else if (now > s.Deadline && Pending.Remove(kv.Key))
                    GiveUp(kv.Key, s, ModMoneyOutcome.TimedOut, "No answer from " + s.Name + "'s PC; the money may still change.");
            }
        }

        private static void GiveUp(uint id, Sent s, ModMoneyOutcome outcome, string reason)
        {
            if (s.Take > 0) Late[id] = s;
            Complete(s, ModMoneyStatus.Failed, outcome, null, null, reason);
        }

        // ---- the receiver's PC ----

        private sealed class Gift
        {
            internal ModMessage Message;
            internal uint Id;
            internal ModPlayer Target;
            internal PluginBase Mod;
            internal string ModLabel, Actor, Guid;
            internal bool Set, ForMode;   // ForMode: a game mode closed the prompt
            internal int Amount, Session;
            internal ModPrompt Prompt;
        }

        private static readonly Dictionary<uint, Gift> GiftPrompts = new Dictionary<uint, Gift>();   // by NetworkId
        private static readonly Dictionary<uint, float> TurnedDown = new Dictionary<uint, float>();
        private static int session;
        private static bool notHostLogged;

        /// <summary>The gift prompt open for that player of this PC, or null.</summary>
        internal static ModPrompt OpenGift(ModPlayer player) => player != null && GiftPrompts.TryGetValue(player.NetworkId, out var g) ? g.Prompt : null;

        private static void OnSessionChanged()
        {
            FailAll();
            UnknownLogged.Clear();
            Late.Clear();
            WrongSender.Clear();
            BadFrame.Clear();
            notHostLogged = false;
            session++;   // the closed prompts answer nothing
            var open = new List<Gift>(GiftPrompts.Values);
            GiftPrompts.Clear();
            TurnedDown.Clear();
            foreach (var g in open) g.Prompt?.Close();
        }

        /// <summary>
        /// A game mode started on this joined PC: the gifts that wait for an answer close, except those of the mod in control
        /// (a script's own).
        /// </summary>
        internal static void CloseForMode(string inControl)
        {
            foreach (var g in new List<Gift>(GiftPrompts.Values))
            {
                if (!string.IsNullOrEmpty(inControl) && g.Guid == inControl) continue;
                g.ForMode = true;
                g.Prompt?.Close();
            }
        }

        private static void OnApply(ModMessage msg)
        {
            if (!msg.IsFromHost)
            {
                if (!notHostLogged) { notHostLogged = true; Warn("a money change that isn't from the host was ignored (logged once a session)"); }
                return;
            }
            var g = new Gift { Message = msg, Session = session };
            int prompt; string guid;
            try
            {
                var r = msg.Reader;
                g.Id = r.ReadUInt32();
                g.Set = r.ReadBoolean();
                g.Amount = r.ReadInt32();
                prompt = r.ReadUInt16();
                g.Actor = r.ReadString();
                guid = r.ReadString();
                r.ReadString();   // the mod's name, when this PC doesn't have it
            }
            catch (Exception e) { Warn("a money change from the host couldn't be read: " + e.Message); return; }
            if (DropNextApply) { DropNextApply = false; return; }

            var target = msg.Target;
            if (target == null || !target.IsLocal) { Reply(g, ModMoneyStatus.Failed, ModMoneyOutcome.Failed, null, null, "that player isn't on this PC"); return; }
            g.Target = target;
            g.Guid = guid;
            if (PluginTable.TryGet(guid, out var info)) g.Mod = PluginTable.Instance(info);
            if (g.Mod == null) { g.Mod = toolkit; g.ModLabel = guid; }

            var read = PlayerMoney.Read(target);
            if (read == null) { Reply(g, ModMoneyStatus.NoSave, ModMoneyOutcome.Failed, null, null, "their save hasn't loaded yet"); return; }
            int delta = PlayerMoney.Delta(g.Set, g.Amount, read.Value);
            if (delta <= 0 || (!ForceUnmarked && AchievementsFeature.MineMarked() == true))
            {
                Apply(g, ModMoneyOutcome.Applied);
                return;
            }
            if (GiftPrompts.ContainsKey(target.NetworkId)) { Reply(g, ModMoneyStatus.Unchanged, ModMoneyOutcome.GiftPending, read, read, ""); return; }
            if (TurnedDown.TryGetValue(target.NetworkId, out var at) && Time.unscaledTime < at + QuietSeconds)
            {
                Reply(g, ModMoneyStatus.Unchanged, ModMoneyOutcome.RecentlyRefused, read, read, "");
                return;
            }

            var text = g.Set ? g.Actor + " wants to set your money to " + N(g.Amount) + " (+" + N(delta) + ")." : g.Actor + " wants to give you " + N(g.Amount) + ".";
            if (Achievements.Available) text += " Accepting switches achievements off in this PC's save (slot " + ModWorld.SaveSlot + ") for good; it's backed up first.";
            text += " Accept?";
            var shown = ModNotify.Prompt(toolkit, target, "A gift from " + g.Actor, text, new[] { "Accept", "No thanks" }, a => Answered(g, a),
                new ModPromptOptions { TimeoutSeconds = Math.Max(MinPrompt, Math.Min(MaxPrompt, prompt)) });
            g.Prompt = shown;
            // Not shown: its NotShown answer comes on the next frame and replies.
            if (shown.Result == ModSendResult.RanHere) GiftPrompts[target.NetworkId] = g;
        }

        private static void OnTake(ModMessage msg)
        {
            if (!msg.IsFromHost)
            {
                if (!notHostLogged) { notHostLogged = true; Warn("a money change that isn't from the host was ignored (logged once a session)"); }
                return;
            }
            var g = new Gift { Message = msg };
            string guid;
            try
            {
                var r = msg.Reader;
                g.Id = r.ReadUInt32();
                g.Amount = r.ReadInt32();
                g.Actor = r.ReadString();
                guid = r.ReadString();
                r.ReadString();   // the mod's name, when this PC doesn't have it
            }
            catch (Exception e) { Warn("a money change from the host couldn't be read: " + e.Message); return; }

            var target = msg.Target;
            if (g.Amount < 1) { Reply(g, ModMoneyStatus.Failed, ModMoneyOutcome.Failed, null, null, "nothing to take"); return; }
            if (target == null || !target.IsLocal) { Reply(g, ModMoneyStatus.Failed, ModMoneyOutcome.Failed, null, null, "that player isn't on this PC"); return; }
            if (PluginTable.TryGet(guid, out var info)) g.Mod = PluginTable.Instance(info);
            if (g.Mod == null) { g.Mod = toolkit; g.ModLabel = guid; }
            if (!PlayerMoney.Available || !ModWorld.IsFreeRoam) { Reply(g, ModMoneyStatus.Unavailable, ModMoneyOutcome.Failed, null, null, "money can't be taken there now"); return; }

            var result = PlayerMoney.TakeHere(target, g.Mod, g.Amount, g.ModLabel);
            bool ok = result.Status == ModMoneyStatus.Done;
            Reply(g, result.Status, ok ? ModMoneyOutcome.Applied : ModMoneyOutcome.Failed, result.Before, result.After,
                result.Status == ModMoneyStatus.NoSave ? "their save hasn't loaded yet"
                : result.Status == ModMoneyStatus.Unchanged ? PlayerMoney.Held(target.Name) : "");
            if (result.Status == ModMoneyStatus.Done) PlayerMoney.Told(target, g.Actor, result);
        }

        private static void Answered(Gift g, ModPromptAnswer answer)
        {
            if (g.Session != session) return;   // the session ended: nobody waits
            var id = g.Target.NetworkId;
            if (GiftPrompts.TryGetValue(id, out var open) && open == g) GiftPrompts.Remove(id);
            var how = answer.How;
            if (how == ModPromptEnd.Chosen && answer.Choice == 0) { Apply(g, ModMoneyOutcome.Accepted); return; }
            var read = PlayerMoney.Read(g.Target);
            switch (how)
            {
                case ModPromptEnd.Chosen:   // "No thanks"
                    TurnedDown[id] = Time.unscaledTime;
                    Reply(g, ModMoneyStatus.Unchanged, ModMoneyOutcome.Refused, read, read, "");
                    break;
                case ModPromptEnd.Closed:
                    if (g.ForMode) { Reply(g, ModMoneyStatus.Failed, ModMoneyOutcome.Failed, read, read, "a game mode started before she answered"); break; }
                    Reply(g, ModMoneyStatus.Unchanged, ModMoneyOutcome.Refused, read, read, "");
                    break;
                case ModPromptEnd.TimedOut:
                    TurnedDown[id] = Time.unscaledTime;
                    Reply(g, ModMoneyStatus.Unchanged, ModMoneyOutcome.TimedOut, read, read, "");
                    break;
                case ModPromptEnd.PlayerLeft:
                    Reply(g, ModMoneyStatus.Unchanged, ModMoneyOutcome.TargetLeft, read, read, "");
                    break;
                case ModPromptEnd.ClosedByGame:
                    Reply(g, ModMoneyStatus.Unchanged, ModMoneyOutcome.Failed, read, read, "the game closed the gift prompt before she answered");
                    break;
                case ModPromptEnd.WorldUnloaded:
                    Reply(g, ModMoneyStatus.Unchanged, ModMoneyOutcome.Failed, read, read, "the world changed before she answered");
                    break;
                case ModPromptEnd.NotShown:
                    Reply(g, ModMoneyStatus.Unchanged, ModMoneyOutcome.Failed, read, read, "couldn't show the gift prompt (" + g.Prompt?.Error + ")");
                    break;
                default:
                    Reply(g, ModMoneyStatus.Unchanged, ModMoneyOutcome.Failed, read, read, "");
                    break;
            }
        }

        // Applies against the balance now, answers, then tells the receiver.
        private static void Apply(Gift g, ModMoneyOutcome outcome)
        {
            bool markedBefore = AchievementsFeature.MineMarked() == true;
            var r = PlayerMoney.ApplyHere(g.Target, g.Mod, g.Set, g.Amount, out var markFailed, g.ModLabel);
            bool ok = r.Status == ModMoneyStatus.Done || r.Status == ModMoneyStatus.Unchanged;
            string detail = markFailed ? "your save couldn't be marked, so nothing was added" : "";
            Reply(g, r.Status, ok ? outcome : ModMoneyOutcome.Failed, r.Before, r.After, detail);
            if (r.Status != ModMoneyStatus.Done || r.Before == null || r.After == null) return;

            long moved = (long)r.After.Value - r.Before.Value;
            var text = g.Set ? g.Actor + " set your money to " + N(r.After.Value)
                : moved >= 0 ? g.Actor + " gave you " + N(moved) : g.Actor + " took " + N(-moved) + " from you";
            if (ModWorld.Kind == WorldKind.Space) text += " (Space money)";
            if (outcome == ModMoneyOutcome.Accepted && !markedBefore && AchievementsFeature.MineMarked() == true)
                text += ". Achievements are now off in your save (slot " + ModWorld.SaveSlot + ").";
            ModNotify.Show(toolkit, g.Target, ModNotifyPlace.Feed, text);
        }

        private static void Reply(Gift g, ModMoneyStatus status, ModMoneyOutcome outcome, int? before, int? after, string detail)
        {
            detail = CutBytes(detail ?? "", DetailBytes);
            g.Message.Reply(TypeResult, w =>
            {
                w.Write(g.Id);
                w.Write((byte)status);
                w.Write((byte)outcome);
                w.Write(before.HasValue);
                w.Write(before ?? 0);
                w.Write(after.HasValue);
                w.Write(after ?? 0);
                w.Write(detail);
            });
        }

        private static string CutBytes(string s, int bytes)
        {
            s = s ?? "";
            int n = Math.Min(s.Length, bytes);
            while (n > 0 && (Encoding.UTF8.GetByteCount(s.Substring(0, n)) > bytes || char.IsHighSurrogate(s[n - 1]))) n--;
            return s.Substring(0, n);
        }
    }
}
