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

    public static RetailInvoiceSettlement Calculate(decimal netInvoiceAmount, decimal netSettledAmount)
    {
        var outstanding = netInvoiceAmount - netSettledAmount;
        return new(netInvoiceAmount, netSettledAmount, outstanding,
            outstanding == 0m ? "Paid" : netSettledAmount == 0m ? "Unpaid" : "Partial");
    }
}
