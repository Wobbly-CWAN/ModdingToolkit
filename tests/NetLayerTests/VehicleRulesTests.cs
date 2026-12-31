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

        [Theory]
        [InlineData(0f, true)]
        [InlineData(50f, true)]
        [InlineData(-1f, false)]
        [InlineData(float.NaN, false)]
        [InlineData(float.PositiveInfinity, false)]
        public void Speeds(float speed, bool ok) => Assert.Equal(ok, VehicleRules.SpeedOk(speed));

        [Theory]
        [InlineData(359f, 1f, true)]
        [InlineData(1f, 359f, true)]
        [InlineData(105f, 90f, true)]
        [InlineData(106f, 90f, false)]
        [InlineData(-345f, 0f, true)]
        [InlineData(180f, 0f, false)]
        public void WhereThePilotLooks(float input, float heading, bool looks) => Assert.Equal(looks, VehicleRules.Looks(input, heading));

        [Fact]
        public void WhenAHeldVehicleGoes()
        {
            Assert.True(VehicleRules.Ready(false, false, 0f));     // a car: at once
            Assert.False(VehicleRules.Ready(true, false, 0.99f));
            Assert.True(VehicleRules.Ready(true, false, 1f));
            Assert.True(VehicleRules.Ready(true, true, 0f));
        }
    }
}
