using BusinessSaas.Api.Features;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class RetailInvoiceSettlementTests
{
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
