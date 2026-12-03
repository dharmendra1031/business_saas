using System.Data;
using System.Diagnostics;
using System.Security.Claims;
using BusinessSaas.Api.Data;
using BusinessSaas.Api.Reports;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

public static class RetailCashSales
{
    public static void MapRetailCashSales(this WebApplication app)
    {
        var group = app.MapGroup("/api/businesses/{businessId:long}/cash-sales").RequireAuthorization();
        group.MapGet("/products", Search);
        group.MapGet("/catalogue-categories", CatalogueCategories);
        group.MapGet("/customers", SearchCustomers);
        group.MapGet("/receipt", FindReceipt);
        group.MapGet("/latest", Latest);
        group.MapGet("/receipts/{receiptId:long}", ReceiptById);
        group.MapGet("/receipts/{receiptId:long}/pdf", ReceiptPdf);
        group.MapGet("/receipts", ReceiptHistory);
        group.MapGet("/business-receipts", BusinessReceiptHistory);
        group.MapGet("/business-returns", BusinessReturnRegister);
        group.MapGet("/business-receipts/{receiptId:long}", BusinessReceiptById);
        group.MapPost("/business-receipts/{receiptId:long}/return-estimate", EstimateReturn);
        group.MapPost("/business-receipts/{receiptId:long}/exchange-estimate", EstimateExchange);
        group.MapPost("/business-receipts/{receiptId:long}/exchanges", PostExchange);
        group.MapGet("/business-receipts/{receiptId:long}/exchanges", FindExchange);
        group.MapGet("/business-receipts/{receiptId:long}/returns", ReturnHistory);
        group.MapPost("/business-receipts/{receiptId:long}/returns", PostReturn);
        group.MapGet("/business-receipts/{receiptId:long}/pdf", BusinessReceiptPdf);
        group.MapGet("/daily-report", DailyReport);
        group.MapPost("", Post);
        group.MapPost("/pricing-quote", QuotePricing);
        group.MapGet("/pricing", PricingOptions);
        // Owner-only credit pilot.
        var credit = app.MapGroup("/api/businesses/{businessId:long}/credit-sales").RequireAuthorization();
        credit.MapPost("", PostCredit);
        credit.MapGet("/receipt", FindCreditReceipt);
        credit.MapGet("/business-invoices/{receiptId:long}", BusinessCreditInvoice);
        credit.MapGet("/business-invoices/{receiptId:long}/pdf", CreditInvoicePdf);
        credit.MapPost("/business-invoices/{receiptId:long}/exchange-estimate", (long businessId, long receiptId,
            ExchangeEstimateRequest request, ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment) =>
            UnifiedRefundEnabled(config, environment)
                ? Exchange(businessId, receiptId, request with { PreviewPaymentAllocation = true }, user, db, config, null, credit: true)
                : Task.FromResult(PaymentWorkflowPending()));
        credit.MapPost("/business-invoices/{receiptId:long}/exchanges", (long businessId, long receiptId,
            ExchangePostRequest request, ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment) =>
            Exchange(businessId, receiptId, new ExchangeEstimateRequest(request.LocationId, request.Returns,
                request.Replacements, request.PricingRevision, request.DiscountAmount), user, db, config, request,
                credit: true, allocationPostingEnabled: AllocatedExchangeEnabled(config, environment)));
        credit.MapGet("/business-invoices/{receiptId:long}/exchanges", (long businessId, long receiptId, long locationId,
            string requestKey, ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken) =>
            FindExchangeCore(businessId, receiptId, locationId, requestKey, user, db, cancellationToken, credit: true));
        credit.MapPost("/business-invoices/{receiptId:long}/return-estimate", (long businessId, long receiptId,
            ReturnEstimateRequest request, ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment) =>
            EstimateReturnCore(businessId, receiptId, request, user, db, config, environment, credit: true));
        credit.MapPost("/business-invoices/{receiptId:long}/returns", (long businessId, long receiptId,
            ReturnRequest request, ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment) =>
            PostReturnCore(businessId, receiptId, request, user, db, config, environment, credit: true));
        credit.MapGet("/business-invoices/{receiptId:long}/returns", (long businessId, long locationId, long receiptId,
            ClaimsPrincipal user, AppDbContext db, int? page, string? requestKey) =>
            ReturnHistoryCore(businessId, locationId, receiptId, user, db, page ?? 1, requestKey, credit: true));
    }

    internal static async Task<Business?> Shop(AppDbContext db, long businessId, long actor, long locationId,
        bool ownerOnly = false, CancellationToken cancellationToken = default, bool allowManager = true)
    {
        return await (from b in RetailModule.Workspaces(db)
                      join m in db.BusinessUsers on b.Id equals m.BusinessId
                      join loc in db.BusinessLocations on b.Id equals loc.BusinessId
                      where b.Id == businessId && m.UserId == actor &&
                          loc.Id == locationId && (m.RoleCode == "Owner" ||
                          (!ownerOnly && (m.RoleCode == "Cashier" || allowManager && m.RoleCode == "Manager") &&
                           db.BusinessUserLocations.Any(grant => grant.BusinessUserId == m.Id && grant.LocationId == loc.Id)))
                      select b).SingleOrDefaultAsync(cancellationToken);
    }

    private static IQueryable<RetailCashSale> CashOnly(AppDbContext db) =>
        db.RetailCashSales.AsNoTracking().Where(x => x.CreditDueDate == null);

    private static async Task<IResult> FindReceipt(long businessId, long locationId, string requestKey,
        ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId, cancellationToken: cancellationToken) is null) return Results.NotFound();
        var sale = await CashOnly(db).Include(x => x.Lines).SingleOrDefaultAsync(x =>
            x.BusinessId == businessId && x.CashierId == actor && x.LocationId == locationId &&
            x.RequestKey == requestKey, cancellationToken);
        return sale is null ? Results.NotFound() : await ReadCashReceipt(db, sale, cancellationToken: cancellationToken);
    }

    private static async Task<IResult> FindCreditReceipt(long businessId, long locationId, string requestKey,
        ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId, ownerOnly: true, cancellationToken: cancellationToken) is null) return Results.NotFound();
        if (string.IsNullOrWhiteSpace(requestKey) || requestKey.Length > 80) return Results.BadRequest();
        var sale = await db.RetailCashSales.AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x =>
            x.BusinessId == businessId && x.CashierId == actor && x.LocationId == locationId &&
            x.RequestKey == requestKey && x.CreditDueDate != null, cancellationToken);
        if (sale is null) return Results.NotFound();
        return await ReadCreditReceipt(db, sale, cancellationToken);
    }

    private static async Task<IResult> BusinessCreditInvoice(long businessId, long receiptId, long locationId,
        ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken, IConfiguration config, IWebHostEnvironment environment)
    {
        if (await RetailBillingSettingsEndpoints.OwnerId(db, businessId, user, cancellationToken) is null)
            return Results.NotFound();
        var sale = await db.RetailCashSales.AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x =>
            x.BusinessId == businessId && x.Id == receiptId && x.LocationId == locationId && x.CreditDueDate != null, cancellationToken);
        if (sale is null) return Results.NotFound();
        return await ReadCreditReceipt(db, sale, cancellationToken, UnifiedRefundEnabled(config, environment));
    }

    private static async Task<IResult> ReadCreditReceipt(AppDbContext db, RetailCashSale sale,
        CancellationToken cancellationToken = default, bool unifiedRefundAvailable = false)
    {
        var earlier = await ReturnedLines(db, sale.BusinessId, sale.Id, cancellationToken);
        if (!ReturnLinesMatchSale(sale, earlier))
            return Results.Conflict(new { message = "Return lines require reconciliation." });
        var paid = await CreditCollections.PaidAsync(db, sale.BusinessId, sale.Id, cancellationToken) ?? 0m;
        return Results.Ok(Receipt(sale, earlier, creditPaid: paid, unifiedRefundAvailable: unifiedRefundAvailable));
    }

    private static async Task<IResult> Latest(long businessId, long locationId, ClaimsPrincipal user, AppDbContext db)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId) is null) return Results.NotFound();
        var sale = await CashOnly(db).Include(x => x.Lines)
            .Where(x => x.BusinessId == businessId && x.CashierId == actor && x.LocationId == locationId)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync();
        return sale is null ? Results.NotFound() : await ReadCashReceipt(db, sale);
    }

    private static async Task<IResult> ReceiptById(long businessId, long locationId, long receiptId,
        ClaimsPrincipal user, AppDbContext db)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId) is null) return Results.NotFound();
        var sale = await CashOnly(db).Include(x => x.Lines)
            .SingleOrDefaultAsync(x => x.Id == receiptId && x.BusinessId == businessId &&
                x.CashierId == actor && x.LocationId == locationId);
        return sale is null ? Results.NotFound() : await ReadCashReceipt(db, sale);
    }

    private static async Task<IResult> ReadCashReceipt(AppDbContext db, RetailCashSale sale,
        IReadOnlyList<RetailCashReturnLine>? returns = null, CancellationToken cancellationToken = default, bool unifiedRefundAvailable = false)
    {
        var exchange = await db.RetailCashReturns.AsNoTracking().SingleOrDefaultAsync(x =>
            x.BusinessId == sale.BusinessId && x.ReplacementSaleId == sale.Id, cancellationToken);
        if (exchange is not null && !RetailExchangePostingAllocation.MatchesPosted(exchange, sale))
            return Results.Conflict(new { message = "Exchange requires reconciliation." });
        returns ??= await ReturnedLines(db, sale.BusinessId, sale.Id, cancellationToken);
        if (!ReturnLinesMatchSale(sale, returns))
            return Results.Conflict(new { message = "Return lines require reconciliation." });
        return Results.Ok(Receipt(sale, returns, exchange: exchange, unifiedRefundAvailable: unifiedRefundAvailable));
    }

    private static bool HasNewPaymentMethod(RetailCashSale sale) =>
        sale.InitialUpiAmount > 0m || (sale.CreditDueDate.HasValue && sale.InitialCashAmount > 0m);

    private static string PaymentMethod(bool credit, decimal? cash, decimal? upi) =>
        upi > 0m ? credit || cash > 0m ? "Mixed" : "UPI" :
        credit ? cash > 0m ? "Mixed" : "Credit" : "Cash";

    private static IResult PaymentWorkflowPending() => Results.Conflict(new {
        code = "PAYMENT_WORKFLOW_PENDING", message = "This payment requires the new refund or exchange workflow." });

    private static object Receipt(RetailCashSale sale, IReadOnlyList<RetailCashReturnLine>? returns = null,
        decimal creditPaid = 0m, RetailCashReturn? exchange = null, bool unifiedRefundAvailable = false)
    {
        var lines = sale.Lines.OrderBy(x => x.Id).ToArray();
        // Older single-item checkout clients read these four fields from the receipt header.
        var first = lines.First();
        var settlement = RetailInvoiceSettlement.FromPostedAmounts(sale.Total, sale.CreditDueDate.HasValue,
            sale.InitialCashAmount, sale.InitialUpiAmount, creditPaid, returns?.Sum(x => x.Amount) ?? 0m);
        return new { sale.Id, sale.BusinessId, sale.LocationId, sale.CashierId, sale.RequestKey,
            sale.Tendered, sale.Total, sale.DiscountAmount, sale.PricingRevision,
            sale.InitialCashAmount, sale.InitialUpiAmount,
            Subtotal = sale.Total + sale.DiscountAmount, sale.CurrencyCode, sale.CustomerId, sale.CustomerName,
            sale.BusinessName, sale.LocationName, sale.TimeZoneId, sale.CreditDueDate,
            paymentMethod = PaymentMethod(sale.CreditDueDate.HasValue, sale.InitialCashAmount, sale.InitialUpiAmount),
            settlement.Outstanding, settlement.NetInvoiceAmount, settlement.NetSettledAmount,
            settlement.PaymentStatus, unifiedRefundAvailable,
            printAvailable = OperatingSystem.IsWindows(),
            Exchange = exchange is null ? null : new { OriginalSaleId = exchange.SaleId, ReturnId = exchange.Id,
                ReturnTotal = exchange.Total, Difference = exchange.NetCashSettlement + (exchange.NetUpiSettlement ?? 0m),
                exchange.NetCashSettlement, exchange.NetUpiSettlement, exchange.ExchangeAppliedAmount, exchange.CreditAdjustmentAmount },
            PostedAtUtc = DateTime.SpecifyKind(sale.PostedAtUtc, DateTimeKind.Utc),
            first.ProductId, first.ProductName, first.UnitPrice, first.Quantity,
            Lines = lines.Select(line => new { line.Id, line.SaleId, line.ProductId,
                line.ProductName, line.ProductSku, line.UnitCode, line.Quantity, line.UnitPrice,
                line.InventoryMode, line.OriginalUnitPrice, line.AllocatedDiscount,
                line.SelectedUnitId, line.ConversionFactor, line.BaseUnitCode,
                BaseQuantity = line.Quantity * (line.ConversionFactor ?? 1m),
                LineTotal = OriginalAmount(line),
                ReturnedQuantity = returns?.Where(x => x.SaleLineId == line.Id).Sum(x => x.Quantity),
                RemainingQuantity = line.Quantity - returns?.Where(x => x.SaleLineId == line.Id).Sum(x => x.Quantity),
                ReturnedAmount = returns?.Where(x => x.SaleLineId == line.Id).Sum(x => x.Amount),
                RemainingAmount = OriginalAmount(line) - returns?.Where(x => x.SaleLineId == line.Id).Sum(x => x.Amount) }) };
    }

    private static Task<IResult> ReceiptPdf(long businessId, long locationId, long receiptId,
        ClaimsPrincipal user, AppDbContext db, HttpContext context, ILoggerFactory loggerFactory) =>
        PrintPdf(businessId, locationId, receiptId, user, db, context, loggerFactory, ownerOnly: false);

    private static Task<IResult> BusinessReceiptPdf(long businessId, long locationId, long receiptId,
        ClaimsPrincipal user, AppDbContext db, HttpContext context, ILoggerFactory loggerFactory) =>
        PrintPdf(businessId, locationId, receiptId, user, db, context, loggerFactory, ownerOnly: true);

    private static Task<IResult> CreditInvoicePdf(long businessId, long locationId, long receiptId,
        ClaimsPrincipal user, AppDbContext db, HttpContext context, ILoggerFactory loggerFactory) =>
        PrintPdf(businessId, locationId, receiptId, user, db, context, loggerFactory, ownerOnly: true, credit: true);

    private static async Task<IResult> PrintPdf(long businessId, long locationId, long receiptId,
        ClaimsPrincipal user, AppDbContext db, HttpContext context, ILoggerFactory loggerFactory, bool ownerOnly, bool credit = false)
    {
        var started = Stopwatch.GetTimestamp();
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId, ownerOnly, context.RequestAborted) is not { } business)
            return Results.NotFound();

        // Posted receipts are immutable. Split the collection load so the receipt's
        // historical logo and header are not transferred again for every line.
        var sale = await db.RetailCashSales.AsNoTracking().Where(x => (x.CreditDueDate != null) == credit)
            .AsSplitQuery().Include(x => x.Lines)
            .SingleOrDefaultAsync(x => x.Id == receiptId && x.BusinessId == businessId &&
                x.LocationId == locationId && (ownerOnly || x.CashierId == actor), context.RequestAborted);
        if (sale is null) return Results.NotFound();
        // Printing only reads immutable posted amounts. The renderer validates payment
        // allocations independently; no sales, collection or refund posting flag is changed.
        var exchange = credit ? null : await db.RetailCashReturns.AsNoTracking().SingleOrDefaultAsync(x =>
            x.BusinessId == businessId && x.ReplacementSaleId == sale.Id, context.RequestAborted);
        if (exchange is not null && !await db.RetailCashSales.AsNoTracking().AnyAsync(x => x.Id == exchange.SaleId &&
            (exchange.ExchangeAppliedAmount != null || x.CreditDueDate == null) &&
            x.BusinessId == businessId && x.LocationId == locationId && x.CurrencyCode == sale.CurrencyCode,
            context.RequestAborted))
            return Results.Conflict(new { message = "Exchange requires reconciliation." });
        var loaded = Stopwatch.GetTimestamp();
        if (!OperatingSystem.IsWindows())
            return Results.Problem("RDLC PDF printing requires a Windows report host.", statusCode: 503);
        try
        {
            var data = RetailReceiptReportData.FromCashSale(sale, business,
                TimeZoneInfo.FindSystemTimeZoneById(business.TimeZoneId), exchange);
            var mapped = Stopwatch.GetTimestamp();
            var pdf = RetailReceiptRenderer.Render(data, business.ReceiptPaperSize);
            var rendered = Stopwatch.GetTimestamp();
            // Durations only: no customer data, prices or report content in diagnostics.
            context.Response.Headers["Server-Timing"] = FormattableString.Invariant(
                $"receipt-db;dur={Stopwatch.GetElapsedTime(started, loaded).TotalMilliseconds:F1}, receipt-map;dur={Stopwatch.GetElapsedTime(loaded, mapped).TotalMilliseconds:F1}, receipt-render;dur={Stopwatch.GetElapsedTime(mapped, rendered).TotalMilliseconds:F1}");
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.ContentDisposition = $"inline; filename={(credit ? "credit-invoice" : exchange is not null ? "exchange-invoice" : "receipt")}-{sale.Id}.pdf";
            return Results.File(pdf, "application/pdf");
        }
        catch (Exception error)
        {
            loggerFactory.CreateLogger("RetailReceiptRenderer").LogError(error, "RDLC render failed for business {BusinessId}, receipt {ReceiptId}", businessId, receiptId);
            return Results.Problem("Unable to render this posted receipt. Retry printing; do not record another sale.", statusCode: 500);
        }
    }

    private static async Task<IResult> BusinessReceiptById(long businessId, long locationId, long receiptId,
        ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken, IConfiguration config, IWebHostEnvironment environment)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId, ownerOnly: true, cancellationToken: cancellationToken) is null) return Results.NotFound();
        var sale = await CashOnly(db).Include(x => x.Lines)
            .SingleOrDefaultAsync(x => x.Id == receiptId && x.BusinessId == businessId && x.LocationId == locationId, cancellationToken);
        if (sale is null) return Results.NotFound();
        var earlier = await ReturnedLines(db, businessId, receiptId, cancellationToken);
        if (!ReturnLinesMatchSale(sale, earlier))
            return Results.Conflict(new { message = "Return lines require reconciliation." });
        return await ReadCashReceipt(db, sale, earlier, cancellationToken, UnifiedRefundEnabled(config, environment));
    }

    private static Task<List<RetailCashReturnLine>> ReturnedLines(AppDbContext db, long businessId, long receiptId, CancellationToken cancellationToken = default) =>
        db.RetailCashReturns.AsNoTracking()
            .Where(x => x.BusinessId == businessId && x.SaleId == receiptId)
            .SelectMany(x => x.Lines).ToListAsync(cancellationToken);

    private static IQueryable<RetailCashReturn> ReturnsWithInvalidLines(AppDbContext db, long businessId) =>
        db.RetailCashReturns.AsNoTracking().Where(refund => refund.BusinessId == businessId &&
            refund.Lines.Any(line => !db.Set<RetailCashSaleLine>().Any(original =>
                original.Id == line.SaleLineId && original.SaleId == refund.SaleId)));

    private static bool ReturnLinesMatchSale(RetailCashSale sale, IEnumerable<RetailCashReturnLine> returns)
    {
        var lines = sale.Lines.ToDictionary(x => x.Id);
        return returns.All(x => lines.TryGetValue(x.SaleLineId, out var line) &&
            (!x.Restock || line.InventoryMode == "StockManaged"));
    }

    public sealed record ReturnEstimateLine(long LineId, decimal Quantity);
    private static bool UnifiedRefundEnabled(IConfiguration config, IWebHostEnvironment environment) =>
        environment.IsDevelopment() && config.GetValue<bool>("RetailPayments:DevelopmentPostingEnabled");

    private static async Task<RetailRefundAllocation?> RefundQuote(AppDbContext db, RetailCashSale sale,
        decimal earlierLineTotal, decimal amount, Business shop, bool forExchange = false)
    {
        var credit = sale.CreditDueDate.HasValue;
        var history = await db.RetailCashReturns.AsNoTracking().Where(x => x.BusinessId == sale.BusinessId &&
            x.SaleId == sale.Id).Select(x => new { x.Total, x.ReplacementSaleId, x.CashRefundAmount,
                x.UpiRefundAmount, x.CreditAdjustmentAmount }).ToListAsync();
        if (history.Any(x => x.ReplacementSaleId != null) || history.Sum(x => x.Total) != earlierLineTotal)
            return null;
        var collections = credit ? await CreditCollections.Payments(db, sale.BusinessId, sale.Id)
            .GroupBy(x => x.Method).Select(g => new { Method = g.Key, Amount = g.Sum(x => x.Amount) }).ToListAsync() : null;
        if (collections?.Any(x => x.Method != "Cash" && x.Method != "UPI" || x.Amount < 0m) == true)
            return null;
        var cash = (sale.InitialCashAmount ?? (credit ? 0m : sale.Total)) +
            (collections?.Where(x => x.Method == "Cash").Sum(x => x.Amount) ?? 0m);
        var upi = (sale.InitialUpiAmount ?? 0m) +
            (collections?.Where(x => x.Method == "UPI").Sum(x => x.Amount) ?? 0m);
        return RetailRefundAllocation.Quote(sale.Total - earlierLineTotal,
            cash - history.Sum(x => x.CashRefundAmount ?? (credit ? 0m : x.Total)),
            upi - history.Sum(x => x.UpiRefundAmount ?? 0m), amount,
            forExchange || shop.ReturnsEnabled && shop.CashRefundEnabled,
            forExchange || shop.ReturnsEnabled && shop.UpiRefundEnabled);
    }

    public sealed record ReturnEstimateRequest(long LocationId, List<ReturnEstimateLine>? Lines,
        bool PreviewPaymentAllocation = false);

    // Read-only estimate of the original sale; not a refund authorization or posting.
    private static Task<IResult> EstimateReturn(long businessId, long receiptId,
        ReturnEstimateRequest request, ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment) =>
        EstimateReturnCore(businessId, receiptId, request, user, db, config, environment, credit: false);

    private static bool ReturnEnabled(IConfiguration config, bool credit) =>
        config.GetValue<bool>("RetailReturns:PostingEnabled") &&
        (!credit || config.GetValue<bool>("RetailCredit:ReturnsEnabled"));

    private static async Task<IResult> EstimateReturnCore(long businessId, long receiptId,
        ReturnEstimateRequest request, ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment, bool credit)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return Results.NotFound();
        var shop = await Shop(db, businessId, actor, request.LocationId, ownerOnly: true);
        if (shop is null) return Results.NotFound();

        var sale = await db.RetailCashSales.AsNoTracking().Where(x => (x.CreditDueDate != null) == credit)
            .Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == receiptId && x.BusinessId == businessId &&
                x.LocationId == request.LocationId);
        if (sale is null) return Results.NotFound();
        if (!request.PreviewPaymentAllocation && (HasNewPaymentMethod(sale) ||
            await db.RetailCashReturns.AnyAsync(x => x.BusinessId == businessId && x.SaleId == receiptId &&
                x.CashRefundAmount != null))) return PaymentWorkflowPending();
        if (await db.RetailCashReturns.AnyAsync(x => x.BusinessId == businessId && x.ReplacementSaleId == receiptId))
            return Results.Conflict(new { message = "Replacement invoice returns require reconciliation." });
        if (InventoryPolicy.HasUntrackedLines(sale) && !InventoryPolicy.UntrackedEnabled(config))
            return InventoryPolicy.PendingWorkflow();
        var requested = request.Lines;
        if (requested is null || requested.Count is < 1 or > 100 ||
            requested.Any(x => x is null || x.LineId <= 0 || x.Quantity <= 0 ||
                decimal.Round(x.Quantity, 3) != x.Quantity) ||
            requested.Select(x => x.LineId).Distinct().Count() != requested.Count)
            return Results.BadRequest(new { message = "Choose each return line once and enter a positive quantity with up to three decimals." });

        var original = sale.Lines.ToDictionary(x => x.Id);
        var earlier = await ReturnedLines(db, businessId, receiptId);
        if (!ReturnLinesMatchSale(sale, earlier))
            return Results.Conflict(new { message = "Return lines require reconciliation." });
        if (sale.Lines.Count == 0 || sale.Lines.Any(x => x.Quantity <= 0 || OriginalAmount(x) < 0) ||
            sale.Lines.Sum(OriginalAmount) != sale.Total)
            return Results.Conflict(new { message = "Original receipt amounts require reconciliation." });

        var estimates = new List<object>();
        decimal total = 0;
        foreach (var item in requested)
        {
            if (!original.TryGetValue(item.LineId, out var line) || item.Quantity > line.Quantity)
                return Results.BadRequest(new { message = "Return quantity cannot exceed the original sold quantity." });
            if (AllocateReturn(line, earlier, item.Quantity) is not decimal amount)
                return Results.Conflict(new { message = "Return exceeds the remaining balance or requires reconciliation." });
            estimates.Add(new { item.LineId, item.Quantity, Amount = amount,
                CanRestock = line.InventoryMode == "StockManaged" });
            total += amount;
        }
        if (request.PreviewPaymentAllocation)
        {
            var quote = await RefundQuote(db, sale, earlier.Sum(x => x.Amount), total, shop);
            if (quote is null)
                return Results.Conflict(new { message = "Payment or return balance requires reconciliation." });
            var available = UnifiedRefundEnabled(config, environment) && ReturnEnabled(config, credit) &&
                shop.ReturnsEnabled && quote.CanAllocate;
            return Results.Ok(new { receiptId, sale.CurrencyCode, total, lines = estimates,
                paymentAllocation = quote, canPost = available, previewOnly = !available });
        }
        if (credit)
        {
            var paid = await CreditCollections.PaidAsync(db, businessId, sale.Id) ?? 0m;
            var settlement = RetailInvoiceSettlement.FromPostedAmounts(sale.Total, true,
                sale.InitialCashAmount, sale.InitialUpiAmount, paid, earlier.Sum(x => x.Amount));
            if (!settlement.CanAdjustUnpaid(total))
                return Results.Conflict(new { message = "Return exceeds unpaid credit. A separate refund settlement is required." });
        }
        return Results.Ok(new { receiptId, sale.CurrencyCode, total, lines = estimates, canPost = ReturnEnabled(config, credit) && shop.ReturnsEnabled && (credit || shop.CashRefundEnabled) });
    }

    public sealed record ExchangeEstimateRequest(long LocationId, List<ReturnItem>? Returns, List<Item>? Replacements,
        int? PricingRevision = null, decimal DiscountAmount = 0m, bool PreviewPaymentAllocation = false);

    public sealed record ExchangePostRequest(long LocationId, List<ReturnItem>? Returns, List<Item>? Replacements,
        string RequestKey, string Reason, decimal ExpectedSettlement, bool SettlementConfirmed,
        int? PricingRevision = null, decimal DiscountAmount = 0m,
        decimal? ExpectedCreditAdjustment = null, decimal? ExpectedAppliedToReplacement = null,
        decimal? CashSettlement = null, decimal? UpiSettlement = null);

    private static bool AllocatedExchangeEnabled(IConfiguration config, IWebHostEnvironment environment) =>
        UnifiedRefundEnabled(config, environment) && config.GetValue<bool>("RetailPayments:DevelopmentExchangePostingEnabled");

    private static Task<IResult> EstimateExchange(long businessId, long receiptId,
        ExchangeEstimateRequest request, ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment) =>
        request.PreviewPaymentAllocation && !UnifiedRefundEnabled(config, environment)
            ? Task.FromResult(PaymentWorkflowPending())
            : Exchange(businessId, receiptId, request, user, db, config, null);

    private static Task<IResult> PostExchange(long businessId, long receiptId,
        ExchangePostRequest request, ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment) =>
        Exchange(businessId, receiptId, new ExchangeEstimateRequest(request.LocationId, request.Returns,
            request.Replacements, request.PricingRevision, request.DiscountAmount), user, db, config, request,
            allocationPostingEnabled: AllocatedExchangeEnabled(config, environment));

    private static object ExchangeReceipt(RetailCashReturn record, RetailCashSale replacement) => new
    {
        ReturnId = record.Id, OriginalSaleId = record.SaleId, ReplacementSaleId = replacement.Id,
        record.RequestKey, record.Reason, replacement.CurrencyCode, ReturnTotal = record.Total,
        ReplacementTotal = replacement.Total,
        Difference = record.NetCashSettlement + (record.NetUpiSettlement ?? 0m),
        Settlement = record.NetCashSettlement + (record.NetUpiSettlement ?? 0m) > 0 ? "Collect" :
            record.NetCashSettlement + (record.NetUpiSettlement ?? 0m) < 0 ? "Refund" : "Even",
        record.NetCashSettlement, record.NetUpiSettlement, record.ExchangeAppliedAmount, record.CreditAdjustmentAmount
    };

    private static Task<IResult> FindExchange(long businessId, long receiptId, long locationId, string requestKey,
        ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken) =>
        FindExchangeCore(businessId, receiptId, locationId, requestKey, user, db, cancellationToken);

    private static async Task<IResult> FindExchangeCore(long businessId, long receiptId, long locationId, string requestKey,
        ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken, bool credit = false)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId, ownerOnly: true, cancellationToken: cancellationToken) is null)
            return Results.NotFound();
        if (string.IsNullOrWhiteSpace(requestKey) || requestKey.Length is < 12 or > 80)
            return Results.BadRequest();
        var record = await db.RetailCashReturns.AsNoTracking().SingleOrDefaultAsync(x =>
            x.BusinessId == businessId && x.SaleId == receiptId && x.RequestKey == requestKey &&
            x.ReplacementSaleId != null, cancellationToken);
        if (record is null) return Results.NotFound();
        var replacement = await CashOnly(db).SingleOrDefaultAsync(x => x.Id == record.ReplacementSaleId &&
            x.BusinessId == businessId && x.LocationId == locationId, cancellationToken);
        if (replacement is null || !await db.RetailCashSales.AsNoTracking().AnyAsync(x => x.Id == receiptId &&
            x.CreditDueDate.HasValue == credit && x.BusinessId == businessId && x.LocationId == locationId &&
            x.CurrencyCode == replacement.CurrencyCode, cancellationToken))
            return Results.NotFound();
        if (!RetailExchangePostingAllocation.MatchesPosted(record, replacement))
            return Results.Conflict(new { message = "Exchange requires reconciliation." });
        return Results.Ok(ExchangeReceipt(record, replacement));
    }

    // Estimate and posting share price, quantity and stock validation. Only the explicit
    // development posting request writes documents, within this one transaction.
    private static async Task<IResult> Exchange(long businessId, long receiptId,
        ExchangeEstimateRequest request, ClaimsPrincipal user, AppDbContext db, IConfiguration config,
        ExchangePostRequest? posting, bool credit = false, bool allocationPostingEnabled = false)
    {
        var previewAllocation = posting is null && request.PreviewPaymentAllocation;
        var allocated = posting is not null && (posting.ExpectedCreditAdjustment.HasValue ||
            posting.ExpectedAppliedToReplacement.HasValue || posting.CashSettlement.HasValue || posting.UpiSettlement.HasValue);
        if (allocated && (!posting!.ExpectedCreditAdjustment.HasValue || !posting.ExpectedAppliedToReplacement.HasValue ||
            !posting.CashSettlement.HasValue || !posting.UpiSettlement.HasValue))
            return Results.BadRequest(new { message = "Confirm all exchange payment allocations." });
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return Results.NotFound();
        var returns = request.Returns;
        var replacements = request.Replacements;
        if (returns is null || returns.Count is < 1 or > 100 ||
            returns.Any(x => x is null || x.LineId <= 0 || x.Quantity is < 0.001m or > 1000000m ||
                decimal.Round(x.Quantity, 3) != x.Quantity) ||
            returns.Select(x => x.LineId).Distinct().Count() != returns.Count ||
            replacements is null || !ValidSaleItems(replacements))
            return Results.BadRequest(new { message = "Select valid return lines and replacement products." });
        var reason = posting?.Reason?.Trim() ?? "";
        if (posting is not null && (string.IsNullOrWhiteSpace(posting.RequestKey) ||
            posting.RequestKey.Length is < 12 or > 80 || reason.Length is < 5 or > 200 ||
            !posting.SettlementConfirmed || decimal.Round(posting.ExpectedSettlement, 2) != posting.ExpectedSettlement ||
            Math.Abs(posting.ExpectedSettlement) > 9999999999999999.99m))
            return Results.BadRequest(new { message = "Confirm the net cash settlement, reason and request key." });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var shop = await Shop(db, businessId, actor, request.LocationId, ownerOnly: true);
            if (shop is null) return Results.NotFound();
            var original = await db.RetailCashSales.AsNoTracking().Where(x => x.CreditDueDate.HasValue == credit)
                .Include(x => x.Lines).SingleOrDefaultAsync(x =>
                x.BusinessId == businessId && x.Id == receiptId && x.LocationId == request.LocationId);
            if (original is null) return Results.NotFound();
            if (posting is not null)
            {
                var prior = await db.RetailCashReturns.AsNoTracking().Include(x => x.Lines)
                    .SingleOrDefaultAsync(x => x.BusinessId == businessId && x.RequestKey == posting.RequestKey);
                if (prior is not null)
                {
                    var saved = await CashOnly(db).Include(x => x.Lines).SingleOrDefaultAsync(x =>
                        x.BusinessId == businessId && x.LocationId == request.LocationId &&
                        x.Id == prior.ReplacementSaleId);
                    if (saved is null || prior.SaleId != receiptId || prior.ActorUserId != actor ||
                        saved.CashierId != actor || saved.RequestKey != posting.RequestKey ||
                        prior.Reason != reason ||
                        prior.NetCashSettlement + (prior.NetUpiSettlement ?? 0m) != posting.ExpectedSettlement ||
                        !RetailExchangePostingAllocation.MatchesPosted(prior, saved) ||
                        allocated != prior.ExchangeAppliedAmount.HasValue ||
                        (allocated && (prior.CreditAdjustmentAmount != posting.ExpectedCreditAdjustment ||
                            prior.ExchangeAppliedAmount != posting.ExpectedAppliedToReplacement ||
                            prior.NetCashSettlement != posting.CashSettlement || prior.NetUpiSettlement != posting.UpiSettlement)) ||
                        !ReturnLinesMatchSale(original, prior.Lines) ||
                        !prior.Lines.Select(x => new ReturnItem(x.SaleLineId, x.Quantity, x.Restock))
                            .OrderBy(x => x.LineId).SequenceEqual(returns.OrderBy(x => x.LineId)) ||
                        saved.DiscountAmount != request.DiscountAmount ||
                        (request.PricingRevision.HasValue && saved.PricingRevision != request.PricingRevision) ||
                        !RecordedItems(saved).SequenceEqual(RequestedItems(replacements)) ||
                        replacements.Any(item => item.ExpectedBaseUnitCode is not null &&
                            !saved.Lines.Any(line => line.ProductId == item.ProductId && line.SelectedUnitId == item.UnitId &&
                                (line.BaseUnitCode ?? line.UnitCode) == item.ExpectedBaseUnitCode)))
                        return Results.Conflict(new { message = "Exchange key belongs to a different transaction." });
                    return Results.Ok(ExchangeReceipt(prior, saved));
                }
                if (allocated && !allocationPostingEnabled || credit && !allocated)
                    return PaymentWorkflowPending();
                if (!config.GetValue<bool>("RetailExchanges:PostingEnabled") ||
                    !ReturnEnabled(config, credit) || (!allocated && !shop.CashSalesEnabled) || !shop.ReturnsEnabled)
                    return Results.Conflict(new { message = "Exchange posting is not enabled on this development host." });
                var subscription = await db.BusinessSubscriptions.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.BusinessId == businessId);
                if (subscription is null || !SubscriptionAccess.CanOperate(subscription, DateTime.UtcNow))
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                if (await db.RetailCashSales.AnyAsync(x => x.BusinessId == businessId &&
                    x.CashierId == actor && x.RequestKey == posting.RequestKey))
                    return Results.Conflict(new { message = "Exchange key belongs to an existing sale." });
            }
            if (!previewAllocation && !allocated && (credit || HasNewPaymentMethod(original) ||
                await db.RetailCashReturns.AnyAsync(x => x.BusinessId == businessId && x.SaleId == original.Id &&
                    x.CashRefundAmount != null))) return PaymentWorkflowPending();
            if (InventoryPolicy.HasUntrackedLines(original) && !InventoryPolicy.UntrackedEnabled(config))
                return InventoryPolicy.PendingWorkflow();
            // Returns of replacement invoices are a separate settlement policy.
            if (await db.RetailCashReturns.AnyAsync(x => x.BusinessId == businessId && x.ReplacementSaleId == receiptId))
                return Results.Conflict(new { message = "Replacement invoice returns require reconciliation." });
            if (shop.CurrencyCode != original.CurrencyCode)
                return Results.Conflict(new { message = "Exchange currency differs from the original invoice." });
            if (original.Lines.Count == 0 || original.Lines.Any(x => x.Quantity <= 0 || OriginalAmount(x) < 0) ||
                original.Lines.Sum(OriginalAmount) != original.Total)
                return Results.Conflict(new { message = "Original invoice requires reconciliation." });

            var earlier = await ReturnedLines(db, businessId, receiptId);
            if (!ReturnLinesMatchSale(original, earlier))
                return Results.Conflict(new { message = "Return lines require reconciliation." });
            var originals = original.Lines.ToDictionary(x => x.Id);
            var restocks = new Dictionary<long, decimal>();
            var returnLines = new List<object>();
            var record = new RetailCashReturn { BusinessId = businessId, SaleId = receiptId,
                ActorUserId = actor, Reason = reason, RequestKey = posting?.RequestKey ?? "", PostedAtUtc = DateTime.UtcNow };
            decimal returnTotal = 0;
            foreach (var item in returns)
            {
                if (!originals.TryGetValue(item.LineId, out var line))
                    return Results.BadRequest(new { message = "Return line is not on the original invoice." });
                if (item.Restock && line.InventoryMode != "StockManaged")
                    return Results.BadRequest(new { code = "UNTRACKED_RESTOCK_NOT_ALLOWED",
                        message = "Non-stock items can be refunded but cannot be returned to stock." });
                if (AllocateReturn(line, earlier, item.Quantity) is not decimal amount)
                    return Results.Conflict(new { message = "Return exceeds remaining eligible quantity or value." });
                var baseQuantity = item.Quantity * (line.ConversionFactor ?? 1m);
                if (item.Restock)
                    restocks[line.ProductId] = restocks.GetValueOrDefault(line.ProductId) + baseQuantity;
                returnTotal += amount;
                record.Lines.Add(new RetailCashReturnLine { SaleLineId = item.LineId, Quantity = item.Quantity,
                    Amount = amount, Restock = item.Restock });
                returnLines.Add(new { item.LineId, line.ProductName, item.Quantity, line.UnitCode,
                    item.Restock, BaseQuantity = baseQuantity, Amount = amount });
            }

            var replacement = new RetailCashSale();
            var invalid = await BuildSaleLines(db, businessId, replacements, replacement, config);
            if (invalid is not null) return invalid;
            var ids = replacement.Lines.Where(x => x.InventoryMode == "StockManaged")
                .Select(x => x.ProductId).Concat(restocks.Keys).Distinct().ToArray();
            var stock = await db.RetailStockBalances.AsNoTracking().Where(x =>
                x.BusinessId == businessId && x.LocationId == request.LocationId && ids.Contains(x.ProductId))
                .ToDictionaryAsync(x => x.ProductId, x => x.Quantity);
            // Return stock is restored first, but only for goods explicitly marked sellable.
            foreach (var (productId, quantity) in restocks)
                if (stock.GetValueOrDefault(productId) + quantity > 9999999999.999m)
                    return Results.Conflict(new { message = "Restoring stock would exceed the supported balance.", productId });
            foreach (var group in replacement.Lines.Where(x => x.InventoryMode == "StockManaged").GroupBy(x => x.ProductId))
                if (group.Sum(line => line.Quantity * (line.ConversionFactor ?? 1m)) >
                    stock.GetValueOrDefault(group.Key) + restocks.GetValueOrDefault(group.Key))
                    return Results.Conflict(new { message = "Insufficient replacement stock.", productId = group.Key });

            var returnCosts = await OriginalStockCosts(db, businessId, request.LocationId,
                credit ? "CreditSaleLine" : "CashSaleLine", record.Lines);
            var restockValues = new Dictionary<long, (decimal Quantity, decimal? Value)>();
            foreach (var line in record.Lines.Where(x => x.Restock))
            {
                var originalLine = originals[line.SaleLineId];
                var current = restockValues.GetValueOrDefault(originalLine.ProductId, (0m, 0m));
                restockValues[originalLine.ProductId] = (
                    current.Item1 + line.Quantity * (originalLine.ConversionFactor ?? 1m),
                    current.Item2 + AllocateRestockCost(originalLine, earlier, line.Quantity, returnCosts));
            }
            var (pricingError, maximumDiscount) = await ApplyPricing(db, shop, request.LocationId, replacement, replacements,
                posting is null ? request.PricingRevision ?? shop.BillingSettingsRevision : request.PricingRevision,
                request.DiscountAmount, restockValues);
            if (pricingError is not null) return pricingError;
            var difference = replacement.Total - returnTotal;
            if (previewAllocation)
            {
                // A return first reduces the original unpaid balance; only previously paid
                // value can fund the new invoice. No money, stock or invoice is posted here.
                var allocation = await RefundQuote(db, original, earlier.Sum(x => x.Amount), returnTotal, shop, forExchange: true);
                var settlement = allocation is null ? null : RetailExchangeSettlement.Quote(allocation, replacement.Total,
                    shop.CashSalesEnabled, shop.UpiPaymentsEnabled, shop.CashRefundEnabled, shop.UpiRefundEnabled);
                if (settlement is null)
                    return Results.Conflict(new { message = "Original payments or return history require reconciliation." });
                await tx.CommitAsync();
                return Results.Ok(new { receiptId, original.CurrencyCode, ReturnTotal = returnTotal,
                    ReplacementTotal = replacement.Total, GrossDifference = difference,
                    Difference = settlement.CollectionAmount - settlement.RefundAmount,
                    Settlement = settlement.CollectionAmount > 0m ? "Collect" : settlement.RefundAmount > 0m ? "Refund" : "Even",
                    PaymentAllocation = settlement, replacement.PricingRevision, replacement.DiscountAmount,
                    MaximumDiscount = maximumDiscount, ReturnLines = returnLines,
                    ReplacementLines = replacement.Lines.Select(x => new { x.ProductId, x.ProductName,
                        x.Quantity, x.UnitCode, x.UnitPrice, Amount = x.LineTotal,
                        BaseQuantity = x.Quantity * (x.ConversionFactor ?? 1m) }),
                    CanPost = false, PreviewOnly = true });
            }
            if (posting is not null)
            {
                RetailExchangePostingAllocation? confirmedAllocation = null;
                if (allocated)
                {
                    var originalAllocation = await RefundQuote(db, original, earlier.Sum(x => x.Amount), returnTotal, shop, forExchange: true);
                    var settlement = originalAllocation is null ? null : RetailExchangeSettlement.Quote(originalAllocation,
                        replacement.Total, shop.CashSalesEnabled, shop.UpiPaymentsEnabled, shop.CashRefundEnabled, shop.UpiRefundEnabled);
                    confirmedAllocation = settlement?.Allocate(posting.ExpectedCreditAdjustment!.Value,
                        posting.ExpectedAppliedToReplacement!.Value, posting.CashSettlement!.Value, posting.UpiSettlement!.Value);
                    if (confirmedAllocation is null || !confirmedAllocation.MatchesDocuments(returnTotal, replacement.Total) ||
                        confirmedAllocation.ExternalSettlement != posting.ExpectedSettlement)
                        return Results.Conflict(new { message = "Exchange payment allocation changed or exceeds the available balance. Recalculate before recording." });
                    record.CreditAdjustmentAmount = confirmedAllocation.CreditAdjustment;
                    record.ExchangeAppliedAmount = confirmedAllocation.AppliedToReplacement;
                    record.CashRefundAmount = confirmedAllocation.CashRefund;
                    record.UpiRefundAmount = confirmedAllocation.UpiRefund;
                    record.NetUpiSettlement = confirmedAllocation.UpiSettlement;
                }
                else
                {
                    if (difference < 0m && !shop.CashRefundEnabled)
                        return Results.Conflict(new { code = "REFUND_METHOD_DISABLED", message = "Cash refunds are disabled in business settings." });
                    if (difference != posting.ExpectedSettlement)
                        return Results.Conflict(new { message = "Exchange settlement changed. Recalculate before recording." });
                }
                replacement.BusinessId = businessId;
                replacement.LocationId = request.LocationId;
                replacement.CashierId = actor;
                replacement.RequestKey = posting.RequestKey;
                replacement.PostedAtUtc = record.PostedAtUtc;
                replacement.CurrencyCode = original.CurrencyCode;
                // Preserve original customer attribution; no anonymous/new credit is created.
                replacement.CustomerId = original.CustomerId;
                replacement.CustomerName = original.CustomerName;
                replacement.CustomerPhone = original.CustomerPhone;
                replacement.CustomerAddress = original.CustomerAddress;
                replacement.BusinessName = shop.Name;
                replacement.LocationName = await db.BusinessLocations.AsNoTracking()
                    .Where(x => x.BusinessId == businessId && x.Id == request.LocationId).Select(x => x.Name).SingleAsync();
                replacement.TimeZoneId = shop.TimeZoneId;
                replacement.MerchantLegalName = shop.ReceiptLegalName;
                replacement.MerchantAddress = shop.ReceiptAddress;
                replacement.MerchantPhone = shop.ReceiptPhone;
                replacement.MerchantEmail = shop.ReceiptEmail;
                replacement.MerchantLogo = shop.ReceiptLogo;
                // Tendered is actual cash received, never the gross replacement invoice value.
                var cashSettlement = confirmedAllocation?.CashSettlement ?? difference;
                replacement.Tendered = Math.Max(0m, cashSettlement);
                if (confirmedAllocation is null || cashSettlement != 0m)
                {
                    var (registerId, registerError) = await RetailCashRegister.PostingSession(db, config,
                        businessId, request.LocationId, actor, original.CurrencyCode);
                    if (registerError is not null) return registerError;
                    replacement.RegisterSessionId = registerId;
                    record.RegisterSessionId = registerId;
                }
                db.RetailCashSales.Add(replacement);
                await db.SaveChangesAsync();
                record.Total = returnTotal;
                record.ReplacementSaleId = replacement.Id;
                record.NetCashSettlement = cashSettlement;
                db.RetailCashReturns.Add(record);
                await db.SaveChangesAsync();
                foreach (var line in record.Lines.Where(x => x.Restock).OrderBy(x => originals[x.SaleLineId].ProductId))
                {
                    var originalLine = originals[line.SaleLineId];
                    if (await StockPosting.ApplyAsync(db, businessId, request.LocationId, originalLine.ProductId,
                        line.Quantity * (originalLine.ConversionFactor ?? 1m), credit ? "CreditReturnLine" : "CashReturnLine", line.Id, actor,
                        reason: reason, incomingValue: AllocateRestockCost(originalLine, earlier, line.Quantity, returnCosts)) is null)
                        return Results.Conflict(new { message = "Stock restoration failed; exchange was not posted." });
                }
                foreach (var line in replacement.Lines.Where(x => x.InventoryMode == "StockManaged").OrderBy(x => x.ProductId).ThenBy(x => x.SelectedUnitId))
                    if (await StockPosting.ApplyAsync(db, businessId, request.LocationId, line.ProductId,
                        -line.Quantity * (line.ConversionFactor ?? 1m), "CashSaleLine", line.Id, actor) is null)
                        return Results.Conflict(new { message = "Replacement stock changed; exchange was not posted." });
                await tx.CommitAsync();
                return Results.Ok(ExchangeReceipt(record, replacement));
            }
            var canPost = config.GetValue<bool>("RetailExchanges:PostingEnabled") &&
                config.GetValue<bool>("RetailReturns:PostingEnabled") && shop.CashSalesEnabled &&
                shop.ReturnsEnabled && (difference >= 0m || shop.CashRefundEnabled) &&
                await db.BusinessSubscriptions.AsNoTracking().AnyAsync(x => x.BusinessId == businessId &&
                    (x.Status == "Trial" && x.TrialEndsAtUtc > DateTime.UtcNow ||
                     x.Status == "Active" && x.PaidStartsAtUtc <= DateTime.UtcNow &&
                     x.PaidEndsAtUtc > DateTime.UtcNow && x.PaidPlanVersionId != null));
            await tx.CommitAsync();
            return Results.Ok(new { receiptId, original.CurrencyCode, ReturnTotal = returnTotal,
                ReplacementTotal = replacement.Total, Difference = difference,
                replacement.PricingRevision, replacement.DiscountAmount, MaximumDiscount = maximumDiscount,
                Settlement = difference > 0 ? "Collect" : difference < 0 ? "Refund" : "Even",
                ReturnLines = returnLines,
                ReplacementLines = replacement.Lines.Select(x => new { x.ProductId, x.ProductName,
                    x.Quantity, x.UnitCode, x.UnitPrice, Amount = x.LineTotal,
                    BaseQuantity = x.Quantity * (x.ConversionFactor ?? 1m) }),
                CanPost = canPost });
        }
        catch (Exception ex) when (StockPosting.IsSqlConflict(ex))
        {
            return Results.Conflict(new { message = posting is null ? "Stock or return quantities are changing. Recalculate the exchange." : "Concurrent exchange or stock update. Verify or retry the same request key." });
        }
    }

    // Read-only register of posted cash refunds. Stock quantities remain in their original sale units.
    private static async Task<IResult> BusinessReturnRegister(long businessId, ClaimsPrincipal user,
        AppDbContext db, CancellationToken cancellationToken, long locationId = 0, int page = 1, DateOnly? fromDate = null,
        DateOnly? toDate = null, string? search = null)
    {
        if (await RetailBillingSettingsEndpoints.OwnerId(db, businessId, user, cancellationToken) is null)
            return Results.NotFound();
        if (locationId < 0 || locationId > 0 && !await db.BusinessLocations.AnyAsync(x =>
            x.BusinessId == businessId && x.Id == locationId, cancellationToken)) return Results.NotFound();
        var term = search?.Trim() ?? "";
        if (page is < 1 or > 100000 || term.Length > 100 ||
            fromDate?.Year is < 1900 or > 9998 || toDate?.Year is < 1900 or > 9998 || fromDate > toDate)
            return Results.BadRequest(new { message = "Invalid return filters." });

        var zoneId = await db.Businesses.Where(x => x.Id == businessId).Select(x => x.TimeZoneId).SingleAsync(cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var query = from refund in db.RetailCashReturns.AsNoTracking()
                    join sale in CashOnly(db) on refund.SaleId equals sale.Id
                    where refund.BusinessId == businessId && sale.BusinessId == businessId
                    select new { refund.Id, refund.SaleId, refund.Total, refund.Reason, refund.PostedAtUtc,
                        refund.ReplacementSaleId, refund.NetCashSettlement,
                        sale.LocationId, sale.LocationName, sale.CustomerId, sale.CustomerName,
                        sale.CustomerPhone, sale.CurrencyCode };
        if (locationId > 0) query = query.Where(x => x.LocationId == locationId);
        if (fromDate.HasValue)
        {
            var start = LocalDateStart(fromDate.Value, zone);
            query = query.Where(x => x.PostedAtUtc >= start);
        }
        if (toDate.HasValue)
        {
            var end = LocalDateStart(toDate.Value.AddDays(1), zone);
            query = query.Where(x => x.PostedAtUtc < end);
        }
        if (term.Length > 0)
        {
            var name = term.ToUpperInvariant();
            if (long.TryParse(term.TrimStart('#'), out var number) && number > 0)
                query = query.Where(x => x.Id == number || x.SaleId == number ||
                    (x.CustomerPhone != null && x.CustomerPhone.Contains(term)));
            else query = query.Where(x => (x.CustomerName != null && x.CustomerName.ToUpper().Contains(name)) ||
                (x.CustomerPhone != null && x.CustomerPhone.Contains(term)));
        }

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            if (await ReturnsWithInvalidLines(db, businessId)
                .AnyAsync(refund => query.Any(item => item.Id == refund.Id), cancellationToken))
                return Results.Conflict(new { message = "Return lines require reconciliation." });
            const int pageSize = 10;
            var totals = await query.GroupBy(x => x.CurrencyCode).Select(g => new {
                CurrencyCode = g.Key, RefundTotal = g.Sum(x => x.Total), ReturnCount = g.Count()
            }).OrderBy(x => x.CurrencyCode).ToListAsync(cancellationToken);
            var total = totals.Sum(x => x.ReturnCount);
            var items = await query.OrderByDescending(x => x.Id).Skip((page - 1) * pageSize)
                .Take(pageSize).ToListAsync(cancellationToken);
            var ids = items.Select(x => x.Id).ToArray();
            var lines = await (from refund in db.RetailCashReturns.AsNoTracking()
                               where refund.BusinessId == businessId && ids.Contains(refund.Id)
                               from line in refund.Lines
                               join original in db.Set<RetailCashSaleLine>().AsNoTracking()
                                   on new { Id = line.SaleLineId, SaleId = refund.SaleId }
                                   equals new { original.Id, original.SaleId }
                               orderby line.Id
                               select new { ReturnId = refund.Id, line.Id, original.ProductName, original.ProductSku,
                                   original.UnitCode, original.BaseUnitCode, original.ConversionFactor,
                                   line.Quantity, line.Amount, line.Restock }).ToListAsync(cancellationToken);
            var byReturn = lines.ToLookup(x => x.ReturnId);
            await tx.CommitAsync(cancellationToken);
            return Results.Ok(new { total, page, pageSize, totals,
                items = items.Select(x => new { x.Id, x.SaleId, x.Total, x.Reason, x.ReplacementSaleId, x.NetCashSettlement,
                    PostedAtUtc = DateTime.SpecifyKind(x.PostedAtUtc, DateTimeKind.Utc),
                    x.LocationId, x.LocationName, x.CustomerId, x.CustomerName, x.CurrencyCode,
                    Lines = byReturn[x.Id] }),
                hasMore = (long)page * pageSize < total });
        }
        catch (Exception error) when (StockPosting.IsSqlConflict(error))
        {
            return Results.Conflict(new { message = "Returns are being updated. Refresh the register." });
        }
    }

    private static Task<IResult> ReturnHistory(long businessId, long locationId, long receiptId,
        ClaimsPrincipal user, AppDbContext db, int page = 1, string? requestKey = null) =>
        ReturnHistoryCore(businessId, locationId, receiptId, user, db, page, requestKey, credit: false);

    private static async Task<IResult> ReturnHistoryCore(long businessId, long locationId, long receiptId,
        ClaimsPrincipal user, AppDbContext db, int page, string? requestKey, bool credit)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId, ownerOnly: true) is null)
            return Results.NotFound();
        var sale = await db.RetailCashSales.AsNoTracking().Where(x => (x.CreditDueDate != null) == credit &&
                x.Id == receiptId && x.BusinessId == businessId && x.LocationId == locationId)
            .Select(x => new { LineIds = x.Lines.Select(line => line.Id).ToList() }).SingleOrDefaultAsync();
        if (sale is null) return Results.NotFound();
        if (page is < 1 or > 100000 || requestKey is { Length: > 80 })
            return Results.BadRequest(new { message = "Invalid return history filter." });
        const int pageSize = 10;
        var query = db.RetailCashReturns.AsNoTracking().Where(x => x.BusinessId == businessId && x.SaleId == receiptId);
        if (requestKey is not null) query = query.Where(x => x.RequestKey == requestKey);
        var records = await query.OrderByDescending(x => x.Id).Skip((page - 1) * pageSize)
            .Take(pageSize + 1).Include(x => x.Lines).ToListAsync();
        var lineIds = sale.LineIds.ToHashSet();
        if (records.Any(record => record.Lines.Any(line => !lineIds.Contains(line.SaleLineId))))
            return Results.Conflict(new { message = "Return lines require reconciliation." });
        return Results.Ok(new { items = records.Take(pageSize).Select(x => new {
            x.Id, x.SaleId, x.RequestKey, x.Total, x.Reason, x.ActorUserId, x.ReplacementSaleId, x.NetCashSettlement,
            x.CashRefundAmount, x.UpiRefundAmount, x.CreditAdjustmentAmount, x.ExchangeAppliedAmount, x.NetUpiSettlement,
            PostedAtUtc = DateTime.SpecifyKind(x.PostedAtUtc, DateTimeKind.Utc),
            Lines = x.Lines.OrderBy(line => line.Id).Select(line => new {
                line.SaleLineId, line.Quantity, line.Amount, line.Restock
            })
        }), hasMore = records.Count > pageSize });
    }

    public sealed record ReturnItem(long LineId, decimal Quantity, bool Restock);
    public sealed record ReturnRequest(long LocationId, string RequestKey, string Reason,
        decimal ExpectedRefund, bool CashRefundConfirmed, List<ReturnItem>? Lines, bool CreditAdjustmentConfirmed = false,
        decimal? CashRefundAmount = null, decimal? UpiRefundAmount = null, decimal? CreditAdjustmentAmount = null,
        bool UpiRefundConfirmed = false);

    private static decimal OriginalAmount(RetailCashSaleLine line) => line.LineTotal ??
        decimal.Round(line.Quantity * line.UnitPrice, 2, MidpointRounding.AwayFromZero);

    private static async Task<Dictionary<long, decimal>> OriginalStockCosts(AppDbContext db,
        long businessId, long locationId, string sourceType, IEnumerable<RetailCashReturnLine> lines)
    {
        var lineIds = lines.Where(x => x.Restock).Select(x => x.SaleLineId).ToArray();
        if (lineIds.Length == 0) return new();

        return await db.RetailStockMovements.AsNoTracking().Where(x =>
                x.BusinessId == businessId && x.LocationId == locationId && x.SourceType == sourceType &&
                x.SourceId.HasValue && lineIds.Contains(x.SourceId.Value) && x.MovementValue.HasValue)
            .ToDictionaryAsync(x => x.SourceId!.Value, x => -x.MovementValue!.Value);
    }

    private static decimal? AllocateRestockCost(RetailCashSaleLine line,
        IReadOnlyList<RetailCashReturnLine> earlier, decimal quantity, IReadOnlyDictionary<long, decimal> costs)
    {
        if (!costs.TryGetValue(line.Id, out var originalCost)) return null;

        var restocked = earlier.Where(x => x.SaleLineId == line.Id && x.Restock).Sum(x => x.Quantity);
        return StockPosting.Allocate(originalCost, line.Quantity, restocked + quantity) -
            StockPosting.Allocate(originalCost, line.Quantity, restocked);
    }

    // Shared cumulative allocation keeps estimate and posting consistent.
    private static decimal? AllocateReturn(RetailCashSaleLine line,
        IReadOnlyList<RetailCashReturnLine> earlier, decimal quantity)
    {
        var returned = earlier.Where(x => x.SaleLineId == line.Id).ToArray();
        var cumulativeQty = returned.Sum(x => x.Quantity) + quantity;
        var originalAmount = OriginalAmount(line);
        if (cumulativeQty > line.Quantity ||
            !StockPosting.ValidBaseQuantity(quantity, line.ConversionFactor ?? 1m)) return null;
        var cumulativeAmount = cumulativeQty == line.Quantity ? originalAmount :
            decimal.Round(originalAmount * (cumulativeQty / line.Quantity), 2, MidpointRounding.AwayFromZero);
        var amount = cumulativeAmount - returned.Sum(x => x.Amount);
        return amount < 0 || cumulativeAmount > originalAmount ? null : amount;
    }

    // Owner-only development pilot. Confirmation records an actual cash refund,
    // not a provider payout or authorization to dispense cash.
    private static Task<IResult> PostReturn(long businessId, long receiptId, ReturnRequest request,
        ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment) =>
        PostReturnCore(businessId, receiptId, request, user, db, config, environment, credit: false);

    private static async Task<IResult> PostReturnCore(long businessId, long receiptId, ReturnRequest request,
        ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment, bool credit)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return Results.NotFound();
        var explicitAllocation = request.CashRefundAmount.HasValue || request.UpiRefundAmount.HasValue ||
            request.CreditAdjustmentAmount.HasValue || request.UpiRefundConfirmed;
        var items = request.Lines;
        var reason = request.Reason?.Trim() ?? "";
        if (items is null || items.Count is < 1 or > 100 ||
            items.Any(x => x is null || x.LineId <= 0 || x.Quantity is < 0.001m or > 1000000m ||
                decimal.Round(x.Quantity, 3) != x.Quantity) ||
            items.Select(x => x.LineId).Distinct().Count() != items.Count ||
            string.IsNullOrWhiteSpace(request.RequestKey) || request.RequestKey.Length is < 12 or > 80 ||
            reason.Length is < 5 or > 200 ||
            (!explicitAllocation && (request.CashRefundConfirmed == credit || request.CreditAdjustmentConfirmed != credit)) ||
            (explicitAllocation && (!request.CashRefundAmount.HasValue || !request.UpiRefundAmount.HasValue ||
                !request.CreditAdjustmentAmount.HasValue ||
                request.CashRefundConfirmed != (request.CashRefundAmount > 0m) ||
                request.UpiRefundConfirmed != (request.UpiRefundAmount > 0m) ||
                request.CreditAdjustmentConfirmed != (request.CreditAdjustmentAmount > 0m))) ||
            request.ExpectedRefund < 0 || decimal.Round(request.ExpectedRefund, 2) != request.ExpectedRefund)
            return Results.BadRequest(new { message = "Provide unique lines, valid quantities, reason and confirmation of the correct settlement type." });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var shop = await Shop(db, businessId, actor, request.LocationId, ownerOnly: true);
            if (shop is null) return Results.NotFound();
            var sale = await db.RetailCashSales.AsNoTracking().Where(x => (x.CreditDueDate != null) == credit)
                .Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == receiptId && x.BusinessId == businessId && x.LocationId == request.LocationId);
            if (sale is null) return Results.NotFound();
            var prior = await db.RetailCashReturns.AsNoTracking().Include(x => x.Lines)
                .Where(x => x.BusinessId == businessId && x.RequestKey == request.RequestKey).SingleOrDefaultAsync();
            if (prior is not null)
            {
                if (prior.ReplacementSaleId != null || prior.SaleId != receiptId || !ReturnLinesMatchSale(sale, prior.Lines) ||
                    prior.Total != request.ExpectedRefund || prior.Reason != reason ||
                    prior.CashRefundAmount != request.CashRefundAmount ||
                    prior.UpiRefundAmount != request.UpiRefundAmount ||
                    prior.CreditAdjustmentAmount != request.CreditAdjustmentAmount ||
                    !prior.Lines.Select(x => new ReturnItem(x.SaleLineId, x.Quantity, x.Restock)).OrderBy(x => x.LineId)
                        .SequenceEqual(items.OrderBy(x => x.LineId)))
                    return Results.Conflict(new { message = "Return key belongs to a different transaction." });
                return Results.Ok(prior);
            }
            if (InventoryPolicy.HasUntrackedLines(sale) && !InventoryPolicy.UntrackedEnabled(config))
                return InventoryPolicy.PendingWorkflow();
            if (explicitAllocation && !UnifiedRefundEnabled(config, environment)) return PaymentWorkflowPending();
            if (!explicitAllocation && (HasNewPaymentMethod(sale) ||
                await db.RetailCashReturns.AnyAsync(x => x.BusinessId == businessId && x.SaleId == receiptId &&
                    x.CashRefundAmount != null))) return PaymentWorkflowPending();
            if (!shop.ReturnsEnabled || (!explicitAllocation && !credit && !shop.CashRefundEnabled))
                return Results.Conflict(new { code = "REFUND_METHOD_DISABLED",
                    message = "Returns or this refund method are disabled in business settings." });
            if (!ReturnEnabled(config, credit))
                return Results.Conflict(new { message = "Return posting is not enabled on this development host." });
            // Recheck mutable write access inside the posting transaction for both
            // cash refunds and credit adjustments, after original-request recovery.
            var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, true,
                locationId: sale.LocationId, ownerOnly: true);
            if (denied is not null) return denied;
            if (await db.RetailCashReturns.AnyAsync(x => x.BusinessId == businessId && x.ReplacementSaleId == receiptId))
                return Results.Conflict(new { message = "Replacement invoice returns require reconciliation." });
            if (sale.Lines.Count == 0 || sale.Lines.Any(x => x.Quantity <= 0 || OriginalAmount(x) < 0) ||
                sale.Lines.Sum(OriginalAmount) != sale.Total)
                return Results.Conflict(new { message = "Original receipt requires reconciliation." });

            var earlier = await ReturnedLines(db, businessId, receiptId);
            if (!ReturnLinesMatchSale(sale, earlier))
                return Results.Conflict(new { message = "Return lines require reconciliation." });
            var original = sale.Lines.ToDictionary(x => x.Id);
            var record = new RetailCashReturn { BusinessId = businessId, SaleId = receiptId, ActorUserId = actor,
                Reason = reason, RequestKey = request.RequestKey, PostedAtUtc = DateTime.UtcNow };
            foreach (var item in items)
            {
                if (!original.TryGetValue(item.LineId, out var line))
                    return Results.BadRequest(new { message = "Return line is not on the original receipt." });
                if (item.Restock && line.InventoryMode != "StockManaged")
                    return Results.BadRequest(new { code = "UNTRACKED_RESTOCK_NOT_ALLOWED",
                        message = "Non-stock items can be refunded but cannot be returned to stock." });
                if (AllocateReturn(line, earlier, item.Quantity) is not decimal amount)
                    return Results.Conflict(new { code = "RETURN_REJECTED", message = "Return exceeds the remaining balance or requires reconciliation." });
                record.Lines.Add(new RetailCashReturnLine { SaleLineId = line.Id, Quantity = item.Quantity,
                    Amount = amount, Restock = item.Restock });
                record.Total += amount;
            }
            if (record.Total != request.ExpectedRefund)
                return Results.Conflict(new { code = "RETURN_REJECTED", message = "Refund amount changed. Verify remaining return balance." });

            if (explicitAllocation)
            {
                var quote = await RefundQuote(db, sale, earlier.Sum(x => x.Amount), record.Total, shop);
                if (quote is null || quote.CreditAdjustment != request.CreditAdjustmentAmount ||
                    !quote.Allows(request.CashRefundAmount!.Value, request.UpiRefundAmount!.Value))
                    return Results.Conflict(new { code = "RETURN_REJECTED", message = "Refund allocation changed or exceeds the received payment. Reconcile before retrying." });
                record.CashRefundAmount = request.CashRefundAmount;
                record.UpiRefundAmount = request.UpiRefundAmount;
                record.CreditAdjustmentAmount = request.CreditAdjustmentAmount;
                if (record.CashRefundAmount > 0m)
                {
                    var (registerId, registerError) = await RetailCashRegister.PostingSession(db, config,
                        businessId, sale.LocationId, actor, sale.CurrencyCode);
                    if (registerError is not null) return registerError;
                    record.RegisterSessionId = registerId;
                }
            }
            else if (credit)
            {
                var paid = await CreditCollections.PaidAsync(db, businessId, sale.Id) ?? 0m;
                var credited = await CreditCollections.ReturnedAsync(db, businessId, sale.Id) ?? 0m;
                var settlement = RetailInvoiceSettlement.FromPostedAmounts(sale.Total, true,
                    sale.InitialCashAmount, sale.InitialUpiAmount, paid, credited);
                if (credited != earlier.Sum(x => x.Amount) || !settlement.CanAdjustUnpaid(record.Total))
                    return Results.Conflict(new { code = "RETURN_REJECTED", message = "Return exceeds unpaid credit or requires reconciliation. Separate refund settlement is required." });
            }
            else
            {
                var (registerId, registerError) = await RetailCashRegister.PostingSession(db, config,
                    businessId, sale.LocationId, actor, sale.CurrencyCode);
                if (registerError is not null) return registerError;
                record.RegisterSessionId = registerId;
            }
            db.RetailCashReturns.Add(record);
            await db.SaveChangesAsync();
            var returnCosts = await OriginalStockCosts(db, businessId, sale.LocationId,
                credit ? "CreditSaleLine" : "CashSaleLine", record.Lines);
            foreach (var line in record.Lines.Where(x => x.Restock).OrderBy(x => original[x.SaleLineId].ProductId))
            {
                var originalLine = original[line.SaleLineId];
                if (await StockPosting.ApplyAsync(db, businessId, sale.LocationId, originalLine.ProductId,
                    line.Quantity * (originalLine.ConversionFactor ?? 1m),
                    credit ? "CreditReturnLine" : "CashReturnLine", line.Id, actor, reason: reason,
                    incomingValue: AllocateRestockCost(originalLine, earlier, line.Quantity, returnCosts)) is null)
                    return Results.Conflict(new { message = "Stock restoration failed; return was not posted." });
            }
            await tx.CommitAsync();
            return Results.Ok(record);
        }
        catch (Exception ex) when (StockPosting.IsSqlConflict(ex))
        {
            return Results.Conflict(new { message = "Concurrent return or stock update. Retry the same request key." });
        }
    }

    private static async Task<IResult> ReceiptHistory(long businessId, long locationId, ClaimsPrincipal user,
        AppDbContext db, CancellationToken cancellationToken, int page = 1)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId, cancellationToken: cancellationToken) is null)
            return Results.NotFound();
        if (page is < 1 or > 100000) return Results.BadRequest(new { message = "Choose a valid receipt page." });

        const int pageSize = 10;
        var items = await CashOnly(db)
            .Where(x => x.BusinessId == businessId && x.LocationId == locationId && x.CashierId == actor)
            .OrderByDescending(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize + 1)
            .Select(x => new { x.Id, x.Total, x.CurrencyCode,
                PostedAtUtc = DateTime.SpecifyKind(x.PostedAtUtc, DateTimeKind.Utc) }).ToListAsync(cancellationToken);
        return Results.Ok(new { items = items.Take(pageSize), hasMore = items.Count > pageSize });
    }

    private static async Task<IResult> BusinessReceiptHistory(long businessId, long locationId,
        ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken, int page = 1, long? receiptId = null, DateOnly? postedDate = null,
        DateOnly? fromDate = null, DateOnly? toDate = null, string? search = null,
        string payment = "Cash", string status = "All")
    {
        if (await RetailBillingSettingsEndpoints.OwnerId(db, businessId, user, cancellationToken) is null)
            return Results.NotFound();
        if (locationId < 0 || locationId > 0 && !await db.BusinessLocations.AnyAsync(x =>
            x.BusinessId == businessId && x.Id == locationId, cancellationToken)) return Results.NotFound();
        var term = search?.Trim() ?? "";
        fromDate ??= postedDate;
        toDate ??= postedDate;
        if (page is < 1 or > 100000 || receiptId is <= 0 || term.Length > 100 ||
            fromDate?.Year is < 1900 or > 9998 || toDate?.Year is < 1900 or > 9998 ||
            fromDate > toDate || payment is not ("All" or "Cash" or "Credit") ||
            status is not ("All" or "Posted" or "Partial return" or "Returned"))
            return Results.BadRequest(new { message = "Invalid invoice filters." });

        var zoneId = await db.Businesses.Where(x => x.Id == businessId).Select(x => x.TimeZoneId).SingleAsync(cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var sales = db.RetailCashSales.AsNoTracking().Where(x => x.BusinessId == businessId);
        if (locationId > 0) sales = sales.Where(x => x.LocationId == locationId);
        if (receiptId.HasValue) sales = sales.Where(x => x.Id == receiptId.Value);
        if (fromDate.HasValue)
        {
            var start = LocalDateStart(fromDate.Value, zone);
            sales = sales.Where(x => x.PostedAtUtc >= start);
        }
        if (toDate.HasValue)
        {
            var end = LocalDateStart(toDate.Value.AddDays(1), zone);
            sales = sales.Where(x => x.PostedAtUtc < end);
        }
        if (payment == "Cash") sales = sales.Where(x => x.CreditDueDate == null);
        if (payment == "Credit") sales = sales.Where(x => x.CreditDueDate != null);
        if (term.Length > 0)
        {
            var name = term.ToUpperInvariant();
            if (long.TryParse(term.TrimStart('#'), out var number) && number > 0)
                sales = sales.Where(x => x.Id == number || (x.CustomerPhone != null && x.CustomerPhone.Contains(term)));
            else sales = sales.Where(x => (x.CustomerName != null && x.CustomerName.ToUpper().Contains(name)) ||
                (x.CustomerPhone != null && x.CustomerPhone.Contains(term)));
        }

        // Quantity comparison is only a completeness test. Each posted return line is
        // already bounded by its original sale line; never use these sums as stock totals.
        var sold = sales.SelectMany(x => x.Lines).GroupBy(x => x.SaleId)
            .Select(g => new { SaleId = g.Key, Quantity = g.Sum(x => x.Quantity) });
        var returned = db.RetailCashReturns.AsNoTracking()
            .Where(x => x.BusinessId == businessId && sales.Any(sale => sale.Id == x.SaleId))
            .SelectMany(x => x.Lines, (header, line) => new { header.SaleId, line.Quantity })
            .GroupBy(x => x.SaleId).Select(g => new { SaleId = g.Key, Quantity = (decimal?)g.Sum(x => x.Quantity) });

        var query = from sale in sales
                    join original in sold on sale.Id equals original.SaleId
                    join refund in returned on sale.Id equals refund.SaleId into refunds
                    from refund in refunds.DefaultIfEmpty()
                    let returnedQuantity = refund.Quantity ?? 0m
                    let returnStatus = returnedQuantity == 0 ? "Posted" :
                        returnedQuantity >= original.Quantity ? "Returned" : "Partial return"
                    where status == "All" || returnStatus == status
                    select new { sale.Id, sale.LocationId, sale.LocationName, sale.CustomerId, sale.CustomerName, sale.CustomerPhone,
                        sale.CurrencyCode, sale.Total, sale.PostedAtUtc, sale.CreditDueDate,
                        sale.InitialCashAmount, sale.InitialUpiAmount, Status = returnStatus };

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            if (await ReturnsWithInvalidLines(db, businessId)
                .AnyAsync(refund => sales.Any(sale => sale.Id == refund.SaleId), cancellationToken))
                return Results.Conflict(new { message = "Return lines require reconciliation." });
            // Without a return-status filter, header totals do not need line quantity aggregates.
            // Keep the original requirement that a receipt has at least one sale line.
            var totalsSource = status == "All"
                ? sales.Where(x => x.Lines.Any()).Select(x => new { x.CurrencyCode, x.Total, x.CreditDueDate })
                : query.Select(x => new { x.CurrencyCode, x.Total, x.CreditDueDate });
            var totals = await totalsSource.GroupBy(x => x.CurrencyCode).Select(g => new {
                CurrencyCode = g.Key, Count = g.Count(), Total = g.Sum(x => x.Total),
                Cash = g.Sum(x => x.CreditDueDate == null ? x.Total : 0m),
                Credit = g.Sum(x => x.CreditDueDate != null ? x.Total : 0m)
            }).OrderBy(x => x.CurrencyCode).ToListAsync(cancellationToken);
            var total = totals.Sum(x => x.Count);
            const int pageSize = 10;
            var items = await query.OrderByDescending(x => x.Id).Skip((page - 1) * pageSize)
                .Take(pageSize).ToListAsync(cancellationToken);
            // Only the displayed page is needed for payment state. No per-invoice requests.
            var pageIds = items.Select(x => x.Id).ToArray();
            var creditIds = items.Where(x => x.CreditDueDate.HasValue).Select(x => x.Id).ToArray();
            var paid = creditIds.Length == 0 ? new Dictionary<long, decimal>() :
                await db.RetailCreditPayments.AsNoTracking().Where(x => x.BusinessId == businessId && creditIds.Contains(x.SaleId))
                    .GroupBy(x => x.SaleId).Select(g => new { Id = g.Key, Amount = g.Sum(x => x.Amount) })
                    .ToDictionaryAsync(x => x.Id, x => x.Amount, cancellationToken);
            var returnedAmounts = await db.RetailCashReturns.AsNoTracking().Where(x => x.BusinessId == businessId && pageIds.Contains(x.SaleId))
                    .GroupBy(x => x.SaleId).Select(g => new { Id = g.Key, Amount = g.Sum(x => x.Total),
                        Refunded = g.Sum(x => (x.CashRefundAmount ?? 0m) + (x.UpiRefundAmount ?? 0m) + (x.ExchangeAppliedAmount ?? 0m)) })
                    .ToDictionaryAsync(x => x.Id, cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return Results.Ok(new { total, page, pageSize,
                totals = totals.Select(x => new { x.CurrencyCode, x.Total, x.Cash, x.Credit }),
                items = items.Select(x => {
                    var settlement = RetailInvoiceSettlement.FromPostedAmounts(x.Total, x.CreditDueDate.HasValue,
                        x.InitialCashAmount, x.InitialUpiAmount,
                        paid.GetValueOrDefault(x.Id) - (returnedAmounts.GetValueOrDefault(x.Id)?.Refunded ?? 0m),
                        returnedAmounts.GetValueOrDefault(x.Id)?.Amount ?? 0m);
                    return new { x.Id, x.LocationId, x.LocationName, x.CustomerId, x.CustomerName, x.CustomerPhone,
                        x.CurrencyCode, x.Total, PostedAtUtc = DateTime.SpecifyKind(x.PostedAtUtc, DateTimeKind.Utc),
                        x.Status, x.CreditDueDate, PaymentMethod = PaymentMethod(x.CreditDueDate.HasValue, x.InitialCashAmount, x.InitialUpiAmount),
                        settlement.PaymentStatus, settlement.NetInvoiceAmount, settlement.NetSettledAmount,
                        settlement.Outstanding, PrintAvailable = OperatingSystem.IsWindows() };
                }),
                hasMore = (long)page * pageSize < total });
        }
        catch (Exception error) when (StockPosting.IsSqlConflict(error))
        {
            return Results.Conflict(new { message = "Invoices are being updated. Refresh the register." });
        }
    }

    private static DateTime LocalDateStart(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        return zone.IsAmbiguousTime(local)
            ? new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max()).UtcDateTime
            : TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    private static async Task<IResult> DailyReport(long businessId, long locationId, DateOnly date,
        ClaimsPrincipal user, AppDbContext db, bool includeCredit = false)
    {
        // Explicit zero is the owner-only consolidated view, never a location identity.
        if (await RetailBillingSettingsEndpoints.OwnerId(db, businessId, user) is null)
            return Results.NotFound();
        var authorizedLocations = db.BusinessLocations.AsNoTracking().Where(x => x.BusinessId == businessId);
        if (locationId < 0 || (locationId != 0 && !await authorizedLocations.AnyAsync(x => x.Id == locationId)))
            return Results.NotFound();
        var business = await db.Businesses.AsNoTracking().SingleAsync(x => x.Id == businessId);
        if (date.Year is < 1900 or > 9998)
            return Results.BadRequest(new { message = "Choose a valid report date." });

        var zone = TimeZoneInfo.FindSystemTimeZoneById(business.TimeZoneId);
        var start = LocalDateStart(date, zone);
        var end = LocalDateStart(date.AddDays(1), zone);
        var exchangeLinks = db.RetailCashReturns.AsNoTracking()
            .Where(x => x.BusinessId == businessId && x.ReplacementSaleId != null);
        var scopedSales = db.RetailCashSales.AsNoTracking().Where(sale => sale.BusinessId == businessId &&
            (locationId == 0 || sale.LocationId == locationId) && authorizedLocations.Any(x => x.Id == sale.LocationId));
        var sales = from sale in scopedSales.Where(x => x.CreditDueDate == null)
                    where sale.PostedAtUtc >= start && sale.PostedAtUtc < end
                    join link in exchangeLinks on (long?)sale.Id equals link.ReplacementSaleId into links
                    from link in links.DefaultIfEmpty()
                    select new { sale.CurrencyCode, Amount = sale.Total, Kind = 0,
                        CashIn = link == null ? (sale.InitialCashAmount ?? sale.Total) : link.NetCashSettlement > 0 ? link.NetCashSettlement.Value : 0m,
                        CashOut = 0m, UpiIn = link == null ? (sale.InitialUpiAmount ?? 0m) :
                            link.NetUpiSettlement > 0m ? link.NetUpiSettlement.Value : 0m,
                        UpiOut = 0m, CreditAdjustment = 0m };
        // Refunds belong to their own posting date, including returns of older sales.
        var refunds = from r in db.RetailCashReturns.AsNoTracking()
                      join sale in scopedSales.Where(x => x.CreditDueDate == null) on r.SaleId equals sale.Id
                      where r.BusinessId == businessId && r.PostedAtUtc >= start && r.PostedAtUtc < end
                      select new { sale.CurrencyCode, Amount = r.Total, Kind = 1,
                          CashIn = 0m, CashOut = r.ReplacementSaleId == null ? (r.CashRefundAmount ?? r.Total) :
                              r.NetCashSettlement < 0 ? -r.NetCashSettlement.Value : 0m,
                          UpiIn = 0m, UpiOut = r.UpiRefundAmount ?? 0m, CreditAdjustment = 0m };
        // Collection events have their own posting date and must never inflate sales.
        var events = sales.Concat(refunds);
        if (includeCredit)
        {
            var creditSales = scopedSales.Where(x => x.CreditDueDate != null &&
                x.PostedAtUtc >= start && x.PostedAtUtc < end)
                .Select(sale => new { sale.CurrencyCode, Amount = sale.Total, Kind = 2, CashIn = sale.InitialCashAmount ?? 0m, CashOut = 0m,
                    UpiIn = sale.InitialUpiAmount ?? 0m, UpiOut = 0m, CreditAdjustment = 0m });
            var creditReturns = from r in db.RetailCashReturns.AsNoTracking()
                                join sale in scopedSales.Where(x => x.CreditDueDate != null) on r.SaleId equals sale.Id
                                where r.BusinessId == businessId && r.PostedAtUtc >= start && r.PostedAtUtc < end
                                select new { sale.CurrencyCode, Amount = r.Total, Kind = 3, CashIn = 0m, CashOut = r.CashRefundAmount ?? 0m,
                                    UpiIn = 0m, UpiOut = r.UpiRefundAmount ?? 0m,
                                    CreditAdjustment = r.CreditAdjustmentAmount ?? r.Total };
            var collections = from p in db.RetailCreditPayments.AsNoTracking()
                              join sale in scopedSales.Where(x => x.CreditDueDate != null) on p.SaleId equals sale.Id
                              where p.BusinessId == businessId && p.PostedAtUtc >= start && p.PostedAtUtc < end
                              select new { sale.CurrencyCode, Amount = p.Amount, Kind = 4,
                                  CashIn = p.Method == "Cash" ? p.Amount : 0m, CashOut = 0m,
                                  UpiIn = p.Method == "UPI" ? p.Amount : 0m, UpiOut = 0m, CreditAdjustment = 0m };
            events = events.Concat(creditSales).Concat(creditReturns).Concat(collections);
        }
        var totals = await events
            .GroupBy(x => x.CurrencyCode).OrderBy(x => x.Key)
            .Select(x => new {
                CurrencyCode = x.Key,
                ReceiptCount = x.Sum(s => s.Kind == 0 || s.Kind == 2 ? 1 : 0),
                ReturnCount = x.Sum(s => s.Kind == 1 || s.Kind == 3 ? 1 : 0),
                SalesTotal = x.Sum(s => s.Kind == 0 || s.Kind == 2 ? s.Amount : 0m),
                RefundTotal = x.Sum(s => s.Kind == 1 || s.Kind == 3 ? s.Amount : 0m),
                NetSales = x.Sum(s => s.Kind == 0 || s.Kind == 2 ? s.Amount : s.Kind == 1 || s.Kind == 3 ? -s.Amount : 0m),
                CashCollected = x.Sum(s => s.CashIn),
                CashRefunded = x.Sum(s => s.CashOut),
                UpiCollected = x.Sum(s => s.UpiIn),
                UpiRefunded = x.Sum(s => s.UpiOut),
                CreditAdjusted = x.Sum(s => s.CreditAdjustment),
                CashSales = x.Sum(s => s.Kind == 0 ? s.Amount : 0m),
                CashReturns = x.Sum(s => s.Kind == 1 ? s.Amount : 0m),
                CreditSales = x.Sum(s => s.Kind == 2 ? s.Amount : 0m),
                CreditReturns = x.Sum(s => s.Kind == 3 ? s.Amount : 0m),
                CreditCollections = x.Sum(s => s.Kind == 4 ? s.Amount : 0m)
            }).ToListAsync();
        return Results.Ok(new { date, business.TimeZoneId, totals });
    }

    private static async Task<IResult> CatalogueCategories(long businessId, long locationId,
        ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId, cancellationToken: cancellationToken) is null) return Results.NotFound();
        // Only categories with eligible products in this business; no cost or other master details.
        return Results.Ok(await db.RetailCategories.AsNoTracking().Where(c => c.BusinessId == businessId && c.IsActive &&
            db.RetailProducts.Any(p => p.BusinessId == businessId && p.CategoryId == c.Id && p.IsActive &&
                p.SalePrice > 0 && p.TaxClassification == ""))
            .OrderBy(c => c.Name).ThenBy(c => c.Id).Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken));
    }

    private static async Task<IResult> Search(long businessId, long locationId, string? search,
        ClaimsPrincipal user, AppDbContext db, IConfiguration config, CancellationToken cancellationToken, bool exact = false,
        long? categoryId = null, int page = 1)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId, cancellationToken: cancellationToken) is null) return Results.NotFound();
        var term = search?.Trim().ToUpperInvariant() ?? "";
        if (term.Length > 150 || (exact && term.Length == 0) || page is < 1 or > 10000 || categoryId is <= 0 ||
            (exact && (categoryId.HasValue || page != 1))) return Results.BadRequest();
        var eligible = db.RetailProducts.AsNoTracking()
            .Where(x => x.BusinessId == businessId && x.IsActive && x.SalePrice > 0 &&
                x.TaxClassification == "");
        if (categoryId.HasValue)
            eligible = eligible.Where(p => p.CategoryId == categoryId && db.RetailCategories.Any(c =>
                c.Id == p.CategoryId && c.BusinessId == businessId && c.IsActive));
        // Exact scans use the existing business/SKU and business/barcode indexes.
        // Both matches must be returned if a SKU collides with another product's barcode.
        var forms = GlobalProductEndpoints.BarcodeForms(term);
        var matches = exact
            ? eligible.Where(x => x.Sku == term || x.Barcode == term ||
                x.Barcode != null && forms.Contains(x.Barcode))
                .OrderBy(x => x.Id).Take(2)
            : term.Length == 0
                ? eligible.OrderBy(x => x.Name).ThenBy(x => x.Id).Skip((page - 1) * 30).Take(30)
                : eligible.Where(x => x.Name.ToUpper().Contains(term) ||
                    x.Sku.Contains(term) || x.Barcode == term ||
                    x.Barcode != null && forms.Contains(x.Barcode))
                    .OrderByDescending(x => x.Barcode == term || x.Sku == term ||
                        x.Barcode != null && forms.Contains(x.Barcode))
                    .ThenBy(x => x.Name).ThenBy(x => x.Id).Skip((page - 1) * 30).Take(30);
        return Results.Ok(await ReadCheckoutProducts(db, matches, businessId, locationId, config, cancellationToken));
    }

    internal static async Task<object> ReadCheckoutProducts(AppDbContext db, IQueryable<RetailProduct> matches,
        long businessId, long locationId, IConfiguration config, CancellationToken cancellationToken)
    {
        var allowAlternates = config.GetValue<bool>("RetailSales:AlternateUnitsEnabled");
        if (!InventoryPolicy.UntrackedEnabled(config))
            matches = matches.Where(x => x.InventoryMode == "StockManaged");
        var products = await matches.Select(x => new { x.Id, x.Name, x.Sku, x.Barcode, x.ImageUrl, x.SalePrice, x.InventoryMode,
                UnitCode = db.RetailUnits.Where(unit =>
                    unit.Id == x.UnitId && unit.BusinessId == businessId)
                    .Select(unit => unit.Code).FirstOrDefault(),
                Available = db.RetailStockBalances
                .Where(b => b.BusinessId == businessId && b.LocationId == locationId && b.ProductId == x.Id)
                .Select(b => (decimal?)b.Quantity).FirstOrDefault() ?? 0,
                Conversions = x.Conversions.Where(conversion => allowAlternates && conversion.UnitId != x.UnitId &&
                    db.RetailUnits.Any(unit => unit.Id == conversion.UnitId && unit.BusinessId == businessId && unit.IsActive))
                    .OrderBy(conversion => conversion.UnitId)
                    .Select(conversion => new { conversion.UnitId, conversion.Factor, conversion.SalePrice,
                        UnitCode = db.RetailUnits.Where(unit => unit.Id == conversion.UnitId && unit.BusinessId == businessId)
                            .Select(unit => unit.Code).FirstOrDefault() }).ToList()
            }).ToListAsync(cancellationToken);
        return products.Select(x => new {
            x.Id, x.Name, x.Sku, x.Barcode, x.ImageUrl, x.SalePrice, x.UnitCode, x.Available, x.InventoryMode,
            Conversions = x.Conversions.Select(unit => new { unit.UnitId, unit.Factor, unit.UnitCode,
                SalePrice = SaleUnitPrice(x.SalePrice, unit.Factor, unit.SalePrice) })
                .Where(unit => unit.SalePrice > 0 && unit.SalePrice <= 9999999999999999.99m)
        }).ToArray();
    }

    private static async Task<IResult> SearchCustomers(long businessId, long locationId, string? search,
        ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId, cancellationToken: cancellationToken) is null) return Results.NotFound();
        var term = search?.Trim().ToUpperInvariant() ?? "";
        if (term.Length is < 2 or > 100) return Results.BadRequest();
        return Results.Ok(await db.RetailCustomers.AsNoTracking()
            .Where(x => x.BusinessId == businessId && x.IsActive &&
                (x.NameKey.Contains(term) || x.Phone.Contains(term)))
            .OrderBy(x => x.NameKey).ThenBy(x => x.Id).Take(20)
            .Select(x => new { x.Id, x.Name, x.Phone }).ToListAsync(cancellationToken));
    }

    public sealed record CashRequest(long LocationId, decimal Tendered, string RequestKey,
        List<Item>? Lines = null, long ProductId = 0, decimal Quantity = 0, decimal ExpectedUnitPrice = 0,
        long? CustomerId = null, int? PricingRevision = null, decimal DiscountAmount = 0m,
        decimal? CashAmount = null, decimal? UpiAmount = null, bool UpiReceivedConfirmed = false,
        decimal? ExpectedTotal = null);

    public sealed record Item(long ProductId, decimal Quantity, decimal ExpectedUnitPrice,
        long? UnitId = null, decimal? ExpectedFactor = null, string? ExpectedBaseUnitCode = null,
        decimal? EditedUnitPrice = null, string? ExpectedInventoryMode = null);

    private static decimal SaleUnitPrice(decimal basePrice, decimal factor, decimal? overridePrice = null) =>
        overridePrice ?? decimal.Round(basePrice * factor, 2, MidpointRounding.AwayFromZero);

    private static IEnumerable<Item> RequestedItems(IEnumerable<Item> items) => items.OrderBy(x => x.ProductId).ThenBy(x => x.UnitId)
        .Select(x => x with { ExpectedBaseUnitCode = null,
            ExpectedInventoryMode = x.ExpectedInventoryMode ?? "StockManaged",
            EditedUnitPrice = x.EditedUnitPrice == x.ExpectedUnitPrice ? null : x.EditedUnitPrice });

    private static IEnumerable<Item> RecordedItems(RetailCashSale sale) => sale.Lines.OrderBy(x => x.ProductId).ThenBy(x => x.SelectedUnitId)
        .Select(x => new Item(x.ProductId, x.Quantity, x.OriginalUnitPrice ?? x.UnitPrice,
            x.SelectedUnitId, x.ConversionFactor, EditedUnitPrice: x.OriginalUnitPrice == x.UnitPrice ||
                !x.OriginalUnitPrice.HasValue ? null : x.UnitPrice, ExpectedInventoryMode: x.InventoryMode));

    public sealed record PricingQuoteRequest(long LocationId, List<Item>? Lines, int? PricingRevision = null,
        decimal DiscountAmount = 0m);

    private static async Task<IResult> PricingOptions(long businessId, long locationId,
        ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, locationId) is not { } shop) return Results.NotFound();
        var paymentPilot = environment.IsDevelopment() &&
            config.GetValue<bool>("RetailPayments:DevelopmentPostingEnabled") &&
            await RetailBillingSettingsEndpoints.OwnerId(db, businessId, user) == actor;
        return Results.Ok(new { PricingRevision = shop.BillingSettingsRevision, shop.AllowProductPriceEditing,
            shop.EnableDiscount, RequiresQuote = shop.PreventSellingBelowCost || shop.EnableDiscount,
            UpiAvailable = paymentPilot && shop.UpiPaymentsEnabled,
            PartialPaymentsAvailable = paymentPilot && shop.PartialPaymentsEnabled && shop.CreditSalesEnabled &&
                config.GetValue<bool>("RetailCredit:PostingEnabled") && config.GetValue<bool>("RetailCredit:CollectionsEnabled") });
    }

    private static async Task<IResult> QuotePricing(long businessId, PricingQuoteRequest request,
        ClaimsPrincipal user, AppDbContext db, IConfiguration config)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            await Shop(db, businessId, actor, request.LocationId) is not { } shop) return Results.NotFound();
        if (request.Lines is null || !ValidSaleItems(request.Lines))
            return Results.BadRequest(new { message = "Enter a valid basket." });
        var sale = new RetailCashSale();
        var invalid = await BuildSaleLines(db, businessId, request.Lines, sale, config);
        if (invalid is not null) return invalid;
        var (error, maximum) = await ApplyPricing(db, shop, request.LocationId, sale, request.Lines,
            request.PricingRevision ?? shop.BillingSettingsRevision, request.DiscountAmount);
        return error ?? Results.Ok(new { sale.PricingRevision, shop.AllowProductPriceEditing, shop.EnableDiscount,
            MaximumDiscount = maximum, Subtotal = sale.Total + sale.DiscountAmount, sale.DiscountAmount, sale.Total,
            Lines = sale.Lines.Select(x => new { x.ProductId, x.UnitPrice, x.OriginalUnitPrice, x.AllocatedDiscount, x.LineTotal }) });
    }

    internal static async Task<(IResult? Error, decimal MaximumDiscount)> ApplyPricing(AppDbContext db,
        Business shop, long locationId, RetailCashSale sale, List<Item> items, int? revision, decimal discount,
        IReadOnlyDictionary<long, (decimal Quantity, decimal? Value)>? restocks = null)
    {
        const decimal maxAmount = 9999999999999999.99m;
        if ((revision.HasValue || shop.AllowProductPriceEditing || shop.EnableDiscount || shop.PreventSellingBelowCost) &&
            revision != shop.BillingSettingsRevision)
            return (Results.Conflict(new { code = "BILLING_SETTINGS_CHANGED",
                message = "Billing settings changed. Refresh pricing before posting." }), 0m);
        if (discount < 0 || discount > maxAmount || decimal.Round(discount, 2) != discount ||
            (!shop.EnableDiscount && discount != 0))
            return (Results.BadRequest(new { message = "Enter an allowed discount amount." }), 0m);

        var originalTotal = sale.Total;
        var needsCost = shop.PreventSellingBelowCost || (shop.EnableDiscount && shop.DiscountType == "GrossProfitPercentage");
        // Only stock-managed lines use branch inventory valuation.
        var ids = sale.Lines.Where(x => x.InventoryMode == "StockManaged").Select(x => x.ProductId).ToArray();
        var balances = needsCost && ids.Length > 0 ? await db.RetailStockBalances.AsNoTracking().Where(x =>
            x.BusinessId == shop.Id && x.LocationId == locationId && ids.Contains(x.ProductId))
            .ToDictionaryAsync(x => x.ProductId) : null;
        var lines = sale.Lines.OrderBy(x => x.ProductId).ThenBy(x => x.SelectedUnitId).ToArray();
        var requested = items.ToDictionary(x => (x.ProductId, x.UnitId));
        var remainingStock = new Dictionary<long, (decimal Quantity, decimal? Value)>();
        var capacities = new decimal[lines.Length];
        decimal costTotal = 0, markdown = 0, editedTotal = 0;
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var edited = requested[(line.ProductId, line.SelectedUnitId)].EditedUnitPrice ?? line.UnitPrice;
            if (edited < 0 || edited > maxAmount || decimal.Round(edited, 2) != edited ||
                (!shop.AllowProductPriceEditing && edited != line.UnitPrice))
                return (Results.BadRequest(new { code = "PRICE_EDIT_REJECTED", line.ProductId,
                    message = "The edited product price is invalid or price editing is disabled." }), 0m);
            var editedAmount = StockPosting.RoundValue(edited * line.Quantity);
            if (editedAmount > maxAmount - editedTotal)
                return (Results.BadRequest(new { message = "Invoice exceeds the supported amount." }), 0m);
            decimal cost = 0;
            if (needsCost && line.InventoryMode == "Untracked")
            {
                if (line.UntrackedUnitCost is not decimal unitCost || unitCost < 0m || unitCost > 9999999999.99m)
                    return (Results.Conflict(new { code = "INVENTORY_COST_UNKNOWN", line.ProductId,
                        message = "Ask the owner to configure the cost price for this product." }), 0m);
                cost = StockPosting.RoundValue(unitCost * line.Quantity * (line.ConversionFactor ?? 1m));
            }
            else if (balances is not null)
            {
                if (!remainingStock.TryGetValue(line.ProductId, out var remaining))
                {
                    var balance = balances.GetValueOrDefault(line.ProductId);
                    var initialQuantity = balance?.Quantity ?? 0m;
                    decimal? initialValue = initialQuantity == 0 ? 0m : balance?.InventoryValue;
                    if (restocks is not null && restocks.TryGetValue(line.ProductId, out var restock))
                    {
                        initialQuantity += restock.Quantity;
                        initialValue += restock.Value;
                    }
                    remaining = (initialQuantity, initialValue);
                }
                var (quantity, value) = remaining;
                var sold = line.Quantity * (line.ConversionFactor ?? 1m);
                if (sold > quantity)
                    return (Results.Conflict(new { code = "CASH_SALE_BASKET_CHANGED", line.ProductId,
                        message = "There is insufficient stock at this location." }), 0m);
                if (!value.HasValue)
                    return (Results.Conflict(new { code = "INVENTORY_COST_UNKNOWN", line.ProductId,
                        message = "Inventory cost is unknown at this location. Ask the owner to reconcile stock valuation before posting." }), 0m);
                cost = StockPosting.Allocate(value.Value, quantity, sold);
                remainingStock[line.ProductId] = (quantity - sold, value.Value - cost);
            }
            if (shop.PreventSellingBelowCost && editedAmount < cost)
                return (Results.Conflict(new { code = "BELOW_COST", line.ProductId,
                    message = "The price does not meet the store's pricing policy." }), 0m);
            costTotal += cost;
            markdown += Math.Max(0m, line.LineTotal!.Value - editedAmount);
            editedTotal += editedAmount;
            capacities[index] = shop.PreventSellingBelowCost ? editedAmount - cost : editedAmount;
            line.OriginalUnitPrice = line.UnitPrice;
            line.UnitPrice = edited;
            line.LineTotal = editedAmount;
        }

        var budget = !shop.EnableDiscount ? 0m : shop.DiscountType switch
        {
            "FixedAmount" => shop.MaximumDiscountLimit,
            "TotalBillPercentage" => decimal.Floor(originalTotal * shop.MaximumDiscountLimit) / 100m,
            "GrossProfitPercentage" => decimal.Floor(Math.Max(0m, originalTotal - costTotal) * shop.MaximumDiscountLimit) / 100m,
            _ => 0m
        };
        var capacity = capacities.Sum();
        var maximum = Math.Min(capacity, Math.Max(0m, budget - markdown));
        if ((shop.EnableDiscount && markdown > budget) || discount > maximum)
            return (Results.BadRequest(new { code = "DISCOUNT_LIMIT", maximumDiscount = maximum,
                message = "The price reductions and discount exceed the store's discount limit." }), maximum);

        decimal cumulativeCapacity = 0, allocated = 0;
        for (var index = 0; index < lines.Length; index++)
        {
            cumulativeCapacity += capacities[index];
            var cumulativeDiscount = discount == 0 ? 0 : StockPosting.Allocate(discount, capacity, cumulativeCapacity);
            lines[index].AllocatedDiscount = cumulativeDiscount - allocated;
            lines[index].LineTotal -= lines[index].AllocatedDiscount;
            allocated = cumulativeDiscount;
        }
        sale.DiscountAmount = discount;
        sale.Total = editedTotal - discount;
        sale.PricingRevision = shop.BillingSettingsRevision;
        sale.PricingPolicy = FormattableString.Invariant(
            $"edit={shop.AllowProductPriceEditing};protect={shop.PreventSellingBelowCost};discount={shop.EnableDiscount};{shop.DiscountType}={shop.MaximumDiscountLimit}");
        return (null, maximum);
    }

    public sealed record CreditRequest(long LocationId, long CustomerId, string RequestKey,
        DateOnly DueDate, List<Item>? Lines, int? PricingRevision = null, decimal DiscountAmount = 0m,
        decimal Tendered = 0m, decimal? CashAmount = null, decimal? UpiAmount = null,
        bool UpiReceivedConfirmed = false, decimal? ExpectedTotal = null);

    private static Task<IResult> Post(long businessId, CashRequest request,
        ClaimsPrincipal user, AppDbContext db, HttpContext context, IConfiguration config) =>
        PostSale(businessId, request, null, user, db, context, config);

    private static Task<IResult> PostCredit(long businessId, CreditRequest request,
        ClaimsPrincipal user, AppDbContext db, HttpContext context, IConfiguration config) =>
        PostSale(businessId, new CashRequest(request.LocationId, request.Tendered, request.RequestKey,
            request.Lines, CustomerId: request.CustomerId, PricingRevision: request.PricingRevision,
            DiscountAmount: request.DiscountAmount, CashAmount: request.CashAmount,
            UpiAmount: request.UpiAmount, UpiReceivedConfirmed: request.UpiReceivedConfirmed,
            ExpectedTotal: request.ExpectedTotal), request.DueDate, user, db, context, config);

    internal static bool ValidSaleItems(List<Item> items) =>
        !(items.Count is < 1 or > 100 || items.Any(x => x is null || x.ProductId <= 0 || x.Quantity is < 0.001m or > 1000000m ||
            decimal.Round(x.Quantity, 3) != x.Quantity || x.UnitId is <= 0 ||
            x.ExpectedBaseUnitCode is { Length: < 1 or > 12 } ||
            x.ExpectedInventoryMode is not (null or "StockManaged" or "Untracked") ||
            (x.UnitId is null) != (x.ExpectedFactor is null) ||
            x.ExpectedFactor is < 0.001m or > 9999999.999m ||
            x.ExpectedFactor.HasValue && decimal.Round(x.ExpectedFactor.Value, 3) != x.ExpectedFactor.Value) ||
            items.Select(x => (x.ProductId, x.UnitId)).Distinct().Count() != items.Count);

    // Shared by checkout and exchange estimates. No database mutation.
    internal static async Task<IResult?> BuildSaleLines(AppDbContext db, long businessId,
        List<Item> items, RetailCashSale sale, IConfiguration config)
    {
        if (items.Any(x => x.UnitId.HasValue) && !config.GetValue<bool>("RetailSales:AlternateUnitsEnabled"))
            return Results.BadRequest(new { code = "CASH_SALE_BASKET_CHANGED",
                productId = items.First(x => x.UnitId.HasValue).ProductId,
                message = "Alternate sale units are not enabled on this development host." });
        var ids = items.Select(x => x.ProductId).ToArray();
        var products = await db.RetailProducts.AsNoTracking()
            .Where(x => x.BusinessId == businessId && x.IsActive && ids.Contains(x.Id))
            .Include(x => x.Conversions).ToDictionaryAsync(x => x.Id);
        var unitIds = products.Values.Select(x => x.UnitId).Distinct().ToArray();
        var units = await db.RetailUnits.AsNoTracking()
            .Where(x => x.BusinessId == businessId && unitIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Code);
        var alternateIds = items.Where(x => x.UnitId.HasValue).Select(x => x.UnitId!.Value).Distinct().ToArray();
        var alternateUnits = await db.RetailUnits.AsNoTracking()
            .Where(x => x.BusinessId == businessId && x.IsActive && alternateIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Code);
        foreach (var item in items)
        {
            if (!products.TryGetValue(item.ProductId, out var product) || product.TaxClassification != "" ||
                product.SalePrice <= 0 ||
                !units.TryGetValue(product.UnitId, out var unitCode))
                return Results.BadRequest(new { code = "CASH_SALE_BASKET_CHANGED", item.ProductId,
                    message = "Product or price changed. Remove and select the affected item again." });
            if (product.InventoryMode != "StockManaged" &&
                (product.InventoryMode != "Untracked" || !InventoryPolicy.UntrackedEnabled(config)))
                return InventoryPolicy.PendingWorkflow();
            if ((item.ExpectedInventoryMode ?? "StockManaged") != product.InventoryMode)
                return Results.BadRequest(new { code = "CASH_SALE_BASKET_CHANGED", item.ProductId,
                    message = "Inventory mode changed. Remove and select the affected item again." });
            var baseCode = unitCode;
            if (item.ExpectedBaseUnitCode is not null && item.ExpectedBaseUnitCode != baseCode)
                return Results.BadRequest(new { code = "CASH_SALE_BASKET_CHANGED", item.ProductId,
                    message = "Base stock unit changed. Remove and select the affected item again." });
            decimal? factor = null;
            decimal? overridePrice = null;
            if (item.UnitId is long alternateId)
            {
                var conversion = product.Conversions.SingleOrDefault(x => x.UnitId == alternateId);
                if (alternateId == product.UnitId || conversion is null ||
                    conversion.Factor != item.ExpectedFactor ||
                    !alternateUnits.TryGetValue(alternateId, out unitCode))
                    return Results.BadRequest(new { code = "CASH_SALE_BASKET_CHANGED", item.ProductId,
                        message = "Sale unit or conversion changed. Select the affected item again." });
                factor = conversion.Factor;
                overridePrice = conversion.SalePrice;
            }
            var unitPrice = SaleUnitPrice(product.SalePrice, factor ?? 1m, overridePrice);
            if (unitPrice <= 0 || unitPrice > 9999999999999999.99m ||
                unitPrice != item.ExpectedUnitPrice || !StockPosting.ValidBaseQuantity(item.Quantity, factor ?? 1m))
                return Results.BadRequest(new { code = "CASH_SALE_BASKET_CHANGED", item.ProductId,
                    message = "Price or converted quantity is invalid. Select the affected item again." });
            var lineTotal = decimal.Round(unitPrice * item.Quantity, 2,
                MidpointRounding.AwayFromZero);
            // Never post stock for a line whose billable amount rounds to zero.
            if (lineTotal == 0m)
                return Results.BadRequest(new { code = "CASH_SALE_ZERO_VALUE_LINE", item.ProductId,
                    message = "This line rounds to zero. Increase quantity or remove the product." });
            if (lineTotal > 9999999999999999.99m - sale.Total)
                return Results.BadRequest(new { message = "Invoice exceeds the supported amount." });
            sale.Lines.Add(new RetailCashSaleLine { ProductId = product.Id, ProductName = product.Name,
                InventoryMode = product.InventoryMode,
                UntrackedUnitCost = product.InventoryMode == "Untracked" ? product.UntrackedUnitCost : null,
                Quantity = item.Quantity, UnitPrice = unitPrice,
                SelectedUnitId = item.UnitId, ConversionFactor = factor,
                BaseUnitCode = factor.HasValue ? baseCode : null,
                ProductSku = product.Sku, UnitCode = unitCode, LineTotal = lineTotal });
            sale.Total += lineTotal;
        }
        return null;
    }

    private static async Task<IResult> PostSale(long businessId, CashRequest request, DateOnly? dueDate,
        ClaimsPrincipal user, AppDbContext db, HttpContext context, IConfiguration config)
    {
        var isCredit = dueDate.HasValue;
        var explicitPayment = request.CashAmount.HasValue || request.UpiAmount.HasValue ||
            request.UpiReceivedConfirmed || request.ExpectedTotal.HasValue;
        var started = Stopwatch.GetTimestamp();
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return Results.NotFound();
        var items = request.Lines ?? [new Item(request.ProductId, request.Quantity, request.ExpectedUnitPrice)];
        if (request.CustomerId is <= 0 || (isCredit && request.CustomerId is null) || !ValidSaleItems(items) || string.IsNullOrWhiteSpace(request.RequestKey) || request.RequestKey.Length is < 12 or > 80 ||
            request.Tendered < 0 || request.Tendered > 9999999999999999.99m ||
            decimal.Round(request.Tendered, 2) != request.Tendered ||
            (!explicitPayment && isCredit && request.Tendered != 0m) ||
            (explicitPayment && !RetailInitialPayment.ValidRequest(request.CashAmount, request.UpiAmount,
                request.ExpectedTotal, request.UpiReceivedConfirmed)))
            return Results.BadRequest(new { message = "Check the quantity and confirmed payment amounts." });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var shop = await Shop(db, businessId, actor, request.LocationId, ownerOnly: isCredit || explicitPayment);
            if (shop is null) return Results.NotFound();
            var previous = await db.RetailCashSales.AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x =>
                x.BusinessId == businessId && x.CashierId == actor && x.RequestKey == request.RequestKey);
            if (previous is not null)
            {
                if (await db.RetailCashReturns.AnyAsync(x => x.BusinessId == businessId && x.ReplacementSaleId == previous.Id))
                    return Results.Conflict(new { message = "This receipt key belongs to an exchange." });
                if (previous.LocationId != request.LocationId || previous.Tendered != request.Tendered ||
                    previous.CreditDueDate != dueDate ||
                    (explicitPayment ? previous.Total != request.ExpectedTotal ||
                        previous.InitialCashAmount != request.CashAmount || previous.InitialUpiAmount != request.UpiAmount
                        : HasNewPaymentMethod(previous)) ||
                    previous.CustomerId != request.CustomerId ||
                    previous.DiscountAmount != request.DiscountAmount ||
                    (request.PricingRevision.HasValue && previous.PricingRevision != request.PricingRevision) ||
                    !RecordedItems(previous).SequenceEqual(RequestedItems(items)) ||
                    items.Any(item => item.ExpectedBaseUnitCode is not null &&
                        !previous.Lines.Any(line => line.ProductId == item.ProductId && line.SelectedUnitId == item.UnitId &&
                            (line.BaseUnitCode ?? line.UnitCode) == item.ExpectedBaseUnitCode)))
                    return Results.Conflict(new { message = "This receipt key belongs to a different sale." });
                // Never hide a committed receipt or double-post when settings changed mid-retry.
                context.Response.Headers["Server-Timing"] = FormattableString.Invariant(
                    $"sale-replay;dur={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1}");
                return isCredit ? await ReadCreditReceipt(db, previous) : await ReadCashReceipt(db, previous);
            }
            // Local development opt-in only. Do not expose payment methods in the production POS
            // until refund, reporting, RDLC and end-to-end acceptance are complete.
            if (explicitPayment && (!context.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment() ||
                !config.GetValue<bool>("RetailPayments:DevelopmentPostingEnabled")))
                return Results.Conflict(new { code = "PAYMENT_NOT_RELEASED", message = "Mixed payment posting is not released." });
            if (isCredit && (!config.GetValue<bool>("RetailCredit:PostingEnabled") ||
                !config.GetValue<bool>("RetailCredit:CollectionsEnabled") || !shop.CreditSalesEnabled))
                return Results.Conflict(new { code = "CREDIT_NOT_RELEASED", message = "Credit sales are not enabled." });
            if ((!explicitPayment && !isCredit || explicitPayment && request.CashAmount > 0m) && !shop.CashSalesEnabled)
                return Results.Conflict(new { code = "CASH_SALES_DISABLED",
                    message = "Cash sales are disabled by the business owner." });

            var sub = await db.BusinessSubscriptions.AsNoTracking().SingleOrDefaultAsync(x => x.BusinessId == businessId);
            if (sub is null || !SubscriptionAccess.CanOperate(sub, DateTime.UtcNow))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            RetailCustomer? customer = null;
            if (request.CustomerId is long customerId)
            {
                customer = await db.RetailCustomers.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.Id == customerId && x.BusinessId == businessId && x.IsActive);
                if (customer is null)
                    return Results.BadRequest(new { code = "CASH_SALE_CUSTOMER_CHANGED",
                        message = "Customer is unavailable. Select an active customer or continue as walk-in." });
            }
            var locationName = await db.BusinessLocations.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.Id == request.LocationId)
                .Select(x => x.Name).SingleAsync();
            var sale = new RetailCashSale {
                BusinessId = businessId, CashierId = actor, LocationId = request.LocationId,
                CustomerId = customer?.Id, CustomerName = customer?.Name,
                CustomerPhone = customer?.Phone, CustomerAddress = customer?.Address,
                Tendered = request.Tendered, CreditDueDate = dueDate, CurrencyCode = shop.CurrencyCode,
                MerchantLogo = shop.ReceiptLogo,
                MerchantLegalName = shop.ReceiptLegalName,
                MerchantAddress = shop.ReceiptAddress,
                MerchantPhone = shop.ReceiptPhone,
                MerchantEmail = shop.ReceiptEmail,
                BusinessName = shop.Name, LocationName = locationName, TimeZoneId = shop.TimeZoneId,
                PostedAtUtc = DateTime.UtcNow, RequestKey = request.RequestKey
            };
            var invalidBasket = await BuildSaleLines(db, businessId, items, sale, config);
            if (invalidBasket is not null) return invalidBasket;
            var (pricingError, _) = await ApplyPricing(db, shop, request.LocationId, sale, items,
                request.PricingRevision, request.DiscountAmount);
            if (pricingError is not null) return pricingError;
            if (explicitPayment && request.ExpectedTotal != sale.Total)
                return Results.Conflict(new { code = "PAYMENT_TOTAL_CHANGED", message = "Invoice total changed. Review the payment before posting." });
            var payment = RetailInitialPayment.TryCreate(sale.Total,
                explicitPayment ? request.CashAmount!.Value : isCredit ? 0m : sale.Total,
                explicitPayment ? request.UpiAmount!.Value : 0m, request.Tendered, isCredit);
            if (payment is null)
                return Results.BadRequest(new { message = explicitPayment ? "Payment allocations do not match the invoice total." : "Cash received is less than the basket total or the payment is invalid." });
            if (payment.Upi > 0m && !shop.UpiPaymentsEnabled ||
                isCredit && payment.Cash + payment.Upi > 0m && !shop.PartialPaymentsEnabled)
                return Results.Conflict(new { code = "PAYMENT_METHOD_DISABLED", message = "This payment method is disabled by the business owner." });
            if (isCredit)
            {
                // Positive explicit credit limit,
                // no overdue credit, and a due date within one year of the business day.
                var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,
                    TimeZoneInfo.FindSystemTimeZoneById(shop.TimeZoneId)));
                if (dueDate!.Value < today || dueDate.Value > today.AddDays(365))
                    return Results.BadRequest(new { message = "Choose a due date between today and one year from today." });
                var creditInvoices = CreditCollections.Invoices(db, businessId, customer!.Id);
                if (await creditInvoices.AnyAsync(x => (x.CurrencyCode != shop.CurrencyCode || x.CreditDueDate < today) &&
                    x.Total > (x.InitialCashAmount ?? 0m) + (x.InitialUpiAmount ?? 0m) +
                        (db.RetailCreditPayments.Where(p => p.BusinessId == businessId && p.SaleId == x.Id)
                        .Sum(p => (decimal?)p.Amount) ?? 0m) +
                        (db.RetailCashReturns.Where(r => r.BusinessId == businessId && r.SaleId == x.Id)
                        .Sum(r => (decimal?)(r.CreditAdjustmentAmount ?? r.Total)) ?? 0m)))
                    return Results.Conflict(new { code = "CREDIT_OVERDUE", message = "Outstanding overdue or different-currency credit must be resolved first." });
                var billed = await creditInvoices.SumAsync(x => (decimal?)(x.Total -
                    (x.InitialCashAmount ?? 0m) - (x.InitialUpiAmount ?? 0m))) ?? 0m;
                var paid = await CreditCollections.CustomerPayments(db, businessId, customer.Id).SumAsync(x => (decimal?)x.Amount) ?? 0m;
                var credited = await CreditCollections.CustomerReturns(db, businessId, customer.Id)
                    .SumAsync(x => (decimal?)(x.CreditAdjustmentAmount ?? x.Total)) ?? 0m;
                var outstanding = billed - paid - credited;
                if (customer!.CreditLimit <= 0 || payment.Outstanding > customer.CreditLimit - outstanding)
                    return Results.Conflict(new { code = "CREDIT_LIMIT_EXCEEDED", message = "Customer credit limit would be exceeded." });
            }
            sale.InitialCashAmount = payment.Cash;
            sale.InitialUpiAmount = payment.Upi;
            if (payment.Cash > 0m || (!isCredit && !explicitPayment))
            {
                var (registerId, registerError) = await RetailCashRegister.PostingSession(db, config,
                    businessId, sale.LocationId, actor, sale.CurrencyCode);
                if (registerError is not null) return registerError;
                sale.RegisterSessionId = registerId;
            }
            var validated = Stopwatch.GetTimestamp();
            db.RetailCashSales.Add(sale);
            await db.SaveChangesAsync();
            var saved = Stopwatch.GetTimestamp();
            foreach (var line in sale.Lines.Where(x => x.InventoryMode == "StockManaged").OrderBy(x => x.ProductId).ThenBy(x => x.SelectedUnitId))
            {
                if (await StockPosting.ApplyAsync(db, businessId, sale.LocationId, line.ProductId,
                        -line.Quantity * (line.ConversionFactor ?? 1m), isCredit ? "CreditSaleLine" : "CashSaleLine", line.Id, actor) is null)
                    return Results.BadRequest(new { code = "CASH_SALE_BASKET_CHANGED", line.ProductId,
                        message = $"Insufficient stock for {line.ProductName} at this location. Remove it and select it again if stock is available." });
            }
            var stockPosted = Stopwatch.GetTimestamp();
            await tx.CommitAsync();
            var committed = Stopwatch.GetTimestamp();
            context.Response.Headers["Server-Timing"] = FormattableString.Invariant(
                $"sale-validate;dur={Stopwatch.GetElapsedTime(started, validated).TotalMilliseconds:F1}, sale-save;dur={Stopwatch.GetElapsedTime(validated, saved).TotalMilliseconds:F1}, sale-stock;dur={Stopwatch.GetElapsedTime(saved, stockPosted).TotalMilliseconds:F1}, sale-commit;dur={Stopwatch.GetElapsedTime(stockPosted, committed).TotalMilliseconds:F1}");
            return Results.Ok(Receipt(sale));
        }
        catch (Exception ex) when (StockPosting.IsSqlConflict(ex))
        {
            return Results.Conflict(new { message = "Stock is being updated. Retry this same sale." });
        }
    }
}
