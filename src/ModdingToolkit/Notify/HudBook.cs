using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>Whether a player's PC can show <see cref="ModHud"/>. (0.9.0)</summary>
    public enum ModHudReach
    {
        /// <summary>No toolkit there, one without this display, a game where it isn't available, or a PC that doesn't answer.</summary>
        No = 0,
        /// <summary>Just joined, its toolkit hasn't said hello yet: ask again in a second.</summary>
        NotYet,
        /// <summary>It can.</summary>
        Yes,
    }

    /// <summary>
    /// What <see cref="ModHud"/> shows and, between PCs, the rules that keep it there. No game types: the clock and the send
    /// functions are passed in, and the offline tests run a <see cref="Host"/> against a <see cref="Guest"/>.
    /// </summary>
    internal static class HudBook
    {
        internal const int MaxText = 200, MaxDetails = 80;
        internal const float MaxSeconds = 24f * 3600f;
        internal const double SameMoment = 0.25;
        internal const double ChangeEvery = 0.25, Again = 1, GiveUp = 10, SlowAgain = 5, FirstRefresh = 5, RefreshEvery = 60;

        private const int MostWaiting = 64;
        internal const byte HasCard = 1, CountsLeft = 2, CountsPassed = 4;   // State's flags
        internal const byte Taken = 1, CantDraw = 2;                         // Answer's byte; 0: don't answer

        internal enum Clock : byte { None, Left, Passed }

        /// <summary>One display, cleaned and cut. <see cref="Moment"/> is on this PC's stopwatch: the end or the start.</summary>
        internal sealed class Card
        {
            internal string Text, Details = "";
            internal Clock Kind;
            internal double Moment;

            internal static Card Of(string text, string details, Clock kind, double seconds, double now) => new Card
            {
                Text = text,
                Details = details ?? "",
                Kind = kind,
                Moment = kind == Clock.Left ? now + seconds : kind == Clock.Passed ? now - seconds : 0d,
            };

            /// <summary>What the clock says at <paramref name="now"/>: seconds left or passed, never under 0.</summary>
            internal double Seconds(double now) =>
                Kind == Clock.Left ? Math.Max(0d, Moment - now) : Kind == Clock.Passed ? Math.Max(0d, now - Moment) : 0d;

            /// <summary>Showing this again would change nothing.</summary>
            internal bool Same(Card other) =>
                other != null && Text == other.Text && Details == other.Details && Kind == other.Kind
                && Math.Abs(Moment - other.Moment) < SameMoment;
        }

        /// <summary>Message 1: the whole picture for one player, also "nothing".</summary>
        internal struct State
        {
            internal uint Seq;
            internal byte Flags;
            internal string Text, Details;
            internal float Seconds;
        }

        // ---- who can show it ----

        /// <summary>What the host knows about the PC of another PC's player.</summary>
        internal enum Peer
        {
            Gone,        // the connection isn't there any more
            Pending,     // joined, its hello hasn't arrived
            NoToolkit,
            NoChannel,   // a toolkit without the display, or a game where it can't work
            Ready,
        }

        internal struct Facts
        {
            internal bool Player;      // there is one, asked on the main thread
            internal bool Valid;       // and still in the game
            internal bool Local;
            internal bool Draws;       // local: the display works here and for them
            internal bool Session;     // in a multiplayer session
            internal bool Authority;   // this PC is the host
            internal Peer Peer;
            internal bool Blocked;     // that PC said it can't draw, or doesn't answer
        }

        internal static ModHudReach Decide(Facts f)
        {
            if (!f.Player || !f.Valid) return ModHudReach.No;
            if (f.Local) return f.Draws ? ModHudReach.Yes : ModHudReach.No;
            if (!f.Session || !f.Authority) return ModHudReach.No;
            if (f.Peer == Peer.Pending) return ModHudReach.NotYet;
            return f.Peer == Peer.Ready && !f.Blocked ? ModHudReach.Yes : ModHudReach.No;
        }

        private static bool Newer(uint a, uint b) => (int)(a - b) > 0;

        // ---- the host ----

        private sealed class Remote
        {
            internal object Player;
            internal string Guid;
            internal Card Card;
            internal uint Seq;
            internal double SentAt, FirstTry, NextRefresh, LastChange = double.NegativeInfinity;
            internal bool Taken, Refused, Silent, Dirty, Removing;
            internal readonly List<uint> Waiting = new List<uint>();   // sent and not answered yet, oldest first; FirstTry is the oldest's
        }

        /// <summary>What the host keeps for each player on another PC.</summary>
        internal sealed class Host
        {
            private readonly Func<double> now;
            private readonly Action<object, State> send;
            private readonly Func<object, bool> valid;
            private readonly Dictionary<uint, Remote> remotes = new Dictionary<uint, Remote>();
            private readonly List<uint> ids = new List<uint>();
            private uint next;

            internal Host(Func<double> now, Action<object, State> send, Func<object, bool> valid)
            {
                this.now = now; this.send = send; this.valid = valid;
            }

            internal int Count => remotes.Count;

            /// <summary>That PC said it can't draw, or doesn't answer.</summary>
            internal bool Blocked(uint id) => remotes.TryGetValue(id, out var r) && (r.Refused || r.Silent);

            /// <summary>False when that PC said it can't draw.</summary>
            internal bool Show(uint id, object player, string guid, Card card)
            {
                if (!remotes.TryGetValue(id, out var r)) remotes[id] = r = new Remote();
                else if (r.Refused) return false;
                else if (r.Guid == guid && card.Same(r.Card)) return true;
                r.Player = player;
                r.Guid = guid;
                r.Card = card;
                r.Removing = false;
                Changed(r);
                return true;
            }

            /// <summary>Only this mod's card goes.</summary>
            internal void Clear(uint id, string guid)
            {
                if (!remotes.TryGetValue(id, out var r) || r.Guid != guid || r.Removing) return;
                r.Card = null;
                r.Removing = true;
                Changed(r);
            }

            private void Changed(Remote r)
            {
                r.Seq = ++next;
                r.Dirty = true;
            }

            internal void Tick()
            {
                if (remotes.Count == 0) return;
                double t = now();
                ids.Clear();
                ids.AddRange(remotes.Keys);
                foreach (var id in ids)
                {
                    var r = remotes[id];
                    if (!valid(r.Player)) { remotes.Remove(id); continue; }
                    // Asked first: a card that changes all the time would otherwise never get here.
                    if (!r.Silent && !r.Refused && r.Waiting.Count > 0 && t - r.FirstTry >= GiveUp)
                    {
                        r.Silent = true;
                        r.Dirty = false;
                        r.Waiting.Clear();
                        r.Seq = ++next;
                        Send(r);
                    }
                    else if (r.Dirty)
                    {
                        if (t - r.LastChange < ChangeEvery) continue;
                        r.Dirty = false;
                        r.Taken = false;
                        r.LastChange = t;
                        if (r.Waiting.Count == 0) r.FirstTry = t;   // not again while an older one is still unanswered
                        if (!r.Waiting.Contains(r.Seq)) r.Waiting.Add(r.Seq);
                        if (r.Waiting.Count > MostWaiting) r.Waiting.RemoveAt(0);
                        Send(r);
                    }
                    else if (!r.Taken)
                    {
                        if (t - r.SentAt >= (r.Silent || r.Refused ? SlowAgain : Again)) Send(r);
                    }
                    else if (r.Card != null && t >= r.NextRefresh)
                    {
                        r.NextRefresh = t + RefreshEvery;
                        Send(r);
                    }
                }
            }

            private void Send(Remote r)
            {
                double t = now();
                r.SentAt = t;
                var s = new State { Seq = r.Seq, Text = "", Details = "" };
                if (r.Card != null && !r.Silent)
                {
                    s.Flags = (byte)(HasCard | (r.Card.Kind == Clock.Left ? CountsLeft : r.Card.Kind == Clock.Passed ? CountsPassed : 0));
                    s.Text = r.Card.Text;
                    s.Details = r.Card.Details;
                    s.Seconds = (float)r.Card.Seconds(t);   // at this moment, so no common clock is needed
                }
                send(r.Player, s);
            }

            /// <summary>Message 2. <paramref name="fromItsPc"/>: did it come from the PC of the player it answers for.</summary>
            internal void Answer(uint seq, byte result, Func<object, bool> fromItsPc)
            {
                foreach (var kv in remotes)
                {
                    var r = kv.Value;
                    if (r.Seq != seq && !r.Waiting.Contains(seq)) continue;
                    if (!fromItsPc(r.Player)) return;
                    if (r.Seq != seq && result == Taken)
                    {
                        // An older one: that PC is alive, but hasn't said it has what's current.
                        r.FirstTry = now();
                        r.Waiting.RemoveAll(n => !Newer(n, seq));
                        if (r.Silent)
                        {
                            // Giving up cleared the list, so this number was sent during the silence: the PC is back.
                            r.Silent = false;
                            if (r.Card != null) Changed(r);
                        }
                        return;
                    }
                    if (result == Taken || result == CantDraw) r.Waiting.Clear();
                    if (result == CantDraw)
                    {
                        if (r.Refused) return;
                        r.Refused = true;
                        r.Card = null;
                        r.Seq = ++next;
                        r.Taken = r.Dirty = false;
                        Send(r);
                    }
                    else if (result == Taken)
                    {
                        if (r.Removing && !r.Refused) { remotes.Remove(kv.Key); return; }
                        if (r.Silent)
                        {
                            r.Silent = false;
                            if (r.Card != null) { Changed(r); return; }   // it's back: now the card itself, with the seconds of that moment
                        }
                        if (!r.Taken) r.NextRefresh = now() + FirstRefresh;
                        r.Taken = true;
                    }
                    return;
                }
            }

            /// <summary>That PC has just loaded a world: send it what it should show.</summary>
            internal void Ask(Func<object, bool> onThatPc)
            {
                foreach (var r in remotes.Values)
                {
                    if (!onThatPc(r.Player)) continue;
                    r.Refused = r.Silent = false;
                    r.Waiting.Clear();
                    r.Dirty = true;
                }
            }

            /// <summary>The world unloads: "nothing" once to each, then everything is forgotten.</summary>
            internal void Unload()
            {
                foreach (var r in remotes.Values)
                {
                    if (!valid(r.Player)) continue;
                    r.Card = null;
                    r.Seq = ++next;
                    Send(r);
                }
                remotes.Clear();
            }

            /// <summary>The session changed.</summary>
            internal void Reset()
            {
                remotes.Clear();
                next = 0;
            }
        }

        // ---- the joined PC ----

        private sealed class Held
        {
            internal uint Seq;
            internal Card Card;
            internal object Target;
        }

        /// <summary>What a joined PC keeps for each of its players.</summary>
        internal sealed class Guest
        {
            private readonly Func<double> now;
            private readonly Action<object, Card> show;      // null: the host's card goes
            private readonly Action<object, double> retime;
            private readonly Dictionary<uint, Held> held = new Dictionary<uint, Held>();

            internal Guest(Func<double> now, Action<object, Card> show, Action<object, double> retime)
            {
                this.now = now; this.show = show; this.retime = retime;
            }

            /// <summary>A State from the host for a player of this PC. Returns the answer, or 0 for none.</summary>
            internal byte Receive(uint id, object target, State s, bool loading, bool canDraw)
            {
                if (loading) return 0;
                Card card = null;
                if ((s.Flags & HasCard) != 0 && !string.IsNullOrEmpty(s.Text))
                {
                    var kind = (s.Flags & CountsLeft) != 0 ? Clock.Left : (s.Flags & CountsPassed) != 0 ? Clock.Passed : Clock.None;
                    float seconds = float.IsNaN(s.Seconds) || float.IsInfinity(s.Seconds) ? 0f : Math.Max(0f, Math.Min(MaxSeconds, s.Seconds));
                    card = Card.Of(s.Text, s.Details, kind, seconds, now());
                }
                byte answer = card != null && !canDraw ? CantDraw : Taken;
                if (!held.TryGetValue(id, out var h)) held[id] = h = new Held();
                else if (Newer(h.Seq, s.Seq)) return 0;
                else if (h.Seq == s.Seq && (card == null || h.Card != null))
                {
                    // The same again: a late first message would leave the clock behind, so the earlier moment wins.
                    if (card != null && card.Kind != Clock.None && card.Moment < h.Card.Moment)
                    {
                        h.Card.Moment = card.Moment;
                        retime(target, card.Moment);
                    }
                    return answer;
                }
                h.Seq = s.Seq;
                h.Card = card;
                h.Target = target;
                show(target, card);
                return answer;
            }

            /// <summary>The seq to answer "can't draw" with, for a player whose display has just failed.</summary>
            internal bool Last(Func<object, bool> target, out uint seq)
            {
                foreach (var h in held.Values)
                {
                    if (h.Card == null || !target(h.Target)) continue;
                    seq = h.Seq;
                    return true;
                }
                seq = 0;
                return false;
            }

            /// <summary>The world unloads: the cards go, the order of the host's messages stays.</summary>
            internal void Unload()
            {
                foreach (var h in held.Values) h.Card = null;
            }

            /// <summary>The session changed: everything from the host goes.</summary>
            internal void Reset() => held.Clear();
        }
    }
}
