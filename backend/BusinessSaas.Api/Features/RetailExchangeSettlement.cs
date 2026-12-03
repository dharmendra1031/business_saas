namespace BusinessSaas.Api.Features;

// The paid portion of the original return may be applied
// to a replacement; unpaid credit cannot be treated as cash or UPI received.
public sealed record RetailExchangeSettlement(decimal CreditAdjustment, decimal AppliedToReplacement,
    decimal CollectionAmount, decimal RefundAmount, decimal MinimumCashRefund, decimal MaximumCashRefund,
    bool CanCollectCash, bool CanCollectUpi, bool CanSettle)
{
    // The confirmed signed external amounts must match the same authoritative quote.
    // Positive amounts are collections; negative amounts are refunds.
    public RetailExchangePostingAllocation? Allocate(decimal expectedCreditAdjustment, decimal expectedApplied,
        decimal cashSettlement, decimal upiSettlement)
    {
        const decimal max = 9999999999999999.99m;
        static bool Valid(decimal value) => value >= -max && value <= max && decimal.Round(value, 2) == value;
        if (!CanSettle || expectedCreditAdjustment != CreditAdjustment || expectedApplied != AppliedToReplacement ||
            !Valid(cashSettlement) || !Valid(upiSettlement) ||
            cashSettlement + upiSettlement != CollectionAmount - RefundAmount)
            return null;
        if (RefundAmount > 0m)
        {
            if (cashSettlement > 0m || upiSettlement > 0m ||
                -cashSettlement < MinimumCashRefund || -cashSettlement > MaximumCashRefund)
                return null;
        }
        else if (cashSettlement < 0m || upiSettlement < 0m ||
            (cashSettlement > 0m && !CanCollectCash) || (upiSettlement > 0m && !CanCollectUpi))
            return null;
        return new(CreditAdjustment, AppliedToReplacement, cashSettlement, upiSettlement);
    }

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

// Immutable financial posting contract. Validate both document totals before writing.
public sealed record RetailExchangePostingAllocation(decimal CreditAdjustment, decimal AppliedToReplacement,
    decimal CashSettlement, decimal UpiSettlement)
{
    public static RetailExchangePostingAllocation? FromRecord(Data.RetailCashReturn record) =>
        record.CreditAdjustmentAmount is decimal adjustment && record.ExchangeAppliedAmount is decimal applied &&
        record.NetCashSettlement is decimal cash && record.NetUpiSettlement is decimal upi
            ? new(adjustment, applied, cash, upi) : null;

    public static bool MatchesPosted(Data.RetailCashReturn record, Data.RetailCashSale replacement)
    {
        if (record.BusinessId != replacement.BusinessId || record.ReplacementSaleId != replacement.Id ||
            record.SaleId == replacement.Id || replacement.CreditDueDate.HasValue || record.Total < 0m ||
            record.NetCashSettlement is not decimal cash || replacement.Tendered != Math.Max(0m, cash))
            return false;
        if (record.ExchangeAppliedAmount is null && record.NetUpiSettlement is null)
            return record.CashRefundAmount is null && record.UpiRefundAmount is null &&
                record.CreditAdjustmentAmount is null && cash == replacement.Total - record.Total;
        var allocation = FromRecord(record);
        return allocation is not null && allocation.MatchesDocuments(record.Total, replacement.Total) &&
            record.CashRefundAmount == allocation.CashRefund && record.UpiRefundAmount == allocation.UpiRefund &&
            record.RegisterSessionId == replacement.RegisterSessionId &&
            (cash != 0m || record.RegisterSessionId is null);
    }

    public decimal CashRefund => Math.Max(0m, -CashSettlement);
    public decimal UpiRefund => Math.Max(0m, -UpiSettlement);
    public decimal CashCollected => Math.Max(0m, CashSettlement);
    public decimal UpiCollected => Math.Max(0m, UpiSettlement);
    public decimal ExternalSettlement => CashSettlement + UpiSettlement;

    public bool MatchesDocuments(decimal returnTotal, decimal replacementTotal)
    {
        const decimal max = 9999999999999999.99m;
        static bool Valid(decimal value) => value >= -max && value <= max && decimal.Round(value, 2) == value;
        return Valid(returnTotal) && Valid(replacementTotal) && Valid(CreditAdjustment) &&
            Valid(AppliedToReplacement) && Valid(CashSettlement) && Valid(UpiSettlement) &&
            returnTotal >= 0m && replacementTotal >= 0m && CreditAdjustment >= 0m && AppliedToReplacement >= 0m &&
            (CashSettlement >= 0m && UpiSettlement >= 0m || CashSettlement <= 0m && UpiSettlement <= 0m) &&
            returnTotal == CreditAdjustment + AppliedToReplacement + CashRefund + UpiRefund &&
            replacementTotal == AppliedToReplacement + CashCollected + UpiCollected;
    }
}
