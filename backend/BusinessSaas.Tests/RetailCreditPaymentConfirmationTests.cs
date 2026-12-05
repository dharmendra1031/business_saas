using BusinessSaas.Api.Features;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class RetailCreditPaymentConfirmationTests
{
    [Theory]
    [InlineData("Cash", true, false, true)]
    [InlineData("UPI", false, true, true)]
    [InlineData("Cash", false, true, false)]
    [InlineData("UPI", true, false, false)]
    [InlineData("UPI", true, true, false)]
    [InlineData("Cash", false, false, false)]
    [InlineData("Other", true, false, false)]
    [InlineData(null, true, false, false)]
    public void Collection_requires_matching_confirmation(string? method, bool cash, bool upi, bool valid) =>
        Assert.Equal(valid, CreditCollections.ValidCollectionConfirmation(method, cash, upi));
}
