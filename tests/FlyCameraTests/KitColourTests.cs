using System;
using ModdingToolkit;
using Xunit;

public class KitColourTests
{
    [Theory]
    [InlineData(0f)]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(0.8125f)]
    [InlineData(1f)]
    public void The_disc_from_its_shape_is_the_disc(float light)
    {
        byte[] direct = new byte[64 * 64 * 4], fast = new byte[64 * 64 * 4];
        KitColour.Disc(direct, 64, light);
        KitColour.Disc(fast, KitColour.DiscShape(64), light);
        for (int i = 0; i < direct.Length; i++) Assert.True(System.Math.Abs(direct[i] - fast[i]) <= 1, $"byte {i}: {direct[i]} and {fast[i]}");
    }

    [Fact]
    public void HslThereAndBackIsTheSameColour()
    {
        for (int r = 0; r < 256; r += 15)
            for (int g = 0; g < 256; g += 15)
                for (int b = 0; b < 256; b += 15)
                {
                    KitColour.ToHsl(r / 255f, g / 255f, b / 255f, out float h, out float s, out float l);
                    KitColour.FromHsl(h, s, l, out float r2, out float g2, out float b2);
                    Assert.InRange(Math.Abs(KitColour.Byte(r2) - r), 0, 1);
                    Assert.InRange(Math.Abs(KitColour.Byte(g2) - g), 0, 1);
                    Assert.InRange(Math.Abs(KitColour.Byte(b2) - b), 0, 1);
                }
    }

    [Theory]
    [InlineData(0f, 255, 0, 0)]
    [InlineData(1f / 3f, 0, 255, 0)]
    [InlineData(2f / 3f, 0, 0, 255)]
    public void HuesAreWhereTheySay(float hue, int r, int g, int b)
    {
        KitColour.FromHsl(hue, 1f, 0.5f, out float x, out float y, out float z);
        Assert.Equal((r, g, b), (KitColour.Byte(x), KitColour.Byte(y), KitColour.Byte(z)));
    }

    [Fact]
    public void LightEndsAreBlackAndWhite()
    {
        KitColour.FromHsl(0.4f, 1f, 0f, out float r, out float g, out float b);
        Assert.Equal((0, 0, 0), (KitColour.Byte(r), KitColour.Byte(g), KitColour.Byte(b)));
        KitColour.FromHsl(0.4f, 1f, 1f, out r, out g, out b);
        Assert.Equal((255, 255, 255), (KitColour.Byte(r), KitColour.Byte(g), KitColour.Byte(b)));
    }

    [Fact]
    public void WheelPointThereAndBack()
    {
        for (float h = 0f; h < 1f; h += 0.05f)
            foreach (float s in new[] { 0.1f, 0.5f, 1f })
            {
                KitColour.ToWheel(h, s, out float x, out float y);
                KitColour.FromWheel(x, y, out float h2, out float s2);
                Assert.Equal(h, h2, 3);
                Assert.Equal(s, s2, 3);
            }
        KitColour.FromWheel(1f, 0f, out float red, out float full);
        Assert.Equal((0f, 1f), (red, full));
        float px = 3f, py = 4f;
        KitColour.Inside(ref px, ref py);
        Assert.Equal(0.6f, px, 3);
        Assert.Equal(0.8f, py, 3);
    }

    [Fact]
    public void TheDiscIsClearOutsideAndColouredInside()
    {
        const int size = 64;
        var rgba = new byte[size * size * 4];
        KitColour.Disc(rgba, size, 0.5f);
        Assert.Equal(0, rgba[3]);   // a corner
        int Alpha(int i, int j) => rgba[(j * size + i) * 4 + 3];
        Assert.Equal(255, Alpha(32, 32));
        // Right of the middle, near the rim: red.
        int at = (32 * size + 61) * 4;
        Assert.True(rgba[at] > 230 && rgba[at + 1] < 40 && rgba[at + 2] < 40, $"{rgba[at]} {rgba[at + 1]} {rgba[at + 2]}");
        // Near the top: hue a quarter round, yellow-green; lines go upwards.
        at = (61 * size + 32) * 4;
        Assert.True(rgba[at + 1] > 230 && rgba[at] > 90 && rgba[at] < 160, $"{rgba[at]} {rgba[at + 1]}");
    }
}
