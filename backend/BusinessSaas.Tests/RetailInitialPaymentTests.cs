using BusinessSaas.Api.Features;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class RetailInitialPaymentTests
{
    [Theory]
    [InlineData(1000, 1000, 0, 1200, false, 0, 200)]
    [InlineData(1000, 0, 1000, 0, false, 0, 0)]
    [InlineData(1000, 300, 400, 500, true, 300, 200)]
    [InlineData(1000, 300, 700, 300, false, 0, 0)]
    [InlineData(1000, 0, 0, 0, true, 1000, 0)]
    [InlineData(0, 0, 0, 0, false, 0, 0)]
    [InlineData(0, 0, 0, 100, false, 0, 100)]
    [InlineData(0, 0, 0, 0, true, 0, 0)]
    public void Allocations_exclude_change_and_preserve_invoice_balance(int total, int cash, int upi,
        int tendered, bool credit, int outstanding, int change)
    {
        var result = RetailInitialPayment.TryCreate(total, cash, upi, tendered, credit);
        Assert.NotNull(result);
        Assert.Equal((decimal)cash, result.Cash);
        Assert.Equal((decimal)upi, result.Upi);
        Assert.Equal((decimal)outstanding, result.Outstanding);
        Assert.Equal((decimal)change, result.Change);
        Assert.Equal((decimal)total, result.Cash + result.Upi + result.Outstanding);
    }

    [Theory]
    [InlineData(1000, 1000, 1, 1000, false)]
    [InlineData(1000, 300, 400, 300, false)]
    [InlineData(1000, 300, 700, 299, false)]
    [InlineData(1000, 0, 1000, 10, false)]
    [InlineData(1000, -1, 1000, 0, false)]
    [InlineData(1000, 300, 700, 300, true)]
    public void Invalid_allocations_are_rejected(int total, int cash, int upi, int tendered, bool credit) =>
        Assert.Null(RetailInitialPayment.TryCreate(total, cash, upi, tendered, credit));

    [Theory]
    [InlineData(300, 400, 1000, true, true)]
    [InlineData(300, 400, 1000, false, false)]
    [InlineData(300, 0, 1000, false, true)]
    [InlineData(300, 0, 1000, true, false)]
    [InlineData(null, 400, 1000, true, false)]
    [InlineData(300, 400, null, true, false)]
    [InlineData(-1, 400, 1000, true, false)]
    public void Explicit_payment_requires_complete_confirmed_amounts(int? cash, int? upi,
        int? total, bool confirmed, bool valid) =>
        Assert.Equal(valid, RetailInitialPayment.ValidRequest(cash, upi, total, confirmed));

    [Fact]
    public void Subcent_amount_is_rejected() =>
        Assert.Null(RetailInitialPayment.TryCreate(1m, 0.001m, 0.999m, 1m, false));
}
