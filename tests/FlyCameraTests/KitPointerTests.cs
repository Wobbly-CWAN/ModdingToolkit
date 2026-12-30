using ModdingToolkit;
using Xunit;

namespace FlyCameraTests
{
    public class KitPointerTests
    {
        private readonly KitPointer pointer = new KitPointer();

        private bool Tick(float x, int cursor, string key = "a", bool mouse = true)
        {
            pointer.Tick(mouse, x, 5f, cursor, key);
            return pointer.Counts;
        }

        [Fact]
        public void ARestingPointerNeverCounts()
        {
            Assert.False(Tick(1, 1));
            Assert.False(Tick(1, 1));
            Assert.False(Tick(1, 2));
        }

        [Fact]
        public void ItCountsOnceItMovesAndStaysWhileNothingElseDoes()
        {
            Tick(1, 1);
            Assert.True(Tick(2, 1));
            Assert.True(Tick(2, 1));
        }

        [Fact]
        public void MovingUpOrDownIsAMove()
        {
            pointer.Tick(true, 1f, 1f, 1, "a");
            pointer.Tick(true, 1f, 2f, 1, "a");
            Assert.True(pointer.Counts);
        }

        [Fact]
        public void TheCursorMovingTakesOverUntilThePointerMovesAgain()
        {
            Tick(1, 1);
            Tick(2, 1);
            Assert.False(Tick(2, 2));
            Assert.False(Tick(2, 2));
            Assert.True(Tick(3, 2));
        }

        [Fact]
        public void AnotherItemOnTheSameObjectIsACursorMove()
        {
            Tick(1, 1, "a");
            Tick(2, 1, "a");
            Assert.False(Tick(2, 1, "b"));
        }

        [Fact]
        public void InTheSameTickThePointerWins()
        {
            Tick(1, 1);
            Assert.True(Tick(2, 2));
        }

        [Fact]
        public void AfterAPageOpensItHasToMoveAgain()
        {
            Tick(1, 1);
            Tick(2, 1);
            pointer.Reset();
            Assert.False(pointer.Counts);
            Assert.False(Tick(3, 1));   // where it is now, not a move
            Assert.True(Tick(4, 1));
        }

        [Fact]
        public void WithoutTheMouseThereIsNoPointer()
        {
            Tick(1, 1);
            Tick(2, 1);
            Assert.False(Tick(3, 1, mouse: false));
            Assert.False(Tick(4, 1, mouse: false));
            Assert.False(Tick(5, 1));
        }
    }
}
