namespace BusinessSaas.Api.Data;

// The receipt and its lines preserve the amounts recorded at checkout.
public sealed class RetailCashSale
{
    public long Id { get; set; }
    public long? RegisterSessionId { get; set; }
    public long BusinessId { get; set; }
    public long LocationId { get; set; }
    public long CashierId { get; set; }
    public long? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? CustomerAddress { get; set; }
    public string RequestKey { get; set; } = "";
    public string? MerchantLegalName { get; set; }
    public string? MerchantAddress { get; set; }
    public string? MerchantPhone { get; set; }
    public string? MerchantEmail { get; set; }
    public byte[]? MerchantLogo { get; set; }
    public string? BusinessName { get; set; }
    public string? LocationName { get; set; }
    public string? TimeZoneId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public decimal Total { get; set; }
    public decimal DiscountAmount { get; set; }
    public int? PricingRevision { get; set; }
    public string? PricingPolicy { get; set; }
    public decimal Tendered { get; set; }
    // Actual initial payment allocations, excluding cash change. Null on legacy
    // invoices and exchanges; these retain their existing reconciliation rules.
    public decimal? InitialCashAmount { get; set; }
    public decimal? InitialUpiAmount { get; set; }
    // Null identifies an immediately settled cash sale; credit is a separate receivable.
    public DateOnly? CreditDueDate { get; set; }
    public DateTime PostedAtUtc { get; set; }
    public List<RetailCashSaleLine> Lines { get; set; } = [];
}

public sealed class RetailCashSaleLine
{
    public long Id { get; set; }
    public long SaleId { get; set; }
    public long ProductId { get; set; }
    // Historical behavior of this posted line, independent of future product edits.
    public string InventoryMode { get; set; } = "StockManaged";
    // Internal historical cost snapshot; never include it in cashier receipts.
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal? UntrackedUnitCost { get; set; }
    public string ProductName { get; set; } = "";
    public string? ProductSku { get; set; }
    public string? UnitCode { get; set; }
    public long? SelectedUnitId { get; set; }
    public decimal? ConversionFactor { get; set; }
    public string? BaseUnitCode { get; set; }
    public decimal? LineTotal { get; set; }
    public decimal? OriginalUnitPrice { get; set; }
    public decimal? AllocatedDiscount { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Quantity { get; set; }
}

public sealed class RetailCashReturn
{
    public long Id { get; set; }
    public long? RegisterSessionId { get; set; }
    public long BusinessId { get; set; }
    public long SaleId { get; set; }
    // Both null for a standalone return. Positive settlement is cash collected, negative is refunded.
    public long? ReplacementSaleId { get; set; }
    public decimal? NetCashSettlement { get; set; }
    // Null on legacy exchanges and standalone returns. A positive value is
    // collected; a negative value is refunded. Applied value is not new money.
    public decimal? NetUpiSettlement { get; set; }
    public decimal? ExchangeAppliedAmount { get; set; }
    public decimal? CashRefundAmount { get; set; }
    public decimal? UpiRefundAmount { get; set; }
    public decimal? CreditAdjustmentAmount { get; set; }
    public long ActorUserId { get; set; }
    public string RequestKey { get; set; } = "";
    public string Reason { get; set; } = "";
    public decimal Total { get; set; }
    public DateTime PostedAtUtc { get; set; }
    public List<RetailCashReturnLine> Lines { get; set; } = [];
}

public sealed class RetailCashReturnLine
{
    public long Id { get; set; }
    public long ReturnId { get; set; }
    public long SaleLineId { get; set; }
    public decimal Quantity { get; set; }
    public decimal Amount { get; set; }
    public bool Restock { get; set; }
}

// Immutable collection against one posted credit invoice.
public sealed class RetailCreditPayment
{
    public string Method { get; set; } = "Cash";
    public long Id { get; set; }
    public long? RegisterSessionId { get; set; }
    public long BusinessId { get; set; }
    public long SaleId { get; set; }
    public long ActorUserId { get; set; }
    public string RequestKey { get; set; } = "";
    public decimal Amount { get; set; }
    public DateTime PostedAtUtc { get; set; }
}
