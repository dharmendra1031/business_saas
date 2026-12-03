using BusinessSaas.Api.Features;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class RetailExchangeSettlementTests
{
    [Theory]
    [InlineData(1000, 300, 500, 500, 400, 200, 300, 100, 0)]
    [InlineData(1000, 300, 500, 500, 300, 200, 300, 0, 0)]
    [InlineData(1000, 300, 500, 500, 100, 200, 100, 0, 200)]
    [InlineData(1000, 300, 500, 100, 250, 100, 0, 250, 0)]
    [InlineData(1000, 300, 700, 500, 650, 0, 500, 150, 0)]
    [InlineData(1000, 0, 1000, 500, 300, 0, 300, 0, 200)]
    [InlineData(1000, 0, 0, 500, 500, 500, 0, 500, 0)]
    public void Paid_return_value_not_unpaid_credit_funds_replacement(int net, int cash, int upi,
        int returned, int replacement, int adjustment, int applied, int collect, int refund)
    {
        var original = RetailRefundAllocation.Quote(net, cash, upi, returned, true, true)!;
        var result = RetailExchangeSettlement.Quote(original, replacement, true, true, true, true)!;
        Assert.Equal((decimal)adjustment, result.CreditAdjustment);
        Assert.Equal((decimal)applied, result.AppliedToReplacement);
        Assert.Equal((decimal)collect, result.CollectionAmount);
        Assert.Equal((decimal)refund, result.RefundAmount);
        Assert.Equal((decimal)returned, result.CreditAdjustment + result.AppliedToReplacement + result.RefundAmount);
        Assert.Equal((decimal)replacement, result.AppliedToReplacement + result.CollectionAmount);
        Assert.True(result.CanSettle);
    }

    [Fact]
    public void Refund_methods_limit_surplus_but_not_transfer_to_replacement()
    {
        var original = RetailRefundAllocation.Quote(1000m, 300m, 700m, 500m, true, true)!;
        var refund = RetailExchangeSettlement.Quote(original, 100m, true, true, true, false)!;
        Assert.False(refund.CanSettle);
        Assert.Equal(400m, refund.MinimumCashRefund);
        Assert.Equal(300m, refund.MaximumCashRefund);
        Assert.True(RetailExchangeSettlement.Quote(original, 500m, false, false, false, false)!.CanSettle);
        Assert.False(RetailExchangeSettlement.Quote(original, 600m, false, false, true, true)!.CanSettle);
        Assert.Null(RetailExchangeSettlement.Quote(original, -1m, true, true, true, true));
        Assert.Null(RetailExchangeSettlement.Quote(original, 1.001m, true, true, true, true));
    }
}
