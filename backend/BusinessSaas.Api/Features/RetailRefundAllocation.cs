namespace BusinessSaas.Api.Features;

// A quote allocates returns to unpaid debt first. Money refunded must never
// exceed the net amount received by that method. No payment or stock side effects.
public sealed record RetailRefundAllocation(decimal ReturnAmount, decimal CreditAdjustment,
    decimal RefundAmount, decimal CashCapacity, decimal UpiCapacity, decimal MinimumCashRefund,
    decimal MaximumCashRefund, bool CanAllocate)
{
    public static RetailRefundAllocation? Quote(decimal netInvoice, decimal netCash, decimal netUpi,
        decimal returnAmount, bool cashEnabled, bool upiEnabled)
    {
        const decimal max = 9999999999999999.99m;
        static bool Valid(decimal amount) => amount >= 0m && amount <= max && decimal.Round(amount, 2) == amount;
        if (!Valid(netInvoice) || !Valid(netCash) || !Valid(netUpi) || !Valid(returnAmount) ||
            netCash > netInvoice || netUpi > netInvoice - netCash || returnAmount > netInvoice)
            return null;
        var outstanding = netInvoice - netCash - netUpi;
        var adjustment = Math.Min(returnAmount, outstanding);
        var refund = returnAmount - adjustment;
        var cashCapacity = cashEnabled ? netCash : 0m;
        var upiCapacity = upiEnabled ? netUpi : 0m;
        return new(returnAmount, adjustment, refund, cashCapacity, upiCapacity,
            Math.Max(0m, refund - upiCapacity), Math.Min(refund, cashCapacity),
            refund <= cashCapacity + upiCapacity);
    }

    public bool Allows(decimal cashRefund, decimal upiRefund) =>
        CanAllocate && cashRefund >= 0m && upiRefund >= 0m &&
        decimal.Round(cashRefund, 2) == cashRefund && decimal.Round(upiRefund, 2) == upiRefund &&
        cashRefund <= CashCapacity && upiRefund <= UpiCapacity &&
        cashRefund <= RefundAmount && upiRefund == RefundAmount - cashRefund;
}
