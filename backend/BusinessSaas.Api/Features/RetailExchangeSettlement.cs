namespace BusinessSaas.Api.Features;

// Preview contract only. The paid portion of the original return may be applied
// to a replacement; unpaid credit cannot be treated as cash or UPI received.
public sealed record RetailExchangeSettlement(decimal CreditAdjustment, decimal AppliedToReplacement,
    decimal CollectionAmount, decimal RefundAmount, decimal MinimumCashRefund, decimal MaximumCashRefund,
    bool CanCollectCash, bool CanCollectUpi, bool CanSettle)
{
    public static RetailExchangeSettlement? Quote(RetailRefundAllocation original, decimal replacement,
        bool cashEnabled, bool upiEnabled, bool cashRefundEnabled, bool upiRefundEnabled)
    {
        const decimal max = 9999999999999999.99m;
        if (replacement < 0m || replacement > max || decimal.Round(replacement, 2) != replacement ||
            !original.CanAllocate || original.CreditAdjustment < 0m || original.RefundAmount < 0m ||
            original.CreditAdjustment + original.RefundAmount != original.ReturnAmount)
            return null;
        var applied = Math.Min(original.RefundAmount, replacement);
        var collection = replacement - applied;
        var refund = original.RefundAmount - applied;
        var cashCapacity = cashRefundEnabled ? original.CashCapacity : 0m;
        var upiCapacity = upiRefundEnabled ? original.UpiCapacity : 0m;
        return new(original.CreditAdjustment, applied, collection, refund,
            Math.Max(0m, refund - upiCapacity), Math.Min(refund, cashCapacity),
            cashEnabled, upiEnabled,
            (collection == 0m || cashEnabled || upiEnabled) && refund <= cashCapacity + upiCapacity);
    }
}
