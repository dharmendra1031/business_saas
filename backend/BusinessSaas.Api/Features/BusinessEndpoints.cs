using System.Security.Claims;
using System.Text.Json;
using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

public sealed record BusinessMarket(string Code, string Name, string[] Currencies, string[] TimeZones);

// These numbers cover recorded cash receipts only, not all future payment methods.
public sealed record CashReceiptSummary(long Id, long LocationId, decimal Total, DateTime PostedAtUtc);
public sealed record OwnerCashSalesToday(decimal Total, int BillCount, DateOnly BusinessDate,
    IReadOnlyList<CashReceiptSummary> RecentReceipts);
public sealed record LowStockItem(long ProductId, string ProductName, string Sku,
    long LocationId, string LocationName, decimal Quantity, decimal ReorderLevel);
public sealed record OwnerStockAlerts(int Count, int OutOfStockCount, IReadOnlyList<LowStockItem> Items);

public static class BusinessEndpoints
{
    private static readonly BusinessMarket[] Markets = LoadMarkets();

    internal static bool ValidMarket(string country, string currency, string timeZone) =>
        Markets.Any(x => x.Code == country && x.Currencies.Contains(currency) && x.TimeZones.Contains(timeZone));

    internal static IQueryable<BusinessType> ProvisionableTypes(AppDbContext db, bool foodSnacksEnabled = false) =>
        db.BusinessTypes.AsNoTracking().Where(x => x.ReleaseState == "Available" &&
            ((x.IsSupported && x.Code == "RETAIL") ||
            (foodSnacksEnabled && x.Code == RetailModule.FoodTypeCode &&
                db.BusinessSubtypes.Any(s => s.Id == RetailModule.FoodSnacksSubtypeId &&
                    s.BusinessTypeId == x.Id && s.IsActive))));

    public static void MapBusinessEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api").RequireAuthorization();

        group.MapGet("/business-types", async (AppDbContext db, IWebHostEnvironment environment, IConfiguration config) =>
            await ProvisionableTypes(db, RetailModule.FoodSnacksProvisioningEnabled(environment, config))
                .OrderBy(x => x.Name)
                .Select(x => new { x.Id, x.Code, x.Name })
                .ToListAsync());

        group.MapGet("/business-markets", () => Results.Ok(Markets));

        group.MapGet("/businesses", async (ClaimsPrincipal principal, AppDbContext db) =>
        {
            var userId = CurrentUserId(principal);
            return await (from member in db.BusinessUsers.AsNoTracking()
                          join business in db.Businesses.AsNoTracking()
                            on member.BusinessId equals business.Id
                          join type in db.BusinessTypes.AsNoTracking()
                            on business.BusinessTypeId equals type.Id
                          where member.UserId == userId
                          orderby business.Name
                          select new
                          {
                              business.Id,
                              business.Name,
                              business.CountryCode,
                              business.CurrencyCode,
                              business.TimeZoneId,
                              business.BusinessTypeId,
                              business.BusinessSubtypeId,
                              TypeName = type.Name,
                              TypeCode = type.Code,
                              member.RoleCode
                          }).ToListAsync();
        });

        group.MapPost("/businesses", () => Results.Forbid());

        group.MapGet("/businesses/{businessId:long}/dashboard", async (
            long businessId, ClaimsPrincipal principal, AppDbContext db, IWebHostEnvironment environment, IConfiguration config) =>
        {
            var userId = CurrentUserId(principal);
            var roleCode = await db.BusinessUsers.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.UserId == userId)
                .Select(x => x.RoleCode)
                .SingleOrDefaultAsync();
            if (roleCode is not ("Owner" or "Manager" or "Cashier"))
                return Results.NotFound();

            var retailWorkspaces = RetailModule.Workspaces(db);
            var details = await (from business in db.Businesses.AsNoTracking()
                                 join type in db.BusinessTypes.AsNoTracking()
                                     on business.BusinessTypeId equals type.Id
                                 where business.Id == businessId
                                 select new
                                 {
                                     business.Id,
                                     business.Name,
                                     business.CurrencyCode,
                                     business.CountryCode,
                                     business.TimeZoneId,
                                     business.CashSalesEnabled,
                                     business.CashRegisterEnabled,
                                     business.CreditSalesEnabled,
                                     business.ReceiptAutoOpen,
                                     TypeCode = type.Code,
                                     TypeName = type.Name,
                                     business.BusinessSubtypeId,
                                     RetailWorkspace = retailWorkspaces.Any(x => x.Id == business.Id)
                                 }).SingleAsync();

            var locations = await StaffLocationAccess.Locations(db, businessId, userId)
                .OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.Name, x.Code })
                .ToListAsync();

            var subscription = await db.BusinessSubscriptions.AsNoTracking()
                .Where(x => x.BusinessId == businessId)
                .Select(x => new { x.PlanCode, x.Status, x.TrialEndsAtUtc,
                    x.PaidStartsAtUtc, x.PaidEndsAtUtc, x.PaidPlanVersionId })
                .SingleOrDefaultAsync();
            var accessStatus = SubscriptionAccess.ResolveStatus(subscription?.Status,
                subscription?.TrialEndsAtUtc, subscription?.PaidStartsAtUtc, subscription?.PaidEndsAtUtc,
                subscription?.PaidPlanVersionId, DateTime.UtcNow);
            var canOperate = accessStatus is "Active" or "Trial";

            var hasProducts = roleCode != "Cashier" && await db.RetailProducts.AnyAsync(x => x.BusinessId == businessId);
            var hasInitializedStock = roleCode == "Owner" && hasProducts &&
                await db.RetailStockBalances.AnyAsync(x => x.BusinessId == businessId);
            var pendingApprovals = roleCode == "Owner" ? await db.RetailPurchaseOrders.CountAsync(x =>
                x.BusinessId == businessId && x.Status == "Draft") : 0;

            OwnerCashSalesToday? cashSalesToday = null;
            // Cash posting requires a released host; never present these as
            // all-channel production sales or disclose financial data to cashiers.
            if (roleCode == "Owner" && RetailModule.ReleaseEnabled(environment, config) && details.RetailWorkspace)
            {
                var nowUtc = DateTime.UtcNow;
                var zone = TimeZoneInfo.FindSystemTimeZoneById(details.TimeZoneId);
                var localDate = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone).Date;
                var startUtc = TimeZoneInfo.ConvertTimeToUtc(localDate, zone);
                var endUtc = TimeZoneInfo.ConvertTimeToUtc(localDate.AddDays(1), zone);
                var today = db.RetailCashSales.AsNoTracking().Where(x =>
                    x.BusinessId == businessId && x.CreditDueDate == null && x.PostedAtUtc >= startUtc &&
                    x.PostedAtUtc < endUtc && x.PostedAtUtc <= nowUtc);
                var summary = await today.GroupBy(_ => 1)
                    .Select(g => new { Total = g.Sum(x => x.Total), Bills = g.Count() })
                    .SingleOrDefaultAsync();
                var recent = await db.RetailCashSales.AsNoTracking()
                    .Where(x => x.BusinessId == businessId && x.CreditDueDate == null && x.PostedAtUtc <= nowUtc)
                    .OrderByDescending(x => x.PostedAtUtc).ThenByDescending(x => x.Id)
                    .Take(5)
                    .Select(x => new CashReceiptSummary(x.Id, x.LocationId, x.Total, x.PostedAtUtc))
                    .ToListAsync();
                cashSalesToday = new OwnerCashSalesToday(summary?.Total ?? 0m, summary?.Bills ?? 0, DateOnly.FromDateTime(localDate), recent);
            }

            OwnerStockAlerts? stockAlerts = null;
            if (roleCode == "Owner" && details.RetailWorkspace &&
                await db.RetailProducts.AsNoTracking().AnyAsync(x =>
                    x.BusinessId == businessId && x.IsActive && x.ReorderLevel.HasValue))
            {
                // A threshold is explicit and stock must have been initialized.
                // An absent balance or unconfigured threshold never implies zero stock.
                var atRisk = from balance in db.RetailStockBalances.AsNoTracking()
                             join product in db.RetailProducts.AsNoTracking()
                                 on balance.ProductId equals product.Id
                             join location in db.BusinessLocations.AsNoTracking()
                                 on balance.LocationId equals location.Id
                             where balance.BusinessId == businessId &&
                                   product.BusinessId == businessId &&
                                   location.BusinessId == businessId &&
                                   product.IsActive && product.ReorderLevel.HasValue &&
                                   balance.Quantity <= product.ReorderLevel.Value
                             select new
                             {
                                 ProductId = product.Id,
                                 ProductName = product.Name,
                                 product.Sku,
                                 LocationId = location.Id,
                                 LocationName = location.Name,
                                 balance.Quantity,
                                 ReorderLevel = product.ReorderLevel.Value
                             };
                var counts = await atRisk.GroupBy(_ => 1)
                    .Select(g => new { Total = g.Count(), Zero = g.Count(x => x.Quantity == 0m) })
                    .SingleOrDefaultAsync();
                var firstFive = await atRisk
                    .OrderBy(x => x.Quantity != 0m)
                    .ThenBy(x => x.ProductName)
                    .ThenBy(x => x.LocationName)
                    .ThenBy(x => x.ProductId)
                    .Take(5).ToListAsync();
                var alertItems = firstFive.Select(x => new LowStockItem(x.ProductId,
                    x.ProductName, x.Sku, x.LocationId, x.LocationName,
                    x.Quantity, x.ReorderLevel)).ToList();
                stockAlerts = new OwnerStockAlerts(counts?.Total ?? 0, counts?.Zero ?? 0, alertItems);
            }

            return Results.Ok(new { hasProducts, hasInitializedStock, pendingApprovals, cashSalesToday, stockAlerts,
                business = details, roleCode, locations, subscription, accessStatus,
                canOperate, cashSaleEnabled = details.RetailWorkspace && RetailModule.ReleaseEnabled(environment, config),
                cashRegisterRequired = RetailModule.ReleaseEnabled(environment, config) && details.RetailWorkspace &&
                    details.CashRegisterEnabled && config.GetValue<bool>("RetailCashRegister:LinkingEnabled"),
                cashRegisterOpeningEnabled = RetailModule.ReleaseEnabled(environment, config) && details.RetailWorkspace &&
                    details.CashRegisterEnabled && (roleCode == "Owner" || roleCode == "Cashier") && config.GetValue<bool>("RetailCashRegister:OpeningEnabled"),
                cashPaymentEnabled = details.CashSalesEnabled && (roleCode != "Manager" ||
                    details.CashRegisterEnabled || !config.GetValue<bool>("RetailCashRegister:LinkingEnabled")),
                creditPaymentEnabled = roleCode == "Owner" && details.RetailWorkspace &&
                    details.CreditSalesEnabled && RetailBillingSettingsEndpoints.CreditAvailable(config, environment),
                receiptAutoOpen = details.ReceiptAutoOpen && RetailModule.ReleaseEnabled(environment, config) && OperatingSystem.IsWindows() });
        });
    }

    private static BusinessMarket[] LoadMarkets()
    {
        using var stream = typeof(BusinessEndpoints).Assembly
            .GetManifestResourceStream("BusinessSaas.Api.Data.countries.json")
            ?? throw new InvalidOperationException("Country catalog is missing.");

        return JsonSerializer.Deserialize<BusinessMarket[]>(stream,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Country catalog is invalid.");
    }

    private static long CurrentUserId(ClaimsPrincipal principal) =>
        long.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
