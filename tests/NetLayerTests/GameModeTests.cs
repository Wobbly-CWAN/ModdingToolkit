using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    public class GameModeTests
    {
        private static ModGameModeInfo Make(ModGameModeOptions o, List<string> log = null, string mod = "WobblyScript") =>
            GameModeRules.Make("cwan.test", mod, o, s => log?.Add(s));

        [Fact]
        public void FreeRoamAllowsEverything()
        {
            Assert.True(GameModeRules.Allows(null, "cheats"));
            Assert.True(GameModeRules.Allows(null, "disasters"));
        }

        [Fact]
        public void AModeAllowsOnlyWhatItLeavesOn()
        {
            var s = Make(new ModGameModeOptions { Name = "Race", LeaveOn = new[] { "disasters" } });
            Assert.True(GameModeRules.Allows(s, "disasters"));
            Assert.False(GameModeRules.Allows(s, "vehicle-handling"));
            Assert.False(GameModeRules.Allows(s, "Disasters"));
            Assert.False(GameModeRules.Allows(s, "cheats"));
            Assert.False(GameModeRules.Allows(s, null));
        }

        [Fact]
        public void CheatsIsNeverLeftOn()
        {
            var log = new List<string>();
            var s = Make(new ModGameModeOptions { LeaveOn = new[] { "cheats", "building" } }, log);
            Assert.Equal(new[] { "building" }, s.LeaveOn);
            Assert.False(GameModeRules.Allows(s, "cheats"));
            Assert.Single(log);
        }

        [Fact]
        public void LeaveOnKeepsSixteenNamesOfThirtyTwoCharacters()
        {
            var log = new List<string>();
            var names = Enumerable.Range(0, 17).Select(i => "f" + i).ToList();
            names.Insert(0, new string('a', 33));
            names.Insert(0, "with space");
            names.Insert(0, null);
            names.Insert(0, new string('b', 32));
            var s = Make(new ModGameModeOptions { LeaveOn = names }, log);
            Assert.Equal(16, s.LeaveOn.Count);
            Assert.Equal(new string('b', 32), s.LeaveOn[0]);
            Assert.Equal("f14", s.LeaveOn[15]);
            Assert.Single(log);
        }

        [Theory]
        [InlineData("disasters", true)]
        [InlineData("super-jump", true)]
        [InlineData("a.b:c_d", true)]
        [InlineData("", false)]
        [InlineData(null, false)]
        [InlineData("super jump", false)]
        [InlineData("é", false)]
        public void FeatureNames(string name, bool ok) => Assert.Equal(ok, GameModeRules.ValidFeature(name));

        [Fact]
        public void IdsOutsideTheLimitsAreEmpty()
        {
            var log = new List<string>();
            var s = Make(new ModGameModeOptions { Pack = "a pack", Mode = new string('m', 65) }, log);
            Assert.Equal("", s.Pack);
            Assert.Equal("", s.Mode);
            Assert.Equal(2, log.Count);
            var ok = Make(new ModGameModeOptions { Pack = "game-manager", Mode = new string('m', 64) });
            Assert.Equal("game-manager", ok.Pack);
            Assert.Equal(64, ok.Mode.Length);
        }

        [Theory]
        [InlineData("<color=#ff0000><b>Race</b></color>", "Race")]
        [InlineData("<<b>b>Race", "Race")]
        [InlineData("  Capture\r\nthe\nflag  ", "Capture the flag")]
        [InlineData("<path> 1<2", "<path> 1<2")]
        public void NamesLoseTagsAndLineBreaks(string name, string expected) => Assert.Equal(expected, Make(new ModGameModeOptions { Name = name }).Name);

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("<b></b>")]
        public void AnEmptyNameIsTheModsName(string name) => Assert.Equal("WobblyScript", Make(new ModGameModeOptions { Name = name }).Name);

        [Fact]
        public void NoOptionsCountAsEmptyOnes()
        {
            var s = Make(null);
            Assert.Equal("WobblyScript", s.Name);
            Assert.Equal("", s.Pack);
            Assert.Empty(s.LeaveOn);
        }

        [Fact]
        public void TheModsNameIsCutLikeTheModes()
        {
            var s = Make(null, null, "<b>" + new string('w', 80) + "</b>");
            Assert.Equal(new string('w', 60), s.Name);
            Assert.Equal(new string('w', 60), s.OwnerName);
        }

        [Fact]
        public void ACutNeverSplitsAnEmoji()
        {
            // 59 letters, then a surrogate pair across the 60-character limit.
            var s = Make(new ModGameModeOptions { Name = new string('a', 59) + "\U0001F3C1" });
            Assert.Equal(new string('a', 59), s.Name);
            // 40 characters of 3 bytes are 120 bytes: the byte limit cuts before the character limit does.
            var wide = Make(new ModGameModeOptions { Name = new string('\u4E2D', 50) });
            Assert.Equal(40, wide.Name.Length);
            // 118 bytes, then a pair of 4: it goes whole.
            var pair = Make(new ModGameModeOptions { Name = new string('\u4E2D', 39) + "a\U0001F3C1" });
            Assert.Equal(new string('\u4E2D', 39) + "a", pair.Name);
        }

        [Fact]
        public void TextsNameTheModeAndTheMod()
        {
            Assert.Equal("Cheats are off while Race is running.", GameModeTexts.CheatsOff("Race"));
            Assert.Equal("Off while Race is running.", GameModeTexts.Off("Race"));
            Assert.Equal("Race is running (WobblyScript).", GameModeTexts.RunningLine("Race", "WobblyScript"));
            Assert.Equal("Cheats are on in this world. Race is running (WobblyScript): players' cheats are off until it ends.", GameModeTexts.CheatsOnHost("Race", "WobblyScript"));
            Assert.Equal("Cheats are on in this world. Players can use them when Race is over.", GameModeTexts.CheatsOnLater("Race"));
            Assert.Equal("Race is running (WobblyScript). Cheats are off until it ends.", GameModeTexts.MenuHostCheatsOn("Race", "WobblyScript"));
            Assert.Equal("Race is running. Cheats are off.", GameModeTexts.MenuJoined("Race"));
            Assert.Equal("Off while Race is running (WobblyScript): cheats, Disasters.", GameModeTexts.Started("Race", "WobblyScript", new[] { "cheats", "Disasters" }));
        }

        [Theory]
        [InlineData("Tag")]
        [InlineData("")]
        public void TheModIsNamedOnce(string mod)
        {
            Assert.Equal("Tag is running.", GameModeTexts.RunningLine("Tag", mod));
            Assert.Equal("Cheats are on in this world. Tag is running: players' cheats are off until it ends.", GameModeTexts.CheatsOnHost("Tag", mod));
            Assert.Equal("Tag is running. Cheats are off until it ends.", GameModeTexts.MenuHostCheatsOn("Tag", mod));
            Assert.Equal("Off while Tag is running: cheats.", GameModeTexts.Started("Tag", mod, new[] { "cheats" }));
        }

        [Fact]
        public void ASwitchThatNeverStartedIsSaidApartFromARefusalForNow()
        {
            bool was = GameModeRules.Ready;
            try
            {
                GameModeRules.Ready = false;
                Assert.Equal(GameModeTexts.Unavailable, GameModeRules.NeverWhy());
                GameModeRules.Ready = true;
                Assert.Null(GameModeRules.NeverWhy());
            }
            finally { GameModeRules.Ready = was; }
        }

        [Fact]
        public void TheDebugLine()
        {
            Assert.Equal("game mode: none", GameModeTexts.Debug(null));
            var s = Make(new ModGameModeOptions { Name = "Race", Pack = "races", Mode = "lap", LeaveOn = new[] { "disasters", "building" } });
            Assert.Equal("game mode: Race (races:lap), WobblyScript, leaves on: disasters, building", GameModeTexts.Debug(s));
        }

        [Fact]
        public void ActiveHereStepsBack()
        {
            var s = Make(new ModGameModeOptions { LeaveOn = new[] { "disasters" } });
            Assert.False(GameModeRules.StepsBack(null, true, "disasters"));
            Assert.True(GameModeRules.StepsBack(s, true, null));
            Assert.True(GameModeRules.StepsBack(s, true, "disasters"));
            Assert.False(GameModeRules.StepsBack(s, false, "disasters"));
            Assert.True(GameModeRules.StepsBack(s, false, "building"));
            Assert.False(GameModeRules.StepsBack(s, false, null));
        }

        private static GameModeMessage Read(byte[] d)
        {
            Assert.True(GameModeWire.TryRead(d, out var m));
            return m;
        }

        [Fact]
        public void TheLongestMessageFitsOneSend()
        {
            var wide = new string('\u20AC', 200);   // three bytes each in UTF-8
            var names = Enumerable.Range(0, 20).Select(i => i.ToString("D2") + new string('x', 30)).ToArray();
            var s = GameModeRules.Make(new string('g', 64), wide, new ModGameModeOptions
            {
                Name = wide, Pack = new string('p', 64), Mode = new string('m', 64), LeaveOn = names,
            }, null);
            var d = GameModeWire.Write(uint.MaxValue, s);
            Assert.InRange(d.Length, 800, 999);
            var back = GameModeWire.ToState(Read(d), _ => null);
            Assert.True(GameModeWire.Same(s, back));
            Assert.Equal(16, back.LeaveOn.Count);
        }

        [Fact]
        public void TheOwnerTravelsByGuidAndIsNamedOnEachPc()
        {
            var s = Make(new ModGameModeOptions { Name = "Race", Pack = "races", Mode = "lap" });
            var m = Read(GameModeWire.Write(3, s));
            Assert.Equal("Scripting", GameModeWire.ToState(m, g => g == "cwan.test" ? "Scripting" : null).OwnerName);
            Assert.Equal("cwan.test", GameModeWire.ToState(m, _ => null).OwnerName);
            var longOwner = GameModeRules.Make(new string('g', 65), "X", new ModGameModeOptions { Name = "Race" }, null);
            var back = GameModeWire.ToState(Read(GameModeWire.Write(4, longOwner)), _ => "never asked");
            Assert.Equal("", back.Owner);
            Assert.Equal("", back.OwnerName);
        }

        [Fact]
        public void FreeRoamIsSixBytesAndMoreBytesAreIgnored()
        {
            var d = GameModeWire.Write(7, null);
            Assert.Equal(6, d.Length);
            var longer = Read(d.Concat(new byte[] { 9, 9 }).ToArray());
            Assert.Equal(7u, longer.Counter);
            Assert.False(longer.Running);
            Assert.Null(GameModeWire.ToState(longer, null));
            Assert.False(GameModeWire.TryRead(new byte[] { 2, 0, 0, 0, 0, 0 }, out _));
            Assert.False(GameModeWire.TryRead(new byte[] { 1, 0, 0, 0, 0, 1 }, out _));   // says running, then nothing
        }

        [Fact]
        public void AnOldRunningAfterOverIsIgnored()
        {
            var heard = new GameModeHeard();
            var running = Read(GameModeWire.Write(1, Make(new ModGameModeOptions { Name = "Race" })));
            var over = Read(GameModeWire.Write(2, null));
            Assert.True(heard.Take(over));
            Assert.False(heard.Take(running));
            Assert.False(heard.Last.Running);
            heard.Forget();   // another host, whose count is lower
            Assert.True(heard.Take(running));
        }

        [Fact]
        public void ALostOverIsRepairedByTheRepeat()
        {
            var heard = new GameModeHeard();
            var state = Make(new ModGameModeOptions { Name = "Race" });
            Assert.True(heard.Take(Read(GameModeWire.Write(1, state))));
            // "over" (2) is lost; the host's next repeat carries the same count.
            Assert.True(heard.Take(Read(GameModeWire.Write(2, null))));
            Assert.False(GameModeWire.Same(state, GameModeWire.ToState(heard.Last, null)));
        }

        [Fact]
        public void CheatsGoEveryTenSecondsInAModeAndThreeTimesAfter()
        {
            var r = new GameModeRepeats();
            r.Started(100f);
            Assert.Equal(new[] { 110, 120, 130 }, Due(r, 100, 135));
            r.Ended(135f);
            Assert.Equal(new[] { 137, 145, 155 }, Due(r, 136, 200));
        }

        [Fact]
        public void ANewModeCancelsTheLaterSends()
        {
            var r = new GameModeRepeats();
            r.Started(0f);
            r.Ended(5f);
            r.Started(6f);
            Assert.Equal(new[] { 16, 26 }, Due(r, 6, 30));
        }

        [Fact]
        public void AnUnloadOwesTheNextWorldTheRealValues()
        {
            var r = new GameModeRepeats();
            Assert.False(r.Loaded(0f));
            r.Started(0f);
            r.Unloaded();
            Assert.Empty(Due(r, 1, 40));
            Assert.True(r.Loaded(40f));
            Assert.Equal(new[] { 42, 50, 60 }, Due(r, 41, 90));
            Assert.False(r.Loaded(90f));

            // Sends that were still waiting after a mode's end count too, and a second unload keeps the debt.
            r.Started(100f);
            r.Ended(101f);
            r.Unloaded();
            r.Unloaded();
            Assert.True(r.Loaded(200f));
            // Nothing waiting any more: the next world owes nothing.
            Due(r, 200, 230);
            r.Unloaded();
            Assert.False(r.Loaded(300f));
        }

        [Fact]
        public void TheMessageGoesEveryTenSeconds()
        {
            var r = new GameModeRepeats();
            Assert.True(r.MessageDue(0f));
            r.MessageSent(0f);
            Assert.False(r.MessageDue(9.9f));
            Assert.True(r.MessageDue(10f));
        }

        // The whole seconds at which the cheats values are due.
        private static int[] Due(GameModeRepeats r, int from, int to) =>
            Enumerable.Range(from, to - from + 1).Where(t => r.CheatsDue(t)).ToArray();
    }
}
