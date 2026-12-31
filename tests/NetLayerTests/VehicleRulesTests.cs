using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    public class VehicleRulesTests
    {
        [Theory]
        [InlineData(0, 0, true, 0)]    // an empty vehicle changes into anything
        [InlineData(0, 4, true, 0)]
        [InlineData(3, 4, true, 3)]
        [InlineData(3, 3, true, 3)]
        [InlineData(3, 1, true, 1)]    // two get out
        [InlineData(1, 0, false, 0)]
        [InlineData(2, -1, false, 0)]
        public void WhoGoes(int riders, int free, bool ok, int going)
        {
            Assert.Equal(ok, VehicleRules.Fit(riders, free, out var n));
            Assert.Equal(going, n);
        }
    }
}
