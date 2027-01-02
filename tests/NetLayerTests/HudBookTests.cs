using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using Xunit;

// ModHud's host and joined PC against each other, with a link that can lose, delay and swap messages.
public class HudBookTests
{
    private sealed class Link
    {
        internal double Now;
        internal readonly HudBook.Host Host;
        internal readonly HudBook.Guest Guest;
        internal HudBook.Card Shown;
        internal readonly List<HudBook.State> Sent = new List<HudBook.State>();
        private readonly List<(double At, HudBook.State State)> states = new List<(double, HudBook.State)>();
        private readonly List<(double At, uint Seq, byte Result)> answers = new List<(double, uint, byte)>();

        internal Func<int, bool> LoseState = _ => false;   // by the send's number, from 0
        internal Func<int, double> Delay = _ => 0;
        internal Func<bool> LoseAnswer = () => false;
        internal bool LoseAnswers, CanDraw = true, Loading, Left;
        internal int Answered;
        internal double AnswerDelay;

        internal Link()
        {
            Host = new HudBook.Host(() => Now, (p, s) =>
            {
                int n = Sent.Count;
                Sent.Add(s);
                if (!LoseState(n)) states.Add((Now + Delay(n), s));
            }, p => !Left);
            Guest = new HudBook.Guest(() => Now, (t, card) => Shown = card, (t, moment) => Shown.Moment = moment);
        }

        internal void Show(string text, double? left = null, string guid = "mode") =>
            Host.Show(7, "p", guid, HudBook.Card.Of(text, null, left.HasValue ? HudBook.Clock.Left : HudBook.Clock.None, left ?? 0, Now));

        internal bool Blocked => Host.Blocked(7);

        internal void Deliver(HudBook.State s)
        {
            byte a = Guest.Receive(7, "p", s, Loading, CanDraw);
            if (a == 0) return;
            Answered++;
            if (!LoseAnswers && !LoseAnswer()) answers.Add((Now + AnswerDelay, s.Seq, a));
        }

        internal void Run(double seconds)
        {
            for (double end = Now + seconds; Now < end - 1e-9;)
            {
                Now += Math.Min(0.05, end - Now);
                Host.Tick();
                foreach (var m in states.Where(m => m.At <= Now + 1e-9).ToList()) { states.Remove(m); Deliver(m.State); }
                foreach (var a in answers.Where(a => a.At <= Now + 1e-9).ToList()) { answers.Remove(a); Host.Answer(a.Seq, a.Result, p => true); }
            }
        }
    }

    [Fact]
    public void HN1_ALostStateIsRepeatedUntilOneAnswer()
    {
        var l = new Link { LoseState = n => n % 2 == 0 };
        l.Show("Lap 1");
        l.Run(4);
        Assert.Equal("Lap 1", l.Shown.Text);
        Assert.Equal(2, l.Sent.Count);
        Assert.Equal(1, l.Answered);
    }

    [Fact]
    public void HN2_TheNewestWinsWhenTwoArriveSwapped()
    {
        var l = new Link { Delay = n => n == 0 ? 0.8 : 0 };
        l.Show("old");
        l.Run(0.4);
        l.Show("new");
        l.Run(2);
        Assert.Equal("new", l.Shown.Text);
    }

    [Fact]
    public void HN3_ALostClearIsRepeated()
    {
        var l = new Link();
        l.Show("Lap 1");
        l.Run(1);
        int sent = l.Sent.Count;
        l.LoseState = n => n < sent + 3;
        l.Host.Clear(7, "mode");
        l.Run(5);
        Assert.Null(l.Shown);
        Assert.Equal(0, l.Host.Count);
    }

    [Fact]
    public void AnotherModsClearDoesNothing()
    {
        var l = new Link();
        l.Show("Lap 1");
        l.Run(1);
        l.Host.Clear(7, "other");
        l.Run(1);
        Assert.Equal("Lap 1", l.Shown.Text);
    }

    [Fact]
    public void HN4_NoAnswerFor10SecondsIsNoAndAnAnswerIsYesAgain()
    {
        var l = new Link { LoseState = _ => true };
        l.Show("Lap 1");
        l.Run(9.5);
        Assert.False(l.Blocked);
        l.Run(1);
        Assert.True(l.Blocked);
        Assert.Equal(0, l.Sent.Last().Flags);   // "nothing" goes out
        int sent = l.Sent.Count;
        l.Run(10);
        Assert.Equal(sent + 2, l.Sent.Count);   // every 5 s
        l.LoseState = _ => false;
        l.Run(6);
        Assert.False(l.Blocked);
        Assert.Equal("Lap 1", l.Shown.Text);
    }

    [Fact]
    public void HN5_LostAnswersTakeTheCardWithTheFirstNothingThatArrives()
    {
        var l = new Link { LoseAnswers = true };
        l.Show("Lap 1");
        l.Run(9);
        Assert.Equal("Lap 1", l.Shown.Text);
        l.Run(2);
        Assert.True(l.Blocked);
        Assert.Null(l.Shown);
    }

    [Fact]
    public void HN6_ALateFirstMessageIsPutRightByTheRefresh()
    {
        // Only the first message arrives, 3 s late; those repeated meanwhile are lost.
        var l = new Link { Delay = n => n == 0 ? 3 : 0, LoseState = n => n > 0 && n < 3 };
        l.Show("Race", 60);
        l.Run(3.1);
        Assert.True(l.Shown.Seconds(l.Now) > 59);   // behind by the delay
        l.Run(7);
        Assert.InRange(l.Shown.Seconds(l.Now) - (60 - l.Now), -0.3, 0.3);
    }

    [Fact]
    public void HN7_ARunningClockCostsAtMost15MessagesIn10Minutes()
    {
        var l = new Link();
        for (int i = 0; i < 6000; i++) { l.Show("Race", 600 - l.Now); l.Run(0.1); }
        Assert.InRange(l.Sent.Count, 2, 15);
        Assert.InRange(l.Shown.Seconds(l.Now) - (600 - l.Now), -0.3, 0.3);
    }

    [Fact]
    public void HN8_FiftyChangesInASecondSendAtMostFiveAndTheLastShows()
    {
        var l = new Link();
        for (int i = 0; i < 50; i++) { l.Show("place " + i); l.Run(0.02); }
        l.Run(1);
        Assert.InRange(l.Sent.Count, 1, 6);
        Assert.InRange(l.Sent.Select(s => s.Seq).Distinct().Count(), 1, 5);
        Assert.Equal("place 49", l.Shown.Text);
    }

    [Fact]
    public void HN9_AskAfterAWorldChangeBringsTheCardBack()
    {
        var l = new Link();
        l.Show("Lap 1");
        l.Run(1);
        l.Guest.Unload();
        l.Shown = null;
        l.Host.Ask(p => true);
        l.Run(1);
        Assert.Equal("Lap 1", l.Shown.Text);
    }

    [Fact]
    public void NothingIsTakenOrAnsweredWhileLoading()
    {
        var l = new Link { Loading = true };
        l.Show("Lap 1");
        l.Run(2);
        Assert.Null(l.Shown);
        Assert.Equal(0, l.Answered);
        l.Loading = false;
        l.Run(2);
        Assert.Equal("Lap 1", l.Shown.Text);
    }

    [Fact]
    public void HN10_ASessionChangeEmptiesBoth()
    {
        var l = new Link();
        l.Show("Lap 1");
        l.Run(1);
        var old = l.Sent[0];
        l.Host.Reset();
        l.Guest.Reset();
        l.Shown = null;
        Assert.Equal(0, l.Host.Count);
        l.Show("next session");
        l.Run(1);
        Assert.Equal(old.Seq, l.Sent.Last().Seq);   // numbering starts again
        Assert.Equal("next session", l.Shown.Text);
    }

    [Fact]
    public void TheHostsWorldEndSendsNothingOnce()
    {
        var l = new Link();
        l.Show("Lap 1");
        l.Run(1);
        int sent = l.Sent.Count;
        l.Host.Unload();
        l.Run(1);
        Assert.Equal(sent + 1, l.Sent.Count);
        Assert.Null(l.Shown);
        Assert.Equal(0, l.Host.Count);
    }

    [Fact]
    public void APlayerWhoLeftIsForgotten()
    {
        var l = new Link();
        l.Show("Lap 1");
        l.Run(1);
        l.Left = true;
        l.Run(0.1);
        Assert.Equal(0, l.Host.Count);
    }

    [Fact]
    public void HN11_AnAnswerFromAnotherPcIsIgnored()
    {
        var l = new Link { LoseAnswers = true };
        l.Show("Lap 1");
        l.Run(1);
        int sent = l.Sent.Count;
        l.Host.Answer(l.Sent[0].Seq, HudBook.Taken, p => false);
        l.Run(2);
        Assert.Equal(sent + 2, l.Sent.Count);   // still repeated
    }

    [Fact]
    public void HN12_CantDrawIsNoUntilAsk()
    {
        var l = new Link { CanDraw = false };
        l.Show("Lap 1");
        l.Run(1);
        Assert.True(l.Blocked);
        Assert.Equal(0, l.Sent.Last().Flags);
        int sent = l.Sent.Count;
        l.Run(20);
        Assert.Equal(sent, l.Sent.Count);   // "nothing" was taken
        Assert.True(l.Blocked);
        Assert.False(l.Host.Show(7, "p", "mode", HudBook.Card.Of("again", null, HudBook.Clock.None, 0, l.Now)));
        l.CanDraw = true;
        l.Host.Ask(p => true);
        Assert.False(l.Blocked);
    }

    private static HudBook.Facts Remote(HudBook.Peer peer) =>
        new HudBook.Facts { Player = true, Valid = true, Session = true, Authority = true, Peer = peer };

    [Fact]
    public void HN13_WhoCanShowIt()
    {
        HudBook.Facts With(HudBook.Facts f, Func<HudBook.Facts, HudBook.Facts> change) => change(f);
        var ready = Remote(HudBook.Peer.Ready);
        var local = new HudBook.Facts { Player = true, Valid = true, Local = true, Draws = true };
        var rows = new (string, HudBook.Facts, ModHudReach)[]
        {
            ("null or another thread", With(ready, f => { f.Player = false; return f; }), ModHudReach.No),
            ("left", With(ready, f => { f.Valid = false; return f; }), ModHudReach.No),
            ("a joined PC asking about another's player", With(ready, f => { f.Authority = false; return f; }), ModHudReach.No),
            ("local", local, ModHudReach.Yes),
            ("local, drawing failed", With(local, f => { f.Draws = false; return f; }), ModHudReach.No),
            ("hello pending", Remote(HudBook.Peer.Pending), ModHudReach.NotYet),
            ("no toolkit", Remote(HudBook.Peer.NoToolkit), ModHudReach.No),
            ("no channel", Remote(HudBook.Peer.NoChannel), ModHudReach.No),
            ("gone", Remote(HudBook.Peer.Gone), ModHudReach.No),
            ("refused or silent", With(ready, f => { f.Blocked = true; return f; }), ModHudReach.No),
            ("ready, before the first Show", ready, ModHudReach.Yes),
        };
        foreach (var (what, facts, expected) in rows) Assert.True(expected == HudBook.Decide(facts), what);
    }

    [Fact]
    public void TheChannelsNameHashIsItsOwn()
    {
        // Every channel of the toolkit's own.
        var names = new[] { "hud", "notify", "world", "cmd", "gamemode", "money", "money.take", "players", "rpc" }
            .Select(n => "cwan.moddingtoolkit." + n).Append("cwan.moddingtoolkit").ToArray();
        Assert.Equal(names.Length, names.Select(NetWire.Hash).Distinct().Count());
    }

    // A PC that never answers, while the card keeps changing: a change each second, or more often than one can be sent.
    [Theory]
    [InlineData(1)]
    [InlineData(0.05)]
    public void HN16_ADeafPcIsNoWithin10SecondsWhileTheCardChanges(double every)
    {
        var l = new Link { LoseState = _ => true };
        for (int i = 0; l.Now < 10.5; i++) { l.Show("score " + i); l.Run(every); }
        Assert.True(l.Blocked);
        Assert.Equal(0, l.Sent.Last().Flags);
    }

    [Fact]
    public void HN17_LateAnswersKeepAPcWithAChangingCardYes()
    {
        var l = new Link { AnswerDelay = 2 };
        for (int i = 0; i < 120; i++)
        {
            l.Show("score " + i);
            l.Run(0.5);
            Assert.False(l.Blocked);
        }
        Assert.Equal("score 119", l.Shown.Text);
    }

    [Fact]
    public void HN18_AnOldAnswerDoesntEndAClear()
    {
        var l = new Link { AnswerDelay = 2 };
        l.Show("Lap 1");
        l.Run(0.5);
        l.LoseState = _ => true;
        l.Host.Clear(7, "mode");
        l.Run(2);                       // the card's answer arrives during the Clear
        Assert.Equal(1, l.Host.Count);
        Assert.Equal("Lap 1", l.Shown.Text);
        l.LoseState = _ => false;
        l.Run(3.5);
        Assert.Null(l.Shown);
        Assert.Equal(0, l.Host.Count);
    }

    [Fact]
    public void HN19_TwoPlayersOfOnePcDontAnswerForEachOther()
    {
        var sent = new List<(object Player, HudBook.State State)>();
        double now = 0;
        var host = new HudBook.Host(() => now, (p, s) => sent.Add((p, s)), p => true);
        void Run(double seconds) { for (double end = now + seconds; now < end - 1e-9;) { now += 0.05; host.Tick(); } }
        HudBook.Card Card(string text) => HudBook.Card.Of(text, null, HudBook.Clock.None, 0, now);
        host.Show(1, "a", "mode", Card("one"));
        host.Show(2, "b", "mode", Card("two"));
        Run(1);
        // Only the first player's answers arrive, each for the card before the one just sent.
        for (int i = 0; i < 12; i++)
        {
            uint older = sent.Last(m => (string)m.Player == "a").State.Seq;
            host.Show(1, "a", "mode", Card("one " + i));
            host.Show(2, "b", "mode", Card("two " + i));
            Run(1);
            host.Answer(older, HudBook.Taken, p => true);
        }
        Assert.False(host.Blocked(1));
        Assert.True(host.Blocked(2));
    }

    // A PC that loads for longer than the 10 s: its card is hidden meanwhile, not lost.
    private static Link Loaded15s()
    {
        var l = new Link { Loading = true };
        l.Show("Race", 60);
        l.Run(15);
        Assert.True(l.Blocked);
        l.Loading = false;
        return l;
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 6)]
    public void HN14_TheCardComesBackAfterASilence(bool asks, double run)
    {
        var l = Loaded15s();
        if (asks) l.Host.Ask(p => true);
        l.Run(run);
        Assert.Equal("Race", l.Shown.Text);
        Assert.InRange(l.Shown.Seconds(l.Now) - (60 - l.Now), -0.3, 0.3);
        Assert.False(l.Blocked);
    }

    [Fact]
    public void HN15_AClearDuringTheSilenceStays()
    {
        var l = Loaded15s();
        l.Host.Clear(7, "mode");
        l.Run(6);
        Assert.Null(l.Shown);
        Assert.Equal(0, l.Host.Count);
    }

    // Every pace of a card against every line: a change each second, each 0.25 s and every frame of the link (0.05 s);
    // 200, 400 and 800 ms there and back; none or one message in ten lost each way (always the same ones).
    public static IEnumerable<object[]> Lines() =>
        from every in new[] { 1, 0.5, 0.25, 0.05 }
        from back in new[] { 0.2, 0.4, 0.8 }
        from lost in new[] { 0, 0.1 }
        select new object[] { every, back, lost };

    private static Link Line(double back, double lost)
    {
        var l = new Link { AnswerDelay = back / 2, Delay = _ => back / 2 };
        var states = new Random(1);
        var answers = new Random(2);
        l.LoseState = _ => states.NextDouble() < lost;
        l.LoseAnswer = () => answers.NextDouble() < lost;
        return l;
    }

    // Shows a new card every <paramref name="every"/> seconds, and looks at each change.
    private static void Changing(Link l, double every, double seconds, Action look = null)
    {
        for (double end = l.Now + seconds; l.Now < end - 1e-9;)
        {
            l.Show("at " + l.Now.ToString("F2"));
            l.Run(every);
            look?.Invoke();
        }
    }

    [Theory]
    [MemberData(nameof(Lines))]
    public void HN20_APcThatAnswersStaysYes(double every, double back, double lost)
    {
        var l = Line(back, lost);
        Changing(l, every, 120, () => Assert.False(l.Blocked, "No at " + l.Now.ToString("F2")));
        Assert.NotNull(l.Shown);
    }

    [Theory]
    [MemberData(nameof(Lines))]
    public void HN21_AHangDoesntLoseAFastCard(double every, double back, double lost)
    {
        var l = Line(back, lost);
        var line = l.LoseState;
        Changing(l, every, 20);
        l.LoseState = _ => true;
        Changing(l, every, 12);
        Assert.True(l.Blocked);
        l.LoseState = line;
        Changing(l, every, 5);
        Assert.False(l.Blocked);
        Assert.NotNull(l.Shown);
    }
}
