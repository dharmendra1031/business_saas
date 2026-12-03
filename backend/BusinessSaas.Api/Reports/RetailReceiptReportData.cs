using System.Globalization;
using BusinessSaas.Api.Data;
using BusinessSaas.Api.Features;

namespace BusinessSaas.Api.Reports;

// Contract for the two static RDLC datasets in RetailReceiptDataSet.xsd.
// There is intentionally NO report-engine, SQL query or RDLC XML generation here.
public sealed record RetailReceiptHeader(
    string BusinessName, string ReceiptNumber, string DateText, string TimeText,
    string CurrencyCode, string PaymentMethod, decimal TotalAmount,
    decimal CashReceived, decimal ChangeAmount, string FooterText, string MerchantLegalName, string MerchantAddress, string MerchantPhone, string MerchantEmail,
    string CustomerName, string CustomerPhone, string CustomerAddress, string LocationName, byte[]? MerchantLogo,
    string CreditDueDateText = "", string OriginalSaleNumber = "", string ReturnNumber = "",
    decimal ReturnValue = 0m, decimal NetSettlement = 0m,
    decimal SubtotalAmount = 0m, decimal DiscountAmount = 0m, string PaymentSummary = "");

public sealed record RetailReceiptLine(
    int LineNumber, string ProductName, decimal Quantity,
    decimal UnitPrice, decimal LineTotal, string ProductSku, string UnitCode);

public sealed record RetailReceiptParameters(
    bool ShowTime, bool ShowUnitPrice, bool ShowCashReceived,
    bool ShowChange, bool ShowFooter, bool ShowBranch, bool ShowSku, bool ShowUnit,
    bool ShowLegalName, bool ShowAddress, bool ShowPhone, bool ShowEmail,
    bool ShowCustomerName, bool ShowCustomerPhone, bool ShowCustomerAddress, bool ShowLogo);

public sealed record RetailReceiptReportData(
    RetailReceiptHeader Header,
    IReadOnlyList<RetailReceiptLine> Lines,
    RetailReceiptParameters Parameters)
{
    // Only historical transaction values feed the financial rows.
    // Legacy receipts retain the existing merchant-name fallback; missing SKU/unit/location remain blank.
    public static RetailReceiptReportData FromCashSale(
        RetailCashSale sale, Business business, TimeZoneInfo timeZone, RetailCashReturn? exchange = null)
    {
        ArgumentNullException.ThrowIfNull(sale);
        ArgumentNullException.ThrowIfNull(business);
        ArgumentNullException.ThrowIfNull(timeZone);
        if (sale.BusinessId != business.Id)
            throw new InvalidOperationException("Cross-business receipt access is not allowed.");
        if (sale.Lines.Count == 0)
            throw new InvalidOperationException("Cannot print a receipt without posted sale lines.");

        var lines = sale.Lines.OrderBy(x => x.Id)
            .Select((line, index) => new RetailReceiptLine(
                index + 1, line.ProductName, line.Quantity, line.UnitPrice,
                line.LineTotal ?? decimal.Round(line.Quantity * line.UnitPrice, 2, MidpointRounding.AwayFromZero),
                line.ProductSku ?? "", line.UnitCode ?? ""))
            .ToArray();
        var credit = sale.CreditDueDate.HasValue;
        if (exchange is not null && !RetailExchangePostingAllocation.MatchesPosted(exchange, sale))
            throw new InvalidOperationException("Posted exchange amounts require reconciliation.");
        var mixed = exchange is null && (sale.InitialUpiAmount > 0m || credit && sale.InitialCashAmount > 0m);
        RetailInitialPayment? payment = null;
        if (exchange is null && (sale.InitialCashAmount.HasValue || sale.InitialUpiAmount.HasValue))
        {
            if (!sale.InitialCashAmount.HasValue || !sale.InitialUpiAmount.HasValue ||
                (payment = RetailInitialPayment.TryCreate(sale.Total, sale.InitialCashAmount.Value,
                    sale.InitialUpiAmount.Value, sale.Tendered, credit)) is null)
                throw new InvalidOperationException("Posted payment allocations require reconciliation.");
        }
        if (lines.Sum(x => x.LineTotal) != sale.Total || sale.DiscountAmount < 0m ||
            (credit ? (!mixed && sale.Tendered != 0m) || !sale.CustomerId.HasValue || string.IsNullOrWhiteSpace(sale.CustomerName)
                    : exchange is null && !mixed && sale.Tendered < sale.Total))
            throw new InvalidOperationException("Posted receipt amounts require reconciliation.");
        var method = exchange is not null ? "Exchange" : mixed
            ? credit || payment!.Cash > 0m ? "Mixed" : "UPI"
            : credit ? "Credit" : "Cash";
        string Amount(decimal amount) => sale.CurrencyCode + " " + amount.ToString("0.00", CultureInfo.InvariantCulture);
        var paymentSummary = mixed
            ? "Payment at issue" + "\nCash: " + Amount(payment!.Cash) + "\nUPI: " + Amount(payment.Upi) +
                "\nPaid: " + Amount(payment.Cash + payment.Upi) + "\nOutstanding: " + Amount(payment.Outstanding) +
                (credit ? "\nDue date: " + sale.CreditDueDate!.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) : "") +
                "\nStatus: " + (payment.Outstanding == 0m ? "Paid" : "Partial")
            : exchange?.ExchangeAppliedAmount is not null
                ? "Exchange payment at issue" + "\nCredit adjustment: " + Amount(exchange.CreditAdjustmentAmount!.Value) +
                    "\nApplied to replacement: " + Amount(exchange.ExchangeAppliedAmount.Value) +
                    "\nUPI collected: " + Amount(Math.Max(0m, exchange.NetUpiSettlement!.Value)) +
                    "\nUPI refunded: " + Amount(Math.Max(0m, -exchange.NetUpiSettlement.Value))
                : "";

        var receiptZone = sale.TimeZoneId is null
            ? timeZone : TimeZoneInfo.FindSystemTimeZoneById(sale.TimeZoneId);
        var local = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(sale.PostedAtUtc, DateTimeKind.Utc), receiptZone);
        var header = new RetailReceiptHeader(
            sale.BusinessName ?? business.Name, sale.Id.ToString(CultureInfo.InvariantCulture),
            local.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
            local.ToString("hh:mm tt", CultureInfo.InvariantCulture),
            sale.CurrencyCode, method, sale.Total, sale.Tendered,
            mixed ? payment!.Change : credit || exchange is not null ? 0m : sale.Tendered - sale.Total, business.ReceiptFooterText,
            sale.MerchantLegalName ?? "", sale.MerchantAddress ?? "", sale.MerchantPhone ?? "", sale.MerchantEmail ?? "",
            sale.CustomerName ?? "", sale.CustomerPhone ?? "", sale.CustomerAddress ?? "", sale.LocationName ?? "", sale.MerchantLogo,
            sale.CreditDueDate?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "",
            exchange?.SaleId.ToString(CultureInfo.InvariantCulture) ?? "",
            exchange?.Id.ToString(CultureInfo.InvariantCulture) ?? "",
            exchange?.Total ?? 0m, exchange?.NetCashSettlement ?? 0m,
            sale.Total + sale.DiscountAmount, sale.DiscountAmount, paymentSummary);
        return new RetailReceiptReportData(header, lines,
            new RetailReceiptParameters(
                business.ReceiptShowTime, business.ReceiptShowUnitPrice,
                exchange is null && (mixed ? payment!.Cash > 0m : !credit) && business.ReceiptShowCashReceived,
                exchange is null && (mixed ? payment!.Cash > 0m : !credit) && business.ReceiptShowChange,
                business.ReceiptShowFooter, business.ReceiptShowBranch,
                business.ReceiptShowSku, business.ReceiptShowUnit,
                business.ReceiptShowLegalName, business.ReceiptShowAddress, business.ReceiptShowPhone, business.ReceiptShowEmail,
                credit || business.ReceiptShowCustomerName, business.ReceiptShowCustomerPhone, business.ReceiptShowCustomerAddress, business.ReceiptShowLogo));
    }
}
