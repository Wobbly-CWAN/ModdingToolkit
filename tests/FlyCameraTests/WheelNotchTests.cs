using ModdingToolkit;
using Xunit;

namespace FlyCameraTests
{
    public class WheelNotchTests
    {
        private const float Frame = 1f / 60f;

        private static int Run(WheelNotches w, float amount, int frames, float from = 1f, int modifier = 0)
        {
            int notches = 0;
            for (int i = 0; i < frames; i++) notches += w.Step(amount, modifier, from + i * Frame);
            return notches;
        }

        [Fact]
        public void AMouseNotchIsOneNotch()
        {
            var w = new WheelNotches();
            Assert.Equal(5, Run(w, 1f, 5));
            Assert.Equal(-1, w.Step(-1f, 0, 2f));
            Assert.Equal(1, w.Step(3f, 0, 3f));
        }

        [Fact]
        public void SmallAmountsAddUp()
        {
            var w = new WheelNotches();
            Assert.Equal(0, Run(w, 0.1f, 9));
            Assert.Equal(1, w.Step(0.1f, 0, 1f + 9 * Frame));
            Assert.Equal(2, Run(new WheelNotches(), 0.1f, 20));
        }

        [Theory]
        [InlineData(0.3f, 0)]
        [InlineData(0.2f, 1)]
        public void APauseDropsWhatIsLeft(float pause, int notches)
        {
            var w = new WheelNotches();
            Assert.Equal(0, w.Step(0.9f, 0, 1f));
            Assert.Equal(notches, w.Step(0.2f, 0, 1f + pause));
        }

        [Fact]
        public void TurningBackStartsOver()
        {
            var w = new WheelNotches();
            Assert.Equal(0, w.Step(0.9f, 0, 1f));
            Assert.Equal(0, w.Step(-0.2f, 0, 1.02f));
            Assert.Equal(-1, w.Step(-0.8f, 0, 1.04f));
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(1, 2)]
        public void AnotherModifierStartsOver(int first, int second)
        {
            var w = new WheelNotches();
            Assert.Equal(0, w.Step(0.9f, first, 1f));
            Assert.Equal(0, w.Step(0.2f, second, 1.02f));
        }

        [Fact]
        public void DisarmDropsWhatIsLeft()
        {
            var state = new FlyButtonState();
            Assert.Equal(0, state.Wheel.Step(0.9f, 0, 1f));
            state.Disarm();
            Assert.Equal(0, state.Wheel.Step(0.2f, 0, 1.02f));
        }

        [Fact]
        public void AFastSwipeDoesNotNotchInEveryFrame() => Assert.InRange(Run(new WheelNotches(), 1.5f, 30), 1, 9);

        [Fact]
        public void AMouseBetweenLeavesNothingOver()
        {
            var w = new WheelNotches();
            Assert.Equal(0, w.Step(0.6f, 0, 1f));
            Assert.Equal(1, w.Step(1f, 0, 1.02f));
            Assert.Equal(0, w.Step(0.5f, 0, 1.04f));
        }

        [Fact]
        public void TheFirstFiveSwipesAreToldOnceTheyEnd()
        {
            var s = new WheelSwipes();
            Assert.Null(s.Step(0.1f, 0, 1f));
            Assert.Null(s.Step(0.9f, 1, 1.1f));
            Assert.Null(s.Step(0f, 0, 1.2f));
            Assert.Equal("Wheel swipe 1: 2 frames, amounts 0.1 to 0.9, 1 notches", s.Step(0f, 0, 1.4f));
            Assert.Null(s.Step(0f, 0, 2f));
            for (int i = 2; i <= 5; i++)
            {
                Assert.Null(s.Step(1f, 1, i * 10f));
                Assert.StartsWith($"Wheel swipe {i}:", s.Step(0f, 0, i * 10f + 1f));
            }
            Assert.Null(s.Step(1f, 1, 100f));
            Assert.Null(s.Step(0f, 0, 101f));
        }
    }
}
