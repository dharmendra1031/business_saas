using BusinessSaas.Api.Features;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class RetailRefundAllocationTests
{
    [Theory]
    [InlineData(1000, 300, 400, 500, 300, 200)]
    [InlineData(1000, 300, 400, 200, 200, 0)]
    [InlineData(1000, 300, 400, 1000, 300, 700)]
    [InlineData(1000, 1000, 0, 500, 0, 500)]
    [InlineData(1000, 0, 1000, 500, 0, 500)]
    [InlineData(1000, 0, 0, 1000, 1000, 0)]
    [InlineData(1000, 300, 400, 0, 0, 0)]
    public void Return_reduces_outstanding_before_refunding(int net, int cash, int upi, int returned, int adjustment, int refund)
    {
        var quote = RetailRefundAllocation.Quote(net, cash, upi, returned, true, true);
        Assert.NotNull(quote);
        Assert.Equal((decimal)adjustment, quote.CreditAdjustment);
        Assert.Equal((decimal)refund, quote.RefundAmount);
        Assert.True(quote.CanAllocate);
    }

    [Theory]
    [InlineData(200, 0, true, true, true)]
    [InlineData(0, 200, true, true, true)]
    [InlineData(100, 100, true, true, true)]
    [InlineData(200, 0, false, true, false)]
    [InlineData(0, 200, true, false, false)]
    [InlineData(100, 100, false, false, false)]
    [InlineData(201, 0, true, true, false)]
    [InlineData(-1, 201, true, true, false)]
    public void Refund_split_requires_enabled_methods_and_exact_amount(int cash, int upi, bool cashEnabled, bool upiEnabled, bool allowed)
    {
        var quote = RetailRefundAllocation.Quote(1000m, 300m, 400m, 500m, cashEnabled, upiEnabled);
        Assert.NotNull(quote);
        Assert.Equal(allowed, quote.Allows(cash, upi));
    }

    [Theory]
    [InlineData(1000, 700, 400, 500)]
    [InlineData(1000, -1, 400, 500)]
    [InlineData(1000, 300, 400, 1001)]
    [InlineData(1000, 300, 400, -1)]
    public void Inconsistent_balance_or_excess_return_is_rejected(int net, int cash, int upi, int returned) =>
        Assert.Null(RetailRefundAllocation.Quote(net, cash, upi, returned, true, true));

    [Fact]
    public void Full_refund_cannot_switch_to_a_method_that_received_less()
    {
        var quote = RetailRefundAllocation.Quote(1000m, 300m, 400m, 1000m, true, true)!;
        Assert.Equal(300m, quote.MinimumCashRefund);
        Assert.Equal(300m, quote.MaximumCashRefund);
        Assert.True(quote.Allows(300m, 400m));
        Assert.False(quote.Allows(700m, 0m));
    }
}
