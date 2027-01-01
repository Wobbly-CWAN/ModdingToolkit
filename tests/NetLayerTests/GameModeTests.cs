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

        [Theory]
        [InlineData(5u, 4u, true, false)]
        [InlineData(5u, 4u, false, false)]
        [InlineData(5u, 5u, true, true)]
        [InlineData(5u, 5u, false, false)]
        [InlineData(5u, 6u, true, true)]
        [InlineData(5u, 6u, false, true)]
        public void Counter(uint have, uint counter, bool differs, bool applies) => Assert.Equal(applies, GameModeRules.Applies(have, counter, differs));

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
    }
}
