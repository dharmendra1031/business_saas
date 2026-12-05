namespace BusinessSaas.Api.Features;

// Initial allocations are not subsequent credit collections. Cash tender includes
// change, whereas Cash is the actual amount retained in the register.
public sealed record RetailInitialPayment(decimal Cash, decimal Upi, decimal Outstanding, decimal Change)
{
    public static bool ValidRequest(decimal? cash, decimal? upi, decimal? expectedTotal, bool upiConfirmed) =>
        cash.HasValue && upi.HasValue && expectedTotal.HasValue &&
        Valid(cash.Value) && Valid(upi.Value) && Valid(expectedTotal.Value) &&
        upiConfirmed == (upi.Value > 0m);

    private const decimal MaxAmount = 9999999999999999.99m;
    private static bool Valid(decimal amount) =>
        amount >= 0m && amount <= MaxAmount && decimal.Round(amount, 2) == amount;

    public static RetailInitialPayment? TryCreate(decimal total, decimal cash, decimal upi,
        decimal tendered, bool hasCredit)
    {
        if (!Valid(total) || !Valid(cash) || !Valid(upi) || !Valid(tendered) ||
            cash > total || upi > total - cash || tendered < cash ||
            (cash == 0m && tendered != 0m && (total != 0m || hasCredit)))
            return null;
        var outstanding = total - cash - upi;
        if ((!hasCredit && outstanding != 0m) || (hasCredit && outstanding == 0m && total != 0m))
            return null;
        return new(cash, upi, outstanding, tendered - cash);
    }
}
