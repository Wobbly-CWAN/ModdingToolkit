using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    public class MoneyRulesTests
    {
        [Fact]
        public void EnoughIsTheWholeAmount()
        {
            Assert.True(MoneyRules.Enough(50, 50));
            Assert.True(MoneyRules.Enough(int.MaxValue, 1));
            Assert.False(MoneyRules.Enough(49, 50));
            Assert.False(MoneyRules.Enough(0, 1));
        }

        [Fact]
        public void TookAllIsExactlyTheAmount()
        {
            Assert.True(MoneyRules.TookAll(80, 30, 50));
            Assert.True(MoneyRules.TookAll(int.MaxValue, 0, int.MaxValue));
            Assert.False(MoneyRules.TookAll(80, 80, 50));   // held by another mod
            Assert.False(MoneyRules.TookAll(80, 50, 50));
            Assert.False(MoneyRules.TookAll(80, null, 50));
        }
    }
}
