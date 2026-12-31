using System;
using System.Linq;
using System.Text;
using ModdingToolkit;
using Xunit;

public class BannerTextTests
{
    private static int Bytes(string s) => Encoding.UTF8.GetByteCount(s);

    [Fact]
    public void TwoHundredStayAndOneMoreIsCut()
    {
        var text = new string('a', 200);
        Assert.Equal(text, BannerText.Fit(text));
        Assert.Equal(text, BannerText.Fit(text + "b"));
    }

    [Fact]
    public void ColourTagsDoNotCount()
    {
        var text = string.Concat(Enumerable.Repeat("<color=#ff0000>abcde</color>", 30)) + new string('x', 50);
        Assert.Equal(200, BannerText.Visible(text));
        Assert.Equal(text, BannerText.Fit(text));
    }

    [Fact]
    public void ACutInsideAColourClosesIt()
    {
        var cut = BannerText.Fit("<color=#ff0000>" + new string('a', 300) + "</color>");
        Assert.Equal("<color=#ff0000>" + new string('a', 200) + "</color>", cut);
        Assert.EndsWith("</color>", BannerText.Fit("<#00ff00>" + new string('a', 300)));
    }

    [Fact]
    public void NestedTagsCloseLastOpenedFirst()
    {
        var cut = BannerText.Fit("<b><color=red>" + new string('a', 300));
        Assert.EndsWith("</color></b>", cut);
        Assert.Equal(200, BannerText.Visible(cut));
    }

    [Fact]
    public void ACutNeverLandsInATagOrAnEmoji()
    {
        var cut = BannerText.Fit(new string('a', 199) + "<color=red>😀😀</color>");
        Assert.Equal(new string('a', 199) + "<color=red>😀</color>", cut);
        for (int bytes = 1; bytes < 40; bytes++)
        {
            var c = BannerText.Fit("ab<color=red>😀é</color>cd😀<b>x</b>", 200, bytes);
            Assert.True(Bytes(c) <= bytes, c);
            for (int i = 0; i < c.Length; i++)
                if (char.IsHighSurrogate(c[i])) Assert.True(i + 1 < c.Length && char.IsLowSurrogate(c[i + 1]), c);
            Assert.Equal(c.Count(x => x == '<'), c.Count(x => x == '>'));
        }
    }

    [Fact]
    public void ThreeByteLettersStopAtTheByteLimit()
    {
        var cut = BannerText.Fit(new string('€', 400), 400);
        Assert.True(Bytes(cut) <= 1000 && Bytes(cut) > 996);
    }

    [Fact]
    public void TagsAloneThatAreTooLongComeBackEmpty()
    {
        var tags = string.Concat(Enumerable.Repeat("<b></b>", 286));
        Assert.True(tags.Length >= 2000);
        Assert.Equal("", BannerText.Fit(tags));
    }

    [Fact]
    public void LoneAnglesAreText()
    {
        Assert.Equal(5, BannerText.Visible("a < b"));
        Assert.Equal(2, BannerText.Visible("<3"));
        Assert.Equal(1, BannerText.Visible("<br>"));
        Assert.Equal(1, BannerText.Visible("<sprite=1>"));
    }

    [Fact]
    public void NoparseKeepsItsContent()
    {
        const string text = "<noparse><b></noparse>";
        Assert.Equal(3, BannerText.Visible(text));
        Assert.Equal(text, BannerText.Fit(text));
        var cut = BannerText.Fit("<noparse>" + new string('<', 300));
        Assert.EndsWith("</noparse>", cut);
        Assert.Equal(200, BannerText.Visible(cut));
    }

    [Fact]
    public void RandomTextsStayWithinBothLimits()
    {
        var parts = new[] { "a", " ", "é", "€", "😀", "<", ">", "<b>", "</b>", "<color=red>", "</color>", "<br>", "<noparse>", "</noparse>", "<#fff>" };
        var random = new Random(8);
        for (int n = 0; n < 1000; n++)
        {
            var sb = new StringBuilder();
            for (int i = random.Next(600); i > 0; i--) sb.Append(parts[random.Next(parts.Length)]);
            var cut = BannerText.Fit(sb.ToString());
            Assert.True(Bytes(cut) <= BannerText.Bytes, cut);
            Assert.True(BannerText.Visible(cut) <= BannerText.Chars, cut);
        }
    }
}
