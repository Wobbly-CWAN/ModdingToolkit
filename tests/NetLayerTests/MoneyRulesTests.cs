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

        [Fact]
        public void A_take_that_moved_another_amount_is_put_back()
        {
            Assert.Equal(30, MoneyRules.PutBack(80, 50));     // only a part
            Assert.Equal(70, MoneyRules.PutBack(80, 10));     // too much
            Assert.Equal(-5, MoneyRules.PutBack(80, 85));     // it rose
            Assert.Null(MoneyRules.PutBack(80, 80));          // nothing moved
            Assert.Null(MoneyRules.PutBack(80, null));        // can't be read
            Assert.Equal(int.MaxValue, MoneyRules.PutBack(int.MaxValue, 0));
        }

        [Fact]
        public void Only_the_old_balance_counts_as_nothing_taken()
        {
            Assert.True(MoneyRules.AsBefore(80, 80));
            Assert.False(MoneyRules.AsBefore(80, 50));
            Assert.False(MoneyRules.AsBefore(80, null));
        }
    }
}
