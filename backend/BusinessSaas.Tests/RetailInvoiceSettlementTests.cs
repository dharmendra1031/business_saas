using BusinessSaas.Api.Features;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class RetailInvoiceSettlementTests
{
    [Theory]
    [InlineData(1000, true, 300, 400, 0, 0, 700, 300, "Partial")]
    [InlineData(1000, true, 300, 400, 100, 0, 800, 200, "Partial")]
    [InlineData(1000, true, 300, 400, 100, 200, 800, 0, "Paid")]
    [InlineData(1000, true, null, null, 200, 100, 200, 700, "Partial")]
    [InlineData(1000, false, 300, 700, 0, 0, 1000, 0, "Paid")]
    [InlineData(1000, false, 1000, 0, 0, 100, 900, 0, "Paid")]
    public void Posted_payment_allocations_reconcile_with_collections_and_returns(int total, bool credit,
        int? cash, int? upi, int collected, int returned, int paid, int outstanding, string status)
    {
        var settlement = RetailInvoiceSettlement.FromPostedAmounts(total, credit, cash, upi, collected, returned);
        Assert.Equal((decimal)paid, settlement.NetSettledAmount);
        Assert.Equal((decimal)outstanding, settlement.Outstanding);
        Assert.Equal(status, settlement.PaymentStatus);
    }

    [Theory]
    [InlineData(500, 100, 100, 500, 500, 0)]
    [InlineData(200, 0, 0, 800, 700, 100)]
    [InlineData(1000, 300, 400, 0, 0, 0)]
    public void Mixed_refund_reduces_net_paid_and_invoice_without_creating_credit(
        int returned, int cashRefund, int upiRefund, int netInvoice, int netPaid, int outstanding)
    {
        var settlement = RetailInvoiceSettlement.FromPostedAmounts(1000m, true, 300m, 400m,
            -(cashRefund + upiRefund), returned);
        Assert.True(settlement.HasValidBalance);
        Assert.Equal((decimal)netInvoice, settlement.NetInvoiceAmount);
        Assert.Equal((decimal)netPaid, settlement.NetSettledAmount);
        Assert.Equal((decimal)outstanding, settlement.Outstanding);
    }

    [Fact]
    public void Repeated_refund_uses_remaining_payment_capacity()
    {
        var first = RetailRefundAllocation.Quote(1000m, 300m, 400m, 500m, true, true)!;
        Assert.True(first.Allows(100m, 100m));
        var next = RetailRefundAllocation.Quote(500m, 200m, 300m, 500m, true, true)!;
        Assert.True(next.Allows(200m, 300m));
        Assert.False(next.Allows(300m, 200m));
    }

    [Theory]
    [InlineData(400, 600, 600, true)]
    [InlineData(600, 600, 600, true)]
    [InlineData(601, 600, 600, false)]
    [InlineData(400, 500, 600, false)]
    [InlineData(0, 600, 600, false)]
    [InlineData(-1, 600, 600, false)]
    public void Collection_requires_positive_amount_and_current_outstanding(int amount, int expected, int outstanding, bool allowed)
    {
        var settlement = RetailInvoiceSettlement.Calculate(1000m, 1000m - outstanding);
        Assert.Equal(allowed, settlement.CanCollect(amount, expected));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(600, true)]
    [InlineData(601, false)]
    [InlineData(-1, false)]
    public void Unpaid_return_cannot_consume_paid_balance(int amount, bool allowed)
    {
        var settlement = RetailInvoiceSettlement.FromLegacy(1000m, true, 300m, 100m);
        Assert.Equal(allowed, settlement.CanAdjustUnpaid(amount));
    }

    [Theory]
    [InlineData(1000, -1)]
    [InlineData(1000, 1001)]
    [InlineData(-1, 0)]
    public void Inconsistent_balance_rejects_posting(int net, int settled)
    {
        var settlement = RetailInvoiceSettlement.Calculate(net, settled);
        Assert.False(settlement.HasValidBalance);
        Assert.False(settlement.CanCollect(1m, settlement.Outstanding));
        Assert.False(settlement.CanAdjustUnpaid(0m));
    }

    [Theory]
    [InlineData(1000, false, 0, 0, 1000, 1000, 0, "Paid")]
    [InlineData(1000, true, 0, 0, 1000, 0, 1000, "Unpaid")]
    [InlineData(1000, true, 400, 0, 1000, 400, 600, "Partial")]
    [InlineData(1000, true, 1000, 0, 1000, 1000, 0, "Paid")]
    [InlineData(1000, true, 400, 600, 400, 400, 0, "Paid")]
    [InlineData(1000, true, 0, 1000, 0, 0, 0, "Paid")]
    [InlineData(1000, false, 0, 350, 650, 650, 0, "Paid")]
    public void Legacy_invoice_state_matches_net_settlement(int total, bool credit, int collected, int returned,
        int net, int settled, int outstanding, string status)
    {
        var result = RetailInvoiceSettlement.FromLegacy(total, credit, collected, returned);
        Assert.Equal((decimal)net, result.NetInvoiceAmount);
        Assert.Equal((decimal)settled, result.NetSettledAmount);
        Assert.Equal((decimal)outstanding, result.Outstanding);
        Assert.Equal(status, result.PaymentStatus);
    }
}
