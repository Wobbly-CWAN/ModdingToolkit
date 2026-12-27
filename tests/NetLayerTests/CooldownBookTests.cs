using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    public class CooldownBookTests
    {
        [Fact]
        public void NoPlayerAndPlayerZeroDoNotShare()
        {
            var book = new CooldownBook();
            Assert.True(book.Take(0u, "spawn", 10f, 5f, out _));
            Assert.True(book.Take(null, "spawn", 10f, 5f, out _));
            Assert.False(book.Take(null, "spawn", 11f, 5f, out _));
        }

        [Fact]
        public void PlayerZeroWaitsForItself()
        {
            var book = new CooldownBook();
            Assert.True(book.Take(0u, "spawn", 10f, 5f, out var wait));
            Assert.Equal(0f, wait);
            Assert.False(book.Take(0u, "spawn", 12f, 5f, out wait));
            Assert.Equal(3f, wait);
            Assert.True(book.Take(0u, "spawn", 15f, 5f, out _));
        }

        [Fact]
        public void TwoCommandsDoNotShare()
        {
            var book = new CooldownBook();
            Assert.True(book.Take(1u, "spawn", 10f, 5f, out _));
            Assert.True(book.Take(1u, "weather", 10f, 5f, out _));
        }

        [Fact]
        public void CaseDoesNotMatter()
        {
            var book = new CooldownBook();
            Assert.True(book.Take(1u, "Spawn", 10f, 5f, out _));
            Assert.False(book.Take(1u, "sPAWN", 11f, 5f, out _));
        }

        [Fact]
        public void ClearForgetsEveryCooldown()
        {
            var book = new CooldownBook();
            Assert.True(book.Take(1u, "spawn", 10f, 5f, out _));
            book.Clear();
            Assert.True(book.Take(1u, "spawn", 11f, 5f, out _));
        }
    }
}
