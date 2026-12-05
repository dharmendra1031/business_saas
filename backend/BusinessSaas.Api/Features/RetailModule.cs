using BusinessSaas.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

// Keep Retail routes and its initial data together. Other business types add their
// own module without changing Retail endpoints or Retail tables.
public static class RetailModule
{
    // FOOD-01 has a permanent seeded identity and an immutable parent/code.
    internal const long FoodSnacksSubtypeId = 101;
    internal const string FoodTypeCode = "RESTAURANT";

    // Existing tenants retain workspace access when new provisioning is paused.
    internal static IQueryable<Business> Workspaces(AppDbContext db) =>
        from business in db.Businesses.AsNoTracking()
        join type in db.BusinessTypes.AsNoTracking() on business.BusinessTypeId equals type.Id
        where type.Code == "RETAIL" ||
            (type.Code == FoodTypeCode && business.BusinessSubtypeId == FoodSnacksSubtypeId)
        select business;

    internal static bool FoodSnacksProvisioningEnabled(IWebHostEnvironment environment, IConfiguration config) =>
        ReleaseEnabled(environment, config) && InventoryPolicy.UntrackedEnabled(config);

    // Explicit host release; the isolated acceptance environment retains its separate startup guard.
    // Set RetailRelease:Enabled before startup and restart the host when changing it.
    internal static bool ReleaseEnabled(IWebHostEnvironment environment, IConfiguration config) =>
        environment.IsDevelopment() || environment.IsEnvironment("RetailAcceptance") ||
        ((environment.IsProduction() || environment.IsStaging()) && config.GetValue<bool>("RetailRelease:Enabled"));

    internal static void ValidateReleaseConfiguration(IWebHostEnvironment environment, IConfiguration config)
    {
        if ((!environment.IsProduction() && !environment.IsStaging()) || !ReleaseEnabled(environment, config))
            return;

        // A released retail host must support the full cash lifecycle; never silently
        // post unlinked cash or create sessions that cannot be closed.
        if (!config.GetValue<bool>("RetailCashRegister:OpeningEnabled") ||
            !config.GetValue<bool>("RetailCashRegister:LinkingEnabled") ||
            !config.GetValue<bool>("RetailCashRegister:ClosingEnabled"))
            throw new InvalidOperationException("Retail release requires OpeningEnabled, LinkingEnabled and ClosingEnabled cash register settings.");

        if (config.GetValue<bool>("RetailCredit:PostingEnabled") &&
            !config.GetValue<bool>("RetailCredit:CollectionsEnabled"))
            throw new InvalidOperationException("RetailCredit:PostingEnabled requires RetailCredit:CollectionsEnabled.");

        if ((config.GetValue<bool>("RetailExchanges:PostingEnabled") ||
             config.GetValue<bool>("RetailCredit:ReturnsEnabled")) &&
            !config.GetValue<bool>("RetailReturns:PostingEnabled"))
            throw new InvalidOperationException("Exchange and credit return release requires RetailReturns:PostingEnabled.");
    }

    public static void MapRetailModule(this WebApplication app)
    {
        app.MapRetailMasterEndpoints();
        app.MapRetailProductEndpoints();
        app.MapRetailContactEndpoints();
        app.MapRetailBillingSettings();
        app.MapRetailStockEndpoints();
        app.MapRetailAdjustmentEndpoints();
        app.MapRetailPurchaseEndpoints();
        if (ReleaseEnabled(app.Environment, app.Configuration))
        {
            app.MapRetailCashSales();
            app.MapRetailHeldBills();
            app.MapRetailCashRegister();
            app.MapGlobalProductEndpoints();
        }
    }

    internal static bool IsDuplicateKey(DbUpdateException error) =>
        error.InnerException is SqlException { Number: 2601 or 2627 };

    public static void AddBusinessDefaults(AppDbContext db, long businessId)
    {
        db.RetailCategories.Add(new RetailCategory
        {
            BusinessId = businessId,
            Name = "General",
            NameKey = "GENERAL"
        });
        db.RetailUnits.Add(new RetailUnit
        {
            BusinessId = businessId,
            Name = "Item",
            NameKey = "ITEM",
            Code = "ITEM"
        });
    }
}
