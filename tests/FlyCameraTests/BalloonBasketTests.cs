using ModdingToolkit;
using Xunit;

public class BalloonBasketTests
{
    [Theory]
    [InlineData(0f, 1.1f, 0f, true)]       // standing in the middle
    [InlineData(1.5f, 0.3f, -1.5f, true)]  // lying in a corner
    [InlineData(0f, 2.8f, 0f, true)]       // jumping
    [InlineData(2.1f, 1.1f, 0f, false)]    // leaning on a wall from outside
    [InlineData(0f, 1.1f, -2.1f, false)]
    [InlineData(0f, -0.9f, 0f, false)]     // under it
    [InlineData(0f, 5.5f, 0f, false)]      // on the envelope above
    public void Only_someone_in_the_basket_counts(float x, float y, float z, bool inside) =>
        Assert.Equal(inside, BalloonBasket.Holds(x, y, z));
}
