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

    [Theory]
    [InlineData(400, 50, 50, true)]
    [InlineData(400, 100, 0, true)]
    [InlineData(400, 0, 100, true)]
    [InlineData(400, -50, 150, false)]
    [InlineData(400, 100, 1, false)]
    [InlineData(300, 0, 0, true)]
    [InlineData(300, 1, -1, false)]
    [InlineData(100, -100, -100, true)]
    [InlineData(100, -200, 0, true)]
    [InlineData(100, 0, -200, true)]
    [InlineData(100, 50, -250, false)]
    public void Confirmed_allocation_reconciles_both_documents(int replacement, int cash, int upi, bool valid)
    {
        var original = RetailRefundAllocation.Quote(1000m, 300m, 500m, 500m, true, true)!;
        var quote = RetailExchangeSettlement.Quote(original, replacement, true, true, true, true)!;
        var allocation = quote.Allocate(200m, quote.AppliedToReplacement, cash, upi);
        Assert.Equal(valid, allocation is not null);
        if (allocation is null) return;
        Assert.True(allocation.MatchesDocuments(500m, replacement));
        Assert.False(allocation.MatchesDocuments(501m, replacement));
        Assert.False(allocation.MatchesDocuments(500m, replacement + 1m));
        Assert.Null(quote.Allocate(201m, quote.AppliedToReplacement, cash, upi));
        Assert.Null(quote.Allocate(200m, quote.AppliedToReplacement + 1m, cash, upi));
    }

    [Fact]
    public void Allocation_rechecks_methods_limits_and_decimal_precision()
    {
        var original = RetailRefundAllocation.Quote(1000m, 300m, 500m, 500m, true, true)!;
        var collect = RetailExchangeSettlement.Quote(original, 400m, false, true, true, true)!;
        Assert.Null(collect.Allocate(200m, 300m, 100m, 0m));
        Assert.NotNull(collect.Allocate(200m, 300m, 0m, 100m));
        Assert.Null(collect.Allocate(200m, 300m, 0.001m, 99.999m));
        var refund = RetailExchangeSettlement.Quote(original, 100m, true, true, false, true)!;
        Assert.Null(refund.Allocate(200m, 100m, -100m, -100m));
        Assert.NotNull(refund.Allocate(200m, 100m, 0m, -200m));
        Assert.False(new RetailExchangePostingAllocation(200m, 100m, 100m, -300m).MatchesDocuments(500m, 200m));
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
