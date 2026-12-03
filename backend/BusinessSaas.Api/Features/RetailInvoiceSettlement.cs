namespace BusinessSaas.Api.Features;

// Payment status is derived from net invoice value, never stored as a mutable flag.
// Existing immediately settled invoices (including exchanges) are fully settled;
// existing credit invoices receive collections and only unpaid-credit adjustments.
public sealed record RetailInvoiceSettlement(decimal NetInvoiceAmount, decimal NetSettledAmount, decimal Outstanding, string PaymentStatus)
{
    public static RetailInvoiceSettlement FromLegacy(decimal total, bool credit, decimal collected, decimal returned)
    {
        var net = total - returned;
        return Calculate(net, credit ? collected : net);
    }

    // Posting guards share the same balance as the invoice receipt. Never conceal
    // an inconsistent historical balance by clamping it to zero.
    public bool HasValidBalance => NetInvoiceAmount >= 0m && NetSettledAmount >= 0m && Outstanding >= 0m;

    public bool CanCollect(decimal amount, decimal expectedOutstanding) =>
        HasValidBalance && amount > 0m && expectedOutstanding == Outstanding && amount <= Outstanding;

    // A zero-value return can still restore stock; a paid portion needs a refund instead.
    public bool CanAdjustUnpaid(decimal amount) =>
        HasValidBalance && amount >= 0m && amount <= Outstanding;

    public static RetailInvoiceSettlement FromPostedAmounts(decimal total, bool credit,
        decimal? initialCash, decimal? initialUpi, decimal collected, decimal returned)
    {
        // A non-credit invoice is immediately settled; its existing refunds reduce
        // both the invoice and settlement. Credit returns reduce unpaid debt only.
        if (!credit) return FromLegacy(total, false, collected, returned);
        return Calculate(total - returned, (initialCash ?? 0m) + (initialUpi ?? 0m) + collected);
    }

    public static RetailInvoiceSettlement Calculate(decimal netInvoiceAmount, decimal netSettledAmount)
    {
        var outstanding = netInvoiceAmount - netSettledAmount;
        return new(netInvoiceAmount, netSettledAmount, outstanding,
            outstanding == 0m ? "Paid" : netSettledAmount == 0m ? "Unpaid" : "Partial");
    }
}
