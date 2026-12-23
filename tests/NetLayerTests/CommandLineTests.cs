using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    public class CommandLineTests
    {
        private static List<Word> Split(string line)
        {
            var words = new List<Word>();
            Assert.True(CommandLine.Split(line, words, out var error), error);
            return words;
        }

        [Theory]
        [InlineData("money 10,000", new[] { "money", "10,000" })]
        [InlineData("kick Anna \"bad words, really\"", new[] { "kick", "Anna", "bad words, really" })]
        [InlineData("say \"a \\\"b\\\"\"", new[] { "say", "a \"b\"" })]
        [InlineData("x ab\"c d\"", new[] { "x", "abc d" })]
        [InlineData("x \"\"", new[] { "x", "" })]
        [InlineData("  x   (1)\t2  ", new[] { "x", "(1)", "2" })]
        [InlineData("x \"a\\b\" c\\d", new[] { "x", "a\\b", "c\\d" })]
        [InlineData("", new string[0])]
        public void Splits(string line, string[] expected)
        {
            var words = Split(line);
            Assert.Equal(expected, words.Select(w => w.Text).ToArray());
            var again = Split(CommandLine.Join(words));
            Assert.Equal(expected, again.Select(w => w.Text).ToArray());
        }

        [Fact]
        public void AnUnclosedQuoteFails()
        {
            var words = new List<Word>();
            Assert.False(CommandLine.Split("x \"open", words, out var error));
            Assert.Equal(CommandLine.UnclosedQuote, error);
            Assert.Empty(words);
        }

        [Fact]
        public void AQuotedOptionStaysQuotedThroughJoin()
        {
            var words = Split("money \"p2\" \"confirm\" p2");
            Assert.True(words[1].Quoted);
            Assert.False(words[3].Quoted);
            Assert.Equal("money \"p2\" \"confirm\" p2", CommandLine.Join(words));
        }
    }
}
