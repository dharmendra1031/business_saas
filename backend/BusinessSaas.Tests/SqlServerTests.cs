using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BusinessSaas.Api.Data;
using BusinessSaas.Api.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class SqlServerTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    [Trait("Database", "SqlServer")]
    public async Task Migration_and_concurrent_business_creation_preserve_tenant_isolation()
    {
        var connectionString = Environment.GetEnvironmentVariable("SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
            });
        });

        using var owner = factory.CreateClient();
        using var stranger = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/ready")).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_InitialCreate"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddRetailCategoriesAndUnits"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddRetailProducts"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddRetailContacts"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddRetailStockLedger"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddRetailStockAdjustments"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddRetailPurchaseReceiving"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddStockAdjustmentReason"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddPurchaseDraftRequestKeys"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddPlatformAuditEvents"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddPlatformAuditChangeValues"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddPlanDraftsAndSubscriptionSuspension"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddPublishedPlanVersions"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddSubscriptionBillingDrafts"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddBillingDraftPeriods"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddSubscriptionPaymentRequests"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddRazorpayPaymentsAndPaidValidity"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith("_AddVerifiedSubscriptionRefunds"));
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(),
                name => name.EndsWith("_AddBillingTaxDocumentDrafts"));
            Assert.Contains("20261118210000_RetailCashBasket", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261125170000_RetailReadIndexes", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261125180000_RetailExchangeLink", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261126190000_RetailCashRegisterSessions", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261127090000_RetailCashRegisterPostingLinks", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261127110000_RetailCashRegisterMovements", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261128100000_GlobalProducts", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261128110000_GlobalProductIdentityIndex", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261128120000_GlobalProductAuditRevision", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261128130000_RetailGlobalProductLink", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261128140000_RetailPurchaseReturns", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261128150000_RetailSupplierDocuments", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261128160000_RetailRegisterClosing", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261128170000_RetailStockTransfers", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261128180000_RetailTransferReturn", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261128190000_RetailTransferDraft", await db.Database.GetAppliedMigrationsAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('RetailProducts') " +
                "AND name = 'GlobalProductId' AND is_nullable = 1").SingleAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM sys.indexes WHERE object_id = OBJECT_ID('RetailProducts') " +
                "AND name = 'IX_RetailProducts_BusinessId_GlobalProductId' AND is_unique = 1 AND has_filter = 1").SingleAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('RetailProducts') " +
                "AND referenced_object_id = OBJECT_ID('GlobalProducts') AND name = 'FK_RetailProducts_GlobalProducts_GlobalProductId' " +
                "AND delete_referential_action = 0").SingleAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM sys.indexes WHERE object_id = OBJECT_ID('GlobalProducts') " +
                "AND name = 'IX_GlobalProducts_NameKey_BrandKey_PackSizeKey_Unit' AND is_unique = 1 AND has_filter = 1").SingleAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM sys.indexes WHERE object_id = OBJECT_ID('RetailCashReturns') " +
                "AND name = 'IX_RetailCashReturns_ReplacementSaleId' AND is_unique = 1 AND has_filter = 1").SingleAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('RetailCashReturns') " +
                "AND name = 'FK_RetailCashReturns_RetailCashSales_ReplacementSaleId' AND is_disabled = 0").SingleAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID('RetailCashReturns') " +
                "AND name = 'CK_RetailCashReturns_ExchangeLink' AND is_disabled = 0 AND is_not_trusted = 0").SingleAsync());
            var indexes = await db.Database.SqlQueryRaw<string>(
                "SELECT name AS [Value] FROM sys.indexes WHERE name IN " +
                "('IX_RetailProducts_BusinessId_Name_Id', 'IX_RetailCashSales_BusinessId_PostedAtUtc_Id', " +
                "'IX_RetailCashReturns_BusinessId_PostedAtUtc_Id')").ToListAsync();
            Assert.Equal(3, indexes.Count);
            Assert.True(await db.Database.CanConnectAsync());
            Assert.True(await db.BusinessTypes.AnyAsync(x => x.Id == 1 && x.Code == "RETAIL" && x.IsSupported));
            Assert.Equal(15, await db.BusinessTypes.CountAsync());
            Assert.Equal(14, await db.BusinessTypes.CountAsync(x => !x.IsSupported && x.ReleaseState == "Coming Soon"));
            Assert.Contains("20261202080000_BusinessSubtypeFoundation", await db.Database.GetAppliedMigrationsAsync());
            Assert.Equal(20, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 1 && x.IsActive));
            Assert.Equal(6, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 2 && x.IsActive));
            Assert.Contains("20261202090000_CompleteBusinessSubtypeCatalogue", await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains("20261202110000_InventoryModeFoundation", await db.Database.GetAppliedMigrationsAsync());
            Assert.Equal(3, await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM sys.check_constraints WHERE name IN " +
                "('CK_Businesses_DefaultInventoryMode','CK_RetailProducts_InventoryMode','CK_RetailCashSaleLine_InventoryMode') " +
                "AND is_disabled = 0 AND is_not_trusted = 0").SingleAsync());
            Assert.Equal(69, await db.BusinessSubtypes.CountAsync());
            Assert.Equal(15, await db.BusinessSubtypes.Select(x => x.BusinessTypeId).Distinct().CountAsync());
            Assert.Equal(4, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 3 && x.IsActive));
            Assert.Equal(4, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 4 && x.IsActive));
            Assert.Equal(4, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 5 && x.IsActive));
            Assert.Equal(3, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 6 && x.IsActive));
            Assert.Equal(3, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 7 && x.IsActive));
            Assert.Equal(3, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 8 && x.IsActive));
            Assert.Equal(4, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 9 && x.IsActive));
            Assert.Equal(3, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 10 && x.IsActive));
            Assert.Equal(3, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 11 && x.IsActive));
            Assert.Equal(3, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 12 && x.IsActive));
            Assert.Equal(3, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 13 && x.IsActive));
            Assert.Equal(3, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 14 && x.IsActive));
            Assert.Equal(3, await db.BusinessSubtypes.CountAsync(x => x.BusinessTypeId == 15 && x.IsActive));
            Assert.True(await db.BusinessSubtypes.AnyAsync(x => x.Id == 1 && x.Code == "RET-01"));
            Assert.True(await db.BusinessSubtypes.AnyAsync(x => x.Id == 101 && x.BusinessTypeId == 2 && x.Code == "FOOD-01" && x.Name == "Food & Snacks Shop"));
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('Businesses') " +
                "AND name = 'FK_Businesses_BusinessSubtypes_BusinessSubtypeId_BusinessTypeId' AND is_disabled = 0 AND is_not_trusted = 0").SingleAsync());
        }

        // Simulate a newer schema history in the disposable CI database only.
        // Never change a real applied migration or leave the synthetic entry behind.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            const string unknownMigration = "99991231000000_ReadinessSyntheticFutureMigration";
            try
            {
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion]) VALUES ({unknownMigration}, {"10.0.14"})");
                Assert.Equal(HttpStatusCode.ServiceUnavailable, (await owner.GetAsync("/api/ready")).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/health")).StatusCode);
            }
            finally
            {
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"DELETE FROM [__EFMigrationsHistory] WHERE [MigrationId] = {unknownMigration}");
            }
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/ready")).StatusCode);
        }

        // Independent SQL Server contexts race on the same barcode-less identity.
        var duplicateName = "CATALOGUE-RACE-" + Guid.NewGuid().ToString("N");
        async Task<bool> AddCatalogueProduct(string brand, string pack)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.GlobalProducts.Add(new GlobalProduct
            {
                Name = duplicateName, NameKey = duplicateName, Brand = brand,
                PackSize = pack, Unit = "PCS", CreatedAtUtc = DateTime.UtcNow
            });
            try { await db.SaveChangesAsync(); return true; }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            { return false; }
        }
        var catalogueRace = await Task.WhenAll(
            AddCatalogueProduct("Example Brand", "70g"), AddCatalogueProduct("EXAMPLE BRAND", "70G"));
        Assert.Single(catalogueRace.Where(x => x));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.GlobalProducts.CountAsync(x => x.NameKey == duplicateName));
            // Different package sizes must remain separate identities.
            Assert.True(await AddCatalogueProduct("Example Brand", "140g"));
        }

        await RegisterAndLogin(owner, "sql-owner@example.test");
        await RegisterAndLogin(stranger, "sql-stranger@example.test");

        using var admin = factory.CreateClient();
        await BusinessFlowTests.SignInProvisioningAdmin(factory.Services, admin,
            "sql-platform-admin@example.test", "sql-owner@example.test");

        const string subtypePath = "/api/platform/business-subtypes";
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(subtypePath + "?businessTypeId=1")).StatusCode);
        var retailSubtypes = await admin.GetFromJsonAsync<JsonElement>(subtypePath + "?businessTypeId=1");
        Assert.Equal(20, retailSubtypes.GetArrayLength());
        var subtypeCode = "QA-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        object SubtypePayload(long parent, string name, bool active, string? expectedName = null, bool? expectedActive = null) =>
            new { businessTypeId = parent, code = subtypeCode, name, isActive = active,
                reason = "SQL regression classification test", expectedName, expectedIsActive = expectedActive };
        var subtypeName = "QA subtype " + subtypeCode;
        var subtypeRequest = SubtypePayload(2, subtypeName, true);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(owner, subtypePath, subtypeRequest)).StatusCode);
        var subtypeCreated = await Post(admin, subtypePath, subtypeRequest);
        Assert.Equal(HttpStatusCode.Created, subtypeCreated.StatusCode);
        var subtypeId = (await subtypeCreated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, subtypePath, subtypeRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, subtypePath + "/" + subtypeId,
            SubtypePayload(1, subtypeName, false, subtypeName, true))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(admin, subtypePath + "/" + subtypeId,
            SubtypePayload(2, subtypeName, false, subtypeName, true))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, subtypePath + "/" + subtypeId,
            SubtypePayload(2, subtypeName, true, subtypeName, true))).StatusCode);
        using (var subtypeScope = factory.Services.CreateScope())
        {
            var subtypeDb = subtypeScope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False((await subtypeDb.BusinessSubtypes.SingleAsync(x => x.Id == subtypeId)).IsActive);
            Assert.False((await subtypeDb.BusinessTypes.SingleAsync(x => x.Id == 2)).IsSupported);
            Assert.Equal(2, await subtypeDb.PlatformAuditEvents.CountAsync(x =>
                x.TargetType == "BusinessSubtype" && x.TargetId == subtypeId));
        }

        const string catalogue = "/api/platform/global-products";
        object CatalogueItem(string barcode, string name = "QA Catalogue item", string pack = "70g",
            string unit = "PCS", bool active = true, int? revision = null) =>
            new { name, barcode, brand = "QA Brand", category = "QA Grocery", packSize = pack,
                unit, isActive = active, expectedRevision = revision };
        var created = await Post(admin, catalogue, CatalogueItem("036000291452"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
        var globalId = createdBody.GetProperty("id").GetInt64();
        var revision = createdBody.GetProperty("revision").GetInt32();
        Assert.Equal(1, revision);
        foreach (var barcode in new[] { "036000291452", "0036000291452", "00036000291452" })
        {
            var page = await admin.GetFromJsonAsync<JsonElement>(catalogue + "?barcode=" + barcode);
            Assert.Equal(globalId, page.GetProperty("items")[0].GetProperty("id").GetInt64());
        }
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, catalogue, CatalogueItem("0036000291452"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, catalogue, CatalogueItem("036000291453"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await Post(admin, catalogue, CatalogueItem("96385074", "QA GTIN8 item", unit: "BOX"))).StatusCode);
        var gtin8 = await admin.GetFromJsonAsync<JsonElement>(catalogue + "?barcode=00000096385074");
        Assert.Single(gtin8.GetProperty("items").EnumerateArray());
        var url = catalogue + "/" + globalId;
        Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, url,
            CatalogueItem("036000291452", pack: "140g", revision: revision))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, url,
            CatalogueItem("036000291452", unit: "KG", revision: revision))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, url,
            CatalogueItem("96385074", revision: revision))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(owner, url,
            CatalogueItem("036000291452", revision: revision))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(admin, url,
            CatalogueItem("0036000291452", name: "QA Catalogue corrected", active: false, revision: revision))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, url,
            CatalogueItem("036000291452", name: "Stale change", revision: revision))).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stored = await db.GlobalProducts.SingleAsync(x => x.Id == globalId);
            Assert.Equal(2, stored.Revision);
            Assert.False(stored.IsActive);
            Assert.Equal("QA Catalogue corrected", stored.Name);
            var audit = await db.PlatformAuditEvents.Where(x => x.TargetType == "GlobalProduct" &&
                x.TargetId == globalId).OrderBy(x => x.Id).ToListAsync();
            Assert.Equal(2, audit.Count);
            Assert.Equal("GlobalProduct.Created", audit[0].Action);
            Assert.Null(audit[0].PreviousValue);
            Assert.Equal("GlobalProduct.Updated", audit[1].Action);
            Assert.Contains("QA Catalogue item", audit[1].PreviousValue);
            Assert.Contains("QA Catalogue corrected", audit[1].NewValue);
            Assert.True(audit[1].ActorUserId > 0);
        }

        var eligibility = await admin.GetFromJsonAsync<JsonElement>("/api/platform/provisioning-eligibility");
        var eligibleSubtypes = eligibility.GetProperty("subtypes").EnumerateArray().ToArray();
        Assert.Equal(20, eligibleSubtypes.Length);
        Assert.All(eligibleSubtypes, x => Assert.Equal(1L, x.GetProperty("businessTypeId").GetInt64()));
        var inactiveRetail = await Post(admin, subtypePath, new
        {
            businessTypeId = 1, code = "QA-INACTIVE-" + Guid.NewGuid().ToString("N")[..12],
            name = "QA inactive Retail " + Guid.NewGuid().ToString("N"), isActive = false,
            reason = "SQL provisioning validation test"
        });
        Assert.Equal(HttpStatusCode.Created, inactiveRetail.StatusCode);
        var inactiveRetailId = (await inactiveRetail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        object ProvisionWithSubtype(long? selectedSubtype, string key) => new
        {
            name = "SQL Retail Shop", businessTypeId = 1, businessSubtypeId = selectedSubtype,
            countryCode = "IN", currencyCode = "INR", timeZoneId = "Asia/Kolkata",
            ownerEmail = "sql-owner@example.test", locationName = "Main Shop",
            planCode = "STARTER", requestKey = key
        };
        foreach (var unavailable in new[] { 101L, long.MaxValue, inactiveRetailId })
        {
            var subtypeRejected = await Post(admin, "/api/platform/businesses",
                ProvisionWithSubtype(unavailable, "subtype-rejection-20261202"));
            Assert.Equal(HttpStatusCode.Conflict, subtypeRejected.StatusCode);
            Assert.Equal("BUSINESS_SUBTYPE_NOT_AVAILABLE",
                (await subtypeRejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        var creation = new
        {
            name = "SQL Retail Shop",
            businessTypeId = 1,
            businessSubtypeId = 1L,
            countryCode = "IN",
            currencyCode = "INR",
            timeZoneId = "Asia/Kolkata",
            ownerEmail = "sql-owner@example.test",
            locationName = "Main Shop",
            planCode = "STARTER",
            requestKey = "same-request-20261109"
        };

        var results = await Task.WhenAll(
            Post(admin, "/api/platform/businesses", creation),
            Post(admin, "/api/platform/businesses", creation));

        foreach (var result in results)
            Assert.True(result.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK,
                await result.Content.ReadAsStringAsync());

        var ids = await Task.WhenAll(results.Select(async response =>
            (await response.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("id").GetInt64()));

        Assert.True(ids[0] > 0);
        Assert.Equal(ids[0], ids[1]);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, "/api/platform/businesses",
            ProvisionWithSubtype(2, creation.requestKey))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, "/api/platform/businesses",
            ProvisionWithSubtype(null, creation.requestKey))).StatusCode);
        var directory = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/businesses?search=SQL&ownerEmail=SQL-OWNER&businessTypeId=1&planCode=STARTER&status=Trial&pageSize=1");
        Assert.Equal(1, directory.GetProperty("total").GetInt32());
        Assert.Equal(ids[0], directory.GetProperty("items")[0].GetProperty("id").GetInt64());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.Businesses.CountAsync(x => x.Id == ids[0]));
            Assert.Equal(1L, await db.Businesses.Where(x => x.Id == ids[0]).Select(x => x.BusinessSubtypeId).SingleAsync());
            // Test assignment and rejection in a disposable transaction, leaving the existing workflow untouched.
            await using (var subtypeTransaction = await db.Database.BeginTransactionAsync())
            {
                await db.Database.ExecuteSqlInterpolatedAsync(
                     $"UPDATE [Businesses] SET [BusinessSubtypeId] = {2L} WHERE [Id] = {ids[0]}");
                Assert.Equal(2L, await db.Businesses.Where(x => x.Id == ids[0]).Select(x => x.BusinessSubtypeId).SingleAsync());
                var wrongType = await Assert.ThrowsAsync<SqlException>(async () =>
                {
                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"UPDATE [Businesses] SET [BusinessSubtypeId] = {101L} WHERE [Id] = {ids[0]}");
                });
                Assert.Equal(547, wrongType.Number);
                await subtypeTransaction.RollbackAsync();
            }
            Assert.Equal(1L, await db.Businesses.Where(x => x.Id == ids[0]).Select(x => x.BusinessSubtypeId).SingleAsync());
            Assert.Equal(1, await db.BusinessUsers.CountAsync(x => x.BusinessId == ids[0]));
            Assert.Equal(1, await db.BusinessLocations.CountAsync(x => x.BusinessId == ids[0]));
            Assert.Equal(1, await db.BusinessSubscriptions.CountAsync(x => x.BusinessId == ids[0]));
            Assert.Equal(1, await db.PlatformAuditEvents.CountAsync(x =>
                x.TargetId == ids[0] && x.Action == "Business.Provisioned"));
        }

        Assert.Equal(HttpStatusCode.OK,
            (await owner.GetAsync($"/api/businesses/{ids[0]}/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await stranger.GetAsync($"/api/businesses/{ids[0]}/dashboard")).StatusCode);


        var activeGlobalId = gtin8.GetProperty("items")[0].GetProperty("id").GetInt64();
        var adoptUrl = $"/api/businesses/{ids[0]}/global-products/{activeGlobalId}/adopt";
        var adoption = new { salePrice = 15m, expectedRevision = 1 };
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, adoptUrl, adoption)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(owner,
            $"/api/businesses/{ids[0]}/global-products/{globalId}/adopt", adoption)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, adoptUrl,
            new { salePrice = 15m, expectedRevision = 0 })).StatusCode);
        var adopted = await Post(owner, adoptUrl, adoption);
        Assert.Equal(HttpStatusCode.Created, adopted.StatusCode);
        var localId = (await adopted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var repeated = await Post(owner, adoptUrl, new { salePrice = 99m, expectedRevision = 1 });
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(localId, (await repeated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        var lookup = await owner.GetFromJsonAsync<JsonElement>($"/api/businesses/{ids[0]}/products?code=96385074");
        Assert.Equal(localId, lookup.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal("BOX", lookup.GetProperty("items")[0].GetProperty("unitCode").GetString());
        Assert.Empty(lookup.GetProperty("items")[0].GetProperty("conversions").EnumerateArray());
        var adoptedItem = lookup.GetProperty("items")[0];
        foreach (var equivalentBarcode in new[] { "96385074", "000096385074", "0000096385074", "00000096385074" })
        {
            using var duplicate = await Post(owner, $"/api/businesses/{ids[0]}/products", new
            {
                name = "Duplicate catalogue identity", sku = "QA-ALIAS-DUP", barcode = equivalentBarcode,
                categoryId = adoptedItem.GetProperty("categoryId").GetInt64(),
                unitId = adoptedItem.GetProperty("unitId").GetInt64(), salePrice = 15m
            });
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        }
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var linked = await db.RetailProducts.SingleAsync(x => x.BusinessId == ids[0] && x.GlobalProductId == activeGlobalId);
            Assert.Equal(15m, linked.SalePrice);
            var catalogueUnit = await db.GlobalProducts.Where(x => x.Id == activeGlobalId)
                .Select(x => x.GlobalUnitId).SingleAsync();
            var adoptedUnit = await db.RetailUnits.SingleAsync(x => x.Id == linked.UnitId && x.BusinessId == ids[0]);
            Assert.NotNull(catalogueUnit);
            Assert.Equal(catalogueUnit, adoptedUnit.GlobalUnitId);
            Assert.Equal("BOX", adoptedUnit.Code);
            // PackSize is descriptive metadata, not a trusted conversion factor.
            Assert.False(await db.RetailProductUnits.AnyAsync(x => x.ProductId == linked.Id));
            Assert.False(await db.RetailStockMovements.AnyAsync(x => x.ProductId == localId));
            Assert.False(await db.RetailStockBalances.AnyAsync(x => x.ProductId == localId));
        }

        const string globalMasters = "/api/platform/global-masters/";
        async Task<long> CreateGlobalMaster(string kind, object payload)
        {
            var response = await Post(admin, globalMasters + kind, payload);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(owner, globalMasters + "brands", new { name = "Denied" })).StatusCode);
        var globalGroupId = await CreateGlobalMaster("categories", new { name = "QA Global Group" });
        var globalSubgroupId = await CreateGlobalMaster("categories", new { name = "QA Global Subgroup", parentId = globalGroupId });
        var globalLeafId = await CreateGlobalMaster("categories", new { name = "QA Global Leaf", parentId = globalSubgroupId });
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, globalMasters + "categories",
            new { name = "Fourth level", parentId = globalLeafId })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, globalMasters + "categories",
            new { name = " qa global leaf ", parentId = globalSubgroupId })).StatusCode);
        var globalLeafPage = await admin.GetFromJsonAsync<JsonElement>(globalMasters + "categories?level=3&search=QA%20Global%20Leaf");
        Assert.Equal("QA Global Group / QA Global Subgroup / QA Global Leaf",
            globalLeafPage.GetProperty("items")[0].GetProperty("path").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(globalMasters + "categories")).StatusCode);
        // Selection filtering must happen before pagination; the admin register still includes inactive masters.
        var retiredMaster = await CreateGlobalMaster("brands", new { name = "QA Picker Retired", isActive = false });
        var activeMaster = await CreateGlobalMaster("brands", new { name = "QA Picker Active" });
        var masterRegister = await admin.GetFromJsonAsync<JsonElement>(globalMasters + "brands?search=QA%20Picker");
        Assert.Equal(2, masterRegister.GetProperty("items").GetArrayLength());
        Assert.Contains(masterRegister.GetProperty("items").EnumerateArray(), x => x.GetProperty("id").GetInt64() == retiredMaster);
        var selectableMasters = await admin.GetFromJsonAsync<JsonElement>(globalMasters + "brands?search=QA%20Picker&activeOnly=true");
        Assert.Single(selectableMasters.GetProperty("items").EnumerateArray());
        Assert.Equal(activeMaster, selectableMasters.GetProperty("items")[0].GetProperty("id").GetInt64());
        var rootPage = await admin.GetFromJsonAsync<JsonElement>(globalMasters + "categories?level=1&id=" + globalGroupId);
        Assert.Equal("QA Global Group", rootPage.GetProperty("items")[0].GetProperty("path").GetString());
        var globalBrandId = await CreateGlobalMaster("brands", new { name = "QA Hierarchy Brand" });
        var globalUnitId = await CreateGlobalMaster("units", new { name = "QA Bundle", code = "QABUNDLE" });
        var classified = await Post(admin, catalogue, new { name = "QA Hierarchical product", packSize = "1",
            globalCategoryId = globalLeafId, globalBrandId, globalUnitId });
        Assert.Equal(HttpStatusCode.Created, classified.StatusCode);
        var classifiedId = (await classified.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var classifiedAdoption = await Post(owner, $"/api/businesses/{ids[0]}/global-products/{classifiedId}/adopt", adoption);
        Assert.Equal(HttpStatusCode.Created, classifiedAdoption.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var linked = await db.RetailProducts.SingleAsync(x => x.BusinessId == ids[0] && x.GlobalProductId == classifiedId);
            var leaf = await db.RetailCategories.SingleAsync(x => x.Id == linked.CategoryId && x.BusinessId == ids[0]);
            var subgroup = await db.RetailCategories.SingleAsync(x => x.Id == leaf.ParentId && x.BusinessId == ids[0]);
            var group = await db.RetailCategories.SingleAsync(x => x.Id == subgroup.ParentId && x.BusinessId == ids[0]);
            Assert.Equal(globalLeafId, leaf.GlobalCategoryId);
            Assert.Equal(globalSubgroupId, subgroup.GlobalCategoryId);
            Assert.Equal(globalGroupId, group.GlobalCategoryId);
            Assert.Null(group.ParentId);
            Assert.Equal(globalBrandId, await db.RetailBrands.Where(x => x.Id == linked.BrandId && x.BusinessId == ids[0]).Select(x => x.GlobalBrandId).SingleAsync());
            Assert.Equal(globalUnitId, await db.RetailUnits.Where(x => x.Id == linked.UnitId && x.BusinessId == ids[0]).Select(x => x.GlobalUnitId).SingleAsync());
            Assert.False(await db.RetailStockMovements.AnyAsync(x => x.ProductId == linked.Id));
        }

        var raceGlobal = await Post(admin, catalogue, CatalogueItem("", "QA Concurrent adoption", unit: "BOX"));
        Assert.Equal(HttpStatusCode.Created, raceGlobal.StatusCode);
        var raceGlobalId = (await raceGlobal.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var raceUrl = $"/api/businesses/{ids[0]}/global-products/{raceGlobalId}/adopt";
        var adoptionRace = await Task.WhenAll(Post(owner, raceUrl, adoption), Post(owner, raceUrl, adoption));
        Assert.Contains(adoptionRace, x => x.StatusCode == HttpStatusCode.Created);
        Assert.All(adoptionRace, x => Assert.True(x.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK or HttpStatusCode.Conflict));
        var recovered = await Post(owner, raceUrl, adoption);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        var raceId = (await recovered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(raceId, await db.RetailProducts.Where(x => x.BusinessId == ids[0] &&
                x.GlobalProductId == raceGlobalId).Select(x => x.Id).SingleAsync());
            Assert.False(await db.RetailStockMovements.AnyAsync(x => x.ProductId == raceId));
        }

        // Starter template membership is global, never a copy of the product or stock.
        const string templatesPath = "/api/platform/starter-templates";
        var bulkA = await Post(admin, catalogue, new { name = "QA Bulk A", packSize = "1", globalCategoryId = globalLeafId, globalBrandId, globalUnitId });
        var bulkB = await Post(admin, catalogue, new { name = "QA Bulk B", packSize = "1", globalCategoryId = globalLeafId, globalBrandId, globalUnitId });
        Assert.Equal(HttpStatusCode.Created, bulkA.StatusCode);
        Assert.Equal(HttpStatusCode.Created, bulkB.StatusCode);
        var bulkAId = (await bulkA.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var bulkBId = (await bulkB.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var templatePayload = new { name = "QA Kirana Starter", isActive = true, productIds = new[] { bulkAId, bulkBId } };
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(owner, templatesPath, templatePayload)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, templatesPath,
            new { name = "QA Duplicate Products", isActive = true, productIds = new[] { bulkAId, bulkAId } })).StatusCode);
        var templateCreated = await Post(admin, templatesPath, templatePayload);
        Assert.Equal(HttpStatusCode.Created, templateCreated.StatusCode);
        var templateId = (await templateCreated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, templatesPath, templatePayload)).StatusCode);
        var tenantTemplates = $"/api/businesses/{ids[0]}/starter-templates";
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(tenantTemplates)).StatusCode);
        var templateList = await owner.GetFromJsonAsync<JsonElement>(tenantTemplates + "?search=QA%20Kirana");
        Assert.Equal(templateId, templateList.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal(2, templateList.GetProperty("items")[0].GetProperty("productCount").GetInt32());
        var templateDetail = await owner.GetFromJsonAsync<JsonElement>(tenantTemplates + "/" + templateId);
        Assert.Equal(2, templateDetail.GetProperty("items").GetArrayLength());

        var barcodeMatchUrl = $"/api/businesses/{ids[0]}/global-products/match-barcodes";
        var barcodeFixture = await Post(admin, catalogue, CatalogueItem("2900012345671", "QA Scan Product", unit: "BOX"));
        Assert.Equal(HttpStatusCode.Created, barcodeFixture.StatusCode);
        var barcodePayload = new { barcodes = new[] { "2900012345671", "02900012345671", "invalid", "2900012345688" } };
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, barcodeMatchUrl, barcodePayload)).StatusCode);
        var barcodeResult = await Post(owner, barcodeMatchUrl, barcodePayload);
        Assert.Equal(HttpStatusCode.OK, barcodeResult.StatusCode);
        var barcodeRows = (await barcodeResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items");
        Assert.Equal("matched", barcodeRows[0].GetProperty("status").GetString());
        Assert.Equal("duplicate", barcodeRows[1].GetProperty("status").GetString());
        Assert.Equal("invalid", barcodeRows[2].GetProperty("status").GetString());
        Assert.Equal("not-found", barcodeRows[3].GetProperty("status").GetString());

        var bulkUrl = $"/api/businesses/{ids[0]}/global-products/bulk-adopt";
        object BulkPayload(int secondRevision, decimal firstPrice = 11m) => new
        {
            items = new[]
            {
                new { globalProductId = bulkAId, expectedRevision = 1, salePrice = firstPrice },
                new { globalProductId = bulkBId, expectedRevision = secondRevision, salePrice = 22m }
            }
        };
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, bulkUrl, BulkPayload(1))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, bulkUrl, BulkPayload(0))).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.RetailProducts.AnyAsync(x => x.BusinessId == ids[0] &&
                (x.GlobalProductId == bulkAId || x.GlobalProductId == bulkBId)));
        }
        // Paid quota: one slot, two new rows. The whole batch must roll back.
        // A manual create and a global adoption then compete for that last slot.
        long quotaPlanId;
        int productsBeforeQuota;
        long quotaCategoryId, quotaUnitId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            productsBeforeQuota = await db.RetailProducts.CountAsync(x => x.BusinessId == ids[0]);
            var existing = await db.RetailProducts.SingleAsync(x => x.Id == localId);
            quotaCategoryId = existing.CategoryId;
            quotaUnitId = existing.UnitId;
            var nextVersion = (await db.PublishedPlanVersions.Where(x => x.PlanCode == "STARTER")
                .MaxAsync(x => (int?)x.Version) ?? 0) + 1;
            var plan = new PublishedPlanVersion
            {
                PlanCode = "STARTER", Version = nextVersion, SourceDraftRevision = nextVersion,
                CurrencyCode = "INR", MonthlyPrice = 100, QuarterlyPrice = 300, YearlyPrice = 1200,
                MaxLocations = 1, MaxUsers = 10, MaxProducts = productsBeforeQuota + 1,
                PublishedByUserId = await db.Users.Where(x => x.Email == "sql-platform-admin@example.test")
                    .Select(x => x.Id).SingleAsync()
            };
            db.PublishedPlanVersions.Add(plan);
            await db.SaveChangesAsync();
            quotaPlanId = plan.Id;
            var sub = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == ids[0]);
            sub.Status = "Active";
            sub.PaidPlanVersionId = quotaPlanId;
            sub.PaidStartsAtUtc = DateTime.UtcNow.AddDays(-1);
            sub.PaidEndsAtUtc = DateTime.UtcNow.AddDays(20);
            await db.SaveChangesAsync();
        }
        var quotaBatch = await Post(owner, bulkUrl, BulkPayload(1));
        Assert.Equal(HttpStatusCode.Conflict, quotaBatch.StatusCode);
        Assert.Contains("product limit", await quotaBatch.Content.ReadAsStringAsync());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(productsBeforeQuota, await db.RetailProducts.CountAsync(x => x.BusinessId == ids[0]));
            Assert.False(await db.RetailProducts.AnyAsync(x => x.BusinessId == ids[0] &&
                (x.GlobalProductId == bulkAId || x.GlobalProductId == bulkBId)));
        }
        var quotaGlobalId = (await barcodeFixture.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var quotaRace = await Task.WhenAll(
            Post(owner, $"/api/businesses/{ids[0]}/products", new {
                name = "QA manual quota candidate", sku = "QA-QUOTA-MANUAL",
                categoryId = quotaCategoryId, unitId = quotaUnitId, salePrice = 12m, taxClassification = "NONE"
            }),
            Post(owner, $"/api/businesses/{ids[0]}/global-products/{quotaGlobalId}/adopt", adoption));
        Assert.Single(quotaRace.Where(x => x.StatusCode == HttpStatusCode.Created));
        Assert.Single(quotaRace.Where(x => x.StatusCode == HttpStatusCode.Conflict));
        // At quota, adopting an already-linked product remains idempotent.
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, adoptUrl, adoption)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(productsBeforeQuota + 1, await db.RetailProducts.CountAsync(x => x.BusinessId == ids[0]));
            var sub = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == ids[0]);
            sub.Status = "Trial";
            sub.PaidPlanVersionId = null;
            sub.PaidStartsAtUtc = null;
            sub.PaidEndsAtUtc = null;
            await db.SaveChangesAsync();
            // Remove only the disposable test plan; no payment or billing records use it.
            db.PublishedPlanVersions.Remove(await db.PublishedPlanVersions.SingleAsync(x => x.Id == quotaPlanId));
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, bulkUrl, BulkPayload(1, -1m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, bulkUrl, BulkPayload(1, 1.001m))).StatusCode);
        var batch = await Post(owner, bulkUrl, BulkPayload(1, 0m));
        Assert.Equal(HttpStatusCode.OK, batch.StatusCode);
        var batchBody = await batch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, batchBody.GetProperty("created").GetInt32());
        var replay = await Post(owner, bulkUrl, BulkPayload(1, 99m));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var replayBody = await replay.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, replayBody.GetProperty("created").GetInt32());
        Assert.Equal(2, replayBody.GetProperty("retained").GetInt32());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var localBatch = await db.RetailProducts.Where(x => x.BusinessId == ids[0] &&
                (x.GlobalProductId == bulkAId || x.GlobalProductId == bulkBId)).ToListAsync();
            Assert.Equal(2, localBatch.Count);
            foreach (var localProduct in localBatch)
            {
                var mappedUnit = await db.RetailUnits.SingleAsync(x => x.Id == localProduct.UnitId && x.BusinessId == ids[0]);
                Assert.Equal(globalUnitId, mappedUnit.GlobalUnitId);
                Assert.Equal("QABUNDLE", mappedUnit.Code);
                Assert.False(await db.RetailProductUnits.AnyAsync(x => x.ProductId == localProduct.Id));
            }
            Assert.Equal(0m, localBatch.Single(x => x.GlobalProductId == bulkAId).SalePrice);
            Assert.Equal(22m, localBatch.Single(x => x.GlobalProductId == bulkBId).SalePrice);
            Assert.Single(localBatch.Select(x => x.CategoryId).Distinct());
            Assert.Single(localBatch.Select(x => x.BrandId).Distinct());
            Assert.Single(localBatch.Select(x => x.UnitId).Distinct());
            var localIds = localBatch.Select(x => x.Id).ToArray();
            Assert.False(await db.RetailStockMovements.AnyAsync(x => localIds.Contains(x.ProductId)));
            Assert.False(await db.RetailStockBalances.AnyAsync(x => localIds.Contains(x.ProductId)));
        }
        var remainingTemplate = await owner.GetFromJsonAsync<JsonElement>(tenantTemplates + "/" + templateId);
        Assert.Empty(remainingTemplate.GetProperty("items").EnumerateArray());
        var remainingSearch = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{ids[0]}/global-products?search=QA%20Bulk&availableOnly=true");
        Assert.Empty(remainingSearch.GetProperty("items").EnumerateArray());
        var inactiveTemplate = new { name = "QA Kirana Starter", isActive = false, expectedRevision = 1, productIds = new[] { bulkAId, bulkBId } };
        Assert.Equal(HttpStatusCode.OK, (await Put(admin, templatesPath + "/" + templateId, inactiveTemplate)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, templatesPath + "/" + templateId, inactiveTemplate)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(tenantTemplates + "/" + templateId)).StatusCode);

        var changedPayload = await Post(admin, "/api/platform/businesses", new
        {
            name = "Not The Same Business",
            businessTypeId = 1,
            countryCode = "IN",
            currencyCode = "INR",
            timeZoneId = "Asia/Kolkata",
            ownerEmail = "sql-owner@example.test",
            locationName = "Main Shop",
            planCode = "STARTER",
            requestKey = "same-request-20261109"
        });
        Assert.Equal(HttpStatusCode.Conflict, changedPayload.StatusCode);

        long locationId;
        long productId;
        long actorId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            locationId = await db.BusinessLocations.Where(x => x.BusinessId == ids[0])
                .Select(x => x.Id).SingleAsync();
            actorId = await db.BusinessUsers.Where(x => x.BusinessId == ids[0])
                .Select(x => x.UserId).SingleAsync();

            var category = new RetailCategory
            {
                BusinessId = ids[0], Name = "Concurrency", NameKey = "CONCURRENCY"
            };
            var unit = new RetailUnit
            {
                BusinessId = ids[0], Name = "Pieces", NameKey = "PIECES", Code = "PCS"
            };
            db.RetailCategories.Add(category);
            db.RetailUnits.Add(unit);
            await db.SaveChangesAsync();

            var product = new RetailProduct
            {
                BusinessId = ids[0],
                CategoryId = category.Id,
                UnitId = unit.Id,
                Name = "Concurrent stock product",
                Sku = "CONCURRENT-1",
                TaxClassification = "NONE",
                SalePrice = 1m
            };
            db.RetailProducts.Add(product);
            await db.SaveChangesAsync();
            productId = product.Id;
            db.RetailStockBalances.Add(new RetailStockBalance
            {
                BusinessId = ids[0],
                LocationId = locationId,
                ProductId = productId,
                Quantity = 90m
            });
            await db.SaveChangesAsync();
        }

        async Task<bool> PostMovement(long sourceId, decimal quantity)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var transaction =
                await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            var balance = await StockPosting.ApplyAsync(db, ids[0], locationId,
                productId, quantity, "Sale", sourceId, actorId);
            if (balance is null)
                return false;
            await transaction.CommitAsync();
            return true;
        }

        // Two independent database connections try to sell 70 from an available 90.
        // The guarded SQL UPDATE must let exactly one through.
        var sales = await Task.WhenAll(PostMovement(1001, -70m), PostMovement(1002, -70m));
        Assert.Equal(1, sales.Count(x => x));
        Assert.False(await PostMovement(1001, -70m));
        Assert.False(await PostMovement(1003, -30m));
        Assert.True(await PostMovement(1004, -20m));
        Assert.False(await PostMovement(1005, -1m));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0m, await db.RetailStockBalances
                .Where(x => x.BusinessId == ids[0] && x.LocationId == locationId &&
                    x.ProductId == productId)
                .Select(x => x.Quantity).SingleAsync());
            var movements = await db.RetailStockMovements.AsNoTracking()
                .Where(x => x.BusinessId == ids[0] && x.LocationId == locationId &&
                    x.ProductId == productId).ToListAsync();
            Assert.Equal(2, movements.Count);
            Assert.Equal(-90m, movements.Sum(x => x.QuantityChange));
            Assert.Equal(0m, movements.OrderByDescending(x => x.Id)
                .First().BalanceAfter);
        }

        // This fixture deliberately seeded a balance without an opening ledger entry.
        // Reconciliation must report the missing 90 units, never silently repair them.
        var reconciliationUrl = $"/api/businesses/{ids[0]}/stock/locations/{locationId}/reconciliation/{productId}";
        var reconciliation = await owner.GetFromJsonAsync<JsonElement>(reconciliationUrl);
        Assert.Equal("Mismatch", reconciliation.GetProperty("status").GetString());
        Assert.Equal(0m, reconciliation.GetProperty("recordedQuantity").GetDecimal());
        Assert.Equal(-90m, reconciliation.GetProperty("ledgerQuantity").GetDecimal());
        Assert.Equal(90m, reconciliation.GetProperty("difference").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(reconciliationUrl)).StatusCode);

        var ordersPath = $"/api/businesses/{ids[0]}/purchase-orders";
        var supplier = await Post(owner, $"/api/businesses/{ids[0]}/suppliers",
            new { name = "SQL Purchase Supplier", phone = "9999999988", email = "" });
        Assert.Equal(HttpStatusCode.Created, supplier.StatusCode);
        var supplierId = (await supplier.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();

        var orderRequest = new
        {
            locationId, supplierId,
            requestKey = "sql-purchase-order-20261117",
            lines = new[] { new { productId, quantity = 100m, unitCost = 1m } }
        };
        var orderResponses = await Task.WhenAll(
            Post(owner, ordersPath, orderRequest),
            Post(owner, ordersPath, orderRequest));
        var orderIds = new List<long>();
        foreach (var response in orderResponses)
        {
            Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK,
                await response.Content.ReadAsStringAsync());
            orderIds.Add((await response.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("id").GetInt64());
        }
        Assert.Equal(orderIds[0], orderIds[1]);
        var orderId = orderIds[0];
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.RetailPurchaseOrders.CountAsync(x =>
                x.BusinessId == ids[0] && x.Id == orderId));
        }
        var orderPath = ordersPath + "/" + orderId;
        Assert.Equal(HttpStatusCode.OK,
            (await Post(owner, orderPath + "/approve", new { })).StatusCode);

        var orderData = await owner.GetFromJsonAsync<JsonElement>(orderPath);
        var purchaseLineId = orderData.GetProperty("lines")[0].GetProperty("id").GetInt64();

        async Task<long> DraftReceipt(string requestKey)
        {
            var response = await Post(owner, orderPath + "/receivings", new
            {
                requestKey,
                lines = new[] { new { purchaseOrderLineId = purchaseLineId, quantity = 70m } }
            });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("id").GetInt64();
        }

        var receiptA = await DraftReceipt("sql-receipt-first-20261117");
        var receiptB = await DraftReceipt("sql-receipt-second-20261117");
        var csrf = await owner.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        var csrfToken = csrf.GetProperty("token").GetString()!;
        async Task<HttpResponseMessage> PostReceipt(long receiptId)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                orderPath + "/receivings/" + receiptId + "/post")
            {
                Content = JsonContent.Create(new { })
            };
            request.Headers.Add("X-CSRF-TOKEN", csrfToken);
            return await owner.SendAsync(request);
        }

        var competingReceipts = await Task.WhenAll(
            PostReceipt(receiptA), PostReceipt(receiptB));
        Assert.Equal(1, competingReceipts.Count(x => x.StatusCode == HttpStatusCode.OK));
        var rejected = competingReceipts.Single(x => x.StatusCode != HttpStatusCode.OK);
        Assert.True(rejected.StatusCode == HttpStatusCode.Conflict,
            $"Expected 409; got {(int)rejected.StatusCode}: {await rejected.Content.ReadAsStringAsync()}");

        var finalOrder = await owner.GetFromJsonAsync<JsonElement>(orderPath);
        Assert.Equal(70m, finalOrder.GetProperty("lines")[0]
            .GetProperty("receivedQuantity").GetDecimal());
        Assert.Equal(30m, finalOrder.GetProperty("lines")[0]
            .GetProperty("remainingQuantity").GetDecimal());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(70m, await db.RetailStockBalances
                .Where(x => x.BusinessId == ids[0] && x.LocationId == locationId &&
                    x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(1, await db.RetailStockMovements.CountAsync(x =>
                x.BusinessId == ids[0] && x.ProductId == productId &&
                x.SourceType == "Receiving"));
        }
        var postedReceivingId = competingReceipts[0].StatusCode == HttpStatusCode.OK ? receiptA : receiptB;
        var returnsPath = orderPath + "/receivings/" + postedReceivingId + "/returns";
        var eligible = await owner.GetFromJsonAsync<JsonElement>(returnsPath);
        var receivingLineId = eligible.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var purchaseReturn = new { receivingLineId, quantity = 50m, expectedReturned = 0m,
            requestKey = "sql-purchase-return-20261128-a", reason = "Supplier return" };
        var competingReturns = await Task.WhenAll(Post(owner, returnsPath, purchaseReturn),
            Post(owner, returnsPath, purchaseReturn with { requestKey = "sql-purchase-return-20261128-b" }));
        Assert.Single(competingReturns.Where(x => x.StatusCode == HttpStatusCode.OK));
        Assert.Single(competingReturns.Where(x => x.StatusCode == HttpStatusCode.Conflict));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.RetailPurchaseReturns.CountAsync(x => x.BusinessId == ids[0] && x.ReceivingLineId == receivingLineId));
            Assert.Equal(20m, await db.RetailStockBalances.Where(x => x.BusinessId == ids[0] &&
                x.LocationId == locationId && x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(1, await db.RetailStockMovements.CountAsync(x => x.BusinessId == ids[0] &&
                x.ProductId == productId && x.SourceType == "PurchaseReturn"));
        }

    }


    [Fact]
    [Trait("Database", "SqlServer")]
    public async Task Classified_product_flows_from_purchase_to_stock_and_cash_sale()
    {
        var connectionString = Environment.GetEnvironmentVariable("SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString)) return;

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("RetailAcceptance");
            builder.UseSetting("ConnectionStrings:Default", connectionString);
            builder.UseSetting("RetailAcceptance:Enabled", "true");
            builder.UseSetting("Payments:Enabled", "false");
            builder.UseSetting("Payments:AllowLive", "false");
            builder.UseSetting("Razorpay:Mode", "Test");
            builder.UseSetting("RetailCashRegister:ClosingEnabled", "true");
            builder.UseSetting("RetailReturns:PostingEnabled", "true");
            builder.UseSetting("RetailSales:AlternateUnitsEnabled", "true");
            builder.UseSetting("RetailExchanges:PostingEnabled", "true");
            builder.UseSetting("RetailCashRegister:OpeningEnabled", "true");
            builder.UseSetting("RetailCashRegister:LinkingEnabled", "true");
            builder.UseSetting("RetailCredit:PostingEnabled", "true");
            builder.UseSetting("RetailCredit:CollectionsEnabled", "true");
            builder.UseSetting("RetailCredit:ReturnsEnabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
            });
        });
        var clientOptions = new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") };
        using var owner = factory.CreateClient(clientOptions);
        using var cashier = factory.CreateClient(clientOptions);
        using var manager = factory.CreateClient(clientOptions);
        using var stranger = factory.CreateClient(clientOptions);
        // Only test fixtures: apply reviewed migrations explicitly, as required by the acceptance host.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.MigrateAsync();
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
            foreach (var email in new[] { "sql-retail-flow-owner@example.test", "sql-retail-flow-cashier@example.test",
                "sql-retail-flow-stranger@example.test", "sql-retail-flow-manager@example.test" })
            {
                var created = await users.CreateAsync(new AppUser { UserName = email, Email = email,
                    EmailConfirmed = true }, "TestPassword123!");
                Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
            }
        }
        Assert.False((await owner.GetFromJsonAsync<JsonElement>("/api/auth/options")).GetProperty("canRegister").GetBoolean());
        foreach (var (client, email) in new[] { (owner, "sql-retail-flow-owner@example.test"),
            (cashier, "sql-retail-flow-cashier@example.test"), (stranger, "sql-retail-flow-stranger@example.test"),
            (manager, "sql-retail-flow-manager@example.test") })
        {
            using var login = await Post(client, "/api/auth/login", new { email, password = "TestPassword123!" });
            Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
            Assert.Contains(login.Headers.GetValues("Set-Cookie"), cookie =>
                cookie.StartsWith("BusinessSaas.Auth=", StringComparison.Ordinal) &&
                cookie.Contains("; secure", StringComparison.OrdinalIgnoreCase));
        }

        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner,
            "SQL Retail Flow", "sql-retail-flow-20261124");
        long locationId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            locationId = await db.BusinessLocations.Where(x => x.BusinessId == businessId)
                .Select(x => x.Id).SingleAsync();
            var cashierId = await db.Users.Where(x => x.Email == "sql-retail-flow-cashier@example.test")
                .Select(x => x.Id).SingleAsync();
            db.BusinessUsers.Add(new BusinessUser
            {
                BusinessId = businessId, UserId = cashierId, RoleCode = "Cashier"
            });
            var managerId = await db.Users.Where(x => x.Email == "sql-retail-flow-manager@example.test")
                .Select(x => x.Id).SingleAsync();
            db.BusinessUsers.Add(new BusinessUser
            {
                BusinessId = businessId, UserId = managerId, RoleCode = "Manager"
            });
            await db.SaveChangesAsync();
            await BusinessFixtures.AssignPrimaryStaffLocationsAsync(db);
        }

        async Task<long> Created(string path, object body)
        {
            using var response = await Post(owner, path, body);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        }

        var prefix = $"/api/businesses/{businessId}";
        var groupId = await Created(prefix + "/categories", new { name = "SQL Garments" });
        var subgroupId = await Created(prefix + "/categories",
            new { name = "SQL Menswear", parentId = groupId });
        var categoryId = await Created(prefix + "/categories",
            new { name = "SQL Shirts", parentId = subgroupId });
        var brandId = await Created(prefix + "/brands", new { name = "SQL Test Brand" });
        var unitId = await Created(prefix + "/units",
            new { name = "Test Pieces", code = "SQPCS" });
        var productId = await Created(prefix + "/products", new
        {
            name = "SQL Blue Shirt", sku = "SQL-BLUE-SHIRT", barcode = "890000010001", categoryId, brandId, unitId,
            salePrice = 80m, taxClassification = ""
        });

        var byGroup = await owner.GetFromJsonAsync<JsonElement>(
            prefix + "/products?categoryId=" + groupId);
        Assert.Contains(byGroup.GetProperty("items").EnumerateArray(),
            x => x.GetProperty("id").GetInt64() == productId);
        var product = await owner.GetFromJsonAsync<JsonElement>(prefix + "/products/" + productId);
        Assert.Equal(brandId, product.GetProperty("brandId").GetInt64());
        Assert.Equal(categoryId, product.GetProperty("categoryId").GetInt64());

        var supplierId = await Created(prefix + "/suppliers",
            new { name = "SQL Retail Supplier", phone = "9999999981", email = "" });
        var orderId = await Created(prefix + "/purchase-orders", new
        {
            locationId, supplierId, requestKey = "sql-flow-purchase-20261124",
            lines = new[] { new { productId, quantity = 1.250m, unitCost = 40m } }
        });
        var orderPath = prefix + "/purchase-orders/" + orderId;
        Assert.Equal(HttpStatusCode.OK,
            (await Post(owner, orderPath + "/approve", new { })).StatusCode);
        var order = await owner.GetFromJsonAsync<JsonElement>(orderPath);
        var orderLineId = order.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var receivingId = await Created(orderPath + "/receivings", new
        {
            requestKey = "sql-flow-receiving-20261124",
            lines = new[] { new { purchaseOrderLineId = orderLineId, quantity = 1.250m } }
        });
        var postPath = orderPath + "/receivings/" + receivingId + "/post";
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, postPath, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, postPath, new { })).StatusCode);

        var stockPath = prefix + "/stock/locations/" + locationId;
        var stock = await owner.GetFromJsonAsync<JsonElement>(stockPath + "?search=SQL-BLUE-SHIRT");
        Assert.Equal(1.250m, stock.GetProperty("items")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal("SQPCS", stock.GetProperty("items")[0].GetProperty("unitCode").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(stockPath)).StatusCode);

        var cashierCatalog = await cashier.GetFromJsonAsync<JsonElement>(
            prefix + "/cash-sales/products?locationId=" + locationId + "&search=SQL-BLUE-SHIRT");
        Assert.Equal(productId, cashierCatalog[0].GetProperty("id").GetInt64());
        var exactPath = prefix + "/cash-sales/products?locationId=" + locationId + "&exact=true&search=";
        var exactSku = await cashier.GetFromJsonAsync<JsonElement>(exactPath + "sql-blue-shirt");
        Assert.Equal(1, exactSku.GetArrayLength());
        Assert.Equal(productId, exactSku[0].GetProperty("id").GetInt64());
        Assert.Equal(1.250m, exactSku[0].GetProperty("available").GetDecimal());
        Assert.Equal("SQPCS", exactSku[0].GetProperty("unitCode").GetString());
        var exactBarcode = await cashier.GetFromJsonAsync<JsonElement>(exactPath + "890000010001");
        Assert.Equal(1, exactBarcode.GetArrayLength());
        Assert.Equal(productId, exactBarcode[0].GetProperty("id").GetInt64());
        Assert.Equal(0, (await cashier.GetFromJsonAsync<JsonElement>(exactPath + "SQL-BLUE")).GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await cashier.GetAsync(exactPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(exactPath + "890000010001")).StatusCode);
        var ambiguousId = await Created(prefix + "/products", new
        {
            name = "SQL Code Collision", sku = "890000010001",
            categoryId, brandId, unitId, salePrice = 10m, taxClassification = ""
        });
        var ambiguous = await cashier.GetFromJsonAsync<JsonElement>(exactPath + "890000010001");
        Assert.Equal(2, ambiguous.GetArrayLength());
        Assert.Contains(ambiguous.EnumerateArray(), x => x.GetProperty("id").GetInt64() == productId);
        Assert.Contains(ambiguous.EnumerateArray(), x => x.GetProperty("id").GetInt64() == ambiguousId);
        var receiptSettingsPath = prefix + "/receipt-settings";
        var initialReceiptSettings = await owner.GetFromJsonAsync<JsonElement>(receiptSettingsPath);
        var logo = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j2ZsAAAAASUVORK5CYII=");
        var receiptSettings = new {
            paperSize = "A4", showTime = true, showUnitPrice = true,
            showCashReceived = true, showChange = true, showFooter = true,
            footerText = "Thank you", expectedRevision = initialReceiptSettings.GetProperty("revision").GetInt32(),
            reason = "Verify receipt logo preferences", logo, showLogo = true, printCopies = 2, autoOpen = true,
            legalName = "", address = "", phone = "", email = ""
        };
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(receiptSettingsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(stranger, receiptSettingsPath, receiptSettings)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, receiptSettingsPath, receiptSettings with { printCopies = 6 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, receiptSettingsPath, receiptSettings with { logo = new byte[50] })).StatusCode);
        using var settingsSaved = await Put(owner, receiptSettingsPath, receiptSettings);
        Assert.Equal(HttpStatusCode.OK, settingsSaved.StatusCode);
        var settingsBody = await settingsSaved.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(settingsBody.GetProperty("unchanged").GetBoolean());
        Assert.Equal(2, settingsBody.GetProperty("settings").GetProperty("printCopies").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, receiptSettingsPath, receiptSettings)).StatusCode);
        var savedReceiptSettings = await owner.GetFromJsonAsync<JsonElement>(receiptSettingsPath);
        Assert.Equal(2, savedReceiptSettings.GetProperty("printCopies").GetInt32());
        Assert.True(savedReceiptSettings.GetProperty("autoOpen").GetBoolean());
        Assert.Equal(Convert.ToBase64String(logo), savedReceiptSettings.GetProperty("logo").GetString());

        using var unchangedSettings = await Put(owner, receiptSettingsPath, receiptSettings with {
            expectedRevision = savedReceiptSettings.GetProperty("revision").GetInt32()
        });
        Assert.Equal(HttpStatusCode.OK, unchangedSettings.StatusCode);
        var unchangedBody = await unchangedSettings.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(unchangedBody.GetProperty("unchanged").GetBoolean());
        Assert.Equal(savedReceiptSettings.GetProperty("revision").GetInt32(),
            unchangedBody.GetProperty("settings").GetProperty("revision").GetInt32());

        var saleRequest = new
        {
            locationId, requestKey = "sql-flow-cash-sale-20261124", tendered = 35m,
            lines = new[] { new { productId, quantity = 0.375m, expectedUnitPrice = 80m } }
        };
        using (var withoutRegister = await Post(cashier, prefix + "/cash-sales", saleRequest))
        {
            Assert.Equal(HttpStatusCode.Conflict, withoutRegister.StatusCode);
            Assert.Equal("REGISTER_REQUIRED", (await withoutRegister.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("code").GetString());
        }
        async Task<long> OpenRegister(HttpClient client, string key)
        {
            using var response = await Post(client, prefix + "/cash-register/open",
                new { locationId, requestKey = key, openingCash = 100m });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        }
        var cashierRegisterId = await OpenRegister(cashier, "sql-retail-flow-cashier-register");
        var ownerRegisterId = await OpenRegister(owner, "sql-retail-flow-owner-register");
        var saleResponse = await Post(cashier, prefix + "/cash-sales", saleRequest);
        Assert.Equal(HttpStatusCode.OK, saleResponse.StatusCode);
        var saleTiming = Assert.Single(saleResponse.Headers.GetValues("Server-Timing"));
        foreach (var phase in new[] { "sale-validate", "sale-save", "sale-stock", "sale-commit" })
            Assert.Contains(phase + ";dur=", saleTiming);
        Console.WriteLine("SQL synthetic cash checkout: " + saleTiming);
        var sale = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(30m, sale.GetProperty("total").GetDecimal());
        Assert.Equal("SQL Retail Flow", sale.GetProperty("businessName").GetString());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal("StockManaged", await db.Businesses.Where(x => x.Id == businessId)
                .Select(x => x.DefaultInventoryMode).SingleAsync());
            Assert.Equal("StockManaged", await db.RetailProducts.Where(x => x.Id == productId && x.BusinessId == businessId)
                .Select(x => x.InventoryMode).SingleAsync());
            var postedId = sale.GetProperty("id").GetInt64();
            Assert.Equal("StockManaged", await db.Set<RetailCashSaleLine>()
                .Where(x => x.SaleId == postedId && x.ProductId == productId)
                .Select(x => x.InventoryMode).SingleAsync());
        }
        string RegisterSummary(long id) => prefix + "/cash-register/" + id + "/summary?locationId=" + locationId;
        var firstSummary = await owner.GetFromJsonAsync<JsonElement>(RegisterSummary(cashierRegisterId));
        Assert.Equal(100m, firstSummary.GetProperty("openingCash").GetDecimal());
        Assert.Equal(30m, firstSummary.GetProperty("cashSales").GetDecimal());
        Assert.Equal(130m, firstSummary.GetProperty("expectedCash").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(RegisterSummary(cashierRegisterId))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(RegisterSummary(cashierRegisterId))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(RegisterSummary(long.MaxValue))).StatusCode);
        var originalLine = sale.GetProperty("lines")[0];
        Assert.Equal(0.375m, originalLine.GetProperty("quantity").GetDecimal());
        Assert.Equal(30m, originalLine.GetProperty("lineTotal").GetDecimal());
        Assert.Equal("SQL-BLUE-SHIRT", originalLine.GetProperty("productSku").GetString());
        Assert.Equal("SQPCS", originalLine.GetProperty("unitCode").GetString());
        var originalReceiptPath = prefix + "/cash-sales/business-receipts/" +
            sale.GetProperty("id").GetInt64() + "?locationId=" + locationId;
        var originalReceipt = await owner.GetFromJsonAsync<JsonElement>(originalReceiptPath);
        Assert.Equal(30m, originalReceipt.GetProperty("lines")[0].GetProperty("lineTotal").GetDecimal());
        Assert.False(string.IsNullOrWhiteSpace(originalReceipt.GetProperty("locationName").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(originalReceiptPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(originalReceiptPath)).StatusCode);
        var estimatePath = prefix + "/cash-sales/business-receipts/" +
            sale.GetProperty("id").GetInt64() + "/return-estimate";
        var lineId = originalLine.GetProperty("id").GetInt64();
        object Estimate(decimal quantity) => new { locationId, lines = new[] { new { lineId, quantity } } };
        using var partialEstimate = await Post(owner, estimatePath, Estimate(0.125m));
        Assert.Equal(HttpStatusCode.OK, partialEstimate.StatusCode);
        var partialBody = await partialEstimate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(10m, partialBody.GetProperty("total").GetDecimal());
        Assert.True(partialBody.GetProperty("canPost").GetBoolean());
        using var fullEstimate = await Post(owner, estimatePath, Estimate(0.375m));
        Assert.Equal(HttpStatusCode.OK, fullEstimate.StatusCode);
        Assert.Equal(30m, (await fullEstimate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, estimatePath, Estimate(0.376m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, estimatePath, Estimate(0.0001m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, estimatePath, new { locationId,
            lines = new[] { new { lineId, quantity = 0.125m }, new { lineId, quantity = 0.125m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cashier, estimatePath, Estimate(0.125m))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, estimatePath, Estimate(0.125m))).StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(sale.GetProperty("timeZoneId").GetString()));
        var saleRetry = await Post(cashier, prefix + "/cash-sales", saleRequest);
        Assert.Equal(HttpStatusCode.OK, saleRetry.StatusCode);
        Assert.StartsWith("sale-replay;dur=", Assert.Single(saleRetry.Headers.GetValues("Server-Timing")));
        Assert.Equal(sale.GetProperty("id").GetInt64(),
            (await saleRetry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound,
            (await stranger.GetAsync(prefix + "/cash-sales/receipts?locationId=" + locationId)).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0.875m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                    x.ProductId == productId)
                .Select(x => x.Quantity).SingleAsync());
            var movements = await db.RetailStockMovements.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                    x.ProductId == productId)
                .OrderBy(x => x.Id).Select(x => x.QuantityChange).ToListAsync();
            Assert.Equal(new[] { 1.250m, -0.375m }, movements);
        }

        Assert.Equal(HttpStatusCode.OK, (await Put(owner, receiptSettingsPath, receiptSettings with {
            expectedRevision = savedReceiptSettings.GetProperty("revision").GetInt32(),
            logo = Array.Empty<byte>(), showLogo = false
        })).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var historical = await db.RetailCashSales.AsNoTracking().SingleAsync(x =>
                x.Id == sale.GetProperty("id").GetInt64() && x.BusinessId == businessId);
            Assert.Equal(logo, historical.MerchantLogo);
            Assert.Null(await db.Businesses.Where(x => x.Id == businessId).Select(x => x.ReceiptLogo).SingleAsync());
        }

        // SQL Server rollback: a later out-of-stock line must not commit an earlier
        // line's deduction, a receipt, or any cash-sale movement.
        var unavailableId = await Created(prefix + "/products", new
        {
            name = "SQL Unstocked Item", sku = "SQL-UNSTOCKED-ITEM",
            categoryId, brandId, unitId, salePrice = 10m, taxClassification = ""
        });
        var atomicBasket = new
        {
            locationId, requestKey = "sql-flow-atomic-basket-20261124", tendered = 100m,
            lines = new[] {
                new { productId, quantity = 0.250m, expectedUnitPrice = 80m },
                new { productId = unavailableId, quantity = 1m, expectedUnitPrice = 10m }
            }
        };
        using (var rejected = await Post(cashier, prefix + "/cash-sales", atomicBasket))
        {
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            var error = await rejected.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("CASH_SALE_BASKET_CHANGED", error.GetProperty("code").GetString());
            Assert.Equal(unavailableId, error.GetProperty("productId").GetInt64());
        }
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0.875m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                    x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            Assert.False(await db.RetailCashSales.AsNoTracking()
                .AnyAsync(x => x.BusinessId == businessId &&
                    x.RequestKey == atomicBasket.requestKey));
            Assert.Single(await db.RetailStockMovements.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.ProductId == productId &&
                    x.SourceType == "CashSaleLine").ToListAsync());
        }

        Assert.Equal(HttpStatusCode.Created,
            (await Post(owner, stockPath + "/opening",
                new { productId = unavailableId, quantity = 3m })).StatusCode);
        using var recoveredBasket = await Post(cashier, prefix + "/cash-sales", atomicBasket);
        Assert.Equal(HttpStatusCode.OK, recoveredBasket.StatusCode);
        var recoveredSale = await recoveredBasket.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(30m, recoveredSale.GetProperty("total").GetDecimal());
        using var repeatedBasket = await Post(cashier, prefix + "/cash-sales", atomicBasket);
        Assert.Equal(HttpStatusCode.OK, repeatedBasket.StatusCode);
        Assert.Equal(recoveredSale.GetProperty("id").GetInt64(),
            (await repeatedBasket.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("id").GetInt64());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0.625m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                    x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(2m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                    x.ProductId == unavailableId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(1, await db.RetailCashSales.AsNoTracking().CountAsync(x =>
                x.BusinessId == businessId && x.RequestKey == atomicBasket.requestKey));
            // One prior sale movement, plus exactly two from the recovered basket.
            Assert.Equal(3, await db.RetailStockMovements.AsNoTracking().CountAsync(x =>
                x.BusinessId == businessId && x.SourceType == "CashSaleLine" &&
                (x.ProductId == productId || x.ProductId == unavailableId)));
        }

        // Two simultaneous cash checkouts must not sell the same final unit twice.
        // This exercises the HTTP cash posting transaction, not just StockPosting directly.
        var lastUnitId = await Created(prefix + "/products", new
        {
            name = "SQL Last Stock Unit", sku = "SQL-LAST-STOCK",
            categoryId, brandId, unitId, salePrice = 20m, taxClassification = ""
        });
        using (var opening = await Post(owner, stockPath + "/opening",
            new { productId = lastUnitId, quantity = 1m }))
            Assert.Equal(HttpStatusCode.Created, opening.StatusCode);

        object RaceRequest(string requestKey) => new
        {
            locationId, requestKey, tendered = 20m,
            lines = new[] { new { productId = lastUnitId,
                quantity = 1m, expectedUnitPrice = 20m } }
        };
        const string firstKey = "sql-cash-race-first-20261124";
        const string secondKey = "sql-cash-race-second-20261124";
        var raceResponses = await Task.WhenAll(
            Post(cashier, prefix + "/cash-sales", RaceRequest(firstKey)),
            Post(cashier, prefix + "/cash-sales", RaceRequest(secondKey)));
        using var firstRace = raceResponses[0];
        using var secondRace = raceResponses[1];
        var successes = raceResponses.Where(r => r.StatusCode == HttpStatusCode.OK).ToArray();
        Assert.Single(successes);
        var raceRejected = raceResponses.Single(r => r.StatusCode != HttpStatusCode.OK);
        Assert.True(raceRejected.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict,
            $"Concurrent checkout must reject the oversell; status {(int)raceRejected.StatusCode}: " +
            await raceRejected.Content.ReadAsStringAsync());

        var winningKey = firstRace.StatusCode == HttpStatusCode.OK ? firstKey : secondKey;
        var successfulSale = await successes[0].Content.ReadFromJsonAsync<JsonElement>();
        using var replay = await Post(cashier, prefix + "/cash-sales", RaceRequest(winningKey));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(successfulSale.GetProperty("id").GetInt64(),
            (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                    x.ProductId == lastUnitId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(1, await db.RetailCashSales.AsNoTracking().CountAsync(x =>
                x.BusinessId == businessId && x.Lines.Any(l => l.ProductId == lastUnitId)));
            Assert.Equal(1, await db.RetailStockMovements.AsNoTracking().CountAsync(x =>
                x.BusinessId == businessId && x.ProductId == lastUnitId &&
                x.SourceType == "CashSaleLine"));
        }

        // Two identical requests racing must have one durable outcome. A concurrent
        // HTTP response may be OK or a retriable conflict, but never a second sale.
        var retriedId = await Created(prefix + "/products", new
        {
            name = "SQL Idempotent Checkout", sku = "SQL-RETRY-UNIT",
            categoryId, brandId, unitId, salePrice = 15m, taxClassification = ""
        });
        using (var opening = await Post(owner, stockPath + "/opening",
            new { productId = retriedId, quantity = 2m }))
            Assert.Equal(HttpStatusCode.Created, opening.StatusCode);

        const string sharedKey = "sql-same-key-concurrent-20261124";
        var identicalCheckout = new
        {
            locationId, requestKey = sharedKey, tendered = 15m,
            lines = new[] { new { productId = retriedId,
                quantity = 1m, expectedUnitPrice = 15m } }
        };
        var duplicateRequests = await Task.WhenAll(
            Post(cashier, prefix + "/cash-sales", identicalCheckout),
            Post(cashier, prefix + "/cash-sales", identicalCheckout));
        using var duplicateA = duplicateRequests[0];
        using var duplicateB = duplicateRequests[1];
        Assert.Contains(duplicateRequests, response => response.StatusCode == HttpStatusCode.OK);
        foreach (var response in duplicateRequests)
            Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict,
                $"Same-key checkout returned {(int)response.StatusCode}: " +
                await response.Content.ReadAsStringAsync());

        var outcome = await cashier.GetFromJsonAsync<JsonElement>(
            prefix + "/cash-sales/receipt?locationId=" + locationId +
            "&requestKey=" + sharedKey);
        var saleId = outcome.GetProperty("id").GetInt64();
        Assert.Equal(15m, outcome.GetProperty("total").GetDecimal());
        foreach (var response in duplicateRequests.Where(x => x.StatusCode == HttpStatusCode.OK))
            Assert.Equal(saleId, (await response.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("id").GetInt64());
        using var finalReplay = await Post(cashier, prefix + "/cash-sales", identicalCheckout);
        Assert.Equal(HttpStatusCode.OK, finalReplay.StatusCode);
        Assert.Equal(saleId, (await finalReplay.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                    x.ProductId == retriedId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(1, await db.RetailCashSales.AsNoTracking().CountAsync(x =>
                x.BusinessId == businessId && x.CashierId != 0 &&
                x.RequestKey == sharedKey));
            Assert.Equal(1, await db.RetailStockMovements.AsNoTracking().CountAsync(x =>
                x.BusinessId == businessId && x.ProductId == retriedId &&
                x.SourceType == "CashSaleLine"));
        }

        // SQL Server migration + Owner policy + idempotent historical retry.
        var billingSettingsPath = prefix + "/billing-settings";
        var defaultSettings = await owner.GetFromJsonAsync<JsonElement>(billingSettingsPath);
        Assert.True(defaultSettings.GetProperty("cashSalesEnabled").GetBoolean());
        Assert.True(defaultSettings.GetProperty("creditAvailable").GetBoolean());
        Assert.False(defaultSettings.GetProperty("creditSalesEnabled").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, billingSettingsPath,
            new { cashSalesEnabled = true, creditSalesEnabled = true,
                expectedRevision = 99, reason = "Stale revision cannot enable credit" })).StatusCode);
        using var disabledSettings = await Put(owner, billingSettingsPath, new {
            cashSalesEnabled = false, creditSalesEnabled = false, expectedRevision = 0,
            reason = "Pause cash checkout during register verification"
        });
        Assert.Equal(HttpStatusCode.OK, disabledSettings.StatusCode);
        var deniedKey = new {
            locationId, requestKey = "sql-business-cash-paused-20261124", tendered = 15m,
            lines = new[] { new { productId = retriedId,
                quantity = 1m, expectedUnitPrice = 15m } }
        };
        using var deniedCheckout = await Post(cashier, prefix + "/cash-sales", deniedKey);
        Assert.Equal(HttpStatusCode.Conflict, deniedCheckout.StatusCode);
        Assert.Equal("CASH_SALES_DISABLED", (await deniedCheckout.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());
        using var originalReplayAfterDisable = await Post(cashier, prefix + "/cash-sales", identicalCheckout);
        Assert.Equal(HttpStatusCode.OK, originalReplayAfterDisable.StatusCode);
        Assert.Equal(saleId, (await originalReplayAfterDisable.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                    x.ProductId == retriedId).Select(x => x.Quantity).SingleAsync());
            Assert.False(await db.RetailCashSales.AsNoTracking().AnyAsync(x =>
                x.BusinessId == businessId && x.RequestKey == deniedKey.requestKey));
            Assert.Single(await db.PlatformAuditEvents.AsNoTracking()
                .Where(x => x.TargetType == "Business" && x.TargetId == businessId &&
                    x.Action == "Business.BillingSettingsChanged").ToListAsync());
        }
        using var enabledSettings = await Put(owner, billingSettingsPath, new {
            cashSalesEnabled = true, creditSalesEnabled = false, expectedRevision = 1,
            reason = "Resume verified cash checkout after store check"
        });
        Assert.Equal(HttpStatusCode.OK, enabledSettings.StatusCode);
        using var resumedCheckout = await Post(cashier, prefix + "/cash-sales", deniedKey);
        Assert.Equal(HttpStatusCode.OK, resumedCheckout.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                    x.ProductId == retriedId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(2, await db.PlatformAuditEvents.AsNoTracking().CountAsync(x =>
                x.TargetType == "Business" && x.TargetId == businessId &&
                x.Action == "Business.BillingSettingsChanged"));
        }
        // Return only after all original sale assertions have completed.
        var returnPath = prefix + "/cash-sales/business-receipts/" +
            sale.GetProperty("id").GetInt64() + "/returns";
        var request = new { locationId, requestKey = "sql-return-partial-20261125",
            reason = "Customer returned goods", expectedRefund = 10m, cashRefundConfirmed = true,
            lines = new[] { new { lineId, quantity = 0.125m, restock = true } } };
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cashier, returnPath, request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, returnPath, request)).StatusCode);
        DateTime refundTrialEnd;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var subscription = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == businessId);
            refundTrialEnd = subscription.TrialEndsAtUtc;
            subscription.TrialEndsAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        try
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Post(owner, returnPath, request)).StatusCode);
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.RetailCashReturns.AnyAsync(x =>
                x.BusinessId == businessId && x.RequestKey == request.requestKey));
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var subscription = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == businessId);
            subscription.TrialEndsAtUtc = refundTrialEnd;
            await db.SaveChangesAsync();
        }
        using var returned = await Post(owner, returnPath, request);
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        var returnedBody = await returned.Content.ReadFromJsonAsync<JsonElement>();
        using var replayReturn = await Post(owner, returnPath, request);
        Assert.Equal(HttpStatusCode.OK, replayReturn.StatusCode);
        Assert.Equal(returnedBody.GetProperty("id").GetInt64(),
            (await replayReturn.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, returnPath, request with {
            requestKey = "sql-return-excess-20261125", expectedRefund = 30m,
            lines = new[] { new { lineId, quantity = 0.375m, restock = true } }
        })).StatusCode);
        var historyPath = returnPath + "?locationId=" + locationId;
        var history = await owner.GetFromJsonAsync<JsonElement>(historyPath);
        Assert.Equal(returnedBody.GetProperty("id").GetInt64(), history.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.False(history.GetProperty("hasMore").GetBoolean());
        var recovered = await owner.GetFromJsonAsync<JsonElement>(historyPath + "&requestKey=" + request.requestKey);
        Assert.Equal(10m, recovered.GetProperty("items")[0].GetProperty("total").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(historyPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(historyPath)).StatusCode);
        var returnRegisterPath = prefix + "/cash-sales/business-returns?locationId=0";
        var returnRegister = await owner.GetFromJsonAsync<JsonElement>(returnRegisterPath);
        Assert.Equal(1, returnRegister.GetProperty("total").GetInt32());
        Assert.Equal(10m, returnRegister.GetProperty("totals")[0].GetProperty("refundTotal").GetDecimal());
        Assert.Equal(sale.GetProperty("id").GetInt64(), returnRegister.GetProperty("items")[0].GetProperty("saleId").GetInt64());
        Assert.True(returnRegister.GetProperty("items")[0].GetProperty("lines")[0].GetProperty("restock").GetBoolean());
        Assert.Equal(0.125m, returnRegister.GetProperty("items")[0].GetProperty("lines")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(returnRegisterPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(returnRegisterPath)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync(returnRegisterPath + "&fromDate=2026-12-01&toDate=2026-11-01")).StatusCode);
        var partialDetail = await owner.GetFromJsonAsync<JsonElement>(originalReceiptPath);
        Assert.Equal(0.125m, partialDetail.GetProperty("lines")[0].GetProperty("returnedQuantity").GetDecimal());
        Assert.Equal(0.250m, partialDetail.GetProperty("lines")[0].GetProperty("remainingQuantity").GetDecimal());
        Assert.Equal(20m, partialDetail.GetProperty("lines")[0].GetProperty("remainingAmount").GetDecimal());
        using var remainingEstimate = await Post(owner, estimatePath, Estimate(0.250m));
        Assert.Equal(HttpStatusCode.OK, remainingEstimate.StatusCode);
        Assert.Equal(20m, (await remainingEstimate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetDecimal());
        async Task<(int Sales, int Returns, int Movements, decimal SalesTotal, decimal ReturnsTotal)> ExchangeBaseline()
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sales = db.RetailCashSales.Where(x => x.BusinessId == businessId);
            var returns = db.RetailCashReturns.Where(x => x.BusinessId == businessId);
            return (await sales.CountAsync(), await returns.CountAsync(),
                await db.RetailStockMovements.CountAsync(x => x.BusinessId == businessId),
                await sales.SumAsync(x => x.Total), await returns.SumAsync(x => x.Total));
        }

        var beforeExchange = await ExchangeBaseline();
        var exchangePath = returnPath.Replace("/returns", "/exchange-estimate");
        var exchange = new {
            locationId,
            returns = new[] { new { lineId, quantity = 0.250m, restock = true } },
            replacements = new[] { new { productId = unavailableId, quantity = 1m, expectedUnitPrice = 10m } }
        };
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cashier, exchangePath, exchange)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, exchangePath, exchange)).StatusCode);
        using var exchangeResponse = await Post(owner, exchangePath, exchange);
        Assert.Equal(HttpStatusCode.OK, exchangeResponse.StatusCode);
        var quote = await exchangeResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(20m, quote.GetProperty("returnTotal").GetDecimal());
        Assert.Equal(10m, quote.GetProperty("replacementTotal").GetDecimal());
        Assert.Equal(-10m, quote.GetProperty("difference").GetDecimal());
        Assert.Equal("Refund", quote.GetProperty("settlement").GetString());
        Assert.True(quote.GetProperty("canPost").GetBoolean());
        foreach (var (qty, difference, settlement) in new[] { (2m, 0m, "Even"), (1.5m, -5m, "Refund") })
        {
            using var otherQuote = await Post(owner, exchangePath, exchange with {
                replacements = new[] { new { productId = unavailableId, quantity = qty, expectedUnitPrice = 10m } }
            });
            Assert.Equal(HttpStatusCode.OK, otherQuote.StatusCode);
            var body = await otherQuote.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(difference, body.GetProperty("difference").GetDecimal());
            Assert.Equal(settlement, body.GetProperty("settlement").GetString());
        }
        using var collectQuote = await Post(owner, exchangePath, exchange with {
            returns = new[] { new { lineId, quantity = 0.125m, restock = true } },
            replacements = new[] { new { productId = unavailableId, quantity = 2m, expectedUnitPrice = 10m } }
        });
        Assert.Equal(HttpStatusCode.OK, collectQuote.StatusCode);
        var collectBody = await collectQuote.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(10m, collectBody.GetProperty("difference").GetDecimal());
        Assert.Equal("Collect", collectBody.GetProperty("settlement").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, exchangePath, exchange with {
            replacements = new[] { new { productId = unavailableId, quantity = 3m, expectedUnitPrice = 10m } }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, exchangePath, exchange with {
            replacements = new[] { new { productId = unavailableId, quantity = 1m, expectedUnitPrice = 11m } }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, exchangePath, exchange with {
            returns = new[] { new { lineId, quantity = 0.375m, restock = true } }
        })).StatusCode);
        // The same product can use returned sellable stock, but damaged goods
        // must not increase the replacement quantity available to the customer.
        var sameProduct = exchange with {
            replacements = new[] { new { productId, quantity = 1m, expectedUnitPrice = 80m } }
        };
        using var sameProductQuote = await Post(owner, exchangePath, sameProduct);
        Assert.Equal(HttpStatusCode.OK, sameProductQuote.StatusCode);
        var sameProductBody = await sameProductQuote.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(20m, sameProductBody.GetProperty("returnTotal").GetDecimal());
        Assert.Equal(80m, sameProductBody.GetProperty("replacementTotal").GetDecimal());
        Assert.Equal(60m, sameProductBody.GetProperty("difference").GetDecimal());
        Assert.True(sameProductBody.GetProperty("canPost").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, exchangePath, sameProduct with {
            returns = new[] { new { lineId, quantity = 0.250m, restock = false } }
        })).StatusCode);
        Assert.Equal(beforeExchange, await ExchangeBaseline());
        using (var exchangeScope = factory.Services.CreateScope())
        {
            var exchangeDb = exchangeScope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await exchangeDb.RetailCashReturns.CountAsync(x => x.SaleId == sale.GetProperty("id").GetInt64()));
            Assert.Equal(2m, await exchangeDb.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == unavailableId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(0.750m, await exchangeDb.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
        }
        using var remainder = await Post(owner, returnPath, request with {
            requestKey = "sql-return-final-20261125", expectedRefund = 20m,
            lines = new[] { new { lineId, quantity = 0.250m, restock = false } }
        });
        Assert.Equal(HttpStatusCode.OK, remainder.StatusCode);
        var completeRegister = await owner.GetFromJsonAsync<JsonElement>(returnRegisterPath);
        Assert.Equal(2, completeRegister.GetProperty("total").GetInt32());
        Assert.Equal(30m, completeRegister.GetProperty("totals")[0].GetProperty("refundTotal").GetDecimal());
        Assert.False(completeRegister.GetProperty("items")[0].GetProperty("lines")[0].GetProperty("restock").GetBoolean());
        var fullDetail = await owner.GetFromJsonAsync<JsonElement>(originalReceiptPath);
        Assert.Equal(0m, fullDetail.GetProperty("lines")[0].GetProperty("remainingQuantity").GetDecimal());
        Assert.Equal(0m, fullDetail.GetProperty("lines")[0].GetProperty("remainingAmount").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, estimatePath, Estimate(0.001m))).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(30m, await db.RetailCashReturns.Where(x => x.SaleId == sale.GetProperty("id").GetInt64()).SumAsync(x => x.Total));
            Assert.Equal(2, await db.RetailCashReturns.CountAsync(x => x.SaleId == sale.GetProperty("id").GetInt64()));
            Assert.False(await db.RetailCashReturns.AnyAsync(x => x.SaleId == sale.GetProperty("id").GetInt64() &&
                (x.ReplacementSaleId != null || x.NetCashSettlement != null)));
            Assert.Equal(0.750m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            Assert.Single(await db.RetailStockMovements.Where(x => x.BusinessId == businessId &&
                x.ProductId == productId && x.SourceType == "CashReturnLine").ToListAsync());
        }
        // Two competing returns of one original line must produce exactly one compensating transaction.
        var finalSale = await resumedCheckout.Content.ReadFromJsonAsync<JsonElement>();
        var raceSaleId = finalSale.GetProperty("id").GetInt64();
        var raceLineId = finalSale.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var raceReturnPath = prefix + "/cash-sales/business-receipts/" + raceSaleId + "/returns";
        var returnRace = request with { expectedRefund = 15m,
            lines = new[] { new { lineId = raceLineId, quantity = 1m, restock = true } } };
        var returnResponses = await Task.WhenAll(
            Post(owner, raceReturnPath, returnRace with { requestKey = "sql-return-race-a-20261125" }),
            Post(owner, raceReturnPath, returnRace with { requestKey = "sql-return-race-b-20261125" }));
        using var returnA = returnResponses[0];
        using var returnB = returnResponses[1];
        Assert.Single(returnResponses.Where(x => x.StatusCode == HttpStatusCode.OK));
        Assert.Single(returnResponses.Where(x => x.StatusCode == HttpStatusCode.Conflict));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.RetailCashReturns.CountAsync(x => x.SaleId == raceSaleId));
            Assert.Equal(1m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == retriedId).Select(x => x.Quantity).SingleAsync());
            Assert.Single(await db.RetailStockMovements.Where(x => x.BusinessId == businessId &&
                x.ProductId == retriedId && x.SourceType == "CashReturnLine").ToListAsync());
        }
        // Put only the synthetic original sale on an earlier date: refunds must
        // still appear on their own posting date, not the original invoice date.
        var returnUtc = DateTime.SpecifyKind(returnedBody.GetProperty("postedAtUtc").GetDateTime(), DateTimeKind.Utc);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(sale.GetProperty("timeZoneId").GetString()!);
        var reportDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(returnUtc, zone));
        var earlierUtc = returnUtc.AddDays(-2);
        var backdatedSaleId = sale.GetProperty("id").GetInt64();
        DateTime originalPostedAtUtc;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            originalPostedAtUtc = await db.RetailCashSales.Where(x => x.Id == backdatedSaleId)
                .Select(x => x.PostedAtUtc).SingleAsync();
            await db.RetailCashSales.Where(x => x.Id == backdatedSaleId)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.PostedAtUtc, earlierUtc));
        }
        var dailyPath = prefix + "/cash-sales/daily-report?locationId=" + locationId + "&date=";
        try
        {
            var earlierDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(earlierUtc, zone));
            var earlierReport = await owner.GetFromJsonAsync<JsonElement>(dailyPath + earlierDate.ToString("yyyy-MM-dd"));
            var earlierTotal = earlierReport.GetProperty("totals")[0];
            Assert.Equal(30m, earlierTotal.GetProperty("salesTotal").GetDecimal());
            Assert.Equal(0m, earlierTotal.GetProperty("refundTotal").GetDecimal());
            Assert.Equal(30m, earlierTotal.GetProperty("netSales").GetDecimal());
            Assert.Equal(30m, earlierTotal.GetProperty("cashCollected").GetDecimal());
            Assert.Equal(0m, earlierTotal.GetProperty("cashRefunded").GetDecimal());
            var dailyReport = await owner.GetFromJsonAsync<JsonElement>(dailyPath + reportDate.ToString("yyyy-MM-dd"));
            var todayTotal = dailyReport.GetProperty("totals")[0];
            Assert.True(todayTotal.GetProperty("refundTotal").GetDecimal() >= 10m);
            Assert.Equal(todayTotal.GetProperty("salesTotal").GetDecimal() - todayTotal.GetProperty("refundTotal").GetDecimal(),
                todayTotal.GetProperty("netSales").GetDecimal());
            Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(dailyPath + reportDate.ToString("yyyy-MM-dd"))).StatusCode);
            var allDailyPath = prefix + "/cash-sales/daily-report?locationId=0&date=" + reportDate.ToString("yyyy-MM-dd");
            Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(allDailyPath)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(allDailyPath)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(allDailyPath)).StatusCode);
            var allDaily = await owner.GetFromJsonAsync<JsonElement>(allDailyPath);
            Assert.True(allDaily.GetProperty("totals").EnumerateArray().Any(x =>
                x.GetProperty("currencyCode").GetString() == todayTotal.GetProperty("currencyCode").GetString() &&
                x.GetProperty("salesTotal").GetDecimal() >= todayTotal.GetProperty("salesTotal").GetDecimal()));
            using var invalidSummary = await owner.GetAsync(RegisterSummary(cashierRegisterId));
            Assert.Equal(HttpStatusCode.Conflict, invalidSummary.StatusCode);
            Assert.Equal("REGISTER_RECONCILIATION_REQUIRED",
                (await invalidSummary.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
        finally
        {
            // Restore the synthetic timestamp before testing register reconciliation.
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.RetailCashSales.Where(x => x.Id == backdatedSaleId)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.PostedAtUtc, originalPostedAtUtc));
        }

        // Converted purchase quantities use the factor recorded on the PO, not a later master edit.
        var boxId = await Created(prefix + "/units", new { name = "SQL Box", code = "SQBOX" });
        var convertedProduct = new { name = "SQL Pack Test", sku = "SQL-PACK-TEST", categoryId, unitId,
            salePrice = 10m, taxClassification = "", isActive = true,
            conversions = new[] { new { unitId = boxId, factor = 12m } } };
        var packProductId = await Created(prefix + "/products", convertedProduct);
        var convertedPurchase = new { locationId, supplierId, requestKey = "sql-converted-purchase-20261125",
            lines = new[] { new { productId = packProductId, quantity = 10m, unitCost = 100m,
                unitId = boxId, expectedFactor = 12m, expectedBaseUnitCode = "SQPCS" } } };
        var purchasePath = prefix + "/purchase-orders";
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, purchasePath, convertedPurchase with {
            requestKey = "sql-stale-base-purchase-20261125",
            lines = new[] { new { productId = packProductId, quantity = 10m, unitCost = 100m,
                unitId = boxId, expectedFactor = 12m, expectedBaseUnitCode = "KG" } }
        })).StatusCode);
        var packOrderId = await Created(purchasePath, convertedPurchase);
        var packOrderPath = purchasePath + "/" + packOrderId;
        var packDetail = await owner.GetFromJsonAsync<JsonElement>(packOrderPath);
        var packLine = packDetail.GetProperty("lines")[0];
        var packLineId = packLine.GetProperty("id").GetInt64();
        Assert.Equal("SQBOX", packLine.GetProperty("unitCode").GetString());
        Assert.Equal("SQPCS", packLine.GetProperty("baseUnitCode").GetString());
        Assert.Equal(120m, packLine.GetProperty("baseOrderedQuantity").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, prefix + "/products/" + packProductId,
            convertedProduct with { conversions = new[] { new { unitId = boxId, factor = 24m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, purchasePath, convertedPurchase)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, purchasePath,
            convertedPurchase with { requestKey = "sql-stale-factor-20261125" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, packOrderPath + "/approve", new { })).StatusCode);
        var packReceivePath = packOrderPath + "/receivings";
        var receivePackId = await Created(packReceivePath, new { requestKey = "sql-pack-receive-20261125",
            lines = new[] { new { purchaseOrderLineId = packLineId, quantity = 2.5m } } });
        var postPack = packReceivePath + "/" + receivePackId + "/post";
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, postPack, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, postPack, new { })).StatusCode);
        var packAfter = (await owner.GetFromJsonAsync<JsonElement>(packOrderPath)).GetProperty("lines")[0];
        Assert.Equal(7.5m, packAfter.GetProperty("remainingQuantity").GetDecimal());
        Assert.Equal(30m, packAfter.GetProperty("baseReceivedQuantity").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(30m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == packProductId).Select(x => x.Quantity).SingleAsync());
            Assert.Single(await db.RetailStockMovements.Where(x => x.BusinessId == businessId &&
                x.ProductId == packProductId && x.SourceType == "Receiving").ToListAsync());
        }
        // The master now says 24 PCS per BOX. Sell one BOX from the 30 PCS received.
        var packSalePath = prefix + "/cash-sales";
        var catalogPath = packSalePath + "/products?locationId=" + locationId + "&search=SQL-PACK-TEST&exact=true";
        var automaticQuote = (await cashier.GetFromJsonAsync<JsonElement>(catalogPath))[0].GetProperty("conversions")[0];
        Assert.Equal(240m, automaticQuote.GetProperty("salePrice").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, prefix + "/products/" + packProductId,
            new { convertedProduct.name, convertedProduct.sku, categoryId, unitId, salePrice = 10m,
                taxClassification = "", isActive = true, conversions = new[] { new { unitId = boxId, factor = 24m, salePrice = 0m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, prefix + "/products/" + packProductId,
            new { convertedProduct.name, convertedProduct.sku, categoryId, unitId, salePrice = 10m,
                taxClassification = "", isActive = true, conversions = new[] { new { unitId = boxId, factor = 24m, salePrice = 220m } } })).StatusCode);
        var convertedSale = new { locationId, requestKey = "sql-pack-sale-20261125", tendered = 220m,
            lines = new[] { new { productId = packProductId, quantity = 1m, expectedUnitPrice = 220m,
                unitId = boxId, expectedFactor = 24m, expectedBaseUnitCode = "SQPCS" } } };
        var packCatalog = await cashier.GetFromJsonAsync<JsonElement>(packSalePath +
            "/products?locationId=" + locationId + "&search=SQL-PACK-TEST&exact=true");
        var packQuote = packCatalog[0].GetProperty("conversions")[0];
        Assert.Equal(boxId, packQuote.GetProperty("unitId").GetInt64());
        Assert.Equal(24m, packQuote.GetProperty("factor").GetDecimal());
        Assert.Equal(220m, packQuote.GetProperty("salePrice").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(cashier, packSalePath, convertedSale with {
            requestKey = "sql-pack-stale-sale-20261125",
            lines = new[] { new { productId = packProductId, quantity = 1m, expectedUnitPrice = 120m,
                unitId = boxId, expectedFactor = 12m, expectedBaseUnitCode = "SQPCS" } }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(cashier, packSalePath, convertedSale with {
            requestKey = "sql-pack-oversell-20261125", tendered = 440m,
            lines = new[] { new { productId = packProductId, quantity = 2m, expectedUnitPrice = 220m,
                unitId = boxId, expectedFactor = 24m, expectedBaseUnitCode = "SQPCS" } }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(cashier, packSalePath, convertedSale with {
            requestKey = "sql-pack-stale-price-20261125", tendered = 240m,
            lines = new[] { new { productId = packProductId, quantity = 1m, expectedUnitPrice = 240m,
                unitId = boxId, expectedFactor = 24m, expectedBaseUnitCode = "SQPCS" } }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(cashier, packSalePath, convertedSale with {
            requestKey = "sql-stale-base-sale-20261125",
            lines = new[] { new { productId = packProductId, quantity = 1m, expectedUnitPrice = 220m,
                unitId = boxId, expectedFactor = 24m, expectedBaseUnitCode = "KG" } }
        })).StatusCode);
        using var packSaleResponse = await Post(cashier, packSalePath, convertedSale);
        Assert.Equal(HttpStatusCode.OK, packSaleResponse.StatusCode);
        var packSale = await packSaleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var packSaleId = packSale.GetProperty("id").GetInt64();
        var soldPack = packSale.GetProperty("lines")[0];
        var soldPackLineId = soldPack.GetProperty("id").GetInt64();
        Assert.Equal("SQBOX", soldPack.GetProperty("unitCode").GetString());
        Assert.Equal("SQPCS", soldPack.GetProperty("baseUnitCode").GetString());
        Assert.Equal(24m, soldPack.GetProperty("baseQuantity").GetDecimal());
        Assert.Equal(220m, soldPack.GetProperty("lineTotal").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, prefix + "/products/" + packProductId,
            convertedProduct)).StatusCode);
        using var replayPack = await Post(cashier, packSalePath, convertedSale);
        Assert.Equal(HttpStatusCode.OK, replayPack.StatusCode);
        Assert.Equal(packSaleId, (await replayPack.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        var packReturnPath = packSalePath + "/business-receipts/" + packSaleId;
        using var packEstimate = await Post(owner, packReturnPath + "/return-estimate",
            new { locationId, lines = new[] { new { lineId = soldPackLineId, quantity = 0.5m } } });
        Assert.Equal(HttpStatusCode.OK, packEstimate.StatusCode);
        Assert.Equal(110m, (await packEstimate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetDecimal());
        var packReturn = new { locationId, requestKey = "sql-pack-return-20261125", reason = "Returned half box",
            expectedRefund = 110m, cashRefundConfirmed = true,
            lines = new[] { new { lineId = soldPackLineId, quantity = 0.5m, restock = true } } };
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, packReturnPath + "/returns", packReturn)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, packReturnPath + "/returns", packReturn)).StatusCode);
        var filteredPackRegister = packSalePath + "/business-receipts?locationId=" + locationId + "&receiptId=" + packSaleId;
        var partialPackRegister = await owner.GetFromJsonAsync<JsonElement>(filteredPackRegister + "&status=Partial%20return");
        Assert.Equal(1, partialPackRegister.GetProperty("total").GetInt32());
        Assert.Equal(packSaleId, partialPackRegister.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal("Partial return", partialPackRegister.GetProperty("items")[0].GetProperty("status").GetString());
        var allPackRegister = await owner.GetFromJsonAsync<JsonElement>(filteredPackRegister + "&status=All");
        Assert.Equal(1, allPackRegister.GetProperty("total").GetInt32());
        Assert.Equal(partialPackRegister.GetProperty("totals").GetRawText(),
            allPackRegister.GetProperty("totals").GetRawText());
        Assert.Equal(220m, allPackRegister.GetProperty("totals")[0].GetProperty("cash").GetDecimal());
        Assert.Equal("Partial return", allPackRegister.GetProperty("items")[0].GetProperty("status").GetString());
        var postedPackRegister = await owner.GetFromJsonAsync<JsonElement>(filteredPackRegister + "&status=Posted");
        Assert.Equal(0, postedPackRegister.GetProperty("total").GetInt32());
        Assert.Empty(postedPackRegister.GetProperty("items").EnumerateArray());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(18m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == packProductId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(-24m, await db.RetailStockMovements.Where(x => x.ProductId == packProductId &&
                x.SourceType == "CashSaleLine").Select(x => x.QuantityChange).SingleAsync());
            Assert.Equal(12m, await db.RetailStockMovements.Where(x => x.ProductId == packProductId &&
                x.SourceType == "CashReturnLine").Select(x => x.QuantityChange).SingleAsync());
            Assert.Equal(100m, await db.RetailStockMovements.Where(x => x.ProductId == packProductId &&
                x.SourceType == "CashReturnLine").Select(x => x.MovementValue).SingleAsync());
        }

        // A valid fractional sale can still have return quantities which would
        // produce a fourth stock decimal. Reject these before any refund posting.
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, prefix + "/products/" + packProductId,
            convertedProduct with { conversions = new[] { new { unitId = boxId, factor = 12.5m } } })).StatusCode);
        var fractionalSale = new { locationId, requestKey = "sql-fraction-pack-sale-20261125", tendered = 125m,
            lines = new[] { new { productId = packProductId, quantity = 1m, expectedUnitPrice = 125m,
                unitId = boxId, expectedFactor = 12.5m } } };
        using var fractionalResponse = await Post(cashier, packSalePath, fractionalSale);
        Assert.Equal(HttpStatusCode.OK, fractionalResponse.StatusCode);
        var fractionReceipt = await fractionalResponse.Content.ReadFromJsonAsync<JsonElement>();
        var fractionLineId = fractionReceipt.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var fractionPath = packSalePath + "/business-receipts/" + fractionReceipt.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, fractionPath + "/return-estimate",
            new { locationId, lines = new[] { new { lineId = fractionLineId, quantity = 0.001m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, fractionPath + "/returns",
            new { locationId, requestKey = "sql-invalid-fraction-return-20261125", reason = "Fractional return",
                expectedRefund = 0.13m, cashRefundConfirmed = true,
                lines = new[] { new { lineId = fractionLineId, quantity = 0.001m, restock = true } } })).StatusCode);
        using var fractionEstimate = await Post(owner, fractionPath + "/return-estimate",
            new { locationId, lines = new[] { new { lineId = fractionLineId, quantity = 0.2m } } });
        Assert.Equal(HttpStatusCode.OK, fractionEstimate.StatusCode);
        Assert.Equal(25m, (await fractionEstimate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(5.5m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == packProductId).Select(x => x.Quantity).SingleAsync());
            Assert.False(await db.RetailCashReturns.AnyAsync(x => x.BusinessId == businessId &&
                x.RequestKey == "sql-invalid-fraction-return-20261125"));
        }
        // The credit pilot requires both host gates and explicit Owner approval.
        var creditCustomerId = await Created(prefix + "/customers", new { name = "SQL Credit Customer", phone = "1234567890", email = "" });
        var creditPath = prefix + "/credit-sales";
        var creditLedgerPath = prefix + "/customers/" + creditCustomerId + "/credit-ledger";
        var creditDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
        var creditRequest = new { locationId, customerId = creditCustomerId, requestKey = "sql-credit-pilot-20261125",
            dueDate = creditDate.AddDays(7),
            lines = new[] { new { productId = packProductId, quantity = 2m, expectedUnitPrice = 10m, expectedBaseUnitCode = "SQPCS" } } };
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, creditPath, creditRequest)).StatusCode);
        var enableCredit = new { cashSalesEnabled = true, creditSalesEnabled = true,
            expectedRevision = 2, reason = "Owner approved credit checkout pilot" };
        Assert.Equal(HttpStatusCode.NotFound, (await Put(cashier, billingSettingsPath, enableCredit)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(stranger, billingSettingsPath, enableCredit)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, billingSettingsPath, enableCredit)).StatusCode);
        var creditSettings = await owner.GetFromJsonAsync<JsonElement>(billingSettingsPath);
        Assert.True(creditSettings.GetProperty("creditSalesEnabled").GetBoolean());
        Assert.Equal(3, creditSettings.GetProperty("revision").GetInt32());
        var creditDashboard = await owner.GetFromJsonAsync<JsonElement>(prefix + "/dashboard");
        Assert.True(creditDashboard.GetProperty("creditPaymentEnabled").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, creditPath, creditRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, prefix + "/customers/" + creditCustomerId + "/credit-limit",
            new { limit = 25m, expectedLimit = 0m, reason = "Approved test credit limit" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cashier, creditPath, creditRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, creditPath, creditRequest with { customerId = 0L })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, creditPath, creditRequest with { dueDate = creditDate.AddDays(-1) })).StatusCode);
        var cashReportBefore = await owner.GetFromJsonAsync<JsonElement>(dailyPath + creditDate.ToString("yyyy-MM-dd"));
        using var creditResponse = await Post(owner, creditPath, creditRequest);
        Assert.Equal(HttpStatusCode.OK, creditResponse.StatusCode);
        var creditInvoice = await creditResponse.Content.ReadFromJsonAsync<JsonElement>();
        var creditId = creditInvoice.GetProperty("id").GetInt64();
        Assert.Equal("Credit", creditInvoice.GetProperty("paymentMethod").GetString());
        Assert.Equal(20m, creditInvoice.GetProperty("outstanding").GetDecimal());
        Assert.Equal("Unpaid", creditInvoice.GetProperty("paymentStatus").GetString());
        Assert.Equal(0m, creditInvoice.GetProperty("tendered").GetDecimal());
        Assert.Equal(OperatingSystem.IsWindows(), creditInvoice.GetProperty("printAvailable").GetBoolean());
        using var creditReplay = await Post(owner, creditPath, creditRequest);
        Assert.Equal(HttpStatusCode.OK, creditReplay.StatusCode);
        Assert.Equal(creditId, (await creditReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, creditPath,
            creditRequest with { requestKey = "sql-credit-over-limit-20261125" })).StatusCode);
        var ledger = await owner.GetFromJsonAsync<JsonElement>(creditLedgerPath);
        Assert.Equal(20m, ledger.GetProperty("totals")[0].GetProperty("outstanding").GetDecimal());
        Assert.Equal(creditId, ledger.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(creditLedgerPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(creditLedgerPath)).StatusCode);
        var creditLookup = creditPath + "/receipt?locationId=" + locationId + "&requestKey=" + creditRequest.requestKey;
        var recoveredCredit = await owner.GetFromJsonAsync<JsonElement>(creditLookup);
        Assert.Equal(creditId, recoveredCredit.GetProperty("id").GetInt64());
        Assert.Equal("Credit", recoveredCredit.GetProperty("paymentMethod").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(creditLookup)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(creditLookup)).StatusCode);
        var registerPath = packSalePath + "/business-receipts?locationId=0&payment=All&search=" + creditId;
        var register = await owner.GetFromJsonAsync<JsonElement>(registerPath);
        Assert.Equal(1, register.GetProperty("total").GetInt32());
        Assert.Equal("Credit", register.GetProperty("items")[0].GetProperty("paymentMethod").GetString());
        Assert.Equal("Posted", register.GetProperty("items")[0].GetProperty("status").GetString());
        Assert.Equal(20m, register.GetProperty("totals")[0].GetProperty("credit").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(registerPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(registerPath)).StatusCode);
        var creditDetailPath = creditPath + "/business-invoices/" + creditId + "?locationId=" + locationId;
        Assert.Equal(creditId, (await owner.GetFromJsonAsync<JsonElement>(creditDetailPath)).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(creditDetailPath)).StatusCode);
        var creditPdfPath = creditPath + "/business-invoices/" + creditId + "/pdf?locationId=" + locationId;
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(creditPdfPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(creditPdfPath)).StatusCode);
        using (var creditPdf = await owner.GetAsync(creditPdfPath))
        {
            Assert.Equal(OperatingSystem.IsWindows() ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable, creditPdf.StatusCode);
            if (OperatingSystem.IsWindows()) Assert.Equal("application/pdf", creditPdf.Content.Headers.ContentType?.MediaType);
        }
        var creditCashPath = packSalePath + "/business-receipts/" + creditId;
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(creditCashPath + "?locationId=" + locationId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(creditCashPath + "/pdf?locationId=" + locationId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(owner, creditCashPath + "/return-estimate",
            new { locationId, lines = new[] { new { lineId = creditInvoice.GetProperty("lines")[0].GetProperty("id").GetInt64(), quantity = 1m } } })).StatusCode);
        var cashReportAfter = await owner.GetFromJsonAsync<JsonElement>(dailyPath + creditDate.ToString("yyyy-MM-dd"));
        Assert.Equal(cashReportBefore.GetProperty("totals").GetRawText(), cashReportAfter.GetProperty("totals").GetRawText());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(3.5m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == packProductId).Select(x => x.Quantity).SingleAsync());
            Assert.Single(await db.RetailCashSales.Where(x => x.BusinessId == businessId && x.CreditDueDate != null).ToListAsync());
            Assert.Single(await db.RetailStockMovements.Where(x => x.BusinessId == businessId &&
                x.ProductId == packProductId && x.SourceType == "CreditSaleLine").ToListAsync());
        }
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, billingSettingsPath, new {
            cashSalesEnabled = true, creditSalesEnabled = false, expectedRevision = 3,
            reason = "Pause new credit while collecting existing invoices"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(creditLedgerPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, creditPath, creditRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, creditPath,
            creditRequest with { requestKey = "sql-credit-disabled-20261125" })).StatusCode);

        // Collections stay available for existing debt when new credit is disabled.
        var paymentsPath = prefix + "/customers/" + creditCustomerId + "/credit-invoices/" + creditId + "/payments";
        var payment = new { requestKey = "sql-credit-payment-20261125", amount = 8m,
            expectedOutstanding = 20m, cashReceivedConfirmed = true };
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cashier, paymentsPath, payment)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(manager, paymentsPath, payment)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, paymentsPath, payment)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, paymentsPath, payment with { amount = 0m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, paymentsPath, payment with { amount = 8.001m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, paymentsPath, payment with { cashReceivedConfirmed = false })).StatusCode);
        using var collectionResponse = await Post(owner, paymentsPath, payment);
        Assert.Equal(HttpStatusCode.OK, collectionResponse.StatusCode);
        var collection = await collectionResponse.Content.ReadFromJsonAsync<JsonElement>();
        var collectionId = collection.GetProperty("id").GetInt64();
        using var collectionReplay = await Post(owner, paymentsPath, payment);
        Assert.Equal(HttpStatusCode.OK, collectionReplay.StatusCode);
        Assert.Equal(collectionId, (await collectionReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await Post(manager, paymentsPath, payment)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(paymentsPath + "?requestKey=" + payment.requestKey)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, paymentsPath, payment with { amount = 9m })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, paymentsPath, payment with {
            requestKey = "sql-stale-collection-20261125" })).StatusCode);
        var partialLedger = await owner.GetFromJsonAsync<JsonElement>(creditLedgerPath);
        Assert.Equal(8m, partialLedger.GetProperty("totals")[0].GetProperty("paid").GetDecimal());
        Assert.Equal(12m, partialLedger.GetProperty("totals")[0].GetProperty("outstanding").GetDecimal());
        Assert.Equal(12m, partialLedger.GetProperty("items")[0].GetProperty("outstanding").GetDecimal());
        Assert.Equal("Partial", partialLedger.GetProperty("items")[0].GetProperty("paymentStatus").GetString());
        var partialInvoiceRegister = await owner.GetFromJsonAsync<JsonElement>(prefix +
            "/cash-sales/business-receipts?locationId=" + locationId + "&payment=All&receiptId=" + creditId);
        var partialInvoiceRow = Assert.Single(partialInvoiceRegister.GetProperty("items").EnumerateArray());
        Assert.Equal("Partial", partialInvoiceRow.GetProperty("paymentStatus").GetString());
        Assert.Equal(8m, partialInvoiceRow.GetProperty("netSettledAmount").GetDecimal());
        Assert.Equal(12m, partialInvoiceRow.GetProperty("outstanding").GetDecimal());
        var outstandingPath = prefix + "/customers/outstanding-report";
        var outstandingReport = await owner.GetFromJsonAsync<JsonElement>(outstandingPath);
        var aging = outstandingReport.GetProperty("totals")[0];
        Assert.Equal(12m, aging.GetProperty("outstanding").GetDecimal());
        Assert.Equal(12m, aging.GetProperty("notDue").GetDecimal());
        Assert.Equal(0m, aging.GetProperty("overdue").GetDecimal());
        Assert.Equal(creditCustomerId, outstandingReport.GetProperty("items")[0].GetProperty("customerId").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(outstandingPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(outstandingPath)).StatusCode);
        var noOverdue = await owner.GetFromJsonAsync<JsonElement>(outstandingPath + "?overdueOnly=true");
        Assert.Empty(noOverdue.GetProperty("items").EnumerateArray());
        // Age a disposable fixture, then restore its due date before invoice replay tests.
        using (var agingScope = factory.Services.CreateScope())
        {
            var agingDb = agingScope.ServiceProvider.GetRequiredService<AppDbContext>();
            await agingDb.RetailCashSales.Where(x => x.Id == creditId).ExecuteUpdateAsync(x =>
                x.SetProperty(sale => sale.CreditDueDate, creditDate.AddDays(-31)));
            var overdueReport = await owner.GetFromJsonAsync<JsonElement>(outstandingPath + "?overdueOnly=true");
            var overdueAging = overdueReport.GetProperty("totals")[0];
            Assert.Equal(12m, overdueAging.GetProperty("overdue").GetDecimal());
            Assert.Equal(12m, overdueAging.GetProperty("days31To60").GetDecimal());
            Assert.Equal(0m, overdueAging.GetProperty("days1To30").GetDecimal());
            await agingDb.RetailCashSales.Where(x => x.Id == creditId).ExecuteUpdateAsync(x =>
                x.SetProperty(sale => sale.CreditDueDate, creditRequest.dueDate));
        }
        var collectionHistory = await owner.GetFromJsonAsync<JsonElement>(paymentsPath + "?requestKey=" + payment.requestKey);
        Assert.Equal(collectionId, collectionHistory.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(paymentsPath)).StatusCode);
        // Independent requests competing for the exact remaining balance.
        var finalPayment = payment with { requestKey = "sql-final-collection-a-20261125",
            amount = 12m, expectedOutstanding = 12m };
        var competing = await Task.WhenAll(Post(owner, paymentsPath, finalPayment),
            Post(owner, paymentsPath, finalPayment with { requestKey = "sql-final-collection-b-20261125" }));
        Assert.Single(competing, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(competing, x => x.StatusCode == HttpStatusCode.Conflict);
        var settledReport = await owner.GetFromJsonAsync<JsonElement>(outstandingPath);
        Assert.Empty(settledReport.GetProperty("items").EnumerateArray());
        Assert.Empty(settledReport.GetProperty("totals").EnumerateArray());
        var settledLedger = await owner.GetFromJsonAsync<JsonElement>(creditLedgerPath);
        Assert.Equal(20m, settledLedger.GetProperty("totals")[0].GetProperty("paid").GetDecimal());
        Assert.Equal(0m, settledLedger.GetProperty("totals")[0].GetProperty("outstanding").GetDecimal());
        using var settledReplay = await Post(owner, creditPath, creditRequest);
        Assert.Equal(HttpStatusCode.OK, settledReplay.StatusCode);
        Assert.Equal(0m, (await settledReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("outstanding").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.RetailCreditPayments.CountAsync(x => x.BusinessId == businessId && x.SaleId == creditId));
            Assert.Equal(20m, await db.RetailCreditPayments.Where(x => x.SaleId == creditId).SumAsync(x => x.Amount));
            Assert.Equal(20m, await db.RetailCashSales.Where(x => x.Id == creditId).Select(x => x.Total).SingleAsync());
            Assert.Equal(3.5m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == packProductId).Select(x => x.Quantity).SingleAsync());
        }
        var finalCashReport = await owner.GetFromJsonAsync<JsonElement>(dailyPath + creditDate.ToString("yyyy-MM-dd"));
        Assert.Equal(cashReportBefore.GetProperty("totals").GetRawText(), finalCashReport.GetProperty("totals").GetRawText());

        // Owner report and cashier checkout may overlap on separate SQL connections.
        // A retriable SQL conflict is allowed, but no partial or duplicate posting is.
        var reportRaceProduct = await Created(prefix + "/products", new
        {
            name = "SQL Report Race Product", sku = "SQL-REPORT-RACE",
            categoryId, brandId, unitId, salePrice = 15m, taxClassification = ""
        });
        using (var opening = await Post(owner, stockPath + "/opening",
            new { productId = reportRaceProduct, quantity = 2m }))
            Assert.Equal(HttpStatusCode.Created, opening.StatusCode);
        var allCashRegister = prefix + "/cash-sales/business-receipts?locationId=0&payment=Cash&status=All";
        var beforeRace = await owner.GetFromJsonAsync<JsonElement>(allCashRegister);
        var beforeCount = beforeRace.GetProperty("total").GetInt32();
        var beforeTotal = beforeRace.GetProperty("totals").EnumerateArray()
            .Sum(x => x.GetProperty("cash").GetDecimal());
        var reportRaceSale = new
        {
            locationId, requestKey = "sql-report-checkout-race-20261125", tendered = 15m,
            lines = new[] { new { productId = reportRaceProduct, quantity = 1m, expectedUnitPrice = 15m } }
        };
        var reportRace = await Task.WhenAll(owner.GetAsync(allCashRegister),
            Post(cashier, prefix + "/cash-sales", reportRaceSale));
        using var concurrentReport = reportRace[0];
        using var concurrentCheckout = reportRace[1];
        Assert.True(concurrentReport.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict,
            await concurrentReport.Content.ReadAsStringAsync());
        Assert.True(concurrentCheckout.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict,
            await concurrentCheckout.Content.ReadAsStringAsync());
        if (concurrentReport.StatusCode == HttpStatusCode.OK)
        {
            var observed = await concurrentReport.Content.ReadFromJsonAsync<JsonElement>();
            var observedCount = observed.GetProperty("total").GetInt32();
            Assert.InRange(observedCount, beforeCount, beforeCount + 1);
            Assert.Equal(beforeTotal + (observedCount - beforeCount) * 15m,
                observed.GetProperty("totals").EnumerateArray().Sum(x => x.GetProperty("cash").GetDecimal()));
            Assert.Equal(Math.Min(observedCount, 10), observed.GetProperty("items").GetArrayLength());
        }
        // Replay the same key after both requests finish, whether checkout won or conflicted.
        using var reportRaceReplay = await Post(cashier, prefix + "/cash-sales", reportRaceSale);
        Assert.Equal(HttpStatusCode.OK, reportRaceReplay.StatusCode);
        var reportRaceId = (await reportRaceReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var afterRace = await owner.GetFromJsonAsync<JsonElement>(allCashRegister);
        Assert.Equal(beforeCount + 1, afterRace.GetProperty("total").GetInt32());
        Assert.Equal(beforeTotal + 15m,
            afterRace.GetProperty("totals").EnumerateArray().Sum(x => x.GetProperty("cash").GetDecimal()));
        Assert.Equal(reportRaceId, afterRace.GetProperty("items")[0].GetProperty("id").GetInt64());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.RetailCashSales.CountAsync(x => x.BusinessId == businessId &&
                x.RequestKey == reportRaceSale.requestKey));
            Assert.Equal(1m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == reportRaceProduct).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(1, await db.RetailStockMovements.CountAsync(x => x.BusinessId == businessId &&
                x.ProductId == reportRaceProduct && x.SourceType == "CashSaleLine"));

            // Reconcile every product/location in this isolated business, not just
            // the individual sale and return examples above.
            var balances = await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId)
                .Select(x => new { x.LocationId, x.ProductId, x.Quantity })
                .ToListAsync();
            var movements = await db.RetailStockMovements.AsNoTracking()
                .Where(x => x.BusinessId == businessId)
                .GroupBy(x => new { x.LocationId, x.ProductId })
                .Select(g => new { g.Key.LocationId, g.Key.ProductId, Quantity = g.Sum(x => x.QuantityChange) })
                .ToListAsync();
            Assert.NotEmpty(balances);
            Assert.Equal(balances.OrderBy(x => x.LocationId).ThenBy(x => x.ProductId).ToArray(),
                movements.OrderBy(x => x.LocationId).ThenBy(x => x.ProductId).ToArray());
            Assert.All(balances, x => Assert.True(x.Quantity >= 0m));

            // Registers expose gross invoice totals and posted refunds separately.
            // Compare unfiltered, paginated API summaries to all persisted records.
            var invoiceRegister = await owner.GetFromJsonAsync<JsonElement>(
                prefix + "/cash-sales/business-receipts?locationId=0&payment=All&status=All");
            var refundRegister = await owner.GetFromJsonAsync<JsonElement>(
                prefix + "/cash-sales/business-returns?locationId=0");
            var invoices = await db.RetailCashSales.AsNoTracking()
                .Where(x => x.BusinessId == businessId).Include(x => x.Lines).ToListAsync();
            var refunds = await db.RetailCashReturns.AsNoTracking()
                .Where(x => x.BusinessId == businessId).Include(x => x.Lines).ToListAsync();
            Assert.Equal(invoices.Count, invoiceRegister.GetProperty("total").GetInt32());
            Assert.Equal(refunds.Count, refundRegister.GetProperty("total").GetInt32());
            Assert.All(invoices, x => Assert.Equal(x.Total, x.Lines.Sum(l => l.LineTotal)));
            Assert.All(refunds, x => Assert.Equal(x.Total, x.Lines.Sum(l => l.Amount)));
            var invoiceTotals = invoiceRegister.GetProperty("totals").EnumerateArray()
                .ToDictionary(x => x.GetProperty("currencyCode").GetString()!);
            Assert.Equal(invoices.Select(x => x.CurrencyCode).Distinct().Count(), invoiceTotals.Count);
            foreach (var group in invoices.GroupBy(x => x.CurrencyCode))
            {
                var total = invoiceTotals[group.Key];
                Assert.Equal(group.Sum(x => x.Total), total.GetProperty("total").GetDecimal());
                Assert.Equal(group.Where(x => x.CreditDueDate == null).Sum(x => x.Total),
                    total.GetProperty("cash").GetDecimal());
                Assert.Equal(group.Where(x => x.CreditDueDate != null).Sum(x => x.Total),
                    total.GetProperty("credit").GetDecimal());
            }
            var refundTotals = refundRegister.GetProperty("totals").EnumerateArray()
                .ToDictionary(x => x.GetProperty("currencyCode").GetString()!);
            var currencyBySale = invoices.ToDictionary(x => x.Id, x => x.CurrencyCode);
            var refundsByCurrency = refunds.GroupBy(x => currencyBySale[x.SaleId]).ToList();
            Assert.Equal(refundsByCurrency.Count, refundTotals.Count);
            foreach (var group in refundsByCurrency)
            {
                Assert.Equal(group.Sum(x => x.Total), refundTotals[group.Key].GetProperty("refundTotal").GetDecimal());
                Assert.Equal(group.Count(), refundTotals[group.Key].GetProperty("returnCount").GetInt32());
            }
        }

        // A same-product exchange restores the sold unit and then issues two units
        // in one transaction; only the price difference is physically collected.
        var exchangeOriginal = await owner.GetFromJsonAsync<JsonElement>(
            prefix + "/cash-sales/business-receipts/" + reportRaceId + "?locationId=" + locationId);
        var exchangeLineId = exchangeOriginal.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var postingPath = prefix + "/cash-sales/business-receipts/" + reportRaceId + "/exchanges";
        var exchangePost = new {
            locationId, requestKey = "sql-atomic-exchange-20261125", reason = "Customer exchanged product",
            expectedSettlement = 15m, settlementConfirmed = true,
            returns = new[] { new { lineId = exchangeLineId, quantity = 1m, restock = true } },
            replacements = new[] { new { productId = reportRaceProduct, quantity = 2m, expectedUnitPrice = 15m } }
        };
        var beforePosting = await ExchangeBaseline();
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cashier, postingPath, exchangePost)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, postingPath, exchangePost)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, postingPath, exchangePost with {
            expectedSettlement = 14m
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, postingPath, exchangePost with {
            returns = new[] { new { lineId = exchangeLineId, quantity = 1m, restock = false } }
        })).StatusCode);
        Assert.Equal(beforePosting, await ExchangeBaseline());
        using var postedExchange = await Post(owner, postingPath, exchangePost);
        Assert.Equal(HttpStatusCode.OK, postedExchange.StatusCode);
        var exchangeReceipt = await postedExchange.Content.ReadFromJsonAsync<JsonElement>();
        var replacementId = exchangeReceipt.GetProperty("replacementSaleId").GetInt64();
        Assert.Equal(15m, exchangeReceipt.GetProperty("difference").GetDecimal());
        Assert.Equal(15m, exchangeReceipt.GetProperty("returnTotal").GetDecimal());
        Assert.Equal(30m, exchangeReceipt.GetProperty("replacementTotal").GetDecimal());
        using var exchangeReplay = await Post(owner, postingPath, exchangePost);
        Assert.Equal(HttpStatusCode.OK, exchangeReplay.StatusCode);
        Assert.Equal(replacementId, (await exchangeReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("replacementSaleId").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, postingPath, exchangePost with {
            reason = "Different exchange reason"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, postingPath, exchangePost with {
            requestKey = "sql-atomic-exchange-excess-20261125"
        })).StatusCode);
        var recoveryPath = postingPath + "?locationId=" + locationId + "&requestKey=" + exchangePost.requestKey;
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(recoveryPath)).StatusCode);
        Assert.Equal(replacementId, (await owner.GetFromJsonAsync<JsonElement>(recoveryPath)).GetProperty("replacementSaleId").GetInt64());
        var replacementPath = prefix + "/cash-sales/business-receipts/" + replacementId;
        var replacementReceipt = await owner.GetFromJsonAsync<JsonElement>(replacementPath + "?locationId=" + locationId);
        Assert.Equal(15m, replacementReceipt.GetProperty("tendered").GetDecimal());
        Assert.Equal(15m, replacementReceipt.GetProperty("exchange").GetProperty("difference").GetDecimal());
        Assert.Equal(OperatingSystem.IsWindows(), replacementReceipt.GetProperty("printAvailable").GetBoolean());
        using var exchangePdf = await owner.GetAsync(replacementPath + "/pdf?locationId=" + locationId);
        Assert.Equal(OperatingSystem.IsWindows() ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable, exchangePdf.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == reportRaceProduct).Select(x => x.Quantity).SingleAsync());
            var linked = await db.RetailCashReturns.Include(x => x.Lines).SingleAsync(x =>
                x.BusinessId == businessId && x.RequestKey == exchangePost.requestKey);
            Assert.Equal(replacementId, linked.ReplacementSaleId);
            Assert.Equal(15m, linked.NetCashSettlement);
            Assert.Single(linked.Lines);
        }
        Assert.Equal((beforePosting.Sales + 1, beforePosting.Returns + 1, beforePosting.Movements + 2,
            beforePosting.SalesTotal + 30m, beforePosting.ReturnsTotal + 15m), await ExchangeBaseline());

        var exchangeDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
            replacementReceipt.GetProperty("postedAtUtc").GetDateTime().ToUniversalTime(), zone));
        var exchangeReport = await owner.GetFromJsonAsync<JsonElement>(dailyPath + exchangeDate.ToString("yyyy-MM-dd"));
        var exchangeTotals = exchangeReport.GetProperty("totals")[0];
        Assert.Equal(exchangeTotals.GetProperty("salesTotal").GetDecimal() - 15m,
            exchangeTotals.GetProperty("cashCollected").GetDecimal());
        Assert.Equal(exchangeTotals.GetProperty("refundTotal").GetDecimal() - 15m,
            exchangeTotals.GetProperty("cashRefunded").GetDecimal());
        Assert.Equal(exchangeTotals.GetProperty("netSales").GetDecimal(),
            exchangeTotals.GetProperty("cashCollected").GetDecimal() - exchangeTotals.GetProperty("cashRefunded").GetDecimal());

        // Run competing exchange requests on independent authenticated clients.
        using var secondOwner = factory.CreateClient(clientOptions);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(secondOwner, "/api/auth/login",
            new { email = "sql-retail-flow-owner@example.test", password = "TestPassword123!" })).StatusCode);

        foreach (var (label, price, sameKey) in new[] { ("refund", 10m, false), ("even", 15m, true) })
        {
            var soldProduct = await Created(prefix + "/products", new
            {
                name = "Exchange original " + label, sku = "EX-ORIGINAL-" + label,
                categoryId, brandId, unitId, salePrice = 15m, taxClassification = ""
            });
            var newProduct = await Created(prefix + "/products", new
            {
                name = "Exchange replacement " + label, sku = "EX-REPLACE-" + label,
                categoryId, brandId, unitId, salePrice = price, taxClassification = ""
            });
            foreach (var exchangeProductId in new[] { soldProduct, newProduct })
                Assert.Equal(HttpStatusCode.Created, (await Post(owner, stockPath + "/opening",
                    new { productId = exchangeProductId, quantity = 1m })).StatusCode);
            using var originalResponse = await Post(cashier, prefix + "/cash-sales", new
            {
                locationId, requestKey = "sql-exchange-original-" + label, tendered = 15m,
                lines = new[] { new { productId = soldProduct, quantity = 1m, expectedUnitPrice = 15m } }
            });
            Assert.Equal(HttpStatusCode.OK, originalResponse.StatusCode);
            var raceOriginalReceipt = await originalResponse.Content.ReadFromJsonAsync<JsonElement>();
            var originalId = raceOriginalReceipt.GetProperty("id").GetInt64();
            var originalLineId = raceOriginalReceipt.GetProperty("lines")[0].GetProperty("id").GetInt64();
            var path = prefix + "/cash-sales/business-receipts/" + originalId + "/exchanges";
            var raceExchangeRequest = new
            {
                locationId, requestKey = "sql-exchange-race-" + label, reason = "Concurrent exchange regression",
                expectedSettlement = price - 15m, settlementConfirmed = true,
                returns = new[] { new { lineId = originalLineId, quantity = 1m, restock = true } },
                replacements = new[] { new { productId = newProduct, quantity = 1m, expectedUnitPrice = price } }
            };
            var raceCompetingRequest = sameKey ? raceExchangeRequest : raceExchangeRequest with { requestKey = raceExchangeRequest.requestKey + "-other" };
            var before = await ExchangeBaseline();
            var reportDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
            var reportPath = dailyPath + reportDay.ToString("yyyy-MM-dd");
            var reportBefore = (await owner.GetFromJsonAsync<JsonElement>(reportPath)).GetProperty("totals")[0];

            var results = await Task.WhenAll(Post(owner, path, raceExchangeRequest), Post(secondOwner, path, raceCompetingRequest));
            using var first = results[0];
            using var second = results[1];
            foreach (var response in results)
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict,
                    $"Unexpected exchange response {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            if (!sameKey)
                Assert.True(results.Count(x => x.StatusCode == HttpStatusCode.OK) <= 1);
            var winner = second.StatusCode == HttpStatusCode.OK ? raceCompetingRequest : raceExchangeRequest;
            using var raceExchangeReplay = await Post(owner, path, winner);
            Assert.Equal(HttpStatusCode.OK, raceExchangeReplay.StatusCode);
            var posted = await raceExchangeReplay.Content.ReadFromJsonAsync<JsonElement>();
            var linkedSaleId = posted.GetProperty("replacementSaleId").GetInt64();
            foreach (var response in results.Where(x => x.StatusCode == HttpStatusCode.OK))
                Assert.Equal(linkedSaleId, (await response.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("replacementSaleId").GetInt64());
            Assert.Equal(price - 15m, posted.GetProperty("difference").GetDecimal());
            Assert.Equal(sameKey ? "Even" : "Refund", posted.GetProperty("settlement").GetString());
            Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, path,
                winner with { requestKey = winner.requestKey + "-new" })).StatusCode);
            Assert.Equal((before.Sales + 1, before.Returns + 1, before.Movements + 2,
                before.SalesTotal + price, before.ReturnsTotal + 15m), await ExchangeBaseline());

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var linked = await db.RetailCashReturns.SingleAsync(x =>
                    x.BusinessId == businessId && x.SaleId == originalId);
                Assert.Equal(linkedSaleId, linked.ReplacementSaleId);
                Assert.Equal(price - 15m, linked.NetCashSettlement);
                Assert.Equal(0m, await db.RetailCashSales.Where(x => x.Id == linkedSaleId &&
                    x.BusinessId == businessId).Select(x => x.Tendered).SingleAsync());
                foreach (var (exchangeProductId, quantity) in new[] { (soldProduct, 1m), (newProduct, 0m) })
                {
                    Assert.Equal(quantity, await db.RetailStockBalances.Where(x =>
                        x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == exchangeProductId)
                        .Select(x => x.Quantity).SingleAsync());
                    Assert.Equal(quantity, await db.RetailStockMovements.Where(x =>
                        x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == exchangeProductId)
                        .SumAsync(x => x.QuantityChange));
                }
            }
            var reportAfter = (await owner.GetFromJsonAsync<JsonElement>(reportPath)).GetProperty("totals")[0];
            Assert.Equal(reportBefore.GetProperty("salesTotal").GetDecimal() + price,
                reportAfter.GetProperty("salesTotal").GetDecimal());
            Assert.Equal(reportBefore.GetProperty("refundTotal").GetDecimal() + 15m,
                reportAfter.GetProperty("refundTotal").GetDecimal());
            Assert.Equal(reportBefore.GetProperty("cashCollected").GetDecimal(),
                reportAfter.GetProperty("cashCollected").GetDecimal());
            Assert.Equal(reportBefore.GetProperty("cashRefunded").GetDecimal() + 15m - price,
                reportAfter.GetProperty("cashRefunded").GetDecimal());
        }

        // Every newly posted cash document belongs to the operator who actually
        // settled it. Unpaid credit invoices never count as cash receipts.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var cashDocuments = await db.RetailCashSales.AsNoTracking().Where(x => x.BusinessId == businessId &&
                x.CreditDueDate == null).ToListAsync();
            var returns = await db.RetailCashReturns.AsNoTracking().Where(x => x.BusinessId == businessId).ToListAsync();
            var replacementIds = returns.Where(x => x.ReplacementSaleId.HasValue)
                .Select(x => x.ReplacementSaleId!.Value).ToHashSet();
            Assert.NotEmpty(cashDocuments);
            Assert.NotEmpty(returns);
            Assert.All(cashDocuments, x => Assert.Equal(replacementIds.Contains(x.Id) ? ownerRegisterId : cashierRegisterId,
                x.RegisterSessionId));
            Assert.All(returns, x => Assert.Equal(ownerRegisterId, x.RegisterSessionId));
            var payments = await db.RetailCreditPayments.AsNoTracking().Where(x => x.BusinessId == businessId).ToListAsync();
            Assert.NotEmpty(payments);
            Assert.All(payments, x => Assert.Equal(ownerRegisterId, x.RegisterSessionId));
            Assert.False(await db.RetailCashSales.AnyAsync(x => x.BusinessId == businessId &&
                x.CreditDueDate != null && x.RegisterSessionId != null));

            var ownerSummary = await owner.GetFromJsonAsync<JsonElement>(RegisterSummary(ownerRegisterId));
            var refundTotal = returns.Where(x => x.ReplacementSaleId == null).Sum(x => x.Total);
            var exchangeTotal = returns.Where(x => x.ReplacementSaleId != null).Sum(x => x.NetCashSettlement!.Value);
            var collections = payments.Sum(x => x.Amount);
            Assert.Equal(0m, ownerSummary.GetProperty("cashSales").GetDecimal());
            Assert.Equal(refundTotal, ownerSummary.GetProperty("cashRefunds").GetDecimal());
            Assert.Equal(exchangeTotal, ownerSummary.GetProperty("netExchangeSettlement").GetDecimal());
            Assert.Equal(collections, ownerSummary.GetProperty("creditCollections").GetDecimal());
            Assert.Equal(100m - refundTotal + exchangeTotal + collections,
                ownerSummary.GetProperty("expectedCash").GetDecimal());

            var cashierSummary = await owner.GetFromJsonAsync<JsonElement>(RegisterSummary(cashierRegisterId));
            var cashierCash = cashDocuments.Where(x => !replacementIds.Contains(x.Id)).Sum(x => x.Total);
            Assert.Equal(cashierCash, cashierSummary.GetProperty("cashSales").GetDecimal());
            Assert.Equal(100m + cashierCash, cashierSummary.GetProperty("expectedCash").GetDecimal());
        }

        Assert.Equal(HttpStatusCode.OK, (await Put(owner, billingSettingsPath, new {
            cashSalesEnabled = true, creditSalesEnabled = true, expectedRevision = 4,
            reason = "Enable credit return regression checkout"
        })).StatusCode);
        var cashBeforeCreditReturn = await owner.GetFromJsonAsync<JsonElement>(RegisterSummary(ownerRegisterId));
        var creditReturnResponse = await Post(owner, creditPath, creditRequest with { requestKey = "sql-credit-return-sale-20261128" });
        Assert.Equal(HttpStatusCode.OK, creditReturnResponse.StatusCode);
        var returnInvoice = await creditReturnResponse.Content.ReadFromJsonAsync<JsonElement>();
        var returnInvoiceId = returnInvoice.GetProperty("id").GetInt64();
        var creditReturnLine = returnInvoice.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var creditReturnPath = creditPath + "/business-invoices/" + returnInvoiceId;
        var adjustment = new {
            locationId, requestKey = "sql-credit-return-20261128-a", reason = "Customer returned unpaid item",
            expectedRefund = 10m, cashRefundConfirmed = false, creditAdjustmentConfirmed = true,
            lines = new[] { new { lineId = creditReturnLine, quantity = 1m, restock = true } }
        };
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cashier, creditReturnPath + "/returns", adjustment)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, creditReturnPath + "/returns", adjustment)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, creditReturnPath + "/returns",
            adjustment with { cashRefundConfirmed = true })).StatusCode);
        var settledAdjustment = adjustment with { requestKey = "sql-credit-return-settled",
            lines = new[] { new { lineId = creditInvoice.GetProperty("lines")[0].GetProperty("id").GetInt64(), quantity = 1m, restock = true } } };
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, creditPath + "/business-invoices/" + creditId + "/returns", settledAdjustment)).StatusCode);
        var estimate = await Post(owner, creditReturnPath + "/return-estimate", new {
            locationId, lines = new[] { new { lineId = creditReturnLine, quantity = 1m } }
        });
        Assert.Equal(HttpStatusCode.OK, estimate.StatusCode);
        Assert.Equal(10m, (await estimate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetDecimal());
        var adjustmentResult = await Post(owner, creditReturnPath + "/returns", adjustment);
        Assert.Equal(HttpStatusCode.OK, adjustmentResult.StatusCode);
        var adjustmentId = (await adjustmentResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var adjustmentReplay = await Post(owner, creditReturnPath + "/returns", adjustment);
        Assert.Equal(HttpStatusCode.OK, adjustmentReplay.StatusCode);
        Assert.Equal(adjustmentId, (await adjustmentReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        var adjustedInvoice = await owner.GetFromJsonAsync<JsonElement>(creditReturnPath + "?locationId=" + locationId);
        Assert.Equal(10m, adjustedInvoice.GetProperty("outstanding").GetDecimal());
        var adjustedLedger = await owner.GetFromJsonAsync<JsonElement>(creditLedgerPath);
        Assert.Equal(10m, adjustedLedger.GetProperty("totals")[0].GetProperty("returned").GetDecimal());
        Assert.Equal(10m, adjustedLedger.GetProperty("totals")[0].GetProperty("outstanding").GetDecimal());
        var adjustedReport = await owner.GetFromJsonAsync<JsonElement>(outstandingPath);
        Assert.Equal(10m, adjustedReport.GetProperty("totals")[0].GetProperty("outstanding").GetDecimal());
        var adjustedPaymentPath = prefix + "/customers/" + creditCustomerId + "/credit-invoices/" + returnInvoiceId + "/payments";
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, adjustedPaymentPath, payment with {
            requestKey = "sql-credit-return-stale-collection", amount = 10m, expectedOutstanding = 20m
        })).StatusCode);
        var secondAdjustment = adjustment with { requestKey = "sql-credit-return-20261128-b" };
        var adjustmentRace = await Task.WhenAll(Post(owner, creditReturnPath + "/returns", secondAdjustment),
            Post(owner, creditReturnPath + "/returns", secondAdjustment with { requestKey = "sql-credit-return-20261128-c" }));
        Assert.Single(adjustmentRace, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(adjustmentRace, x => x.StatusCode == HttpStatusCode.Conflict);
        var fullyReturned = await owner.GetFromJsonAsync<JsonElement>(creditReturnPath + "?locationId=" + locationId);
        Assert.Equal(0m, fullyReturned.GetProperty("outstanding").GetDecimal());
        Assert.Equal("Paid", fullyReturned.GetProperty("paymentStatus").GetString());
        Assert.Equal(0m, fullyReturned.GetProperty("netSettledAmount").GetDecimal());
        var cashAfterCreditReturn = await owner.GetFromJsonAsync<JsonElement>(RegisterSummary(ownerRegisterId));
        Assert.Equal(cashBeforeCreditReturn.GetProperty("expectedCash").GetDecimal(), cashAfterCreditReturn.GetProperty("expectedCash").GetDecimal());
        Assert.Equal(cashBeforeCreditReturn.GetProperty("cashRefunds").GetDecimal(), cashAfterCreditReturn.GetProperty("cashRefunds").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.RetailCashReturns.CountAsync(x => x.SaleId == returnInvoiceId && x.RegisterSessionId == null));
            Assert.Equal(20m, await db.RetailCashReturns.Where(x => x.SaleId == returnInvoiceId).SumAsync(x => x.Total));
            Assert.Equal(2, await db.RetailStockMovements.CountAsync(x => x.BusinessId == businessId &&
                x.ProductId == packProductId && x.SourceType == "CreditReturnLine"));
            Assert.Equal(3.5m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                x.ProductId == packProductId).Select(x => x.Quantity).SingleAsync());
        }
        // Complete the same tenant workflow with a real branch transfer and closing.
        long branchId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var branch = new BusinessLocation
            {
                BusinessId = businessId, Name = "Acceptance Branch", Code = "ACC2", IsPrimary = false
            };
            db.BusinessLocations.Add(branch);
            await db.SaveChangesAsync();
            branchId = branch.Id;
        }
        // The acceptance fixture must have exactly one primary branch. Verify the same
        // SQL-backed role and location contract before running the external browser suite.
        foreach (var (client, role, expectedLocations) in new[]
        {
            (owner, "Owner", new[] { locationId, branchId }),
            (manager, "Manager", new[] { locationId }),
            (cashier, "Cashier", new[] { locationId })
        })
        {
            var roleDashboard = await client.GetFromJsonAsync<JsonElement>(prefix + "/dashboard");
            Assert.Equal(role, roleDashboard.GetProperty("roleCode").GetString());
            Assert.Equal(expectedLocations, roleDashboard.GetProperty("locations").EnumerateArray()
                .Select(x => x.GetProperty("id").GetInt64()).ToArray());
        }
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(prefix + "/stock/locations/" + branchId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(prefix + "/stock/locations/" + locationId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(prefix + "/stock/locations/" + branchId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cashier.GetAsync(prefix + "/cash-sales/products?locationId=" + locationId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(prefix + "/cash-sales/products?locationId=" + branchId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(prefix + "/dashboard")).StatusCode);
        var team = await owner.GetFromJsonAsync<JsonElement>(prefix + "/staff");
        var managerUser = team.EnumerateArray().Single(x => x.GetProperty("roleCode").GetString() == "Manager").GetProperty("userId").GetInt64();
        var cashierUser = team.EnumerateArray().Single(x => x.GetProperty("roleCode").GetString() == "Cashier").GetProperty("userId").GetInt64();
        foreach (var (staffClient, staffId) in new[] { (manager, managerUser), (cashier, cashierUser) })
        {
            var assignmentPath = prefix + "/staff/" + staffId + "/locations";
            var assignment = new { locationIds = new[] { branchId }, expectedLocationIds = new[] { locationId } };
            Assert.Equal(HttpStatusCode.NotFound, (await Put(staffClient, assignmentPath, assignment)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Put(owner, assignmentPath, assignment)).StatusCode);
            var branchDashboard = await staffClient.GetFromJsonAsync<JsonElement>(prefix + "/dashboard");
            Assert.Equal(new[] { branchId }, branchDashboard.GetProperty("locations").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToArray());
            Assert.Equal(HttpStatusCode.OK, (await staffClient.GetAsync(prefix + "/cash-sales/products?locationId=" + branchId)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await staffClient.GetAsync(prefix + "/cash-sales/products?locationId=" + locationId)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Put(owner, assignmentPath, new { locationIds = Array.Empty<long>(), expectedLocationIds = new[] { branchId } })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await staffClient.GetAsync(prefix + "/cash-sales/products?locationId=" + branchId)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Put(owner, assignmentPath, new { locationIds = new[] { locationId }, expectedLocationIds = Array.Empty<long>() })).StatusCode);
        }
        // Seed a catalogue fixture for the real HTTPS browser acceptance of hierarchy adoption.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var group = new GlobalCategory { Name = "Browser Global Group", NameKey = "BROWSER GLOBAL GROUP" };
            db.GlobalCategories.Add(group);
            await db.SaveChangesAsync();
            var subgroup = new GlobalCategory { Name = "Browser Global Subgroup", NameKey = "BROWSER GLOBAL SUBGROUP", ParentId = group.Id };
            db.GlobalCategories.Add(subgroup);
            await db.SaveChangesAsync();
            var leaf = new GlobalCategory { Name = "Browser Global Leaf", NameKey = "BROWSER GLOBAL LEAF", ParentId = subgroup.Id };
            var brand = new GlobalBrand { Name = "Browser Global Brand", NameKey = "BROWSER GLOBAL BRAND" };
            var unit = new GlobalUnit { Name = "Browser Global Unit", NameKey = "BROWSER GLOBAL UNIT", Code = "BROWSERUNIT" };
            db.GlobalCategories.Add(leaf); db.GlobalBrands.Add(brand); db.GlobalUnits.Add(unit);
            await db.SaveChangesAsync();
            GlobalProduct BrowserCatalogueItem(string name) => new()
            {
                Name = name, NameKey = name.ToUpperInvariant(), Category = leaf.Name, Brand = brand.Name, Unit = unit.Code,
                PackSize = "1", GlobalCategoryId = leaf.Id, GlobalBrandId = brand.Id, GlobalUnitId = unit.Id, Revision = 1, CreatedAtUtc = DateTime.UtcNow
            };
            var hierarchy = BrowserCatalogueItem("Browser Global Hierarchy Product");
            var bulkOne = BrowserCatalogueItem("Browser Bulk Product One");
            var bulkTwo = BrowserCatalogueItem("Browser Bulk Product Two");
            var template = new StarterTemplate { Name = "Browser Kirana Starter", NameKey = "BROWSER KIRANA STARTER", Revision = 1 };
            var scanProduct = BrowserCatalogueItem("Browser Scan Product");
            scanProduct.Barcode = "04006381333931";
            var csvProduct = BrowserCatalogueItem("Browser CSV Product");
            csvProduct.Barcode = "05901234123457";
            db.GlobalProducts.AddRange(hierarchy, bulkOne, bulkTwo, scanProduct, csvProduct);
            for (var index = 0; index < 100; index++)
            {
                var digits = "2912345" + index.ToString("D5");
                var sum = digits.Select((ch, i) => (ch - '0') * (i % 2 == 0 ? 1 : 3)).Sum();
                var item = BrowserCatalogueItem("Browser Large Import " + index.ToString("D3"));
                item.Barcode = "0" + digits + ((10 - sum % 10) % 10);
                db.GlobalProducts.Add(item);
            }
            db.StarterTemplates.Add(template);
            await db.SaveChangesAsync();
            db.StarterTemplateProducts.AddRange(new StarterTemplateProduct { StarterTemplateId = template.Id, GlobalProductId = bulkOne.Id },
                new StarterTemplateProduct { StarterTemplateId = template.Id, GlobalProductId = bulkTwo.Id });
            await db.SaveChangesAsync();
        }

        var transferPath = prefix + "/stock/transfers";
        var dispatched = await Post(owner, transferPath, new
        {
            fromLocationId = locationId, toLocationId = branchId, reason = "Replenish acceptance branch",
            requestKey = "sql-acceptance-transfer-001", dispatchNow = true,
            lines = new[] { new { productId = packProductId, quantity = 1m } }
        });
        Assert.Equal(HttpStatusCode.OK, dispatched.StatusCode);
        var transferId = (await dispatched.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var transferDetailPath = transferPath + "/" + transferId;
        var dispatchedDetail = await owner.GetFromJsonAsync<JsonElement>(transferDetailPath);
        var transferLineId = dispatchedDetail.GetProperty("lines")[0].GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, transferDetailPath + "/receive", new
        {
            lineId = transferLineId, quantity = 1m, kind = "Received", reason = "",
            requestKey = "sql-acceptance-transfer-receive", expectedRemaining = 1m
        })).StatusCode);
        Assert.Equal("Completed", (await owner.GetFromJsonAsync<JsonElement>(transferDetailPath))
            .GetProperty("transfer").GetProperty("status").GetString());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var (location, expectedQuantity) in new[] { (locationId, 2.5m), (branchId, 1m) })
            {
                Assert.Equal(expectedQuantity, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                    x.LocationId == location && x.ProductId == packProductId).Select(x => x.Quantity).SingleAsync());
                Assert.Equal(expectedQuantity, await db.RetailStockMovements.Where(x => x.BusinessId == businessId &&
                    x.LocationId == location && x.ProductId == packProductId).SumAsync(x => x.QuantityChange));
            }
        }
        // Practical unit acceptance: all documents are created through the existing APIs.
        // Use independent products and exact base cost to verify both quantity and value.
        foreach (var (key, baseCode, packCode, factor, orderedQty, soldQty, returnedQty) in new[]
        {
            ("WHEAT", "WHTKG", "WHTQTL", 100m, 10m, 5m, 1m),
            ("RICE", "UAKG", "UABAG", 25m, 10m, 2.5m, 1m),
            ("BISCUIT", "UAPCS", "UABOX", 24m, 5m, 7m, 1m),
            ("OIL", "UALTR", "UATIN", 15m, 10m, 2.75m, 1m),
            ("CLOTH", "UAMTR", "UAROLL", 100m, 5m, 3.5m, 1m),
            ("EGG", "UAEACH", "UATRAY", 30m, 10m, 12m, 1m),
            ("LOOSE", "UALOOSEKG", "", 1m, 12.750m, 0.625m, 1.25m)
        })
        {
            var baseCost = key == "WHEAT" ? 25m : 10m;
            var baseSalePrice = key == "WHEAT" ? 30m : 20m;
            var practicalBaseId = await Created(prefix + "/units", new { name = "QA " + baseCode, code = baseCode });
            long? practicalPackId = packCode.Length == 0 ? null :
                await Created(prefix + "/units", new { name = "QA " + packCode, code = packCode });
            var practicalProductId = await Created(prefix + "/products", new
            {
                name = "Unit acceptance " + key, sku = "UA-" + key, categoryId, unitId = practicalBaseId,
                salePrice = baseSalePrice, taxClassification = "", isActive = true,
                conversions = practicalPackId.HasValue
                    ? new[] { new { unitId = practicalPackId.Value, factor, salePrice = key == "WHEAT" ? (decimal?)2800m : null } }
                    : []
            });
            var practicalOrderId = await Created(purchasePath, new
            {
                locationId, supplierId, requestKey = "sql-unit-order-" + key,
                lines = new[] { new { productId = practicalProductId, quantity = orderedQty,
                    unitCost = factor * baseCost, unitId = practicalPackId,
                    expectedFactor = practicalPackId.HasValue ? (decimal?)factor : null,
                    expectedBaseUnitCode = baseCode } }
            });
            var practicalOrderPath = purchasePath + "/" + practicalOrderId;
            var practicalOrder = (await owner.GetFromJsonAsync<JsonElement>(practicalOrderPath)).GetProperty("lines")[0];
            Assert.Equal(orderedQty * factor, practicalOrder.GetProperty("baseOrderedQuantity").GetDecimal());
            Assert.Equal(practicalPackId.HasValue ? packCode : baseCode, practicalOrder.GetProperty("unitCode").GetString());
            Assert.Equal(HttpStatusCode.OK, (await Post(owner, practicalOrderPath + "/approve", new { })).StatusCode);
            var practicalReceivePath = practicalOrderPath + "/receivings";

            async Task VerifyPracticalStock(decimal expectedQuantity, int movements)
            {
                using var scope = factory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var balance = await db.RetailStockBalances.AsNoTracking().SingleAsync(x =>
                    x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == practicalProductId);
                Assert.Equal(expectedQuantity, balance.Quantity);
                Assert.Equal(expectedQuantity * baseCost, balance.InventoryValue);
                var ledger = await db.RetailStockMovements.AsNoTracking().Where(x =>
                    x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == practicalProductId).ToListAsync();
                Assert.Equal(movements, ledger.Count);
                Assert.Equal(expectedQuantity, ledger.Sum(x => x.QuantityChange));
                Assert.Equal(expectedQuantity * baseCost, ledger.Sum(x => x.MovementValue));
            }
            async Task<string> DraftPracticalReceipt(decimal quantity, string suffix)
            {
                var id = await Created(practicalReceivePath, new
                {
                    requestKey = "sql-unit-receive-" + key + suffix,
                    lines = new[] { new { purchaseOrderLineId = practicalOrder.GetProperty("id").GetInt64(), quantity } }
                });
                return practicalReceivePath + "/" + id;
            }
            async Task PostPracticalReceipt(string receiptPath)
            {
                Assert.Equal(HttpStatusCode.OK, (await Post(owner, receiptPath + "/post", new { })).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await Post(owner, receiptPath + "/post", new { })).StatusCode);
            }
            var receiptCount = 1;
            var practicalReceiptPath = await DraftPracticalReceipt(key == "WHEAT" ? 6m : orderedQty, "");
            if (key == "WHEAT")
            {
                using (var scope = factory.Services.CreateScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    Assert.False(await db.RetailStockBalances.AnyAsync(x => x.BusinessId == businessId && x.ProductId == practicalProductId));
                    Assert.False(await db.RetailStockMovements.AnyAsync(x => x.BusinessId == businessId && x.ProductId == practicalProductId));
                }
                await PostPracticalReceipt(practicalReceiptPath);
                await VerifyPracticalStock(600m, 1);
                var partialLine = (await owner.GetFromJsonAsync<JsonElement>(practicalOrderPath)).GetProperty("lines")[0];
                Assert.Equal(4m, partialLine.GetProperty("remainingQuantity").GetDecimal());
                Assert.Equal(600m, partialLine.GetProperty("baseReceivedQuantity").GetDecimal());
                practicalReceiptPath = await DraftPracticalReceipt(4m, "-remaining");
                await VerifyPracticalStock(600m, 1);
                receiptCount = 2;
            }
            await PostPracticalReceipt(practicalReceiptPath);
            await VerifyPracticalStock(orderedQty * factor, receiptCount);
            var completeLine = (await owner.GetFromJsonAsync<JsonElement>(practicalOrderPath)).GetProperty("lines")[0];
            Assert.Equal(0m, completeLine.GetProperty("remainingQuantity").GetDecimal());
            Assert.Equal(orderedQty * factor, completeLine.GetProperty("baseReceivedQuantity").GetDecimal());
            var mixedSoldQuantity = 0m;
            var mixedMovements = 0;
            if (key == "WHEAT")
            {
                var mixedLines = new[]
                {
                    new { productId = practicalProductId, quantity = 1m, expectedUnitPrice = 2800m,
                        unitId = practicalPackId, expectedFactor = (decimal?)100m, expectedBaseUnitCode = baseCode },
                    new { productId = practicalProductId, quantity = 5m, expectedUnitPrice = 30m,
                        unitId = (long?)null, expectedFactor = (decimal?)null, expectedBaseUnitCode = baseCode }
                };
                var mixed = new { locationId, requestKey = "sql-wheat-mixed-units-sale", tendered = 2950m, lines = mixedLines };
                // Both lines separately fit; the combined quantity must not oversell.
                var oversell = await Post(cashier, packSalePath, mixed with {
                    requestKey = "sql-wheat-mixed-oversell", tendered = 31000m,
                    lines = new[] { mixedLines[0] with { quantity = 10m }, mixedLines[1] }
                });
                Assert.False(oversell.IsSuccessStatusCode);
                await VerifyPracticalStock(1000m, 2);
                var duplicate = await Post(cashier, packSalePath, mixed with {
                    requestKey = "sql-wheat-duplicate-unit", tendered = 5600m,
                    lines = new[] { mixedLines[0], mixedLines[0] }
                });
                Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
                using var mixedResponse = await Post(cashier, packSalePath, mixed);
                Assert.Equal(HttpStatusCode.OK, mixedResponse.StatusCode);
                var mixedReceipt = await mixedResponse.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal(2950m, mixedReceipt.GetProperty("total").GetDecimal());
                var receiptLines = mixedReceipt.GetProperty("lines").EnumerateArray().ToArray();
                Assert.Equal(2, receiptLines.Length);
                Assert.Equal(105m, receiptLines.Sum(x => x.GetProperty("baseQuantity").GetDecimal()));
                Assert.Equal(2800m, receiptLines.Single(x => x.GetProperty("unitCode").GetString() == packCode)
                    .GetProperty("lineTotal").GetDecimal());
                Assert.Equal(150m, receiptLines.Single(x => x.GetProperty("unitCode").GetString() == baseCode)
                    .GetProperty("lineTotal").GetDecimal());
                using var mixedReplay = await Post(cashier, packSalePath, mixed with { lines = mixedLines.Reverse().ToArray() });
                Assert.Equal(HttpStatusCode.OK, mixedReplay.StatusCode);
                Assert.Equal(mixedReceipt.GetProperty("id").GetInt64(),
                    (await mixedReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
                await VerifyPracticalStock(895m, 4);
                mixedSoldQuantity = 105m;
                mixedMovements = 2;
            }
            var practicalSale = new { locationId, requestKey = "sql-unit-sale-" + key, tendered = soldQty * baseSalePrice,
                lines = new[] { new { productId = practicalProductId, quantity = soldQty,
                    expectedUnitPrice = baseSalePrice, expectedBaseUnitCode = baseCode } } };
            using var practicalSold = await Post(cashier, packSalePath, practicalSale);
            Assert.Equal(HttpStatusCode.OK, practicalSold.StatusCode);
            Assert.Equal(soldQty * baseSalePrice, (await practicalSold.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("lines")[0].GetProperty("lineTotal").GetDecimal());
            Assert.Equal(HttpStatusCode.OK, (await Post(cashier, packSalePath, practicalSale)).StatusCode);
            await VerifyPracticalStock(orderedQty * factor - mixedSoldQuantity - soldQty, receiptCount + mixedMovements + 1);
            var practicalReturnPath = practicalReceiptPath + "/returns";
            var practicalReturnLine = (await owner.GetFromJsonAsync<JsonElement>(practicalReturnPath)).GetProperty("lines")[0];
            Assert.Equal(factor, practicalReturnLine.GetProperty("factor").GetDecimal());
            var practicalReturn = new { receivingLineId = practicalReturnLine.GetProperty("id").GetInt64(),
                quantity = returnedQty, expectedReturned = 0m, requestKey = "sql-unit-return-" + key, reason = "Unit acceptance supplier return" };
            Assert.Equal(HttpStatusCode.OK, (await Post(owner, practicalReturnPath, practicalReturn)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(owner, practicalReturnPath, practicalReturn)).StatusCode);
            await VerifyPracticalStock(orderedQty * factor - mixedSoldQuantity - soldQty - returnedQty * factor, receiptCount + mixedMovements + 2);
            Assert.Equal(returnedQty, (await owner.GetFromJsonAsync<JsonElement>(practicalReturnPath))
                .GetProperty("lines")[0].GetProperty("returned").GetDecimal());
        }

        // Kirana lifecycle with changing wholesale prices. Supplier settlement is
        // external to the POS drawer; inventory returns use current weighted cost.
        var kiranaCashBefore = (await owner.GetFromJsonAsync<JsonElement>(RegisterSummary(cashierRegisterId)))
            .GetProperty("expectedCash").GetDecimal();
        var kiranaKgId = await Created(prefix + "/units", new { name = "Kirana test kilogram", code = "KNPKG" });
        var kiranaSugarId = await Created(prefix + "/products", new {
            name = "Kirana sugar", sku = "KNP-SUGAR", categoryId, unitId = kiranaKgId,
            salePrice = 50m, taxClassification = "", isActive = true
        });
        var kiranaReceipts = new List<string>();
        foreach (var (index, quantity, rate) in new[] { (1, 100m, 42m), (2, 50m, 44m), (3, 50m, 46m) })
        {
            var id = await Created(purchasePath, new {
                locationId, supplierId, requestKey = "kanpur-sugar-purchase-" + index,
                lines = new[] { new { productId = kiranaSugarId, quantity, unitCost = rate, expectedBaseUnitCode = "KNPKG" } }
            });
            var orderUrl = purchasePath + "/" + id;
            var line = (await owner.GetFromJsonAsync<JsonElement>(orderUrl)).GetProperty("lines")[0];
            Assert.Equal(rate, line.GetProperty("unitCost").GetDecimal());
            Assert.Equal(HttpStatusCode.OK, (await Post(owner, orderUrl + "/approve", new { })).StatusCode);
            var receiptUrl = orderUrl + "/receivings";
            var receiptId = await Created(receiptUrl, new {
                requestKey = "kanpur-sugar-receiving-" + index,
                lines = new[] { new { purchaseOrderLineId = line.GetProperty("id").GetInt64(), quantity } }
            });
            var postedUrl = receiptUrl + "/" + receiptId;
            Assert.Equal(HttpStatusCode.OK, (await Post(owner, postedUrl + "/post", new { })).StatusCode);
            kiranaReceipts.Add(postedUrl);
        }
        async Task VerifySugar(decimal quantity, decimal value, int movementCount)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var balance = await db.RetailStockBalances.AsNoTracking().SingleAsync(x =>
                x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == kiranaSugarId);
            Assert.Equal(quantity, balance.Quantity);
            Assert.Equal(value, balance.InventoryValue);
            var ledger = await db.RetailStockMovements.AsNoTracking().Where(x =>
                x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == kiranaSugarId).ToListAsync();
            Assert.Equal(movementCount, ledger.Count);
            Assert.Equal(quantity, ledger.Sum(x => x.QuantityChange));
            Assert.Equal(value, ledger.Sum(x => x.MovementValue));
        }
        await VerifySugar(200m, 8700m, 3);
        var kiranaSale = new { locationId, requestKey = "kanpur-sugar-cash-sale", tendered = 1000m,
            lines = new[] { new { productId = kiranaSugarId, quantity = 20m, expectedUnitPrice = 50m,
                expectedBaseUnitCode = "KNPKG" } } };
        using var kiranaSaleResponse = await Post(cashier, packSalePath, kiranaSale);
        Assert.Equal(HttpStatusCode.OK, kiranaSaleResponse.StatusCode);
        Assert.Equal(1000m, (await kiranaSaleResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("lines")[0].GetProperty("lineTotal").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await Post(cashier, packSalePath, kiranaSale)).StatusCode);
        await VerifySugar(180m, 7830m, 4);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var cost = await db.RetailStockMovements.Where(x => x.BusinessId == businessId &&
                x.ProductId == kiranaSugarId && x.SourceType == "CashSaleLine").Select(x => x.MovementValue).SingleAsync();
            Assert.Equal(-870m, cost);
            Assert.Equal(130m, 1000m + cost);
        }
        var kiranaSupplierPath = kiranaReceipts[2] + "/supplier-account";
        var kiranaInvoice = new { kind = "Invoice", amount = 2300m, reference = "KNP-SUGAR-INV-3",
            requestKey = "kanpur-sugar-invoice-3", expectedOutstanding = 0m, confirmed = true };
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, kiranaSupplierPath, kiranaInvoice)).StatusCode);
        var kiranaPayment = new { kind = "Payment", amount = 1000m, reference = "KNP-SUGAR-PAY-3",
            requestKey = "kanpur-sugar-payment-3", expectedOutstanding = 2300m, confirmed = true };
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, kiranaSupplierPath, kiranaPayment)).StatusCode);
        var kiranaReturnPath = kiranaReceipts[2] + "/returns";
        var kiranaReturnLine = (await owner.GetFromJsonAsync<JsonElement>(kiranaReturnPath)).GetProperty("lines")[0];
        Assert.Equal(46m, kiranaReturnLine.GetProperty("unitCost").GetDecimal());
        Assert.Equal("KNPKG", kiranaReturnLine.GetProperty("baseUnitCode").GetString());
        var kiranaReturn = new { receivingLineId = kiranaReturnLine.GetProperty("id").GetInt64(),
            quantity = 10m, expectedReturned = 0m, requestKey = "kanpur-sugar-return-3", reason = "Supplier return" };
        using var kiranaReturnResponse = await Post(owner, kiranaReturnPath, kiranaReturn);
        Assert.Equal(HttpStatusCode.OK, kiranaReturnResponse.StatusCode);
        var kiranaReturnId = (await kiranaReturnResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, kiranaReturnPath, kiranaReturn)).StatusCode);
        await VerifySugar(170m, 7395m, 5);
        var kiranaBeforeCredit = await owner.GetFromJsonAsync<JsonElement>(kiranaSupplierPath);
        Assert.Equal(1300m, kiranaBeforeCredit.GetProperty("outstanding").GetDecimal());
        Assert.Equal(460m, Assert.Single(kiranaBeforeCredit.GetProperty("returns").EnumerateArray()).GetProperty("expectedCredit").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var cost = await db.RetailStockMovements.Where(x => x.BusinessId == businessId &&
                x.ProductId == kiranaSugarId && x.SourceType == "PurchaseReturn" && x.SourceId == kiranaReturnId)
                .Select(x => x.MovementValue).SingleAsync();
            Assert.Equal(-435m, cost);
        }
        var kiranaCredit = new { kind = "CreditNote", amount = 460m, reference = "KNP-SUGAR-CN-3",
            requestKey = "kanpur-sugar-credit-note-3", purchaseReturnId = kiranaReturnId,
            expectedOutstanding = 1300m, confirmed = true };
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, kiranaSupplierPath, kiranaCredit)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, kiranaSupplierPath, kiranaCredit)).StatusCode);
        var kiranaAccount = await owner.GetFromJsonAsync<JsonElement>(kiranaSupplierPath);
        Assert.Equal(2300m, kiranaAccount.GetProperty("billed").GetDecimal());
        Assert.Equal(1000m, kiranaAccount.GetProperty("paid").GetDecimal());
        Assert.Equal(460m, kiranaAccount.GetProperty("credited").GetDecimal());
        Assert.Equal(840m, kiranaAccount.GetProperty("outstanding").GetDecimal());
        Assert.Equal(kiranaCashBefore + 1000m,
            (await owner.GetFromJsonAsync<JsonElement>(RegisterSummary(cashierRegisterId))).GetProperty("expectedCash").GetDecimal());

        // Fractional receiving must preserve the rounded purchase line amount.
        // Two half units at 1.01 must post 0.51 + 0.50, not 0.51 + 0.51.
        var fractionalProductId = await Created(prefix + "/products", new {
            name = "Fractional purchase rounding", sku = "SQL-PUR-ROUNDING", categoryId,
            unitId = kiranaKgId, salePrice = 2m, taxClassification = "", isActive = true
        });
        var fractionalOrderId = await Created(purchasePath, new {
            locationId, supplierId, requestKey = "sql-purchase-fractional-rounding",
            lines = new[] { new { productId = fractionalProductId, quantity = 1m, unitCost = 1.01m,
                expectedBaseUnitCode = "KNPKG" } }
        });
        var fractionalOrderPath = purchasePath + "/" + fractionalOrderId;
        var fractionalLineId = (await owner.GetFromJsonAsync<JsonElement>(fractionalOrderPath))
            .GetProperty("lines")[0].GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, fractionalOrderPath + "/approve", new { })).StatusCode);
        foreach (var (index, expectedValue) in new[] { (1, 0.51m), (2, 0.50m) })
        {
            var fractionalReceivingId = await Created(fractionalOrderPath + "/receivings", new {
                requestKey = "sql-purchase-fractional-receipt-" + index,
                lines = new[] { new { purchaseOrderLineId = fractionalLineId, quantity = 0.5m } }
            });
            var fractionalReceivingPath = fractionalOrderPath + "/receivings/" + fractionalReceivingId;
            Assert.Equal(HttpStatusCode.OK, (await Post(owner, fractionalReceivingPath + "/post", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(owner, fractionalReceivingPath + "/post", new { })).StatusCode);
            var fractionalAccount = await owner.GetFromJsonAsync<JsonElement>(fractionalReceivingPath + "/supplier-account");
            Assert.Equal(expectedValue, fractionalAccount.GetProperty("receivedValue").GetDecimal());
            Assert.Equal(HttpStatusCode.OK, (await Post(owner, fractionalReceivingPath + "/supplier-account", new {
                kind = "Invoice", amount = expectedValue, reference = "SQL-FRACTIONAL-INV-" + index,
                requestKey = "sql-fractional-invoice-" + index, expectedOutstanding = 0m, confirmed = true
            })).StatusCode);
        }
        Assert.Equal("Closed", (await owner.GetFromJsonAsync<JsonElement>(fractionalOrderPath)).GetProperty("status").GetString());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var balance = await db.RetailStockBalances.AsNoTracking().SingleAsync(x =>
                x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == fractionalProductId);
            Assert.Equal(1m, balance.Quantity);
            Assert.Equal(1.01m, balance.InventoryValue);
            var moves = await db.RetailStockMovements.AsNoTracking().Where(x =>
                x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == fractionalProductId).ToListAsync();
            Assert.Equal(2, moves.Count);
            Assert.Equal(1.01m, moves.Sum(x => x.MovementValue));
            Assert.Equal(1m, moves.Sum(x => x.QuantityChange));
        }

        var closingSummary = await owner.GetFromJsonAsync<JsonElement>(RegisterSummary(cashierRegisterId));
        var expectedCash = closingSummary.GetProperty("expectedCash").GetDecimal();
        var closePath = prefix + "/cash-register/" + cashierRegisterId + "/close";
        var closing = new { locationId, expectedCash, actualCash = expectedCash, reason = "", requestKey = "sql-acceptance-closing-001" };
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, closePath, closing)).StatusCode);
        var closedReplay = await Post(owner, closePath, closing);
        Assert.Equal(HttpStatusCode.OK, closedReplay.StatusCode);
        Assert.Equal(0m, (await closedReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("variance").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var session = await db.RetailCashRegisterSessions.SingleAsync(x => x.Id == cashierRegisterId);
            Assert.NotNull(session.ClosedAtUtc);
            Assert.Equal(expectedCash, session.ClosingActualCash);
        }

        var adjustmentPath = $"{prefix}/stock/locations/{branchId}/adjustments";
        const decimal originalBranchValue = 8.33m;
        var adjustmentProduct = await Created(prefix + "/products", new {
            name = "Adjusted inventory", sku = "SQL-ADJUSTMENT-COST", categoryId, unitId, salePrice = 10m, taxClassification = ""
        });
        Assert.Equal(HttpStatusCode.Created, (await Post(owner, $"{prefix}/stock/locations/{branchId}/opening",
            new { productId = adjustmentProduct, quantity = 1m, openingUnitCost = originalBranchValue })).StatusCode);
        var positiveRequest = new {
            productId = adjustmentProduct, systemQuantity = 1m, countedQuantity = 2.25m, reason = "Physical Count"
        };
        var positiveAdjustment = await Created(adjustmentPath, positiveRequest);
        var positiveRetry = await Post(owner, adjustmentPath, positiveRequest);
        Assert.Equal(HttpStatusCode.OK, positiveRetry.StatusCode);
        Assert.Equal(positiveAdjustment, (await positiveRetry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        var positivePath = $"{adjustmentPath}/{positiveAdjustment}";
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, positivePath + "/review", new { approve = true })).StatusCode);
        var approvedPositiveRetry = await Post(owner, adjustmentPath, positiveRequest);
        Assert.Equal(HttpStatusCode.OK, approvedPositiveRetry.StatusCode);
        Assert.Equal(positiveAdjustment, (await approvedPositiveRetry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, positivePath + "/post", new { unitCost = 6.124m })).StatusCode);
        var costRequest = new { unitCost = 6.124m, costEvidence = "Supplier invoice 123" };
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, positivePath + "/post", costRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, positivePath + "/post", costRequest)).StatusCode);
        var changedCost = await Post(owner, positivePath + "/post", costRequest with { unitCost = 9m });
        Assert.Equal(HttpStatusCode.Conflict, changedCost.StatusCode);
        Assert.Equal("ADJUSTMENT_POST_CHANGED", (await changedCost.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, positivePath + "/post",
            costRequest with { costEvidence = "Different invoice" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, positivePath + "/post", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, positivePath + "/post",
            costRequest with { costEvidence = " Supplier invoice 123 " })).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var postedAdjustment = await db.RetailStockAdjustments.SingleAsync(x => x.Id == positiveAdjustment);
            Assert.Equal(costRequest.unitCost, postedAdjustment.PostedUnitCost);
            Assert.Equal(costRequest.costEvidence, postedAdjustment.CostEvidence);
            var movement = await db.RetailStockMovements.SingleAsync(x => x.BusinessId == businessId &&
                x.SourceType == "Adjustment" && x.SourceId == positiveAdjustment);
            Assert.Equal(7.66m, movement.MovementValue);
            var balance = await db.RetailStockBalances.SingleAsync(x => x.BusinessId == businessId &&
                x.LocationId == branchId && x.ProductId == adjustmentProduct);
            Assert.Equal(2.25m, balance.Quantity);
            Assert.Equal(originalBranchValue + 7.66m, balance.InventoryValue);
        }

        var adjustmentReconciliation = $"{prefix}/stock/locations/{branchId}/reconciliation/{adjustmentProduct}";
        var valued = await owner.GetFromJsonAsync<JsonElement>(adjustmentReconciliation);
        Assert.Equal("Matched", valued.GetProperty("status").GetString());
        Assert.Equal("Matched", valued.GetProperty("valueStatus").GetString());
        Assert.Equal(15.99m, valued.GetProperty("ledgerValue").GetDecimal());
        // Deliberate test-only corruption: correct quantity but wrong recorded value.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.RetailStockBalances.Where(x => x.BusinessId == businessId && x.LocationId == branchId &&
                x.ProductId == adjustmentProduct).ExecuteUpdateAsync(set => set.SetProperty(x => x.InventoryValue, 16.99m));
        }
        var valueMismatch = await owner.GetFromJsonAsync<JsonElement>(adjustmentReconciliation);
        Assert.Equal("Matched", valueMismatch.GetProperty("status").GetString());
        Assert.Equal("Mismatch", valueMismatch.GetProperty("valueStatus").GetString());
        Assert.Equal(1m, valueMismatch.GetProperty("valueDifference").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.RetailStockBalances.Where(x => x.BusinessId == businessId && x.LocationId == branchId &&
                x.ProductId == adjustmentProduct).ExecuteUpdateAsync(set => set.SetProperty(x => x.InventoryValue, 15.99m));
        }

        var currentSettings = await owner.GetFromJsonAsync<JsonElement>(billingSettingsPath);
        var policy = new { cashSalesEnabled = true, creditSalesEnabled = true,
            expectedRevision = currentSettings.GetProperty("revision").GetInt32(), reason = "Set verified POS pricing preferences",
            allowProductPriceEditing = true, preventSellingBelowCost = true, enableDiscount = true,
            discountType = "GrossProfitPercentage", maximumDiscountLimit = 40m };
        Assert.Equal(HttpStatusCode.NotFound, (await Put(manager, billingSettingsPath, policy)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, billingSettingsPath, policy with { maximumDiscountLimit = 101m })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, billingSettingsPath, policy)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, billingSettingsPath, policy)).StatusCode);
        var savedPolicy = await owner.GetFromJsonAsync<JsonElement>(billingSettingsPath);
        Assert.True(savedPolicy.GetProperty("allowProductPriceEditing").GetBoolean());
        Assert.True(savedPolicy.GetProperty("preventSellingBelowCost").GetBoolean());
        Assert.True(savedPolicy.GetProperty("enableDiscount").GetBoolean());
        Assert.Equal("GrossProfitPercentage", savedPolicy.GetProperty("discountType").GetString());
        Assert.Equal(40m, savedPolicy.GetProperty("maximumDiscountLimit").GetDecimal());
        var pricingRevision = savedPolicy.GetProperty("revision").GetInt32();
        var pricedProduct = await Created(prefix + "/products", new {
            name = "Priced inventory", sku = "SQL-PRICING", categoryId, unitId, salePrice = 1000m, taxClassification = ""
        });
        Assert.Equal(HttpStatusCode.Created, (await Post(owner, stockPath + "/opening",
            new { productId = pricedProduct, quantity = 4m, openingUnitCost = 700m })).StatusCode);
        var pricedBasket = new { locationId, pricingRevision, discountAmount = 70m, tendered = 880m,
            requestKey = "sql-priced-checkout-001",
            lines = new[] { new { productId = pricedProduct, quantity = 1m, expectedUnitPrice = 1000m, editedUnitPrice = 950m } } };
        var pricingPath = prefix + "/cash-sales/pricing-quote";
        using var pricedQuote = await Post(cashier, pricingPath, pricedBasket);
        Assert.Equal(HttpStatusCode.OK, pricedQuote.StatusCode);
        var quoteData = await pricedQuote.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(70m, quoteData.GetProperty("maximumDiscount").GetDecimal());
        Assert.Equal(880m, quoteData.GetProperty("total").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, prefix + "/cash-sales", pricedBasket with { discountAmount = 70.01m })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, prefix + "/cash-sales", pricedBasket with { pricingRevision = pricingRevision - 1 })).StatusCode);
        var raisedBasket = pricedBasket with { discountAmount = 120.01m,
            lines = new[] { pricedBasket.lines[0] with { editedUnitPrice = 1500m } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(cashier, pricingPath, raisedBasket)).StatusCode);
        var belowCost = pricedBasket with { discountAmount = 0m,
            lines = new[] { pricedBasket.lines[0] with { editedUnitPrice = 699.99m } } };
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cashier, pricingPath, belowCost)).StatusCode);
        var unknownProduct = await Created(prefix + "/products", new {
            name = "Inventory awaiting cost", sku = "SQL-PRICING-UNKNOWN", categoryId, unitId, salePrice = 500m, taxClassification = ""
        });
        Assert.Equal(HttpStatusCode.Created, (await Post(owner, stockPath + "/opening",
            new { productId = unknownProduct, quantity = 1m })).StatusCode);
        var unknownValuation = await owner.GetFromJsonAsync<JsonElement>(stockPath + "/reconciliation/" + unknownProduct);
        Assert.Equal("Matched", unknownValuation.GetProperty("status").GetString());
        Assert.Equal("Unknown", unknownValuation.GetProperty("valueStatus").GetString());
        Assert.Equal(JsonValueKind.Null, unknownValuation.GetProperty("ledgerValue").ValueKind);
        using var unknownCost = await Post(cashier, pricingPath, pricedBasket with { discountAmount = 0m,
            lines = new[] { new { productId = unknownProduct, quantity = 1m, expectedUnitPrice = 500m, editedUnitPrice = 500m } } });
        Assert.Equal(HttpStatusCode.Conflict, unknownCost.StatusCode);
        Assert.Equal("INVENTORY_COST_UNKNOWN", (await unknownCost.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        using var pricedReceipt = await Post(owner, prefix + "/cash-sales", pricedBasket);
        Assert.Equal(HttpStatusCode.OK, pricedReceipt.StatusCode);
        var pricedSale = await pricedReceipt.Content.ReadFromJsonAsync<JsonElement>();
        var pricedLine = pricedSale.GetProperty("lines")[0];
        Assert.Equal(1000m, pricedLine.GetProperty("originalUnitPrice").GetDecimal());
        Assert.Equal(950m, pricedLine.GetProperty("unitPrice").GetDecimal());
        Assert.Equal(70m, pricedLine.GetProperty("allocatedDiscount").GetDecimal());
        Assert.Equal(880m, pricedLine.GetProperty("lineTotal").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, prefix + "/cash-sales", pricedBasket)).StatusCode);
        var pricedReturn = await Post(owner, prefix + "/cash-sales/business-receipts/" + pricedSale.GetProperty("id").GetInt64() + "/returns",
            new { locationId, requestKey = "sql-priced-return-001", reason = "Partial priced return", expectedRefund = 440m,
                cashRefundConfirmed = true, lines = new[] { new { lineId = pricedLine.GetProperty("id").GetInt64(), quantity = .5m, restock = true } } });
        Assert.Equal(HttpStatusCode.OK, pricedReturn.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var balance = await db.RetailStockBalances.SingleAsync(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == pricedProduct);
            Assert.Equal(3.5m, balance.Quantity);
            Assert.Equal(2450m, balance.InventoryValue);
        }

        // Mixed-unit billing must share stock and cost, including the GP discount budget.
        var wheatKgId = await Created(prefix + "/units", new { name = "Pricing wheat kilogram", code = "PWKG" });
        var wheatQtlId = await Created(prefix + "/units", new { name = "Pricing wheat quintal", code = "PWQTL" });
        var wheatPricingId = await Created(prefix + "/products", new {
            name = "Wheat pricing reconciliation", sku = "SQL-WHEAT-PRICING", categoryId, unitId = wheatKgId,
            salePrice = 30m, taxClassification = "",
            conversions = new[] { new { unitId = wheatQtlId, factor = 100m, salePrice = 2800m } }
        });
        Assert.Equal(HttpStatusCode.Created, (await Post(owner, stockPath + "/opening",
            new { productId = wheatPricingId, quantity = 1000m, openingUnitCost = 25m })).StatusCode);
        var wheatPricingLines = new[]
        {
            new { productId = wheatPricingId, quantity = 1m, expectedUnitPrice = 2800m,
                unitId = (long?)wheatQtlId, expectedFactor = (decimal?)100m,
                expectedBaseUnitCode = "PWKG", editedUnitPrice = (decimal?)null },
            new { productId = wheatPricingId, quantity = 5m, expectedUnitPrice = 30m,
                unitId = (long?)null, expectedFactor = (decimal?)null,
                expectedBaseUnitCode = "PWKG", editedUnitPrice = (decimal?)null }
        };
        var wheatPricingBasket = new { locationId, pricingRevision, discountAmount = 130m,
            tendered = 2820m, requestKey = "sql-wheat-gp-pricing", lines = wheatPricingLines };
        async Task VerifyWheatPricingStock(decimal quantity, decimal value, int count)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var balance = await db.RetailStockBalances.AsNoTracking().SingleAsync(x =>
                x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == wheatPricingId);
            Assert.Equal(quantity, balance.Quantity);
            Assert.Equal(value, balance.InventoryValue);
            var movements = await db.RetailStockMovements.AsNoTracking().Where(x =>
                x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == wheatPricingId).ToListAsync();
            Assert.Equal(count, movements.Count);
            Assert.Equal(quantity, movements.Sum(x => x.QuantityChange));
            Assert.Equal(value, movements.Sum(x => x.MovementValue));
        }
        using var wheatQuote = await Post(cashier, pricingPath, wheatPricingBasket);
        Assert.Equal(HttpStatusCode.OK, wheatQuote.StatusCode);
        var wheatQuoteData = await wheatQuote.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2950m, wheatQuoteData.GetProperty("subtotal").GetDecimal());
        Assert.Equal(130m, wheatQuoteData.GetProperty("maximumDiscount").GetDecimal());
        Assert.Equal(2820m, wheatQuoteData.GetProperty("total").GetDecimal());
        using var wheatExcessDiscount = await Post(owner, packSalePath, wheatPricingBasket with { discountAmount = 130.01m });
        Assert.Equal(HttpStatusCode.BadRequest, wheatExcessDiscount.StatusCode);
        Assert.Equal("DISCOUNT_LIMIT", (await wheatExcessDiscount.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        using var wheatBelowCost = await Post(cashier, pricingPath, wheatPricingBasket with {
            discountAmount = 0m, lines = new[] { wheatPricingLines[0] with { editedUnitPrice = 2499.99m }, wheatPricingLines[1] }
        });
        Assert.Equal(HttpStatusCode.Conflict, wheatBelowCost.StatusCode);
        Assert.Equal("BELOW_COST", (await wheatBelowCost.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        using var wheatOversellQuote = await Post(cashier, pricingPath, wheatPricingBasket with {
            discountAmount = 0m, lines = new[] { wheatPricingLines[0] with { quantity = 10m }, wheatPricingLines[1] }
        });
        Assert.Equal(HttpStatusCode.Conflict, wheatOversellQuote.StatusCode);
        await VerifyWheatPricingStock(1000m, 25000m, 1);
        using var wheatPricedReceipt = await Post(owner, packSalePath, wheatPricingBasket);
        Assert.Equal(HttpStatusCode.OK, wheatPricedReceipt.StatusCode);
        var wheatPricedSale = await wheatPricedReceipt.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2820m, wheatPricedSale.GetProperty("total").GetDecimal());
        var wheatPricedLines = wheatPricedSale.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal(2, wheatPricedLines.Length);
        Assert.Equal(130m, wheatPricedLines.Sum(x => x.GetProperty("allocatedDiscount").GetDecimal()));
        Assert.Equal(105m, wheatPricedLines.Sum(x => x.GetProperty("baseQuantity").GetDecimal()));
        using var wheatPricingReplay = await Post(owner, packSalePath, wheatPricingBasket with { lines = wheatPricingLines.Reverse().ToArray() });
        Assert.Equal(HttpStatusCode.OK, wheatPricingReplay.StatusCode);
        Assert.Equal(wheatPricedSale.GetProperty("id").GetInt64(),
            (await wheatPricingReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        await VerifyWheatPricingStock(895m, 22375m, 3);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var costs = await db.RetailStockMovements.AsNoTracking().Where(x =>
                x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == wheatPricingId &&
                x.SourceType == "CashSaleLine").ToListAsync();
            Assert.Equal(2, costs.Count);
            Assert.Equal(-2625m, costs.Sum(x => x.MovementValue));
            foreach (var line in wheatPricedLines)
            {
                var movement = costs.Single(x => x.SourceId == line.GetProperty("id").GetInt64());
                Assert.Equal(-line.GetProperty("baseQuantity").GetDecimal() * 25m, movement.MovementValue);
                Assert.True(line.GetProperty("lineTotal").GetDecimal() >= -movement.MovementValue!.Value);
            }
            Assert.Equal(195m, wheatPricedSale.GetProperty("total").GetDecimal() + costs.Sum(x => x.MovementValue));
        }

        // Exchange estimates use the combined replacement stock, including only sellable returns.
        var wheatReturnPath = packSalePath + "/business-receipts/" + wheatPricedSale.GetProperty("id").GetInt64();
        var wheatQtlLine = wheatPricedLines.Single(x => x.GetProperty("unitCode").GetString() == "PWQTL");
        var wheatKgLine = wheatPricedLines.Single(x => x.GetProperty("unitCode").GetString() == "PWKG");
        var wheatReturnLines = new[]
        {
            new { lineId = wheatQtlLine.GetProperty("id").GetInt64(), quantity = 1m, restock = true },
            new { lineId = wheatKgLine.GetProperty("id").GetInt64(), quantity = 2m, restock = true }
        };
        var wheatExchange = new { locationId, pricingRevision, returns = wheatReturnLines,
            replacements = wheatPricingLines, discountAmount = 0m };
        using var wheatExchangeQuote = await Post(owner, wheatReturnPath + "/exchange-estimate", wheatExchange);
        Assert.Equal(HttpStatusCode.OK, wheatExchangeQuote.StatusCode);
        var wheatExchangeData = await wheatExchangeQuote.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2950m, wheatExchangeData.GetProperty("replacementTotal").GetDecimal());
        Assert.Equal(2736m, wheatExchangeData.GetProperty("returnTotal").GetDecimal());
        using var wheatExchangeOversell = await Post(owner, wheatReturnPath + "/exchange-estimate", wheatExchange with {
            replacements = new[] { wheatPricingLines[0] with { quantity = 9m }, wheatPricingLines[1] with { quantity = 100m } }
        });
        Assert.Equal(HttpStatusCode.Conflict, wheatExchangeOversell.StatusCode);
        await VerifyWheatPricingStock(895m, 22375m, 3);

        // Changing today's alternate conversion must never reinterpret the original invoice.
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, prefix + "/products/" + wheatPricingId, new {
            name = "Wheat pricing reconciliation", sku = "SQL-WHEAT-PRICING", categoryId, unitId = wheatKgId,
            salePrice = 32m, taxClassification = "", isActive = true,
            conversions = new[] { new { unitId = wheatQtlId, factor = 90m, salePrice = 2700m } }
        })).StatusCode);
        var wheatReturnRequest = new { locationId, requestKey = "sql-wheat-mixed-unit-return",
            reason = "Return original invoice units", expectedRefund = 2736m, cashRefundConfirmed = true,
            lines = wheatReturnLines };
        using var wheatReturn = await Post(owner, wheatReturnPath + "/returns", wheatReturnRequest);
        Assert.Equal(HttpStatusCode.OK, wheatReturn.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, wheatReturnPath + "/returns", wheatReturnRequest)).StatusCode);
        await VerifyWheatPricingStock(997m, 24925m, 5);
        var wheatAfterReturn = (await owner.GetFromJsonAsync<JsonElement>(wheatReturnPath + "?locationId=" + locationId)).GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal(0m, wheatAfterReturn.Single(x => x.GetProperty("unitCode").GetString() == "PWQTL").GetProperty("remainingQuantity").GetDecimal());
        Assert.Equal(3m, wheatAfterReturn.Single(x => x.GetProperty("unitCode").GetString() == "PWKG").GetProperty("remainingQuantity").GetDecimal());

        // Post a real mixed-unit exchange using the remaining original KG line.
        // The original refund uses the old bill; replacements use today's prices and conversion.
        var wheatExchangePost = new { locationId, pricingRevision, discountAmount = 0m,
            requestKey = "sql-wheat-mixed-exchange-post", reason = "Mixed unit replacement",
            expectedSettlement = 2648m, settlementConfirmed = true,
            returns = new[] { wheatReturnLines[1] with { quantity = 3m } },
            replacements = new[] {
                wheatPricingLines[0] with { expectedFactor = (decimal?)90m, expectedUnitPrice = 2700m },
                wheatPricingLines[1] with { quantity = 1m, expectedUnitPrice = 32m }
            }
        };
        using var wheatPostedExchange = await Post(owner, wheatReturnPath + "/exchanges", wheatExchangePost);
        Assert.Equal(HttpStatusCode.OK, wheatPostedExchange.StatusCode);
        var wheatExchangeReceipt = await wheatPostedExchange.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(84m, wheatExchangeReceipt.GetProperty("returnTotal").GetDecimal());
        Assert.Equal(2732m, wheatExchangeReceipt.GetProperty("replacementTotal").GetDecimal());
        Assert.Equal(2648m, wheatExchangeReceipt.GetProperty("difference").GetDecimal());
        var wheatReplacementId = wheatExchangeReceipt.GetProperty("replacementSaleId").GetInt64();
        using var wheatExchangeReplay = await Post(owner, wheatReturnPath + "/exchanges",
            wheatExchangePost with { replacements = wheatExchangePost.replacements.Reverse().ToArray() });
        Assert.Equal(HttpStatusCode.OK, wheatExchangeReplay.StatusCode);
        Assert.Equal(wheatReplacementId, (await wheatExchangeReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("replacementSaleId").GetInt64());
        var wheatReplacement = await owner.GetFromJsonAsync<JsonElement>(
            packSalePath + "/business-receipts/" + wheatReplacementId + "?locationId=" + locationId);
        var wheatReplacementLines = wheatReplacement.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal(2, wheatReplacementLines.Length);
        Assert.Equal(91m, wheatReplacementLines.Sum(x => x.GetProperty("baseQuantity").GetDecimal()));
        Assert.Equal(2732m, wheatReplacement.GetProperty("total").GetDecimal());
        await VerifyWheatPricingStock(909m, 22725m, 8);

        var lowMarginProduct = await Created(prefix + "/products", new {
            name = "Low margin inventory", sku = "SQL-PRICING-MARGIN", categoryId, unitId, salePrice = 500m, taxClassification = ""
        });
        Assert.Equal(HttpStatusCode.Created, (await Post(owner, stockPath + "/opening",
            new { productId = lowMarginProduct, quantity = 1m, openingUnitCost = 600m })).StatusCode);
        using var grossOnly = await Put(owner, billingSettingsPath, policy with {
            expectedRevision = pricingRevision, preventSellingBelowCost = false });
        Assert.Equal(HttpStatusCode.OK, grossOnly.StatusCode);
        pricingRevision = (await grossOnly.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("settings").GetProperty("revision").GetInt32();
        foreach (var catalogueAmount in new[] { 500m, 600m })
        {
            if (catalogueAmount == 600m)
                Assert.Equal(HttpStatusCode.OK, (await Put(owner, prefix + "/products/" + lowMarginProduct, new {
                    name = "Low margin inventory", sku = "SQL-PRICING-MARGIN", categoryId, unitId,
                    salePrice = catalogueAmount, taxClassification = "", isActive = true })).StatusCode);
            using var marginQuote = await Post(cashier, pricingPath, new { locationId, pricingRevision,
                lines = new[] { new { productId = lowMarginProduct, quantity = 1m, expectedUnitPrice = catalogueAmount } } });
            Assert.Equal(HttpStatusCode.OK, marginQuote.StatusCode);
            Assert.Equal(0m, (await marginQuote.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("maximumDiscount").GetDecimal());
        }

        for (var flags = 0; flags < 8; flags++)
        {
            var edit = (flags & 1) != 0;
            var protect = (flags & 2) != 0;
            var discount = (flags & 4) != 0;
            using var update = await Put(owner, billingSettingsPath, policy with { expectedRevision = pricingRevision,
                allowProductPriceEditing = edit, preventSellingBelowCost = protect, enableDiscount = discount,
                discountType = "FixedAmount", maximumDiscountLimit = 150m });
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            pricingRevision = (await update.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("settings").GetProperty("revision").GetInt32();
            using var matrixQuote = await Post(cashier, pricingPath, pricedBasket with { pricingRevision = pricingRevision,
                discountAmount = discount ? 100m : 0m,
                lines = new[] { pricedBasket.lines[0] with { editedUnitPrice = edit ? 950m : 1000m } } });
            Assert.Equal(HttpStatusCode.OK, matrixQuote.StatusCode);
            Assert.Equal((edit ? 950m : 1000m) - (discount ? 100m : 0m),
                (await matrixQuote.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetDecimal());
            if (!edit)
                Assert.Equal(HttpStatusCode.BadRequest, (await Post(cashier, pricingPath,
                    pricedBasket with { pricingRevision = pricingRevision, discountAmount = 0m })).StatusCode);
            if (!discount)
                Assert.Equal(HttpStatusCode.BadRequest, (await Post(cashier, pricingPath, pricedBasket with {
                    pricingRevision = pricingRevision, discountAmount = .01m,
                    lines = new[] { pricedBasket.lines[0] with { editedUnitPrice = 1000m } }
                })).StatusCode);
        }
        using var billPercentage = await Put(owner, billingSettingsPath, policy with { expectedRevision = pricingRevision,
            discountType = "TotalBillPercentage", maximumDiscountLimit = 12m });
        Assert.Equal(HttpStatusCode.OK, billPercentage.StatusCode);
        pricingRevision = (await billPercentage.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("settings").GetProperty("revision").GetInt32();
        using var billQuote = await Post(cashier, pricingPath, pricedBasket with { pricingRevision = pricingRevision });
        Assert.Equal(HttpStatusCode.OK, billQuote.StatusCode);
        Assert.Equal(70m, (await billQuote.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("maximumDiscount").GetDecimal());
        using var unprotectedPercentage = await Put(owner, billingSettingsPath, policy with { expectedRevision = pricingRevision,
            preventSellingBelowCost = false, discountType = "TotalBillPercentage", maximumDiscountLimit = 12m });
        Assert.Equal(HttpStatusCode.OK, unprotectedPercentage.StatusCode);
        pricingRevision = (await unprotectedPercentage.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("settings").GetProperty("revision").GetInt32();
        using var roundedQuote = await Post(cashier, pricingPath, new { locationId, pricingRevision, discountAmount = 1.01m,
            lines = new[] { new { productId = lowMarginProduct, quantity = .2m, expectedUnitPrice = 600m },
                new { productId = pricedProduct, quantity = .12m, expectedUnitPrice = 1000m } } });
        Assert.Equal(HttpStatusCode.OK, roundedQuote.StatusCode);
        var rounded = await roundedQuote.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(238.99m, rounded.GetProperty("total").GetDecimal());
        Assert.Equal(.51m, rounded.GetProperty("lines")[1].GetProperty("allocatedDiscount").GetDecimal());
        Assert.Equal(.50m, rounded.GetProperty("lines")[0].GetProperty("allocatedDiscount").GetDecimal());
        // Fully discounted drafts previously reached the SQL Total > 0 constraint.
        using var fullDiscountPolicy = await Put(owner, billingSettingsPath, policy with {
            expectedRevision = pricingRevision, preventSellingBelowCost = false,
            discountType = "TotalBillPercentage", maximumDiscountLimit = 100m });
        Assert.Equal(HttpStatusCode.OK, fullDiscountPolicy.StatusCode);
        pricingRevision = (await fullDiscountPolicy.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("settings").GetProperty("revision").GetInt32();
        var zeroLines = new[] { new { productId = pricedProduct, quantity = 1m, expectedUnitPrice = 1000m } };
        using var zeroQuote = await Post(cashier, pricingPath, new { locationId, pricingRevision, discountAmount = 1000m, lines = zeroLines });
        Assert.Equal(HttpStatusCode.OK, zeroQuote.StatusCode);
        Assert.Equal(0m, (await zeroQuote.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetDecimal());
        const string zeroHoldKey = "sql-zero-value-held-bill-001";
        async Task<(int Drafts, int Sales, int Movements, decimal Quantity, decimal? Value)> HoldState()
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var balance = await db.RetailStockBalances.AsNoTracking().SingleAsync(x =>
                x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == pricedProduct);
            return (await db.RetailHeldBills.CountAsync(x => x.BusinessId == businessId),
                await db.RetailCashSales.CountAsync(x => x.BusinessId == businessId),
                await db.RetailStockMovements.CountAsync(x => x.BusinessId == businessId),
                balance.Quantity, balance.InventoryValue);
        }
        var beforeZeroHold = await HoldState();
        using var zeroHold = await Post(cashier, prefix + "/held-bills", new {
            locationId, pricingRevision, requestKey = zeroHoldKey, discountAmount = 1000m, items = zeroLines });
        Assert.Equal(HttpStatusCode.BadRequest, zeroHold.StatusCode);
        Assert.Equal("HELD_BILL_TOTAL_REQUIRED", (await zeroHold.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(beforeZeroHold, await HoldState());
        var concurrentPolicy = policy with { expectedRevision = pricingRevision, maximumDiscountLimit = 30m };
        var policyWrites = await Task.WhenAll(Put(owner, billingSettingsPath, concurrentPolicy),
            Put(owner, billingSettingsPath, concurrentPolicy with { maximumDiscountLimit = 20m }));
        var winningPolicy = Assert.Single(policyWrites, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(policyWrites, response => response.StatusCode == HttpStatusCode.Conflict);
        pricingRevision = (await winningPolicy.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("settings").GetProperty("revision").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, billingSettingsPath, policy with {
            expectedRevision = pricingRevision, allowProductPriceEditing = false, preventSellingBelowCost = false,
            enableDiscount = false, discountType = "FixedAmount", maximumDiscountLimit = 0m })).StatusCode);
    }

    [Fact]
    [Trait("Database", "SqlServer")]
    public async Task Corrupt_cross_business_document_lines_are_rejected()
    {
        var connectionString = Environment.GetEnvironmentVariable("SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString)) return;

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("RetailReturns:PostingEnabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
            });
        });
        using var owner = factory.CreateClient();
        using var other = factory.CreateClient();
        await RegisterAndLogin(owner, "sql-receiving-isolation-owner@example.test");
        await RegisterAndLogin(other, "sql-receiving-isolation-other@example.test");
        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner,
            "Receiving Isolation", "sql-receiving-isolation-owner");
        var otherId = await BusinessFixtures.SeedAsync(factory.Services, other,
            "Foreign Receiving", "sql-receiving-isolation-other");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        async Task<RetailPurchaseOrderLine> CreateOrderLine(long id, string email)
        {
            var supplier = new RetailSupplier { BusinessId = id, Name = "Supplier", NameKey = "SUPPLIER" };
            var product = new RetailProduct
            {
                BusinessId = id, Name = "Item", Sku = "ISOLATION-ITEM", SalePrice = 10m,
                CategoryId = await db.RetailCategories.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync(),
                UnitId = await db.RetailUnits.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync()
            };
            db.AddRange(supplier, product);
            await db.SaveChangesAsync();
            var order = new RetailPurchaseOrder
            {
                BusinessId = id, SupplierId = supplier.Id, Status = "Approved",
                LocationId = await db.BusinessLocations.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync(),
                CreatedByUserId = await db.Users.Where(x => x.Email == email).Select(x => x.Id).SingleAsync()
            };
            db.RetailPurchaseOrders.Add(order);
            await db.SaveChangesAsync();
            var line = new RetailPurchaseOrderLine
            {
                PurchaseOrderId = order.Id, ProductId = product.Id, OrderedQuantity = 5m, UnitCost = 2m
            };
            db.RetailPurchaseOrderLines.Add(line);
            await db.SaveChangesAsync();
            return line;
        }

        var ownLine = await CreateOrderLine(businessId, "sql-receiving-isolation-owner@example.test");
        var foreignLine = await CreateOrderLine(otherId, "sql-receiving-isolation-other@example.test");
        var receipt = new RetailReceiving
        {
            BusinessId = businessId, PurchaseOrderId = ownLine.PurchaseOrderId,
            CreatedByUserId = await db.Users.Where(x => x.Email == "sql-receiving-isolation-owner@example.test")
                .Select(x => x.Id).SingleAsync()
        };
        db.RetailReceivings.Add(receipt);
        await db.SaveChangesAsync();
        var line = new RetailReceivingLine
        {
            ReceivingId = receipt.Id, PurchaseOrderLineId = ownLine.Id, Quantity = 1m
        };
        db.RetailReceivingLines.Add(line);
        await db.SaveChangesAsync();

        var path = $"/api/businesses/{businessId}/purchase-orders/{ownLine.PurchaseOrderId}";
        using var valid = await owner.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        using var denied = await other.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);

        // Simulate pre-existing corrupt data allowed by independent foreign keys.
        line.PurchaseOrderLineId = foreignLine.Id;
        await db.SaveChangesAsync();
        try
        {
            using var invalid = await owner.GetAsync(path);
            Assert.Equal(HttpStatusCode.Conflict, invalid.StatusCode);
            using var post = await Post(owner, path + $"/receivings/{receipt.Id}/post", new { });
            Assert.Equal(HttpStatusCode.Conflict, post.StatusCode);
            Assert.False(await db.RetailStockMovements.AnyAsync(x =>
                x.BusinessId == businessId && x.SourceType == "Receiving" && x.SourceId == line.Id));
        }
        finally
        {
            line.PurchaseOrderLineId = ownLine.Id;
            await db.SaveChangesAsync();
        }

        async Task<RetailCashSale> CreateSale(long tenant, long productId)
        {
            var sale = new RetailCashSale
            {
                BusinessId = tenant,
                LocationId = await db.BusinessLocations.Where(x => x.BusinessId == tenant).Select(x => x.Id).SingleAsync(),
                CashierId = await db.BusinessUsers.Where(x => x.BusinessId == tenant).Select(x => x.UserId).SingleAsync(),
                CurrencyCode = await db.Businesses.Where(x => x.Id == tenant).Select(x => x.CurrencyCode).SingleAsync(),
                RequestKey = "sql-isolation-sale", PostedAtUtc = DateTime.UtcNow, Total = 10m, Tendered = 10m,
                Lines = [new RetailCashSaleLine
                {
                    ProductId = productId, ProductName = "Item", Quantity = 1m, UnitPrice = 10m, LineTotal = 10m
                }]
            };
            db.RetailCashSales.Add(sale);
            await db.SaveChangesAsync();
            return sale;
        }
        var ownSale = await CreateSale(businessId, ownLine.ProductId);
        var foreignSale = await CreateSale(otherId, foreignLine.ProductId);
        var refund = new RetailCashReturn
        {
            BusinessId = businessId, SaleId = ownSale.Id, ActorUserId = ownSale.CashierId,
            RequestKey = "sql-isolation-refund", Reason = "Test refund", Total = 5m, PostedAtUtc = DateTime.UtcNow,
            Lines = [new RetailCashReturnLine
            {
                SaleLineId = ownSale.Lines.Single().Id, Quantity = 0.5m, Amount = 5m
            }]
        };
        db.RetailCashReturns.Add(refund);
        await db.SaveChangesAsync();
        var salePath = $"/api/businesses/{businessId}/cash-sales/business-receipts/{ownSale.Id}";
        var locationQuery = $"?locationId={ownSale.LocationId}";
        using var validHistory = await owner.GetAsync(salePath + "/returns" + locationQuery);
        Assert.Equal(HttpStatusCode.OK, validHistory.StatusCode);
        var refundLine = refund.Lines.Single();
        refundLine.SaleLineId = foreignSale.Lines.Single().Id;
        await db.SaveChangesAsync();
        try
        {
            using var badDetail = await owner.GetAsync(salePath + locationQuery);
            Assert.Equal(HttpStatusCode.Conflict, badDetail.StatusCode);
            using var badHistory = await owner.GetAsync(salePath + "/returns" + locationQuery);
            Assert.Equal(HttpStatusCode.Conflict, badHistory.StatusCode);
            var register = $"/api/businesses/{businessId}/cash-sales";
            Assert.Equal(HttpStatusCode.Conflict, (await owner.GetAsync(register + "/business-returns?locationId=0")).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await owner.GetAsync(register + "/business-receipts?locationId=0")).StatusCode);
            using var estimate = await Post(owner, salePath + "/return-estimate", new
            {
                locationId = ownSale.LocationId,
                lines = new[] { new { lineId = ownSale.Lines.Single().Id, quantity = 0.5m } }
            });
            Assert.Equal(HttpStatusCode.Conflict, estimate.StatusCode);
            using var postRefund = await Post(owner, salePath + "/returns", new
            {
                locationId = ownSale.LocationId, requestKey = "sql-isolation-new-refund",
                reason = "Test refund", expectedRefund = 5m, cashRefundConfirmed = true,
                lines = new[] { new { lineId = ownSale.Lines.Single().Id, quantity = 0.5m, restock = false } }
            });
            Assert.Equal(HttpStatusCode.Conflict, postRefund.StatusCode);
            Assert.Equal(1, await db.RetailCashReturns.CountAsync(x => x.SaleId == ownSale.Id));
        }
        finally
        {
            refundLine.SaleLineId = ownSale.Lines.Single().Id;
            await db.SaveChangesAsync();
        }

        var foreignCustomer = new RetailCustomer
        {
            BusinessId = otherId, Name = "Foreign customer", NameKey = "FOREIGN CUSTOMER"
        };
        db.RetailCustomers.Add(foreignCustomer);
        await db.SaveChangesAsync();
        // A credit document with a foreign customer must not authorize collection.
        ownSale.CustomerId = foreignCustomer.Id;
        ownSale.CreditDueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7));
        ownSale.Tendered = 0m;
        await db.SaveChangesAsync();
        try
        {
            var paymentPath = $"/api/businesses/{businessId}/customers/{foreignCustomer.Id}/credit-invoices/{ownSale.Id}/payments";
            Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(paymentPath)).StatusCode);
            using var collection = await Post(owner, paymentPath, new
            {
                requestKey = "sql-isolation-credit-collection", amount = 5m,
                expectedOutstanding = 10m, cashReceivedConfirmed = true
            });
            Assert.Equal(HttpStatusCode.NotFound, collection.StatusCode);
            Assert.False(await db.RetailCreditPayments.AnyAsync(x => x.SaleId == ownSale.Id));
        }
        finally
        {
            ownSale.CustomerId = null;
            ownSale.CreditDueDate = null;
            ownSale.Tendered = 10m;
            await db.SaveChangesAsync();
        }
    }

    [Theory]
    [InlineData(10000)]
    [InlineData(50000)]
    [Trait("Database", "SqlServer")]
    public async Task Large_catalog_reads_preserve_order_pagination_and_tenant_isolation(int count)
    {
        var connectionString = Environment.GetEnvironmentVariable("SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("RetailCashRegister:OpeningEnabled", "true");
            builder.UseSetting("RetailCashRegister:LinkingEnabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
            });
        });
        using var owner = factory.CreateClient();
        using var other = factory.CreateClient();
        await RegisterAndLogin(owner, $"sql-catalog-scale-{count}-owner@example.test");
        await RegisterAndLogin(other, $"sql-catalog-scale-{count}-other@example.test");
        var id = await BusinessFixtures.SeedAsync(factory.Services, owner, "Scale Catalog", $"sql-catalog-scale-{count}-20261125");
        var otherId = await BusinessFixtures.SeedAsync(factory.Services, other, "Other Catalog", $"sql-catalog-scale-{count}-other-20261125");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var categoryId = await db.RetailCategories.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync();
            var unitId = await db.RetailUnits.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync();
            var otherCategory = await db.RetailCategories.Where(x => x.BusinessId == otherId).Select(x => x.Id).SingleAsync();
            var otherUnit = await db.RetailUnits.Where(x => x.BusinessId == otherId).Select(x => x.Id).SingleAsync();
            // Synthetic test data only; no sales or stock are posted.
            for (var offset = 0; offset < count; offset += 500)
            {
                db.RetailProducts.AddRange(Enumerable.Range(offset + 1, Math.Min(500, count - offset))
                    .Select(n => new RetailProduct
                    {
                        BusinessId = id, CategoryId = categoryId, UnitId = unitId,
                        Name = $"Catalog item {n:D5}", Sku = $"SCALE-{n:D5}",
                        Barcode = $"CAT-{n:D5}", SalePrice = 10m
                    }));
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
            }
            db.RetailProducts.Add(new RetailProduct
            {
                BusinessId = otherId, CategoryId = otherCategory, UnitId = otherUnit,
                Name = "Foreign item", Sku = $"SCALE-{count:D5}", Barcode = $"CAT-{count:D5}", SalePrice = 20m
            });
            await db.SaveChangesAsync();
        }
        var path = $"/api/businesses/{id}/products";
        async Task<JsonElement> Read(string label, string filter)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            var result = await owner.GetFromJsonAsync<JsonElement>(path + filter);
            output.WriteLine($"{count} products | {label}: {started.Elapsed.TotalMilliseconds:F1} ms");
            return result;
        }

        var first = await Read("Catalog first page", "?page=1");
        Assert.Equal(count, first.GetProperty("total").GetInt32());
        Assert.Equal(20, first.GetProperty("items").GetArrayLength());
        Assert.Equal("SCALE-00001", first.GetProperty("items")[0].GetProperty("sku").GetString());
        var last = await Read("Catalog last page", $"?page={count / 20}");
        Assert.Equal($"SCALE-{count - 19:D5}", last.GetProperty("items")[0].GetProperty("sku").GetString());
        Assert.Equal($"SCALE-{count:D5}", last.GetProperty("items")[19].GetProperty("sku").GetString());
        var beyond = await Read("Catalog beyond last page", $"?page={count / 20 + 1}");
        Assert.Empty(beyond.GetProperty("items").EnumerateArray());
        var exact = await Read("Catalog exact SKU", $"?code=SCALE-{count:D5}&status=active");
        Assert.Equal(1, exact.GetProperty("total").GetInt32());
        Assert.Equal(10m, exact.GetProperty("items")[0].GetProperty("salePrice").GetDecimal());
        var barcode = await Read("Catalog exact barcode", $"/lookup?barcode=CAT-{count:D5}");
        Assert.Equal($"SCALE-{count:D5}", barcode.GetProperty("sku").GetString());
        var substring = await Read("Catalog substring", $"?search=item%20{count:D5}");
        Assert.Equal(1, substring.GetProperty("total").GetInt32());
        Assert.Equal($"SCALE-{count:D5}", substring.GetProperty("items")[0].GetProperty("sku").GetString());
        var empty = await Read("Catalog unmatched search", "?search=NO-SUCH-SCALE-ITEM");
        Assert.Equal(0, empty.GetProperty("total").GetInt32());
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);
        var foreign = await other.GetFromJsonAsync<JsonElement>($"/api/businesses/{otherId}/products?code=SCALE-{count:D5}");
        Assert.Equal(1, foreign.GetProperty("total").GetInt32());
        Assert.Equal(20m, foreign.GetProperty("items")[0].GetProperty("salePrice").GetDecimal());

        // Exercise the actual POS endpoint, not just the administrative catalogue.
        long locationId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            locationId = await db.BusinessLocations.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync();
        }
        var posPath = $"/api/businesses/{id}/cash-sales/products?locationId={locationId}";
        async Task<JsonElement> PosRead(string label, string filter)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            var result = await owner.GetFromJsonAsync<JsonElement>(posPath + filter);
            output.WriteLine($"{count} products | POS {label}: {started.Elapsed.TotalMilliseconds:F1} ms");
            return result;
        }
        var posFirst = await PosRead("first page", "");
        Assert.Equal(30, posFirst.GetArrayLength());
        Assert.Equal("SCALE-00001", posFirst[0].GetProperty("sku").GetString());
        var posLast = await PosRead("last page", $"&page={(count + 29) / 30}");
        Assert.Equal($"SCALE-{count:D5}", posLast[posLast.GetArrayLength() - 1].GetProperty("sku").GetString());
        var posExact = await PosRead("exact barcode", $"&exact=true&search=CAT-{count:D5}");
        Assert.Equal(1, posExact.GetArrayLength());
        Assert.Equal(10m, posExact[0].GetProperty("salePrice").GetDecimal());
        Assert.Equal($"SCALE-{count:D5}", posExact[0].GetProperty("sku").GetString());
        var posName = await PosRead("substring", $"&search=item%20{count:D5}");
        Assert.Equal(1, posName.GetArrayLength());
        Assert.Equal(posExact[0].GetProperty("id").GetInt64(), posName[0].GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(posPath)).StatusCode);

        // A bounded posting smoke on the 10k catalogue. Opening stock goes
        // through the real API; independent actors use separate cash registers.
        if (count == 10000)
        {
            using var cashier = factory.CreateClient();
            var cashierEmail = $"sql-catalog-scale-{count}-cashier@example.test";
            await RegisterAndLogin(cashier, cashierEmail);
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var cashierId = await db.Users.Where(x => x.Email == cashierEmail).Select(x => x.Id).SingleAsync();
                db.BusinessUsers.Add(new BusinessUser { BusinessId = id, UserId = cashierId, RoleCode = "Cashier" });
                await db.SaveChangesAsync();
                await BusinessFixtures.AssignPrimaryStaffLocationsAsync(db);
            }
            var productId = posExact[0].GetProperty("id").GetInt64();
            var prefix = $"/api/businesses/{id}";
            using var opening = await Post(owner, prefix + "/stock/locations/" + locationId + "/opening",
                new { productId, quantity = 11m });
            Assert.Equal(HttpStatusCode.Created, opening.StatusCode);
            foreach (var (client, key) in new[] { (owner, "scale-pos-owner-register"), (cashier, "scale-pos-cashier-register") })
            {
                using var shift = await Post(client, prefix + "/cash-register/open",
                    new { locationId, requestKey = key, openingCash = 100m });
                Assert.Equal(HttpStatusCode.OK, shift.StatusCode);
            }
            object Sale(string key) => new { locationId, requestKey = key, tendered = 10m,
                lines = new[] { new { productId, quantity = 1m, expectedUnitPrice = 10m } } };

            var samples = new List<double>();
            for (var n = 0; n < 10; n++)
            {
                var request = Sale($"scale-pos-sequential-{n:D2}");
                var watch = System.Diagnostics.Stopwatch.StartNew();
                using var posted = await Post(cashier, prefix + "/cash-sales", request);
                samples.Add(watch.Elapsed.TotalMilliseconds);
                Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
                var receipt = await posted.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal(10m, receipt.GetProperty("total").GetDecimal());
                using var replay = await Post(cashier, prefix + "/cash-sales", request);
                Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
                Assert.Equal(receipt.GetProperty("id").GetInt64(),
                    (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
            }
            // Two separately authenticated operators contend for the last unit.
            var requests = new[] { Sale("scale-pos-final-owner"), Sale("scale-pos-final-cashier") };
            var results = await Task.WhenAll(Post(owner, prefix + "/cash-sales", requests[0]),
                Post(cashier, prefix + "/cash-sales", requests[1]));
            using var a = results[0];
            using var b = results[1];
            Assert.Single(results.Where(x => x.StatusCode == HttpStatusCode.OK));
            Assert.All(results, x => Assert.True(x.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict or HttpStatusCode.BadRequest));
            var winner = a.StatusCode == HttpStatusCode.OK ? 0 : 1;
            using var winningReplay = await Post(winner == 0 ? owner : cashier, prefix + "/cash-sales", requests[winner]);
            Assert.Equal(HttpStatusCode.OK, winningReplay.StatusCode);
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                Assert.Equal(0m, await db.RetailStockBalances.Where(x => x.BusinessId == id &&
                    x.LocationId == locationId && x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
                Assert.Equal(11, await db.RetailCashSales.CountAsync(x => x.BusinessId == id &&
                    x.Lines.Any(line => line.ProductId == productId)));
                Assert.Equal(11, await db.RetailStockMovements.CountAsync(x => x.BusinessId == id &&
                    x.ProductId == productId && x.SourceType == "CashSaleLine"));
            }
            output.WriteLine($"10k POS sequential checkout (including CSRF): {samples.Count} samples; min {samples.Min():F1} ms; max {samples.Max():F1} ms");

            // Read-path-only fixture in this isolated SQL test business.
            // 200 posted receipts x 50 products = 10,000 historical lines,
            // across 25 suppliers. Do not post synthetic stock or financial documents.
            long[] priceProducts;
            long[] priceSuppliers;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var actor = await db.BusinessUsers.Where(x => x.BusinessId == id && x.RoleCode == "Owner")
                    .Select(x => x.UserId).SingleAsync();
                priceProducts = await db.RetailProducts.Where(x => x.BusinessId == id)
                    .OrderBy(x => x.Id).Select(x => x.Id).Take(50).ToArrayAsync();
                Assert.Equal(50, priceProducts.Length);
                var suppliers = Enumerable.Range(0, 25).Select(n => new RetailSupplier
                {
                    BusinessId = id, Name = $"Benchmark supplier {n:D2}", NameKey = $"BENCHMARK SUPPLIER {n:D2}"
                }).ToArray();
                db.RetailSuppliers.AddRange(suppliers);
                await db.SaveChangesAsync();
                priceSuppliers = suppliers.Select(x => x.Id).ToArray();
                var start = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
                for (var offset = 0; offset < 200; offset += 20)
                {
                    var orders = Enumerable.Range(offset, 20).Select(n => new RetailPurchaseOrder
                    {
                        BusinessId = id, LocationId = locationId, SupplierId = priceSuppliers[n % 25],
                        CreatedByUserId = actor, ApprovedByUserId = actor, Status = "Closed",
                        CreatedAtUtc = start.AddHours(n), ApprovedAtUtc = start.AddHours(n),
                        CreationKey = $"scale-purchase-history-{n:D3}"
                    }).ToArray();
                    db.RetailPurchaseOrders.AddRange(orders);
                    await db.SaveChangesAsync();
                    var lines = orders.SelectMany((order, i) => priceProducts.Select(pid => new RetailPurchaseOrderLine
                    {
                        PurchaseOrderId = order.Id, ProductId = pid, OrderedQuantity = 2m,
                        UnitCost = offset + i + 1m
                    })).ToArray();
                    var receipts = orders.Select((order, i) => new RetailReceiving
                    {
                        BusinessId = id, PurchaseOrderId = order.Id, CreatedByUserId = actor, PostedByUserId = actor,
                        Status = "Posted", PostedAtUtc = start.AddHours(offset + i), CreatedAtUtc = start.AddHours(offset + i)
                    }).ToArray();
                    db.RetailPurchaseOrderLines.AddRange(lines);
                    db.RetailReceivings.AddRange(receipts);
                    await db.SaveChangesAsync();
                    var receiptIds = receipts.ToDictionary(x => x.PurchaseOrderId, x => x.Id);
                    db.RetailReceivingLines.AddRange(lines.Select(x => new RetailReceivingLine
                    {
                        ReceivingId = receiptIds[x.PurchaseOrderId], PurchaseOrderLineId = x.Id, Quantity = 2m
                    }));
                    await db.SaveChangesAsync();
                    db.ChangeTracker.Clear();
                }
            }
            var historyRoot = prefix + "/purchase-price-history?locationId=" + locationId +
                "&supplierId=" + priceSuppliers[0] + "&productIds=";
            var batchPath = historyRoot + string.Join(",", priceProducts);
            var comparisonPath = historyRoot + priceProducts[0] + "&compare=true";
            async Task<JsonElement> MeasurePriceHistory(string label, string url)
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                var result = await owner.GetFromJsonAsync<JsonElement>(url);
                output.WriteLine($"10,000 purchase history lines | {label}: {timer.Elapsed.TotalMilliseconds:F1} ms");
                return result;
            }
            for (var round = 1; round <= 3; round++)
            {
                var batch = await MeasurePriceHistory($"50 products, round {round}", batchPath);
                Assert.Equal(50, batch.GetProperty("products").GetArrayLength());
                var rows = batch.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(50, rows.Length);
                Assert.Equal(priceProducts.OrderBy(x => x).ToArray(),
                    rows.Select(x => x.GetProperty("productId").GetInt64()).OrderBy(x => x).ToArray());
                Assert.All(rows, row =>
                {
                    Assert.Equal(priceSuppliers[0], row.GetProperty("supplierId").GetInt64());
                    Assert.Equal(176m, row.GetProperty("baseRate").GetDecimal());
                    Assert.Equal(352m, row.GetProperty("amount").GetDecimal());
                });
                var firstPage = await MeasurePriceHistory($"supplier comparison page 1, round {round}", comparisonPath);
                var secondPage = await MeasurePriceHistory($"supplier comparison page 2, round {round}", comparisonPath + "&page=2");
                Assert.True(firstPage.GetProperty("hasMore").GetBoolean());
                Assert.False(secondPage.GetProperty("hasMore").GetBoolean());
                Assert.Equal(20, firstPage.GetProperty("items").GetArrayLength());
                Assert.Equal(5, secondPage.GetProperty("items").GetArrayLength());
                var supplierRows = firstPage.GetProperty("items").EnumerateArray()
                    .Concat(secondPage.GetProperty("items").EnumerateArray()).ToArray();
                Assert.Equal(25, supplierRows.Select(x => x.GetProperty("supplierId").GetInt64()).Distinct().Count());
                for (var n = 0; n < 25; n++)
                {
                    var row = supplierRows.Single(x => x.GetProperty("supplierId").GetInt64() == priceSuppliers[n]);
                    Assert.Equal(176m + n, row.GetProperty("baseRate").GetDecimal());
                }
            }
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(batchPath)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(batchPath)).StatusCode);

            // Synthetic, internally consistent ledger in this isolated test tenant.
            // All movement values are known; this is a read-path scale test, not 10k live postings.
            var ledgerProductId = priceProducts[0];
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var actor = await db.BusinessUsers.Where(x => x.BusinessId == id && x.RoleCode == "Owner")
                    .Select(x => x.UserId).SingleAsync();
                db.RetailStockBalances.Add(new RetailStockBalance
                {
                    BusinessId = id, LocationId = locationId, ProductId = ledgerProductId,
                    Quantity = 10000m, InventoryValue = 25000m
                });
                for (var offset = 0; offset < 10000; offset += 500)
                {
                    db.RetailStockMovements.AddRange(Enumerable.Range(offset + 1, 500).Select(n => new RetailStockMovement
                    {
                        BusinessId = id, LocationId = locationId, ProductId = ledgerProductId, ActorUserId = actor,
                        SourceType = "ScaleFixture", SourceId = n, QuantityChange = 1m, BalanceAfter = n,
                        MovementValue = 2.5m
                    }));
                    await db.SaveChangesAsync();
                    db.ChangeTracker.Clear();
                }
            }
            var stockRoot = prefix + "/stock/locations/" + locationId;
            var movementPath = stockRoot + "/movements?productId=" + ledgerProductId;
            var reconciliationPath = stockRoot + "/reconciliation/" + ledgerProductId;
            async Task<JsonElement> MeasureStock(string label, string url)
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                var result = await owner.GetFromJsonAsync<JsonElement>(url);
                output.WriteLine($"10,000 stock movements | {label}: {timer.Elapsed.TotalMilliseconds:F1} ms");
                return result;
            }
            for (var round = 1; round <= 3; round++)
            {
                var stockList = await MeasureStock($"stock list round {round}", stockRoot + "?page=1");
                Assert.Equal(count, stockList.GetProperty("total").GetInt32());
                var newest = await MeasureStock($"history first page round {round}", movementPath + "&page=1");
                var oldest = await MeasureStock($"history last page round {round}", movementPath + "&page=500");
                Assert.Equal(10000, newest.GetProperty("total").GetInt32());
                Assert.Equal(10000m, newest.GetProperty("items")[0].GetProperty("balanceAfter").GetDecimal());
                Assert.Equal(1m, oldest.GetProperty("items")[19].GetProperty("balanceAfter").GetDecimal());
                var recon = await MeasureStock($"quantity and value reconciliation round {round}", reconciliationPath);
                Assert.Equal("Matched", recon.GetProperty("status").GetString());
                Assert.Equal("Matched", recon.GetProperty("valueStatus").GetString());
                Assert.Equal(25000m, recon.GetProperty("ledgerValue").GetDecimal());
            }
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(reconciliationPath)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(reconciliationPath)).StatusCode);
        }
    }

    [Theory]
    [InlineData(10000)]
    [InlineData(100000)]
    [Trait("Database", "SqlServer")]
    public async Task Large_invoice_register_preserves_totals_dates_and_return_status(int count)
    {
        var connectionString = Environment.GetEnvironmentVariable("SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString)) return;

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
            });
        });
        using var owner = factory.CreateClient();
        using var stranger = factory.CreateClient();
        await RegisterAndLogin(owner, $"sql-invoice-scale-{count}-owner@example.test");
        await RegisterAndLogin(stranger, $"sql-invoice-scale-{count}-stranger@example.test");
        var id = await BusinessFixtures.SeedAsync(factory.Services, owner, $"Scale Invoices {count}", $"sql-invoice-scale-{count}-20261125");
        var firstDay = new DateTime(2026, 11, 1, 6, 0, 0, DateTimeKind.Utc);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var actor = await db.BusinessUsers.Where(x => x.BusinessId == id).Select(x => x.UserId).SingleAsync();
            var location = await db.BusinessLocations.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync();
            var category = await db.RetailCategories.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync();
            var unit = await db.RetailUnits.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync();
            var product = new RetailProduct
            {
                BusinessId = id, CategoryId = category, UnitId = unit,
                Name = "Scale invoice product", Sku = "SCALE-INVOICE", SalePrice = 10m
            };
            db.RetailProducts.Add(product);
            await db.SaveChangesAsync();
            var productId = product.Id;
            // Read-path fixture only: historical synthetic documents, no inventory or ledger writes.
            for (var offset = 0; offset < count; offset += 500)
            {
                db.RetailCashSales.AddRange(Enumerable.Range(offset, 500).Select(n => new RetailCashSale
                {
                    BusinessId = id, LocationId = location, CashierId = actor,
                    RequestKey = $"scale-invoice-{n:D5}", CurrencyCode = "INR",
                    Total = 10m, Tendered = 10m,
                    PostedAtUtc = firstDay.AddDays(n < count / 2 ? 0 : 1),
                    Lines = [new RetailCashSaleLine
                    {
                        ProductId = productId, ProductName = "Scale invoice product",
                        Quantity = 1m, UnitPrice = 10m, LineTotal = 10m
                    }]
                }));
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
            }
            var originals = await db.RetailCashSales.AsNoTracking()
                .Where(x => x.BusinessId == id).OrderBy(x => x.Id).Take(2)
                .Include(x => x.Lines).ToListAsync();
            for (var i = 0; i < originals.Count; i++)
            {
                var quantity = i == 0 ? 0.5m : 1m;
                db.RetailCashReturns.Add(new RetailCashReturn
                {
                    BusinessId = id, SaleId = originals[i].Id, ActorUserId = actor,
                    RequestKey = $"scale-refund-{i}", Reason = "Synthetic report fixture",
                    PostedAtUtc = firstDay.AddDays(2), Total = quantity * 10m,
                    Lines = [new RetailCashReturnLine
                    {
                        SaleLineId = originals[i].Lines.Single().Id,
                        Quantity = quantity, Amount = quantity * 10m
                    }]
                });
            }
            await db.SaveChangesAsync();
        }

        var path = $"/api/businesses/{id}/cash-sales/business-receipts?locationId=0&payment=All";
        async Task<JsonElement> Read(string label, string filter)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            var result = await owner.GetFromJsonAsync<JsonElement>(path + filter);
            output.WriteLine($"{count} invoices | {label}: {started.Elapsed.TotalMilliseconds:F1} ms");
            return result;
        }
        var first = await Read("All invoices first page", "&page=1");
        Assert.Equal(count, first.GetProperty("total").GetInt32());
        Assert.Equal(count * 10m, first.GetProperty("totals")[0].GetProperty("cash").GetDecimal());
        Assert.Equal(0m, first.GetProperty("totals")[0].GetProperty("credit").GetDecimal());
        Assert.Equal(10, first.GetProperty("items").GetArrayLength());
        var last = await Read("All invoices last page", $"&page={count / 10}");
        Assert.Equal(count, last.GetProperty("total").GetInt32());
        Assert.Equal(10, last.GetProperty("items").GetArrayLength());
        Assert.True(first.GetProperty("items")[0].GetProperty("id").GetInt64() >
            last.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.False(last.GetProperty("hasMore").GetBoolean());
        Assert.Equal(first.GetProperty("totals").GetRawText(), last.GetProperty("totals").GetRawText());
        var date = await Read("One day invoices", "&fromDate=2026-11-01&toDate=2026-11-01");
        Assert.Equal(count / 2, date.GetProperty("total").GetInt32());
        Assert.Equal(count / 2 * 10m, date.GetProperty("totals")[0].GetProperty("cash").GetDecimal());
        var partial = await Read("Partial return filter", "&status=Partial%20return");
        Assert.Equal(1, partial.GetProperty("total").GetInt32());
        Assert.Equal("Partial return", partial.GetProperty("items")[0].GetProperty("status").GetString());
        var returned = await Read("Returned filter", "&status=Returned");
        Assert.Equal(1, returned.GetProperty("total").GetInt32());
        Assert.Equal("Returned", returned.GetProperty("items")[0].GetProperty("status").GetString());
        var posted = await Read("Posted filter", "&status=Posted");
        Assert.Equal(count - 2, posted.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path)).StatusCode);

        if (count == 100000)
        {
            // Reuse the existing isolated 100k historical fixture. A selected historical
            // business date exercises the full daily report rather than an empty current day.
            var root = $"/api/businesses/{id}";
            var endpoints = new (string Name, string Path)[]
            {
                ("dashboard", root + "/dashboard"),
                ("daily-sales", root + "/cash-sales/daily-report?locationId=0&date=2026-11-01&includeCredit=true"),
                ("recent-invoices", root + "/cash-sales/business-receipts?locationId=0&page=1&fromDate=2026-11-01&toDate=2026-11-01&payment=All&status=All"),
                ("outstanding", root + "/customers/outstanding-report?page=1&overdueOnly=false")
            };
            async Task<double> Measure((string Name, string Path) endpoint)
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                var data = await owner.GetFromJsonAsync<JsonElement>(endpoint.Path);
                var elapsed = timer.Elapsed.TotalMilliseconds;
                switch (endpoint.Name)
                {
                    case "dashboard":
                        Assert.Equal("Owner", data.GetProperty("roleCode").GetString());
                        Assert.True(data.GetProperty("hasProducts").GetBoolean());
                        break;
                    case "daily-sales":
                        Assert.Equal(count / 2, data.GetProperty("totals")[0].GetProperty("receiptCount").GetInt32());
                        Assert.Equal(count / 2 * 10m, data.GetProperty("totals")[0].GetProperty("netSales").GetDecimal());
                        break;
                    case "recent-invoices":
                        Assert.Equal(count / 2, data.GetProperty("total").GetInt32());
                        Assert.Equal(10, data.GetProperty("items").GetArrayLength());
                        break;
                    case "outstanding":
                        Assert.Empty(data.GetProperty("totals").EnumerateArray());
                        break;
                }
                return elapsed;
            }
            var initial = await Measure(endpoints[0]);
            output.WriteLine($"Dashboard read baseline | 100000 invoices | first dashboard: {initial:F1} ms");
            // Three rounds of two concurrent Owner workspace reads (eight requests per round).
            // These observations include the in-process HTTP/EF/SQL path, not real network latency.
            var timings = endpoints.ToDictionary(x => x.Name, _ => new List<double>());
            for (var round = 0; round < 3; round++)
            {
                var requests = Enumerable.Range(0, 2).SelectMany(_ => endpoints).ToArray();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                var durations = await Task.WhenAll(requests.Select(Measure));
                output.WriteLine($"Dashboard read baseline | round {round + 1} | eight requests: {timer.Elapsed.TotalMilliseconds:F1} ms");
                for (var i = 0; i < requests.Length; i++) timings[requests[i].Name].Add(durations[i]);
            }
            foreach (var (name, samples) in timings)
            {
                var sorted = samples.OrderBy(x => x).ToArray();
                var p50 = sorted[(int)Math.Ceiling(sorted.Length * 0.50) - 1];
                var p95 = sorted[(int)Math.Ceiling(sorted.Length * 0.95) - 1];
                output.WriteLine($"Dashboard read baseline | {name} | n={sorted.Length} | p50={p50:F1} ms | p95={p95:F1} ms (small-sample observation)");
            }
        }
    }

    [Fact]
    [Trait("Database", "SqlServer")]
    public async Task Large_customer_outstanding_report_preserves_aging_and_pagination()
    {
        var connectionString = Environment.GetEnvironmentVariable("SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString)) return;

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
            });
        });
        using var owner = factory.CreateClient();
        using var stranger = factory.CreateClient();
        await RegisterAndLogin(owner, "sql-credit-scale-owner@example.test");
        await RegisterAndLogin(stranger, "sql-credit-scale-stranger@example.test");
        var id = await BusinessFixtures.SeedAsync(factory.Services, owner, "Scale Credit", "sql-credit-scale-20261125");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var actor = await db.BusinessUsers.Where(x => x.BusinessId == id).Select(x => x.UserId).SingleAsync();
            var location = await db.BusinessLocations.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync();
            var timeZone = await db.Businesses.Where(x => x.Id == id).Select(x => x.TimeZoneId).SingleAsync();
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,
                TimeZoneInfo.FindSystemTimeZoneById(timeZone)));
            var dueDates = new[] { today.AddDays(10), today.AddDays(-15), today.AddDays(-45),
                today.AddDays(-75), today.AddDays(-105) };
            var category = await db.RetailCategories.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync();
            var unit = await db.RetailUnits.Where(x => x.BusinessId == id).Select(x => x.Id).SingleAsync();
            var product = new RetailProduct
            {
                BusinessId = id, CategoryId = category, UnitId = unit,
                Name = "Scale credit product", Sku = "SCALE-CREDIT", SalePrice = 10m
            };
            var customers = Enumerable.Range(0, 100).Select(n => new RetailCustomer
            {
                BusinessId = id, Name = $"Scale Customer {n:D3}", NameKey = $"SCALE CUSTOMER {n:D3}",
                IsActive = n != 0
            }).ToArray();
            db.RetailProducts.Add(product);
            db.RetailCustomers.AddRange(customers);
            await db.SaveChangesAsync();
            var productId = product.Id;
            var postedAt = DateTime.UtcNow.AddDays(-120);

            // Historical read-path fixtures, not a checkout or collection throughput test.
            for (var offset = 0; offset < customers.Length; offset += 20)
            {
                var sales = customers.Skip(offset).Take(20).SelectMany(customer =>
                    Enumerable.Range(0, 10).Select(n => new RetailCashSale
                    {
                        BusinessId = id, LocationId = location, CashierId = actor,
                        CustomerId = customer.Id, CustomerName = customer.Name,
                        RequestKey = $"credit-scale-{customer.Id}-{n}", CurrencyCode = "INR",
                        CreditDueDate = dueDates[n % 5], Total = 10m, Tendered = 0m,
                        PostedAtUtc = postedAt,
                        Lines = [new RetailCashSaleLine
                        {
                            ProductId = productId, ProductName = product.Name,
                            Quantity = 1m, UnitPrice = 10m, LineTotal = 10m
                        }]
                    })).ToArray();
                db.RetailCashSales.AddRange(sales);
                await db.SaveChangesAsync();
                for (var i = 0; i < sales.Length; i++)
                {
                    var sale = sales[i];
                    // Five partially paid and five settled invoices per customer.
                    var amounts = i % 10 < 5 ? new[] { 1m, 3m } : new[] { 10m };
                    db.RetailCreditPayments.AddRange(amounts.Select((amount, n) => new RetailCreditPayment
                    {
                        BusinessId = id, SaleId = sale.Id, ActorUserId = actor,
                        Amount = amount, RequestKey = $"credit-scale-payment-{sale.Id}-{n}",
                        PostedAtUtc = postedAt.AddDays(1)
                    }));
                }
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
            }
        }

        var path = $"/api/businesses/{id}/customers/outstanding-report";
        async Task<JsonElement> Read(string label, string filter)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            var result = await owner.GetFromJsonAsync<JsonElement>(path + filter);
            output.WriteLine($"{label}: {started.Elapsed.TotalMilliseconds:F1} ms");
            return result;
        }

        var first = await Read("Credit outstanding first page", "?page=1");
        var totals = first.GetProperty("totals")[0];
        Assert.Equal(3000m, totals.GetProperty("outstanding").GetDecimal());
        Assert.Equal(600m, totals.GetProperty("notDue").GetDecimal());
        Assert.Equal(2400m, totals.GetProperty("overdue").GetDecimal());
        foreach (var bucket in new[] { "days1To30", "days31To60", "days61To90", "daysOver90" })
            Assert.Equal(600m, totals.GetProperty(bucket).GetDecimal());
        Assert.Equal(500, totals.GetProperty("invoiceCount").GetInt32());
        Assert.Equal(20, first.GetProperty("items").GetArrayLength());
        Assert.True(first.GetProperty("hasMore").GetBoolean());

        var last = await Read("Credit outstanding last page", "?page=5");
        Assert.Equal(20, last.GetProperty("items").GetArrayLength());
        Assert.False(last.GetProperty("hasMore").GetBoolean());
        Assert.Equal(first.GetProperty("totals").GetRawText(), last.GetProperty("totals").GetRawText());
        Assert.True(first.GetProperty("items")[19].GetProperty("customerId").GetInt64() <
            last.GetProperty("items")[0].GetProperty("customerId").GetInt64());

        var filtered = await Read("Credit customer search", "?search=Scale%20Customer%20000");
        var item = Assert.Single(filtered.GetProperty("items").EnumerateArray());
        Assert.False(item.GetProperty("isActive").GetBoolean());
        Assert.Equal(30m, item.GetProperty("outstanding").GetDecimal());
        Assert.Equal(5, item.GetProperty("invoiceCount").GetInt32());
        Assert.Equal(30m, filtered.GetProperty("totals")[0].GetProperty("outstanding").GetDecimal());

        var overdue = await Read("Credit overdue only", "?overdueOnly=true");
        Assert.Equal(2400m, overdue.GetProperty("totals")[0].GetProperty("outstanding").GetDecimal());
        Assert.Equal(0m, overdue.GetProperty("totals")[0].GetProperty("notDue").GetDecimal());
        Assert.Equal(400, overdue.GetProperty("totals")[0].GetProperty("invoiceCount").GetInt32());

        var empty = await Read("Credit unmatched search", "?search=NO-SUCH-SCALE-CUSTOMER");
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
        Assert.Empty(empty.GetProperty("totals").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path)).StatusCode);
    }

    [Fact]
    [Trait("Database", "SqlServer")]
    public async Task Cash_register_opening_is_scoped_idempotent_and_concurrent()
    {
        var connectionString = Environment.GetEnvironmentVariable("SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString)) return;

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("RetailCashRegister:OpeningEnabled", "true");
            builder.UseSetting("RetailCashRegister:LinkingEnabled", "true");
            builder.UseSetting("RetailCashRegister:MovementsEnabled", "true");
            builder.UseSetting("RetailCashRegister:ClosingEnabled", "true");
            builder.UseSetting("RetailReturns:PostingEnabled", "true");
            builder.UseSetting("RetailExchanges:PostingEnabled", "true");
            builder.UseSetting("RetailCredit:PostingEnabled", "true");
            builder.UseSetting("RetailCredit:CollectionsEnabled", "true");
            builder.UseSetting("RetailCredit:ReturnsEnabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
            });
        });
        using var owner = factory.CreateClient();
        using var secondOwner = factory.CreateClient();
        using var cashier = factory.CreateClient();
        using var manager = factory.CreateClient();
        using var stranger = factory.CreateClient();
        await RegisterAndLogin(owner, "sql-register-owner@example.test");
        await RegisterAndLogin(cashier, "sql-register-cashier@example.test");
        await RegisterAndLogin(manager, "sql-register-manager@example.test");
        await RegisterAndLogin(stranger, "sql-register-stranger@example.test");
        Assert.Equal(HttpStatusCode.NoContent, (await Post(secondOwner, "/api/auth/login",
            new { email = "sql-register-owner@example.test", password = "TestPassword123!" })).StatusCode);
        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner, "Register Test", "sql-register-test");
        var otherBusiness = await BusinessFixtures.SeedAsync(factory.Services, stranger, "Foreign Register", "sql-register-foreign");
        long locationId, foreignLocationId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            locationId = await db.BusinessLocations.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            foreignLocationId = await db.BusinessLocations.Where(x => x.BusinessId == otherBusiness).Select(x => x.Id).SingleAsync();
            foreach (var (email, role) in new[] { ("sql-register-cashier@example.test", "Cashier"),
                ("sql-register-manager@example.test", "Manager") })
                db.BusinessUsers.Add(new BusinessUser { BusinessId = businessId, RoleCode = role,
                    UserId = await db.Users.Where(x => x.Email == email).Select(x => x.Id).SingleAsync() });
            await db.SaveChangesAsync();
            await BusinessFixtures.AssignPrimaryStaffLocationsAsync(db);
        }
        var path = $"/api/businesses/{businessId}/cash-register";
        var current = path + "/current?locationId=" + locationId;
        var opening = new { locationId, openingCash = 2000m, requestKey = "sql-register-opening-owner" };
        Assert.True((await owner.GetFromJsonAsync<JsonElement>(current)).GetProperty("canOpen").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(current)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(current)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(owner, path + "/open",
            opening with { locationId = foreignLocationId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, path + "/open",
            opening with { openingCash = -1m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, path + "/open",
            opening with { openingCash = 0.001m })).StatusCode);
        var competing = opening with { requestKey = "sql-register-opening-competing" };
        var results = await Task.WhenAll(Post(owner, path + "/open", opening), Post(secondOwner, path + "/open", competing));
        using var first = results[0];
        using var second = results[1];
        foreach (var response in results)
            Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict,
                await response.Content.ReadAsStringAsync());
        Assert.True(results.Count(x => x.StatusCode == HttpStatusCode.OK) <= 1);
        var winner = second.StatusCode == HttpStatusCode.OK ? competing : opening;
        using var replay = await Post(owner, path + "/open", winner);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var opened = await replay.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2000m, opened.GetProperty("openingCash").GetDecimal());
        Assert.Equal("INR", opened.GetProperty("currencyCode").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, path + "/open",
            winner with { openingCash = 3000m })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, path + "/open",
            winner with { requestKey = "sql-register-opening-extra" })).StatusCode);
        var currentOwner = await owner.GetFromJsonAsync<JsonElement>(current);
        Assert.False(currentOwner.GetProperty("canOpen").GetBoolean());
        Assert.Equal(opened.GetProperty("id").GetInt64(), currentOwner.GetProperty("session").GetProperty("id").GetInt64());
        Assert.Equal(JsonValueKind.Null, (await cashier.GetFromJsonAsync<JsonElement>(current)).GetProperty("session").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cashier, path + "/open", winner)).StatusCode);
        using var cashierOpen = await Post(cashier, path + "/open",
            opening with { requestKey = "sql-register-opening-cashier", openingCash = 0m });
        Assert.Equal(HttpStatusCode.OK, cashierOpen.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(manager, path + "/open", opening)).StatusCode);

        var registerId = opened.GetProperty("id").GetInt64();
        var openingLookup = path + "/opening?locationId=" + locationId + "&requestKey=" + winner.requestKey;
        Assert.Equal(registerId, (await owner.GetFromJsonAsync<JsonElement>(openingLookup)).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(openingLookup)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(openingLookup)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(openingLookup)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(path + "/opening?locationId=" + locationId +
            "&requestKey=sql-unrecorded-opening")).StatusCode);
        var movementPath = path + "/" + registerId + "/movements";
        var movement = new { locationId, isCashIn = true, amount = 500m, reason = "Add change float",
            requestKey = "sql-register-movement-cash-in" };
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cashier, movementPath, movement)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, movementPath, movement)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(manager, movementPath, movement)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(owner, movementPath,
            movement with { locationId = foreignLocationId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, movementPath, movement with { amount = 0m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, movementPath, movement with { amount = 0.001m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, movementPath, movement with { reason = "" })).StatusCode);
        var cashInResponses = await Task.WhenAll(Post(owner, movementPath, movement), Post(secondOwner, movementPath, movement));
        foreach (var response in cashInResponses)
        {
            using (response)
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict,
                    await response.Content.ReadAsStringAsync());
        }
        using var movementReplay = await Post(owner, movementPath, movement);
        Assert.Equal(HttpStatusCode.OK, movementReplay.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, movementPath, movement with { amount = 600m })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, movementPath, movement with {
            isCashIn = false, amount = 125m, reason = "Cash transfer out", requestKey = "sql-register-movement-cash-out"
        })).StatusCode);
        var summary = await owner.GetFromJsonAsync<JsonElement>(path + "/" + registerId + "/summary?locationId=" + locationId);
        Assert.Equal(500m, summary.GetProperty("cashIn").GetDecimal());
        Assert.Equal(125m, summary.GetProperty("cashOut").GetDecimal());
        Assert.Equal(2375m, summary.GetProperty("expectedCash").GetDecimal());
        var historyPath = movementPath + "?locationId=" + locationId;
        var movementHistory = await owner.GetFromJsonAsync<JsonElement>(historyPath);
        Assert.Equal(registerId, movementHistory.GetProperty("sessionId").GetInt64());
        Assert.Equal("INR", movementHistory.GetProperty("currencyCode").GetString());
        Assert.False(movementHistory.GetProperty("hasMore").GetBoolean());
        var historyRows = movementHistory.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, historyRows.Length);
        Assert.False(historyRows[0].GetProperty("isCashIn").GetBoolean());
        Assert.Equal(125m, historyRows[0].GetProperty("amount").GetDecimal());
        Assert.Equal("Cash transfer out", historyRows[0].GetProperty("reason").GetString());
        Assert.True(historyRows[1].GetProperty("isCashIn").GetBoolean());
        Assert.Equal(500m, historyRows[1].GetProperty("amount").GetDecimal());
        Assert.Equal(opened.GetProperty("actorUserId").GetInt64(), historyRows[1].GetProperty("actorUserId").GetInt64());
        Assert.True(historyRows[1].GetProperty("postedAtUtc").GetDateTime().Kind == DateTimeKind.Utc);
        Assert.False(historyRows[1].TryGetProperty("requestKey", out _));
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(historyPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(historyPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(historyPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(movementPath + "?locationId=" + foreignLocationId)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync(historyPath + "&page=0")).StatusCode);
        Assert.Empty((await owner.GetFromJsonAsync<JsonElement>(historyPath + "&page=2")).GetProperty("items").EnumerateArray());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.RetailCashRegisterSessions.CountAsync(x => x.BusinessId == businessId));
            Assert.Equal(2, await db.RetailCashRegisterSessions.Where(x => x.BusinessId == businessId)
                .Select(x => x.ActorUserId).Distinct().CountAsync());
            Assert.False(await db.RetailCashSales.AnyAsync(x => x.BusinessId == businessId));
            Assert.Equal(2, await db.RetailCashRegisterMovements.CountAsync(x => x.RegisterSessionId == registerId));
        }
        var closingPath = path + "/" + registerId + "/close";
        var closing = new { locationId, expectedCash = 2375m, actualCash = 2370m,
            reason = "Cash count shortage", requestKey = "sql-register-closing-owner" };
        var shiftListPath = path + "?locationId=" + locationId;
        Assert.True((await owner.GetFromJsonAsync<JsonElement>(shiftListPath)).GetProperty("canClose").GetBoolean());
        DateTime originalTrialEnd;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var subscription = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == businessId);
            originalTrialEnd = subscription.TrialEndsAtUtc;
            subscription.TrialEndsAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        Assert.False((await owner.GetFromJsonAsync<JsonElement>(shiftListPath)).GetProperty("canClose").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(path + "/" + registerId + "/summary?locationId=" + locationId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(owner, closingPath, closing)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Null((await db.RetailCashRegisterSessions.SingleAsync(x => x.Id == registerId)).ClosedAtUtc);
            var subscription = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == businessId);
            subscription.TrialEndsAtUtc = originalTrialEnd;
            await db.SaveChangesAsync();
        }
        Assert.True((await owner.GetFromJsonAsync<JsonElement>(shiftListPath)).GetProperty("canClose").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cashier, closingPath, closing)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, closingPath, closing)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, closingPath, closing with { reason = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, closingPath, closing with { expectedCash = 2374m })).StatusCode);
        var closeRace = await Task.WhenAll(Post(owner, closingPath, closing),
            Post(secondOwner, closingPath, closing with { requestKey = "sql-register-closing-competing" }));
        Assert.True(closeRace.Count(x => x.StatusCode == HttpStatusCode.OK) <= 1);
        Assert.All(closeRace, x => Assert.True(x.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict));
        var closeWinner = closeRace[1].StatusCode == HttpStatusCode.OK
            ? closing with { requestKey = "sql-register-closing-competing" } : closing;
        var closed = await Post(owner, closingPath, closeWinner);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        var snapshot = await closed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(-5m, snapshot.GetProperty("variance").GetDecimal());
        Assert.Equal(2370m, snapshot.GetProperty("closingActualCash").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, closingPath, closeWinner with { actualCash = 2375m })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, movementPath, movement with { requestKey = "sql-closed-new-movement" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, movementPath, movement)).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await owner.GetFromJsonAsync<JsonElement>(current)).GetProperty("session").ValueKind);
        var history = await owner.GetFromJsonAsync<JsonElement>(path + "?locationId=" + locationId + "&openOnly=false");
        Assert.Contains(history.GetProperty("items").EnumerateArray(), x =>
            x.GetProperty("id").GetInt64() == registerId && x.GetProperty("variance").GetDecimal() == -5m);
        var settingsPath = $"/api/businesses/{businessId}/billing-settings";
        var settings = await owner.GetFromJsonAsync<JsonElement>(settingsPath);
        Assert.True(settings.GetProperty("cashRegisterEnabled").GetBoolean());
        var disable = new { cashSalesEnabled = true, creditSalesEnabled = true,
            cashRegisterEnabled = false, expectedRevision = settings.GetProperty("revision").GetInt32(),
            reason = "Turn off optional register after shift closing" };
        Assert.Equal(HttpStatusCode.NotFound, (await Put(manager, settingsPath, disable)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, settingsPath, disable)).StatusCode);
        var cashierShift = (await cashierOpen.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        // Seed balanced, immutable SQL history on the second shift to exercise read-side scale,
        // without conflating pagination coverage with the separately tested posting API.
        var cashierHistoryPath = path + "/" + cashierShift + "/movements?locationId=" + locationId;
        var cashierSummaryPath = path + "/" + cashierShift + "/summary?locationId=" + locationId;
        var seededCount = 0;
        long[] expectedMovementIds = [];
        foreach (var targetCount in new[] { 20, 100, 1000 })
        {
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var postedAt = DateTime.UtcNow;
                db.RetailCashRegisterMovements.AddRange(Enumerable.Range(seededCount, targetCount - seededCount)
                    .Select(i => new RetailCashRegisterMovement
                    {
                        RegisterSessionId = cashierShift,
                        ActorUserId = opened.GetProperty("actorUserId").GetInt64(),
                        RequestKey = "sql-register-history-fixture-" + i,
                        IsCashIn = i % 2 == 0,
                        Amount = 1m,
                        Reason = "Balanced history fixture",
                        PostedAtUtc = postedAt
                    }));
                await db.SaveChangesAsync();
                expectedMovementIds = await db.RetailCashRegisterMovements.AsNoTracking()
                    .Where(x => x.RegisterSessionId == cashierShift).OrderByDescending(x => x.Id)
                    .Select(x => x.Id).ToArrayAsync();
            }
            seededCount = targetCount;
            Assert.Equal(targetCount, expectedMovementIds.Length);
            var lastPage = targetCount / 20;
            foreach (var pageNumber in new[] { 1, Math.Max(1, lastPage / 2), lastPage, lastPage + 1 }.Distinct())
            {
                var pageData = await owner.GetFromJsonAsync<JsonElement>(cashierHistoryPath + "&page=" + pageNumber);
                Assert.Equal(cashierShift, pageData.GetProperty("sessionId").GetInt64());
                Assert.Equal(pageNumber, pageData.GetProperty("page").GetInt32());
                Assert.Equal(pageNumber < lastPage, pageData.GetProperty("hasMore").GetBoolean());
                Assert.Equal(expectedMovementIds.Skip((pageNumber - 1) * 20).Take(20).ToArray(),
                    pageData.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToArray());
            }
            var cashierTotals = await owner.GetFromJsonAsync<JsonElement>(cashierSummaryPath);
            Assert.Equal(targetCount / 2m, cashierTotals.GetProperty("cashIn").GetDecimal());
            Assert.Equal(targetCount / 2m, cashierTotals.GetProperty("cashOut").GetDecimal());
            Assert.Equal(0m, cashierTotals.GetProperty("expectedCash").GetDecimal());
        }
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(cashierHistoryPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(cashierHistoryPath)).StatusCode);
        Assert.Equal(movementHistory.GetProperty("items").GetRawText(),
            (await owner.GetFromJsonAsync<JsonElement>(historyPath)).GetProperty("items").GetRawText());
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, path + "/" + cashierShift + "/close",
            closing with { expectedCash = 0m, actualCash = 0m, reason = "", requestKey = "sql-register-close-cashier-zero" })).StatusCode);
        var disabled = await Put(owner, settingsPath, disable);
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        Assert.False((await disabled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("settings").GetProperty("cashRegisterEnabled").GetBoolean());
        Assert.False((await owner.GetFromJsonAsync<JsonElement>(current)).GetProperty("canOpen").GetBoolean());
        Assert.False((await owner.GetFromJsonAsync<JsonElement>($"/api/businesses/{businessId}/dashboard")).GetProperty("cashRegisterRequired").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, path + "/open",
            opening with { requestKey = "sql-register-disabled-opening" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, path + "/open", winner)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(path + "/" + registerId + "/summary?locationId=" + locationId)).StatusCode);
        Assert.True((await stranger.GetFromJsonAsync<JsonElement>($"/api/businesses/{otherBusiness}/billing-settings")).GetProperty("cashRegisterEnabled").GetBoolean());
        var disabledHistory = await owner.GetFromJsonAsync<JsonElement>(historyPath);
        Assert.Equal(movementHistory.GetProperty("items").GetRawText(), disabledHistory.GetProperty("items").GetRawText());
        var disabledCashierHistory = await owner.GetFromJsonAsync<JsonElement>(cashierHistoryPath + "&page=50");
        Assert.False(disabledCashierHistory.GetProperty("hasMore").GetBoolean());
        Assert.Equal(expectedMovementIds.Skip(980).ToArray(), disabledCashierHistory.GetProperty("items")
            .EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToArray());
        Assert.Equal(0m, (await owner.GetFromJsonAsync<JsonElement>(cashierSummaryPath))
            .GetProperty("expectedCash").GetDecimal());

        // Real cash checkout with no register must still post exactly once and deduct stock.
        long categoryId, unitId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            categoryId = await db.RetailCategories.Where(x => x.BusinessId == businessId).Select(x => x.Id).FirstAsync();
            unitId = await db.RetailUnits.Where(x => x.BusinessId == businessId && x.Code == "ITEM").Select(x => x.Id).SingleAsync();
        }
        var prefix = $"/api/businesses/{businessId}";
        var product = await Post(owner, prefix + "/products", new { name = "Register optional test", sku = "REGISTER-OFF-ITEM",
            categoryId, unitId, salePrice = 20m, taxClassification = "" });
        Assert.Equal(HttpStatusCode.Created, product.StatusCode);
        var productId = (await product.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Created, (await Post(owner, prefix + "/stock/locations/" + locationId + "/opening",
            new { productId, quantity = 2m, openingUnitCost = 10m })).StatusCode);
        var bill = new { locationId, requestKey = "sql-register-off-sale", tendered = 20m,
            pricingRevision = disable.expectedRevision + 1,
            lines = new[] { new { productId, quantity = 1m, expectedUnitPrice = 20m } } };
        var sale = await Post(cashier, prefix + "/cash-sales", bill);
        Assert.Equal(HttpStatusCode.OK, sale.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(cashier, prefix + "/cash-sales", bill)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var receipt = await db.RetailCashSales.SingleAsync(x => x.BusinessId == businessId && x.RequestKey == bill.requestKey);
            Assert.Null(receipt.RegisterSessionId);
            Assert.Equal(20m, receipt.Total);
            Assert.Equal(1m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
        }
        // OFF must preserve the complete existing financial flow, including
        // recovery, report totals and stock without linking to historical registers.
        var offReceipt = await sale.Content.ReadFromJsonAsync<JsonElement>();
        var offId = offReceipt.GetProperty("id").GetInt64();
        var offLine = offReceipt.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var refundPath = prefix + "/cash-sales/business-receipts/" + offId + "/returns";
        var refund = new { locationId, requestKey = "sql-register-off-refund", reason = "Register off refund test",
            expectedRefund = 20m, cashRefundConfirmed = true,
            lines = new[] { new { lineId = offLine, quantity = 1m, restock = true } } };
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, refundPath, refund)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, refundPath, refund)).StatusCode);

        var replacementProduct = await Post(owner, prefix + "/products", new { name = "Register exchange replacement",
            sku = "REGISTER-OFF-REPLACEMENT", categoryId, unitId, salePrice = 30m, taxClassification = "" });
        Assert.Equal(HttpStatusCode.Created, replacementProduct.StatusCode);
        var replacementProductId = (await replacementProduct.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Created, (await Post(owner, prefix + "/stock/locations/" + locationId + "/opening",
            new { productId = replacementProductId, quantity = 1m, openingUnitCost = 15m })).StatusCode);
        var exchangeSale = await Post(cashier, prefix + "/cash-sales", bill with { requestKey = "sql-register-off-exchange-sale" });
        Assert.Equal(HttpStatusCode.OK, exchangeSale.StatusCode);
        var exchangeOriginal = await exchangeSale.Content.ReadFromJsonAsync<JsonElement>();
        var exchangePath = prefix + "/cash-sales/business-receipts/" + exchangeOriginal.GetProperty("id").GetInt64() + "/exchanges";
        var exchangeRequest = new { locationId, requestKey = "sql-register-off-exchange", reason = "Register off exchange test",
            expectedSettlement = 10m, settlementConfirmed = true, pricingRevision = disable.expectedRevision + 1,
            returns = new[] { new { lineId = exchangeOriginal.GetProperty("lines")[0].GetProperty("id").GetInt64(), quantity = 1m, restock = true } },
            replacements = new[] { new { productId = replacementProductId, quantity = 1m, expectedUnitPrice = 30m } } };
        var exchangeResult = await Post(owner, exchangePath, exchangeRequest);
        Assert.Equal(HttpStatusCode.OK, exchangeResult.StatusCode);
        Assert.Equal(10m, (await exchangeResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("difference").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, exchangePath, exchangeRequest)).StatusCode);

        var customer = await Post(owner, prefix + "/customers", new { name = "Register off credit customer", phone = "9876543210", email = "" });
        Assert.Equal(HttpStatusCode.Created, customer.StatusCode);
        var customerId = (await customer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var customerPath = prefix + "/customers/" + customerId;
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, customerPath + "/credit-limit",
            new { limit = 100m, expectedLimit = 0m, reason = "Approved test credit limit" })).StatusCode);
        var creditDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata")));
        var creditBill = new { locationId, customerId, requestKey = "sql-register-off-credit",
            dueDate = creditDate.AddDays(7), pricingRevision = disable.expectedRevision + 1,
            lines = new[] { new { productId, quantity = 2m, expectedUnitPrice = 20m } } };
        var creditResult = await Post(owner, prefix + "/credit-sales", creditBill);
        Assert.Equal(HttpStatusCode.OK, creditResult.StatusCode);
        var creditInvoice = await creditResult.Content.ReadFromJsonAsync<JsonElement>();
        var creditId = creditInvoice.GetProperty("id").GetInt64();
        Assert.Equal(40m, creditInvoice.GetProperty("outstanding").GetDecimal());
        var creditReturnPath = prefix + "/credit-sales/business-invoices/" + creditId + "/returns";
        var creditReturn = new { locationId, requestKey = "sql-register-off-credit-return", reason = "Register off credit return",
            expectedRefund = 20m, cashRefundConfirmed = false, creditAdjustmentConfirmed = true,
            lines = new[] { new { lineId = creditInvoice.GetProperty("lines")[0].GetProperty("id").GetInt64(), quantity = 1m, restock = true } } };
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, creditReturnPath, creditReturn)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, creditReturnPath, creditReturn)).StatusCode);
        var collectionPath = customerPath + "/credit-invoices/" + creditId + "/payments";
        var collection = new { requestKey = "sql-register-off-collection", amount = 20m, expectedOutstanding = 20m, cashReceivedConfirmed = true };
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, collectionPath, collection)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, collectionPath, collection)).StatusCode);
        var offLedger = await owner.GetFromJsonAsync<JsonElement>(customerPath + "/credit-ledger");
        Assert.Equal(0m, offLedger.GetProperty("totals")[0].GetProperty("outstanding").GetDecimal());
        var oldSummary = await owner.GetFromJsonAsync<JsonElement>(path + "/" + registerId + "/summary?locationId=" + locationId);
        Assert.Equal(2375m, oldSummary.GetProperty("expectedCash").GetDecimal());
        Assert.Equal(0m, oldSummary.GetProperty("cashSales").GetDecimal());
        Assert.Equal(0m, oldSummary.GetProperty("creditCollections").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sales = await db.RetailCashSales.Where(x => x.BusinessId == businessId).ToListAsync();
            var returns = await db.RetailCashReturns.Where(x => x.BusinessId == businessId).ToListAsync();
            var payments = await db.RetailCreditPayments.Where(x => x.BusinessId == businessId).ToListAsync();
            Assert.Equal(4, sales.Count);
            Assert.Equal(110m, sales.Sum(x => x.Total));
            Assert.Equal(3, returns.Count);
            Assert.Equal(60m, returns.Sum(x => x.Total));
            Assert.Single(payments);
            Assert.Equal(20m, payments[0].Amount);
            Assert.All(sales, x => Assert.Null(x.RegisterSessionId));
            Assert.All(returns, x => Assert.Null(x.RegisterSessionId));
            Assert.Null(payments[0].RegisterSessionId);
            Assert.Equal(1m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(0m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == replacementProductId).Select(x => x.Quantity).SingleAsync());

            // Aggregate actual posting dates so midnight cannot make the regression flaky.
            var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
            var dates = sales.Select(x => x.PostedAtUtc).Concat(returns.Select(x => x.PostedAtUtc))
                .Concat(payments.Select(x => x.PostedAtUtc))
                .Select(x => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(x, DateTimeKind.Utc), tz)))
                .Distinct().ToArray();
            decimal netSales = 0, cashCollected = 0, cashRefunded = 0, collections = 0;
            foreach (var date in dates)
            {
                var report = await owner.GetFromJsonAsync<JsonElement>(prefix + "/cash-sales/daily-report?locationId=0&includeCredit=true&date=" + date.ToString("yyyy-MM-dd"));
                var totals = report.GetProperty("totals")[0];
                netSales += totals.GetProperty("netSales").GetDecimal();
                cashCollected += totals.GetProperty("cashCollected").GetDecimal();
                cashRefunded += totals.GetProperty("cashRefunded").GetDecimal();
                collections += totals.GetProperty("creditCollections").GetDecimal();
            }
            Assert.Equal(50m, netSales);
            Assert.Equal(70m, cashCollected);
            Assert.Equal(20m, cashRefunded);
            Assert.Equal(20m, collections);
        }
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, settingsPath, disable with {
            cashRegisterEnabled = true, expectedRevision = disable.expectedRevision + 1
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cashier, prefix + "/cash-sales", bill with {
            requestKey = "sql-register-reenabled-sale", pricingRevision = disable.expectedRevision + 2
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, path + "/open",
            opening with { requestKey = "sql-register-after-closing" })).StatusCode);
        var historicalOpening = await owner.GetFromJsonAsync<JsonElement>(openingLookup);
        Assert.Equal(registerId, historicalOpening.GetProperty("id").GetInt64());
        Assert.NotEqual(JsonValueKind.Null, historicalOpening.GetProperty("closedAtUtc").ValueKind);
        var newActive = await owner.GetFromJsonAsync<JsonElement>(current);
        Assert.NotEqual(registerId, newActive.GetProperty("session").GetProperty("id").GetInt64());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(3, await db.RetailCashRegisterSessions.CountAsync(x => x.BusinessId == businessId));
        }
    }

    [Fact]
    [Trait("Database", "SqlServer")]
    public async Task Stock_transfer_concurrent_dispatch_and_receiving_conserve_stock()
    {
        var connectionString = Environment.GetEnvironmentVariable("SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString)) return;
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
            });
        });
        using var owner = factory.CreateClient();
        await RegisterAndLogin(owner, "sql-transfer-owner@example.test");
        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner, "Transfer Shop", "sql-transfer-20261128");
        long from, to, productId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            from = await db.BusinessLocations.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            var branch = new BusinessLocation { BusinessId = businessId, Name = "Second Branch", Code = "BR2", IsPrimary = false };
            var product = new RetailProduct
            {
                BusinessId = businessId, Name = "Transfer item", Sku = "TRANSFER-1", SalePrice = 10m,
                CategoryId = await db.RetailCategories.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync(),
                UnitId = await db.RetailUnits.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync()
            };
            db.BusinessLocations.Add(branch);
            db.RetailProducts.Add(product);
            await db.SaveChangesAsync();
            to = branch.Id; productId = product.Id;
        }
        var stock = $"/api/businesses/{businessId}/stock";
        Assert.Equal(HttpStatusCode.Created, (await Post(owner, stock + "/locations/" + from + "/opening",
            new { productId, quantity = 10m })).StatusCode);
        var path = stock + "/transfers";
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, path, new {
            fromLocationId = from, toLocationId = to, reason = "Null line rejection",
            requestKey = "sql-transfer-null-line", lines = new object?[] { null }
        })).StatusCode);
        // Distinguish immutable creation intent from the current transfer status.
        var draftRequest = new { fromLocationId = from, toLocationId = to, reason = "Intent regression",
            requestKey = "sql-transfer-draft-intent", dispatchNow = false, saveDraft = true,
            lines = new[] { new { productId, quantity = 1m } } };
        var draft = await Post(owner, path, draftRequest);
        Assert.Equal(HttpStatusCode.OK, draft.StatusCode);
        var draftId = (await draft.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, path,
            draftRequest with { saveDraft = false, dispatchNow = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, path + "/" + draftId + "/submit", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, path, draftRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, path,
            draftRequest with { saveDraft = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, path + "/" + draftId + "/cancel", new { })).StatusCode);
        var request = new { fromLocationId = from, toLocationId = to, reason = "Restock branch",
            requestKey = "sql-transfer-dispatch-001", dispatchNow = true, lines = new[] { new { productId, quantity = 7m } } };
        var race = await Task.WhenAll(Post(owner, path, request),
            Post(owner, path, request with { requestKey = "sql-transfer-dispatch-002" }));
        Assert.Single(race.Where(x => x.StatusCode == HttpStatusCode.OK));
        Assert.Single(race.Where(x => x.StatusCode == HttpStatusCode.Conflict));
        var winner = race.Single(x => x.StatusCode == HttpStatusCode.OK);
        var transferId = (await winner.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var detailPath = path + "/" + transferId;
        var storedKey = "";
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            storedKey = await db.RetailStockTransfers.Where(x => x.Id == transferId).Select(x => x.RequestKey).SingleAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, path, request with { requestKey = storedKey })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, path,
            request with { requestKey = storedKey, dispatchNow = false })).StatusCode);
        var detail = await owner.GetFromJsonAsync<JsonElement>(detailPath);
        var lineId = detail.GetProperty("lines")[0].GetProperty("id").GetInt64();
        Assert.Equal(7m, detail.GetProperty("lines")[0].GetProperty("remaining").GetDecimal());
        var transit = await owner.GetFromJsonAsync<JsonElement>(path + "/in-transit");
        Assert.Single(transit.GetProperty("items").EnumerateArray());
        Assert.Equal(7m, transit.GetProperty("items")[0].GetProperty("remaining").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(3m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId && x.LocationId == from)
                .Select(x => x.Quantity).SingleAsync());
            Assert.False(await db.RetailStockBalances.AnyAsync(x => x.BusinessId == businessId && x.LocationId == to));
        }
        var receipt = new { lineId, quantity = 5m, kind = "Received", reason = "", requestKey = "sql-transfer-receive-001", expectedRemaining = 7m };
        // A corrupted or missing dispatch must never create destination inventory.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var movement = await db.RetailStockMovements.SingleAsync(x => x.BusinessId == businessId &&
                x.SourceType == "TransferDispatch" && x.SourceId == lineId);
            movement.QuantityChange = -6m;
            await db.SaveChangesAsync();
        }
        using var invalidDetail = await owner.GetAsync(detailPath);
        Assert.Equal(HttpStatusCode.Conflict, invalidDetail.StatusCode);
        Assert.Equal("TRANSFER_RECONCILIATION_REQUIRED",
            (await invalidDetail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var invalidDispatch = await Post(owner, detailPath + "/receive", receipt);
        Assert.Equal(HttpStatusCode.Conflict, invalidDispatch.StatusCode);
        Assert.Equal("TRANSFER_RECONCILIATION_REQUIRED",
            (await invalidDispatch.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.RetailStockTransferReceipts.AnyAsync(x => x.BusinessId == businessId));
            Assert.False(await db.RetailStockBalances.AnyAsync(x => x.BusinessId == businessId && x.LocationId == to));
            var movement = await db.RetailStockMovements.SingleAsync(x => x.BusinessId == businessId &&
                x.SourceType == "TransferDispatch" && x.SourceId == lineId);
            movement.QuantityChange = -7m;
            await db.SaveChangesAsync();
        }
        var receiveRace = await Task.WhenAll(Post(owner, detailPath + "/receive", receipt),
            Post(owner, detailPath + "/receive", receipt with { requestKey = "sql-transfer-receive-002" }));
        Assert.Single(receiveRace.Where(x => x.StatusCode == HttpStatusCode.OK));
        Assert.Single(receiveRace.Where(x => x.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(2m, (await owner.GetFromJsonAsync<JsonElement>(path + "/in-transit")).GetProperty("items")[0].GetProperty("remaining").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, detailPath + "/receive", receipt with
        {
            requestKey = "sql-transfer-damaged-001", quantity = 2m, kind = "Damaged", reason = "Damaged in transit", expectedRemaining = 2m
        })).StatusCode);
        var completed = await owner.GetFromJsonAsync<JsonElement>(detailPath);
        Assert.Equal("Completed", completed.GetProperty("transfer").GetProperty("status").GetString());
        Assert.Equal(0m, completed.GetProperty("lines")[0].GetProperty("remaining").GetDecimal());
        Assert.Equal(2m, completed.GetProperty("lines")[0].GetProperty("damaged").GetDecimal());
        Assert.Empty((await owner.GetFromJsonAsync<JsonElement>(path + "/in-transit")).GetProperty("items").EnumerateArray());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.RetailStockTransfers.CountAsync(x => x.BusinessId == businessId));
            Assert.Equal("Cancelled", await db.RetailStockTransfers.Where(x => x.BusinessId == businessId && x.Id == draftId)
                .Select(x => x.Status).SingleAsync());
            Assert.Equal("Draft", await db.RetailStockTransfers.Where(x => x.BusinessId == businessId && x.Id == draftId)
                .Select(x => x.CreationIntent).SingleAsync());
            Assert.Equal(1, await db.RetailStockTransfers.CountAsync(x => x.BusinessId == businessId && x.Status == "Completed"));
            Assert.Equal(8m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId && x.ProductId == productId).SumAsync(x => x.Quantity));
            Assert.Equal(1, await db.RetailStockMovements.CountAsync(x => x.BusinessId == businessId && x.SourceType == "TransferDispatch"));
            Assert.Equal(1, await db.RetailStockMovements.CountAsync(x => x.BusinessId == businessId && x.SourceType == "TransferReceive"));
        }
        // Count before dispatch; the returned goods will restore the exact same quantity.
        var adjustmentPath = stock + "/locations/" + from + "/adjustments";
        var countRequest = new { productId, systemQuantity = 3m, countedQuantity = 2m, reason = "Physical Count" };
        var counted = await Post(owner, adjustmentPath, countRequest);
        Assert.Equal(HttpStatusCode.Created, counted.StatusCode);
        var countId = (await counted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, adjustmentPath + "/" + countId + "/review",
            new { approve = true })).StatusCode);
        var dispatchAgain = await Post(owner, path, request with {
            requestKey = "sql-transfer-return-dispatch", lines = new[] { new { productId, quantity = 2m } }
        });
        Assert.Equal(HttpStatusCode.OK, dispatchAgain.StatusCode);
        var returnId = (await dispatchAgain.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var returnPath = path + "/" + returnId;
        var returnLine = (await owner.GetFromJsonAsync<JsonElement>(returnPath)).GetProperty("lines")[0].GetProperty("id").GetInt64();
        var returned = receipt with { lineId = returnLine, quantity = 2m, kind = "Returned",
            reason = "Goods received back at source", requestKey = "sql-transfer-return-source", expectedRemaining = 2m };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, returnPath + "/receive", returned with { reason = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, returnPath + "/receive", returned with { quantity = 3m })).StatusCode);
        var returnResult = await Post(owner, returnPath + "/receive", returned);
        Assert.Equal(HttpStatusCode.OK, returnResult.StatusCode);
        var replay = await Post(owner, returnPath + "/receive", returned);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal((await returnResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64(),
            (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        var returnedDetail = await owner.GetFromJsonAsync<JsonElement>(returnPath);
        Assert.Equal("Completed", returnedDetail.GetProperty("transfer").GetProperty("status").GetString());
        Assert.Equal(2m, returnedDetail.GetProperty("lines")[0].GetProperty("returned").GetDecimal());
        Assert.Equal(0m, returnedDetail.GetProperty("lines")[0].GetProperty("remaining").GetDecimal());
        Assert.Empty((await owner.GetFromJsonAsync<JsonElement>(path + "/in-transit")).GetProperty("items").EnumerateArray());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(3m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId && x.LocationId == from &&
                x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(5m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId && x.LocationId == to &&
                x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(1, await db.RetailStockMovements.CountAsync(x => x.BusinessId == businessId && x.SourceType == "TransferReturn"));
        }
        var stalePost = await Post(owner, adjustmentPath + "/" + countId + "/post", new { });
        Assert.Equal(HttpStatusCode.Conflict, stalePost.StatusCode);
        Assert.Equal("ADJUSTMENT_STALE_COUNT",
            (await stalePost.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var recount = await Post(owner, adjustmentPath, countRequest);
        Assert.Equal(HttpStatusCode.Created, recount.StatusCode);
        var recountId = (await recount.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.NotEqual(countId, recountId);
        var retry = await Post(owner, adjustmentPath, countRequest);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(recountId, (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, adjustmentPath + "/" + recountId + "/review",
            new { approve = true })).StatusCode);
        var postingRace = await Task.WhenAll(Post(owner, adjustmentPath + "/" + recountId + "/post", new { }),
            Post(owner, adjustmentPath + "/" + recountId + "/post", new { }));
        Assert.Contains(postingRace, x => x.StatusCode == HttpStatusCode.OK);
        Assert.All(postingRace, x => Assert.True(x.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, adjustmentPath + "/" + recountId + "/post", new { })).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId && x.LocationId == from &&
                x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(2m, await db.RetailStockMovements.Where(x => x.BusinessId == businessId && x.LocationId == from &&
                x.ProductId == productId).SumAsync(x => x.QuantityChange));
            Assert.Equal(1, await db.RetailStockMovements.CountAsync(x => x.BusinessId == businessId &&
                x.SourceType == "Adjustment" && x.SourceId == recountId));
        }

        // Maximum-sized real transfer, including failed dispatch rollback and all settlement kinds.
        long[] scaleProducts;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = await db.RetailCategories.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            var unit = await db.RetailUnits.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            var products = Enumerable.Range(1, 50).Select(n => new RetailProduct
            {
                BusinessId = businessId, CategoryId = category, UnitId = unit,
                Name = $"Transfer scale {n:D2}", Sku = $"TRANSFER-SCALE-{n:D2}", SalePrice = 5m
            }).ToArray();
            db.RetailProducts.AddRange(products);
            await db.SaveChangesAsync();
            scaleProducts = products.Select(x => x.Id).OrderBy(x => x).ToArray();
        }
        var openingTimer = System.Diagnostics.Stopwatch.StartNew();
        var bulkOpening = await Post(owner, stock + "/locations/" + from + "/opening/bulk", new
        {
            items = scaleProducts.Select(pid => new { productId = pid, quantity = 2m, openingUnitCost = 1.01m }).ToArray()
        });
        Assert.Equal(HttpStatusCode.OK, bulkOpening.StatusCode);
        output.WriteLine($"50-product stock transfer | bulk opening: {openingTimer.Elapsed.TotalMilliseconds:F1} ms");
        var multiRequest = new
        {
            fromLocationId = from, toLocationId = to, reason = "50-product transfer acceptance",
            requestKey = "sql-transfer-scale-50", dispatchNow = true,
            lines = scaleProducts.Select(pid => new { productId = pid, quantity = 1m }).ToArray()
        };
        var failedTransfer = await Post(owner, path, multiRequest with
        {
            requestKey = "sql-transfer-scale-rollback",
            lines = scaleProducts.Select(pid => new { productId = pid, quantity = pid == scaleProducts[^1] ? 3m : 1m }).ToArray()
        });
        Assert.Equal(HttpStatusCode.Conflict, failedTransfer.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.RetailStockTransfers.AnyAsync(x => x.BusinessId == businessId &&
                x.RequestKey == "sql-transfer-scale-rollback"));
            Assert.Equal(100m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == from && scaleProducts.Contains(x.ProductId)).SumAsync(x => x.Quantity));
            Assert.Equal(101m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == from && scaleProducts.Contains(x.ProductId)).SumAsync(x => x.InventoryValue));
            Assert.Equal(50, await db.RetailStockMovements.CountAsync(x => x.BusinessId == businessId && scaleProducts.Contains(x.ProductId)));
        }
        var dispatchTimer = System.Diagnostics.Stopwatch.StartNew();
        var multi = await Post(owner, path, multiRequest);
        Assert.Equal(HttpStatusCode.OK, multi.StatusCode);
        output.WriteLine($"50-product stock transfer | dispatch: {dispatchTimer.Elapsed.TotalMilliseconds:F1} ms");
        var multiId = (await multi.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var multiPath = path + "/" + multiId;
        var detailTimer = System.Diagnostics.Stopwatch.StartNew();
        var multiDetail = await owner.GetFromJsonAsync<JsonElement>(multiPath);
        output.WriteLine($"50-product stock transfer | detail: {detailTimer.Elapsed.TotalMilliseconds:F1} ms");
        var multiLines = multiDetail.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal(50, multiLines.Length);
        Assert.All(multiLines, l => Assert.Equal(1.01m, l.GetProperty("dispatchedValue").GetDecimal()));
        var settlementTimer = System.Diagnostics.Stopwatch.StartNew();
        for (var n = 0; n < multiLines.Length; n++)
        {
            var multiLineId = multiLines[n].GetProperty("id").GetInt64();
            if (n == 0)
            {
                // Four fractional outcomes consume exactly one unit and 1.01 in value.
                var outcomes = new[] { "Received", "Damaged", "Missing", "Returned" };
                for (var k = 0; k < outcomes.Length; k++)
                {
                    Assert.Equal(HttpStatusCode.OK, (await Post(owner, multiPath + "/receive", new
                    {
                        lineId = multiLineId, quantity = 0.25m, kind = outcomes[k],
                        reason = k == 0 ? "" : "Verified transit exception",
                        requestKey = $"sql-transfer-scale-{n:D2}-{k:D2}", expectedRemaining = 1m - k * 0.25m
                    })).StatusCode);
                }
            }
            else
            {
                Assert.Equal(HttpStatusCode.OK, (await Post(owner, multiPath + "/receive", new
                {
                    lineId = multiLineId, quantity = 1m, kind = "Received", reason = "",
                    requestKey = $"sql-transfer-scale-{n:D2}-00", expectedRemaining = 1m
                })).StatusCode);
            }
        }
        output.WriteLine($"50-product stock transfer | 53 settlement requests: {settlementTimer.Elapsed.TotalMilliseconds:F1} ms");
        var multiDone = await owner.GetFromJsonAsync<JsonElement>(multiPath);
        Assert.Equal("Completed", multiDone.GetProperty("transfer").GetProperty("status").GetString());
        Assert.All(multiDone.GetProperty("lines").EnumerateArray(), l =>
        {
            Assert.Equal(0m, l.GetProperty("remaining").GetDecimal());
            Assert.Equal(0m, l.GetProperty("remainingValue").GetDecimal());
        });
        Assert.Empty((await owner.GetFromJsonAsync<JsonElement>(path + "/in-transit")).GetProperty("items").EnumerateArray());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var balances = await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                scaleProducts.Contains(x.ProductId)).ToListAsync();
            var movements = await db.RetailStockMovements.Where(x => x.BusinessId == businessId &&
                scaleProducts.Contains(x.ProductId)).ToListAsync();
            var lineIds = multiLines.Select(l => l.GetProperty("id").GetInt64()).ToArray();
            var receipts = await db.RetailStockTransferReceipts.Where(x => x.BusinessId == businessId &&
                lineIds.Contains(x.TransferLineId)).ToListAsync();
            Assert.Equal(100, balances.Count);
            Assert.Equal(53, receipts.Count);
            Assert.Equal(50m, receipts.Sum(x => x.Quantity));
            Assert.Equal(50.50m, receipts.Sum(x => x.AllocatedValue));
            Assert.Equal(99.5m, balances.Sum(x => x.Quantity));
            Assert.Equal(100.49m, balances.Sum(x => x.InventoryValue));
            Assert.Equal(101m, balances.Sum(x => x.InventoryValue) +
                receipts.Where(x => x.Kind is "Damaged" or "Missing").Sum(x => x.AllocatedValue));
            foreach (var balance in balances)
            {
                var ledger = movements.Where(x => x.LocationId == balance.LocationId && x.ProductId == balance.ProductId).ToArray();
                Assert.Equal(balance.Quantity, ledger.Sum(x => x.QuantityChange));
                Assert.Equal(balance.InventoryValue, ledger.Sum(x => x.MovementValue));
            }
        }
    }

    [Fact]
    [Trait("Database", "SqlServer")]
    public async Task Mixed_payment_collection_and_allocated_return_reconcile_cash_credit_stock_and_receipt()
    {
        var connectionString = Environment.GetEnvironmentVariable("SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString)) return;
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("RetailPayments:DevelopmentPostingEnabled", "true");
            builder.UseSetting("RetailCashRegister:OpeningEnabled", "true");
            builder.UseSetting("RetailCashRegister:LinkingEnabled", "true");
            builder.UseSetting("RetailCredit:PostingEnabled", "true");
            builder.UseSetting("RetailCredit:CollectionsEnabled", "true");
            builder.UseSetting("RetailCredit:ReturnsEnabled", "true");
            builder.UseSetting("RetailReturns:PostingEnabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
            });
        });
        using var owner = factory.CreateClient();
        using var stranger = factory.CreateClient();
        await RegisterAndLogin(owner, "sql-mixed-payment-owner@example.test");
        await RegisterAndLogin(stranger, "sql-mixed-payment-stranger@example.test");
        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner,
            "SQL Mixed Payment", "sql-mixed-payment");
        long locationId, productId;
        DateOnly dueDate;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var business = await db.Businesses.SingleAsync(x => x.Id == businessId);
            // Explicit test-only preferences. Existing settings API tests cover the preference writes.
            business.CashSalesEnabled = true;
            business.CreditSalesEnabled = true;
            business.CashRegisterEnabled = true;
            business.UpiPaymentsEnabled = true;
            business.PartialPaymentsEnabled = true;
            business.ReturnsEnabled = true;
            business.CashRefundEnabled = true;
            business.UpiRefundEnabled = true;
            dueDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,
                TimeZoneInfo.FindSystemTimeZoneById(business.TimeZoneId))).AddDays(7);
            locationId = await db.BusinessLocations.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            var product = new RetailProduct { BusinessId = businessId, Name = "Payment test item", Sku = "MIXPAY-1",
                SalePrice = 100m, InventoryMode = "StockManaged",
                CategoryId = await db.RetailCategories.Where(x => x.BusinessId == businessId).Select(x => x.Id).FirstAsync(),
                UnitId = await db.RetailUnits.Where(x => x.BusinessId == businessId).Select(x => x.Id).FirstAsync() };
            db.RetailProducts.Add(product);
            await db.SaveChangesAsync();
            productId = product.Id;
        }
        var prefix = $"/api/businesses/{businessId}";
        async Task<JsonElement> ExpectPost(string url, object body, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var response = await Post(owner, url, body);
            Assert.True(response.StatusCode == expected,
                url + ": " + response.StatusCode + " " + await response.Content.ReadAsStringAsync());
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        var customer = await ExpectPost(prefix + "/customers",
            new { name = "Mixed Payment Customer", phone = "9876543210", email = "" }, HttpStatusCode.Created);
        var customerId = customer.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, prefix + "/customers/" + customerId + "/credit-limit",
            new { limit = 1000m, expectedLimit = 0m, reason = "Mixed payment acceptance credit limit" })).StatusCode);
        using var opening = await Post(owner, prefix + "/stock/locations/" + locationId + "/opening/bulk",
            new { items = new[] { new { productId, quantity = 20m, openingUnitCost = 40m } } });
        Assert.True(opening.IsSuccessStatusCode, await opening.Content.ReadAsStringAsync());
        var register = await ExpectPost(prefix + "/cash-register/open",
            new { locationId, openingCash = 100m, requestKey = "mixed-payment-register-open" });
        var registerId = register.GetProperty("id").GetInt64();
        var summaryPath = prefix + "/cash-register/" + registerId + "/summary?locationId=" + locationId;
        async Task<decimal> ExpectedCash() =>
            (await owner.GetFromJsonAsync<JsonElement>(summaryPath)).GetProperty("expectedCash").GetDecimal();

        var salePath = prefix + "/credit-sales";
        var saleRequest = new { locationId, customerId, dueDate, requestKey = "mixed-payment-credit-sale",
            cashAmount = 300m, upiAmount = 400m, tendered = 500m, expectedTotal = 1000m, upiReceivedConfirmed = true,
            lines = new[] { new { productId, quantity = 10m, expectedUnitPrice = 100m, expectedInventoryMode = "StockManaged" } } };
        var sale = await ExpectPost(salePath, saleRequest);
        var saleId = sale.GetProperty("id").GetInt64();
        var lineId = sale.GetProperty("lines")[0].GetProperty("id").GetInt64();
        Assert.Equal("Mixed", sale.GetProperty("paymentMethod").GetString());
        Assert.Equal("Partial", sale.GetProperty("paymentStatus").GetString());
        Assert.Equal(300m, sale.GetProperty("outstanding").GetDecimal());
        Assert.Equal(400m, await ExpectedCash()); // Opening plus retained cash, not tendered cash or UPI.
        Assert.Equal(saleId, (await ExpectPost(salePath, saleRequest)).GetProperty("id").GetInt64());
        var invoicePath = salePath + "/business-invoices/" + saleId;
        var pdfPath = invoicePath + "/pdf?locationId=" + locationId;
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(pdfPath)).StatusCode);
        using (var pdf = await owner.GetAsync(pdfPath))
        {
            Assert.Equal(OperatingSystem.IsWindows() ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable, pdf.StatusCode);
            if (OperatingSystem.IsWindows()) Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        }
        var paymentsPath = prefix + "/customers/" + customerId + "/credit-invoices/" + saleId + "/payments";
        var paymentRequest = new { requestKey = "mixed-payment-upi-collection", amount = 100m,
            expectedOutstanding = 300m, method = "UPI", cashReceivedConfirmed = false, upiReceivedConfirmed = true };
        var collection = await ExpectPost(paymentsPath, paymentRequest);
        Assert.Equal(collection.GetProperty("id").GetInt64(),
            (await ExpectPost(paymentsPath, paymentRequest)).GetProperty("id").GetInt64());
        Assert.Equal(400m, await ExpectedCash());
        var updated = await owner.GetFromJsonAsync<JsonElement>(invoicePath + "?locationId=" + locationId);
        Assert.Equal(200m, updated.GetProperty("outstanding").GetDecimal());
        // A 500 return offsets 200 unpaid credit, leaving only 300 toward
        // a replacement invoice of 400. The actual collection is 100.
        var exchangeRequest = new { locationId, previewPaymentAllocation = true,
            returns = new[] { new { lineId, quantity = 5m, restock = true } },
            replacements = new[] { new { productId, quantity = 4m, expectedUnitPrice = 100m, expectedInventoryMode = "StockManaged" } } };
        var exchange = await ExpectPost(invoicePath + "/exchange-estimate", exchangeRequest);
        Assert.False(exchange.GetProperty("canPost").GetBoolean());
        Assert.True(exchange.GetProperty("previewOnly").GetBoolean());
        Assert.Equal(-100m, exchange.GetProperty("grossDifference").GetDecimal());
        Assert.Equal(100m, exchange.GetProperty("difference").GetDecimal());
        var exchangeAllocation = exchange.GetProperty("paymentAllocation");
        Assert.Equal(200m, exchangeAllocation.GetProperty("creditAdjustment").GetDecimal());
        Assert.Equal(300m, exchangeAllocation.GetProperty("appliedToReplacement").GetDecimal());
        Assert.Equal(100m, exchangeAllocation.GetProperty("collectionAmount").GetDecimal());
        Assert.Equal(0m, exchangeAllocation.GetProperty("refundAmount").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, invoicePath + "/exchange-estimate", exchangeRequest)).StatusCode);
        Assert.Equal(400m, await ExpectedCash());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.RetailCashSales.CountAsync(x => x.BusinessId == businessId));
            Assert.False(await db.RetailCashReturns.AnyAsync(x => x.BusinessId == businessId));
            Assert.Equal(10m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
        }
        var quote = await ExpectPost(invoicePath + "/return-estimate",
            new { locationId, previewPaymentAllocation = true, lines = new[] { new { lineId, quantity = 5m } } });
        Assert.True(quote.GetProperty("canPost").GetBoolean());
        var allocation = quote.GetProperty("paymentAllocation");
        Assert.Equal(200m, allocation.GetProperty("creditAdjustment").GetDecimal());
        Assert.Equal(300m, allocation.GetProperty("refundAmount").GetDecimal());
        var refund = new { locationId, requestKey = "mixed-payment-allocated-return", reason = "Mixed payment return",
            expectedRefund = 500m, cashRefundAmount = 100m, upiRefundAmount = 200m, creditAdjustmentAmount = 200m,
            cashRefundConfirmed = true, upiRefundConfirmed = true, creditAdjustmentConfirmed = true,
            lines = new[] { new { lineId, quantity = 5m, restock = true } } };
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, invoicePath + "/returns",
            refund with { cashRefundAmount = 400m })).StatusCode);
        Assert.Equal(400m, await ExpectedCash());
        var returned = await ExpectPost(invoicePath + "/returns", refund);
        Assert.Equal(returned.GetProperty("id").GetInt64(),
            (await ExpectPost(invoicePath + "/returns", refund)).GetProperty("id").GetInt64());
        Assert.Equal(300m, await ExpectedCash());
        updated = await owner.GetFromJsonAsync<JsonElement>(invoicePath + "?locationId=" + locationId);
        Assert.Equal("Paid", updated.GetProperty("paymentStatus").GetString());
        Assert.Equal(500m, updated.GetProperty("netInvoiceAmount").GetDecimal());
        Assert.Equal(500m, updated.GetProperty("netSettledAmount").GetDecimal());
        Assert.Equal(0m, updated.GetProperty("outstanding").GetDecimal());
        Assert.Equal(5m, updated.GetProperty("lines")[0].GetProperty("remainingQuantity").GetDecimal());
        var ledger = await owner.GetFromJsonAsync<JsonElement>(prefix + "/customers/" + customerId + "/credit-ledger");
        var totals = ledger.GetProperty("totals")[0];
        Assert.Equal(500m, totals.GetProperty("paid").GetDecimal());
        Assert.Equal(500m, totals.GetProperty("returned").GetDecimal());
        Assert.Equal(0m, totals.GetProperty("outstanding").GetDecimal());
        var daily = await owner.GetFromJsonAsync<JsonElement>(prefix + "/cash-sales/daily-report?locationId=" +
            locationId + "&includeCredit=true&date=" + dueDate.AddDays(-7).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var dailyTotals = Assert.Single(daily.GetProperty("totals").EnumerateArray());
        Assert.Equal(1000m, dailyTotals.GetProperty("salesTotal").GetDecimal());
        Assert.Equal(500m, dailyTotals.GetProperty("refundTotal").GetDecimal());
        Assert.Equal(500m, dailyTotals.GetProperty("netSales").GetDecimal());
        Assert.Equal(300m, dailyTotals.GetProperty("cashCollected").GetDecimal());
        Assert.Equal(100m, dailyTotals.GetProperty("cashRefunded").GetDecimal());
        Assert.Equal(500m, dailyTotals.GetProperty("upiCollected").GetDecimal());
        Assert.Equal(200m, dailyTotals.GetProperty("upiRefunded").GetDecimal());
        Assert.Equal(200m, dailyTotals.GetProperty("creditAdjusted").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(15m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            var postedReturn = await db.RetailCashReturns.SingleAsync(x => x.BusinessId == businessId && x.SaleId == saleId);
            Assert.Equal(100m, postedReturn.CashRefundAmount);
            Assert.Equal(200m, postedReturn.UpiRefundAmount);
            Assert.Equal(200m, postedReturn.CreditAdjustmentAmount);
            Assert.Equal(registerId, postedReturn.RegisterSessionId);
            var postedPayment = await db.RetailCreditPayments.SingleAsync(x => x.BusinessId == businessId && x.SaleId == saleId);
            Assert.Equal("UPI", postedPayment.Method);
            Assert.Null(postedPayment.RegisterSessionId);
        }
    }

    [Fact]
    [Trait("Database", "SqlServer")]
    public async Task Mixed_inventory_hundred_line_checkout_reconciles_stock_cash_and_returns()
    {
        var connectionString = Environment.GetEnvironmentVariable("SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString)) return;
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("RetailInventory:UntrackedCheckoutTestEnabled", "true");
            builder.UseSetting("RetailCashRegister:OpeningEnabled", "true");
            builder.UseSetting("RetailCashRegister:LinkingEnabled", "true");
            builder.UseSetting("RetailReturns:PostingEnabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
            });
        });
        using var owner = factory.CreateClient();
        using var secondOwner = factory.CreateClient();
        using var stranger = factory.CreateClient();
        const string email = "sql-mixed-inventory-owner@example.test";
        await RegisterAndLogin(owner, email);
        await RegisterAndLogin(stranger, "sql-mixed-inventory-stranger@example.test");
        // The same isolated fixture signs in later on a non-Development HTTPS host.
        // Confirm the test account only; do not weaken the application's email policy.
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
            var account = await users.FindByEmailAsync(email);
            Assert.NotNull(account);
            var confirmed = await users.ConfirmEmailAsync(account, await users.GenerateEmailConfirmationTokenAsync(account));
            Assert.True(confirmed.Succeeded, string.Join("; ", confirmed.Errors.Select(e => e.Description)));
            Assert.True(await users.IsEmailConfirmedAsync(account));
        }
        Assert.Equal(HttpStatusCode.NoContent, (await Post(secondOwner, "/api/auth/login",
            new { email, password = "TestPassword123!" })).StatusCode);
        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner,
            "SQL Mixed Inventory", "sql-mixed-inventory");
        long locationId;
        long[] tracked, untracked;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Contains("20261202120000_UntrackedUnitCost", await db.Database.GetAppliedMigrationsAsync());
            locationId = await db.BusinessLocations.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            var categoryId = await db.RetailCategories.Where(x => x.BusinessId == businessId).Select(x => x.Id).FirstAsync();
            var unitId = await db.RetailUnits.Where(x => x.BusinessId == businessId).Select(x => x.Id).FirstAsync();
            var products = Enumerable.Range(0, 100).Select(i => new RetailProduct {
                BusinessId = businessId, CategoryId = categoryId, UnitId = unitId,
                Name = "Mixed item " + i, Sku = "MIX-" + i, SalePrice = 10m,
                InventoryMode = i < 50 ? "StockManaged" : "Untracked",
                UntrackedUnitCost = i < 50 ? null : 4m
            }).ToArray();
            db.RetailProducts.AddRange(products);
            await db.SaveChangesAsync();
            tracked = products.Take(50).Select(x => x.Id).ToArray();
            untracked = products.Skip(50).Select(x => x.Id).ToArray();
        }
        var prefix = $"/api/businesses/{businessId}";
        var stockPath = prefix + "/stock/locations/" + locationId;
        using var opening = await Post(owner, stockPath + "/opening/bulk", new {
            items = tracked.Select(id => new { productId = id, quantity = 2m, openingUnitCost = 4m }).ToArray()
        });
        Assert.True(opening.IsSuccessStatusCode, await opening.Content.ReadAsStringAsync());
        using var register = await Post(owner, prefix + "/cash-register/open",
            new { locationId, openingCash = 100m, requestKey = "mixed-sql-register-opening" });
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        var registerId = (await register.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var summaryPath = prefix + "/cash-register/" + registerId + "/summary?locationId=" + locationId;
        async Task<decimal> ExpectedCash() =>
            (await owner.GetFromJsonAsync<JsonElement>(summaryPath)).GetProperty("expectedCash").GetDecimal();

        var salePath = prefix + "/cash-sales";
        object Line(long id, decimal quantity, string mode) => new {
            productId = id, quantity, expectedUnitPrice = 10m, expectedInventoryMode = mode
        };
        object Bill(string key, decimal tendered, params object[] lines) =>
            new { locationId, requestKey = key, tendered, lines };
        var basket = tracked.Select(id => Line(id, 1m, "StockManaged"))
            .Concat(untracked.Select(id => Line(id, 1m, "Untracked"))).ToArray();
        var sale = Bill("mixed-sql-hundred-lines", 1000m, basket);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, salePath, sale)).StatusCode);
        var oversized = basket.Append(Line(tracked[0], 1m, "StockManaged")).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, salePath,
            Bill("mixed-sql-too-many-lines", 1010m, oversized))).StatusCode);
        var oversell = Bill("mixed-sql-insufficient", 40m, Line(untracked[0], 1m, "Untracked"),
            Line(tracked[0], 3m, "StockManaged"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, salePath, oversell)).StatusCode);
        Assert.Equal(100m, await ExpectedCash());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.RetailCashSales.AnyAsync(x => x.BusinessId == businessId));
            Assert.Equal(100m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId).SumAsync(x => x.Quantity));
        }

        using var posted = await Post(owner, salePath, sale);
        Assert.True(posted.IsSuccessStatusCode, await posted.Content.ReadAsStringAsync());
        var receipt = await posted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1000m, receipt.GetProperty("total").GetDecimal());
        Assert.Equal(100, receipt.GetProperty("lines").GetArrayLength());
        Assert.Equal(50, receipt.GetProperty("lines").EnumerateArray().Count(x =>
            x.GetProperty("inventoryMode").GetString() == "Untracked"));
        Assert.Equal(1100m, await ExpectedCash());
        using var replay = await Post(secondOwner, salePath, sale);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(receipt.GetProperty("id").GetInt64(),
            (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());

        // One remaining tracked unit; two independent sessions compete for it.
        var competingA = Bill("mixed-sql-competing-a", 20m, Line(tracked[1], 1m, "StockManaged"),
            Line(untracked[1], 1m, "Untracked"));
        var competingB = Bill("mixed-sql-competing-b", 20m, Line(tracked[1], 1m, "StockManaged"),
            Line(untracked[1], 1m, "Untracked"));
        var results = await Task.WhenAll(Post(owner, salePath, competingA), Post(secondOwner, salePath, competingB));
        try
        {
            Assert.Single(results.Where(x => x.StatusCode == HttpStatusCode.OK));
            Assert.All(results, response => Assert.True(response.StatusCode is HttpStatusCode.OK or
                HttpStatusCode.BadRequest or HttpStatusCode.Conflict));
        }
        finally { foreach (var result in results) result.Dispose(); }
        Assert.Equal(1120m, await ExpectedCash());

        var receiptId = receipt.GetProperty("id").GetInt64();
        var lines = receipt.GetProperty("lines").EnumerateArray().ToArray();
        var trackedLine = lines.Single(x => x.GetProperty("productId").GetInt64() == tracked[0]).GetProperty("id").GetInt64();
        var nonstockLine = lines.Single(x => x.GetProperty("productId").GetInt64() == untracked[0]).GetProperty("id").GetInt64();
        var returnPath = salePath + "/business-receipts/" + receiptId + "/returns";
        var refund = new { locationId, requestKey = "mixed-sql-refund", reason = "Mixed return reconciliation",
            expectedRefund = 20m, cashRefundConfirmed = true, lines = new[] {
                new { lineId = trackedLine, quantity = 1m, restock = true },
                new { lineId = nonstockLine, quantity = 1m, restock = false }
            } };
        using var returned = await Post(owner, returnPath, refund);
        Assert.True(returned.IsSuccessStatusCode, await returned.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, returnPath, refund)).StatusCode);
        Assert.Equal(1100m, await ExpectedCash());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.RetailCashSales.CountAsync(x => x.BusinessId == businessId));
            Assert.Equal(1, await db.RetailCashReturns.CountAsync(x => x.BusinessId == businessId));
            Assert.False(await db.RetailStockBalances.AnyAsync(x => x.BusinessId == businessId && untracked.Contains(x.ProductId)));
            Assert.False(await db.RetailStockMovements.AnyAsync(x => x.BusinessId == businessId && untracked.Contains(x.ProductId)));
            Assert.Equal(50m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId).SumAsync(x => x.Quantity));
            Assert.Equal(200m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId).SumAsync(x => x.InventoryValue));
            Assert.Equal(0m, await db.RetailStockBalances.Where(x => x.ProductId == tracked[1]).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(2m, await db.RetailStockBalances.Where(x => x.ProductId == tracked[0]).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(102, await db.RetailStockMovements.CountAsync(x => x.BusinessId == businessId));
        }
    }

    [Fact]
    [Trait("Database", "SqlServer")]
    public async Task Platform_customer_to_first_sale_shop_lifecycle_and_food_release_boundary()
    {
        var connectionString = Environment.GetEnvironmentVariable("SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString)) return;
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("RetailInventory:UntrackedCheckoutTestEnabled", "true");
            builder.UseSetting("RetailCashRegister:OpeningEnabled", "true");
            builder.UseSetting("RetailCashRegister:LinkingEnabled", "true");
            builder.UseSetting("RetailCashRegister:ClosingEnabled", "true");
            builder.UseSetting("RetailCashRegister:MovementsEnabled", "true");
            builder.UseSetting("RetailCredit:PostingEnabled", "true");
            builder.UseSetting("RetailCredit:CollectionsEnabled", "true");
            builder.UseSetting("RetailCredit:ReturnsEnabled", "true");
            builder.UseSetting("RetailReturns:PostingEnabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
            });
        });
        using var admin = factory.CreateClient();
        using var kirana = factory.CreateClient();
        using var snacks = factory.CreateClient();
        await BusinessFlowTests.SignInProvisioningAdmin(factory.Services, admin,
            "sql-shop-lifecycle-admin@example.test");

        async Task<JsonElement> ExpectPost(HttpClient client, string path, object body, HttpStatusCode expected)
        {
            using var response = await Post(client, path, body);
            Assert.True(response.StatusCode == expected,
                path + ": " + response.StatusCode + " " + await response.Content.ReadAsStringAsync());
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        async Task<long> Create(HttpClient client, string path, object body) =>
            (await ExpectPost(client, path, body, HttpStatusCode.Created)).GetProperty("id").GetInt64();
        async Task CreateAccount(string email)
        {
            var id = await Create(admin, "/api/platform/owner-accounts", new {
                email, password = "TestPassword123!", reason = "Isolated shop lifecycle acceptance", confirmed = true
            });
            var customers = await admin.GetFromJsonAsync<JsonElement>("/api/platform/customers?search=" + Uri.EscapeDataString(email));
            var customer = Assert.Single(customers.GetProperty("items").EnumerateArray());
            Assert.Equal(id, customer.GetProperty("id").GetInt64());
            Assert.Equal(0, customer.GetProperty("ownedBusinessCount").GetInt32());
        }
        const string kiranaEmail = "sql-shop-kirana@example.test";
        const string snacksEmail = "sql-shop-snacks@example.test";
        await CreateAccount(kiranaEmail);
        await CreateAccount(snacksEmail);
        object Provision(string name, string email, long type, long? subtype, string key) => new {
            name, ownerEmail = email, businessTypeId = type, businessSubtypeId = subtype,
            countryCode = "IN", currencyCode = "INR", timeZoneId = "Asia/Kolkata",
            locationName = "Main Shop", planCode = "STARTER", requestKey = key
        };
        var kiranaId = await Create(admin, "/api/platform/businesses",
            Provision("QA Kirana", kiranaEmail, 1, 1, "shop-lifecycle-kirana"));
        var food = await ExpectPost(admin, "/api/platform/businesses",
            Provision("QA Samosa", snacksEmail, 2, 101, "shop-lifecycle-food"), HttpStatusCode.Conflict);
        Assert.Equal("BUSINESS_TYPE_NOT_AVAILABLE", food.GetProperty("code").GetString());
        // Release only the installed FOOD-01 counter workflow. The parent is not a full restaurant engine.
        const string foodControls = "/api/platform/business-type-controls";
        var foodControl = (await admin.GetFromJsonAsync<JsonElement>(foodControls)).EnumerateArray()
            .Single(x => x.GetProperty("code").GetString() == "RESTAURANT");
        Assert.True(foodControl.GetProperty("canRelease").GetBoolean());
        Assert.False(foodControl.GetProperty("canProvision").GetBoolean());
        var foodRevision = foodControl.GetProperty("releaseRevision").GetInt32();
        await ExpectPost(admin, foodControls + "/RESTAURANT/release", new {
            state = "Available", expectedRevision = foodRevision, reason = "Isolated FOOD-01 lifecycle acceptance"
        }, HttpStatusCode.OK);
        var eligibility = await admin.GetFromJsonAsync<JsonElement>("/api/platform/provisioning-eligibility");
        var foodSubtypes = eligibility.GetProperty("subtypes").EnumerateArray()
            .Where(x => x.GetProperty("businessTypeId").GetInt64() == 2);
        Assert.Equal(101L, Assert.Single(foodSubtypes).GetProperty("id").GetInt64());
        foreach (long? unsupported in new long?[] { null, 102, 103, 104, 105, 106 })
        {
            var rejected = await ExpectPost(admin, "/api/platform/businesses",
                Provision("Unsupported Food", snacksEmail, 2, unsupported, "food-rejected-" + (unsupported?.ToString() ?? "none")),
                HttpStatusCode.Conflict);
            Assert.Equal("BUSINESS_SUBTYPE_NOT_AVAILABLE", rejected.GetProperty("code").GetString());
        }
        var snacksId = await Create(admin, "/api/platform/businesses",
            Provision("QA Food & Snacks Shop", snacksEmail, 2, 101, "shop-lifecycle-food"));
        // Pause new provisioning after the fixture is created; existing tenant access must continue.
        await ExpectPost(admin, foodControls + "/RESTAURANT/release", new {
            state = "Coming Soon", expectedRevision = foodRevision + 1, reason = "Restore isolated provisioning baseline"
        }, HttpStatusCode.OK);
        foreach (var (client, email, id, nonstock) in new[] {
            (kirana, kiranaEmail, kiranaId, false), (snacks, snacksEmail, snacksId, true)
        })
        {
            using var login = await Post(client, "/api/auth/login", new { email, password = "TestPassword123!" });
            Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
            var memberships = await client.GetFromJsonAsync<JsonElement>("/api/businesses");
            Assert.Equal(id, Assert.Single(memberships.EnumerateArray()).GetProperty("id").GetInt64());
            var prefix = "/api/businesses/" + id;
            Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(prefix + "/billing-settings")).StatusCode);
            var settings = await client.GetFromJsonAsync<JsonElement>(prefix + "/billing-settings");
            var configured = new {
                cashSalesEnabled = true, creditSalesEnabled = false,
                defaultInventoryMode = nonstock ? "Untracked" : "StockManaged",
                expectedRevision = settings.GetProperty("revision").GetInt32(),
                reason = "Owner shop setup acceptance", preventSellingBelowCost = true
            };
            using var saved = await Put(client, prefix + "/billing-settings", configured);
            Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
            var dashboard = await client.GetFromJsonAsync<JsonElement>(prefix + "/dashboard");
            Assert.Equal("Owner", dashboard.GetProperty("roleCode").GetString());
            Assert.True(dashboard.GetProperty("business").GetProperty("retailWorkspace").GetBoolean());
            Assert.Equal(nonstock ? "RESTAURANT" : "RETAIL", dashboard.GetProperty("business").GetProperty("typeCode").GetString());
            if (nonstock) Assert.Equal(101L, dashboard.GetProperty("business").GetProperty("businessSubtypeId").GetInt64());
            var locationId = Assert.Single(dashboard.GetProperty("locations").EnumerateArray()).GetProperty("id").GetInt64();
            var options = await client.GetFromJsonAsync<JsonElement>(prefix + "/products/options");
            var categoryId = Assert.Single(options.GetProperty("categories").EnumerateArray()).GetProperty("id").GetInt64();
            var unitId = Assert.Single(options.GetProperty("units").EnumerateArray()).GetProperty("id").GetInt64();
            var purchasedId = await Create(client, prefix + "/products", new {
                name = nonstock ? "QA Cooking Oil" : "QA Rice Pack", sku = "QA-INGREDIENT",
                categoryId, unitId, salePrice = 50m, inventoryMode = "StockManaged", taxClassification = ""
            });
            var supplierId = await Create(client, prefix + "/suppliers", new {
                name = "QA Wholesale Supplier", email = "qa-wholesale@example.test"
            });
            var orderId = await Create(client, prefix + "/purchase-orders", new {
                locationId, supplierId, requestKey = "shop-lifecycle-purchase",
                lines = new[] { new { productId = purchasedId, quantity = 10m, unitCost = 30m } }
            });
            var orderPath = prefix + "/purchase-orders/" + orderId;
            await ExpectPost(client, orderPath + "/approve", new { }, HttpStatusCode.OK);
            var order = await client.GetFromJsonAsync<JsonElement>(orderPath);
            var lineId = order.GetProperty("lines")[0].GetProperty("id").GetInt64();
            var receivingId = await Create(client, orderPath + "/receivings", new {
                requestKey = "shop-lifecycle-receive",
                lines = new[] { new { purchaseOrderLineId = lineId, quantity = 10m } }
            });
            await ExpectPost(client, orderPath + "/receivings/" + receivingId + "/post", new { }, HttpStatusCode.OK);
            var stockPath = prefix + "/stock/locations/" + locationId + "?search=QA-INGREDIENT";
            async Task<decimal> Quantity() =>
                (await client.GetFromJsonAsync<JsonElement>(stockPath)).GetProperty("items")[0].GetProperty("quantity").GetDecimal();
            Assert.Equal(10m, await Quantity());
            var saleProductId = nonstock ? await Create(client, prefix + "/products", new {
                name = "QA Samosa", sku = "QA-SAMOSA", categoryId, unitId,
                salePrice = 15m, untrackedUnitCost = 8m, taxClassification = ""
            }) : purchasedId;
            var unitPrice = nonstock ? 15m : 50m;
            var total = 2m * unitPrice;
            var register = await ExpectPost(client, prefix + "/cash-register/open",
                new { locationId, openingCash = 100m, requestKey = "shop-lifecycle-register" }, HttpStatusCode.OK);
            var registerId = register.GetProperty("id").GetInt64();
            var sale = await ExpectPost(client, prefix + "/cash-sales", new {
                locationId, requestKey = "shop-lifecycle-first-sale", tendered = total,
                lines = new[] { new { productId = saleProductId, quantity = 2m, expectedUnitPrice = unitPrice,
                    expectedInventoryMode = nonstock ? "Untracked" : "StockManaged",
                    expectedBaseUnitCode = "ITEM" } },
                pricingRevision = (await client.GetFromJsonAsync<JsonElement>(prefix + "/billing-settings")).GetProperty("revision").GetInt32()
            }, HttpStatusCode.OK);
            Assert.Equal(total, sale.GetProperty("total").GetDecimal());
            Assert.Equal(nonstock ? "Untracked" : "StockManaged", sale.GetProperty("lines")[0].GetProperty("inventoryMode").GetString());
            Assert.Equal(nonstock ? 10m : 8m, await Quantity());
            var summary = await client.GetFromJsonAsync<JsonElement>(prefix + "/cash-register/" + registerId + "/summary?locationId=" + locationId);
            Assert.Equal(100m + total, summary.GetProperty("expectedCash").GetDecimal());
            var close = await ExpectPost(client, prefix + "/cash-register/" + registerId + "/close",
                new { locationId, expectedCash = 100m + total, actualCash = 100m + total,
                    requestKey = "shop-lifecycle-close", reason = "" }, HttpStatusCode.OK);
            Assert.Equal(0m, close.GetProperty("variance").GetDecimal());
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (nonstock)
            {
                Assert.False(await db.RetailStockMovements.AnyAsync(x => x.BusinessId == id && x.ProductId == saleProductId));
                Assert.False(await db.RetailStockBalances.AnyAsync(x => x.BusinessId == id && x.ProductId == saleProductId));
            }
            Assert.Equal(1, await db.RetailCashSales.CountAsync(x => x.BusinessId == id));
            output.WriteLine(nonstock ? "PASS FOOD-01 lifecycle, no ingredient consumption" : "PASS admin-provisioned Kirana first sale and register closing");
        }
        Assert.Equal(HttpStatusCode.NotFound, (await kirana.GetAsync("/api/businesses/" + snacksId + "/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await snacks.GetAsync("/api/businesses/" + kiranaId + "/dashboard")).StatusCode);

        // Keep the browser's first-sale fixtures unchanged. This separate tenant
        // compresses 30 trading cycles into one CI run; it does not fake calendar dates.
        using var month = factory.CreateClient();
        const string monthEmail = "sql-shop-month@example.test";
        await CreateAccount(monthEmail);
        var monthId = await Create(admin, "/api/platform/businesses",
            Provision("QA Kirana Month", monthEmail, 1, 1, "shop-lifecycle-month"));
        Assert.Equal(HttpStatusCode.NoContent, (await Post(month, "/api/auth/login",
            new { email = monthEmail, password = "TestPassword123!" })).StatusCode);
        var root = "/api/businesses/" + monthId;
        var setup = await month.GetFromJsonAsync<JsonElement>(root + "/billing-settings");
        Assert.Equal(HttpStatusCode.OK, (await Put(month, root + "/billing-settings", new
        {
            cashSalesEnabled = true, creditSalesEnabled = true, cashRegisterEnabled = true,
            defaultInventoryMode = "StockManaged", preventSellingBelowCost = true,
            enableDiscount = true, discountType = "FixedAmount", maximumDiscountLimit = 10m,
            expectedRevision = setup.GetProperty("revision").GetInt32(), reason = "Month trading acceptance"
        })).StatusCode);
        var revision = (await month.GetFromJsonAsync<JsonElement>(root + "/billing-settings")).GetProperty("revision").GetInt32();
        var dash = await month.GetFromJsonAsync<JsonElement>(root + "/dashboard");
        var shop = Assert.Single(dash.GetProperty("locations").EnumerateArray()).GetProperty("id").GetInt64();
        long warehouse;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var branch = new BusinessLocation { BusinessId = monthId, Code = "STORE", Name = "Godown" };
            db.BusinessLocations.Add(branch);
            await db.SaveChangesAsync();
            warehouse = branch.Id;
        }
        var opts = await month.GetFromJsonAsync<JsonElement>(root + "/products/options");
        var cat = Assert.Single(opts.GetProperty("categories").EnumerateArray()).GetProperty("id").GetInt64();
        var uom = await Create(month, root + "/units", new { name = "Kilogram", code = "MONTHKG" });
        var pid = await Create(month, root + "/products", new {
            name = "Loose rice", sku = "MONTH-RICE", categoryId = cat, unitId = uom,
            salePrice = 50m, inventoryMode = "StockManaged", taxClassification = ""
        });
        var supplier = await Create(month, root + "/suppliers", new { name = "Month wholesaler", email = "month-wholesaler@example.test" });
        var customer = await Create(month, root + "/customers", new { name = "Regular credit customer", phone = "9999999901" });
        Assert.Equal(HttpStatusCode.OK, (await Put(month, root + "/customers/" + customer + "/credit-limit",
            new { limit = 500m, expectedLimit = 0m, reason = "Verified regular customer" })).StatusCode);
        var stockRoot = root + "/stock/locations/" + shop;
        await ExpectPost(month, stockRoot + "/opening", new { productId = pid, quantity = 100m, openingUnitCost = 30m }, HttpStatusCode.Created);
        decimal expectedStock = 100m, expectedWarehouse = 0m, expectedCredit = 0m, expectedSupplier = 0m;
        decimal totalNetCashSales = 0m, totalCollections = 0m, totalCashIn = 0m, totalCashOut = 0m;
        var due = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"))).AddDays(30);
        var monthTimer = System.Diagnostics.Stopwatch.StartNew();
        for (var day = 1; day <= 30; day++)
        {
            var key = $"month-cycle-{day:D2}";
            var session = await ExpectPost(month, root + "/cash-register/open",
                new { locationId = shop, openingCash = 2000m, requestKey = key + "-open" }, HttpStatusCode.OK);
            var registerPath = root + "/cash-register/" + session.GetProperty("id").GetInt64();
            decimal expectedCash = 2000m;
            if (day % 7 == 0)
            {
                var buy = new {
                    locationId = shop, supplierId = supplier, requestKey = key + "-purchase",
                    lines = new[] { new { productId = pid, quantity = 10m, unitCost = 30m } },
                    directInvoice = new { reference = key + "-invoice", paidAmount = 100m, paymentReference = key + "-payment", confirmed = true }
                };
                var orderId = await Create(month, root + "/purchase-orders", buy);
                var repeated = await ExpectPost(month, root + "/purchase-orders", buy, HttpStatusCode.OK);
                Assert.Equal(orderId, repeated.GetProperty("id").GetInt64());
                var orderPath = root + "/purchase-orders/" + orderId;
                var order = await month.GetFromJsonAsync<JsonElement>(orderPath);
                var receivingId = Assert.Single(order.GetProperty("receivings").EnumerateArray()).GetProperty("id").GetInt64();
                var account = await month.GetFromJsonAsync<JsonElement>(orderPath + "/receivings/" + receivingId + "/supplier-account");
                Assert.Equal(200m, account.GetProperty("outstanding").GetDecimal());
                expectedStock += 10m; expectedSupplier += 200m;
            }
            var discount = day % 3 == 0 ? 0m : 5m;
            var saleBody = new {
                locationId = shop, requestKey = key + "-sale", tendered = 100m - discount,
                pricingRevision = revision, discountAmount = discount,
                lines = new[] { new { productId = pid, quantity = 2m, expectedUnitPrice = 50m, expectedBaseUnitCode = "MONTHKG" } }
            };
            var sold = await ExpectPost(month, root + "/cash-sales", saleBody, HttpStatusCode.OK);
            Assert.Equal(100m - discount, sold.GetProperty("total").GetDecimal());
            if (day % 5 == 0)
            {
                var repeated = await ExpectPost(month, root + "/cash-sales", saleBody, HttpStatusCode.OK);
                Assert.Equal(sold.GetProperty("id").GetInt64(), repeated.GetProperty("id").GetInt64());
            }
            expectedStock -= 2m; expectedCash += 100m - discount; totalNetCashSales += 100m - discount;
            if (day % 3 == 0)
            {
                var returned = new {
                    locationId = shop, requestKey = key + "-refund", reason = "Customer returned sellable rice",
                    expectedRefund = 25m, cashRefundConfirmed = true,
                    lines = new[] { new { lineId = sold.GetProperty("lines")[0].GetProperty("id").GetInt64(), quantity = 0.5m, restock = true } }
                };
                var returnUrl = root + "/cash-sales/business-receipts/" + sold.GetProperty("id").GetInt64() + "/returns";
                await ExpectPost(month, returnUrl, returned, HttpStatusCode.OK);
                await ExpectPost(month, returnUrl, returned, HttpStatusCode.OK);
                expectedStock += 0.5m; expectedCash -= 25m; totalNetCashSales -= 25m;
            }
            if (day % 5 == 0)
            {
                var credit = await ExpectPost(month, root + "/credit-sales", new {
                    locationId = shop, customerId = customer, requestKey = key + "-credit", dueDate = due, pricingRevision = revision,
                    lines = new[] { new { productId = pid, quantity = 1m, expectedUnitPrice = 50m, expectedBaseUnitCode = "MONTHKG" } }
                }, HttpStatusCode.OK);
                var invoiceId = credit.GetProperty("id").GetInt64();
                await ExpectPost(month, root + "/credit-sales/business-invoices/" + invoiceId + "/returns", new {
                    locationId = shop, requestKey = key + "-credit-return", reason = "Unpaid quantity returned",
                    expectedRefund = 25m, cashRefundConfirmed = false, creditAdjustmentConfirmed = true,
                    lines = new[] { new { lineId = credit.GetProperty("lines")[0].GetProperty("id").GetInt64(), quantity = 0.5m, restock = true } }
                }, HttpStatusCode.OK);
                var collection = new { requestKey = key + "-collection", amount = 20m, expectedOutstanding = 25m, cashReceivedConfirmed = true };
                var collectionPath = root + "/customers/" + customer + "/credit-invoices/" + invoiceId + "/payments";
                await ExpectPost(month, collectionPath, collection, HttpStatusCode.OK);
                await ExpectPost(month, collectionPath, collection, HttpStatusCode.OK);
                expectedStock -= 0.5m; expectedCredit += 5m; expectedCash += 20m; totalCollections += 20m;
            }
            if (day == 10)
            {
                var transfer = await ExpectPost(month, root + "/stock/transfers", new {
                    fromLocationId = shop, toLocationId = warehouse, reason = "Move stock to godown",
                    requestKey = key + "-transfer", dispatchNow = true, lines = new[] { new { productId = pid, quantity = 2m } }
                }, HttpStatusCode.OK);
                var transferPath = root + "/stock/transfers/" + transfer.GetProperty("id").GetInt64();
                var details = await month.GetFromJsonAsync<JsonElement>(transferPath);
                await ExpectPost(month, transferPath + "/receive", new {
                    lineId = details.GetProperty("lines")[0].GetProperty("id").GetInt64(), quantity = 2m,
                    kind = "Received", reason = "", expectedRemaining = 2m, requestKey = key + "-receive"
                }, HttpStatusCode.OK);
                expectedStock -= 2m; expectedWarehouse += 2m;
            }
            if (day == 20)
            {
                var adjustmentPath = stockRoot + "/adjustments";
                var adj = await Create(month, adjustmentPath, new { productId = pid, systemQuantity = expectedStock,
                    countedQuantity = expectedStock - 1m, reason = "Damage" });
                await ExpectPost(month, adjustmentPath + "/" + adj + "/review", new { approve = true }, HttpStatusCode.OK);
                await ExpectPost(month, adjustmentPath + "/" + adj + "/post", new { }, HttpStatusCode.OK);
                expectedStock -= 1m;
            }
            if (day % 7 == 0)
            {
                await ExpectPost(month, registerPath + "/movements", new { locationId = shop, isCashIn = true,
                    amount = 15m, reason = "Owner added change", requestKey = key + "-cash-in" }, HttpStatusCode.OK);
                await ExpectPost(month, registerPath + "/movements", new { locationId = shop, isCashIn = false,
                    amount = 10m, reason = "Shop cleaning expense", requestKey = key + "-cash-out" }, HttpStatusCode.OK);
                expectedCash += 5m; totalCashIn += 15m; totalCashOut += 10m;
            }
            var recon = await month.GetFromJsonAsync<JsonElement>(stockRoot + "/reconciliation/" + pid);
            Assert.Equal("Matched", recon.GetProperty("status").GetString());
            Assert.Equal("Matched", recon.GetProperty("valueStatus").GetString());
            Assert.Equal(expectedStock, recon.GetProperty("recordedQuantity").GetDecimal());
            Assert.Equal(expectedStock * 30m, recon.GetProperty("recordedValue").GetDecimal());
            var ledger = await month.GetFromJsonAsync<JsonElement>(root + "/customers/" + customer + "/credit-ledger");
            Assert.Equal(expectedCredit, ledger.GetProperty("totals").EnumerateArray().Sum(x => x.GetProperty("outstanding").GetDecimal()));
            var summary = await month.GetFromJsonAsync<JsonElement>(registerPath + "/summary?locationId=" + shop);
            Assert.Equal(expectedCash, summary.GetProperty("expectedCash").GetDecimal());
            var close = await ExpectPost(month, registerPath + "/close", new {
                locationId = shop, expectedCash, actualCash = expectedCash, reason = "", requestKey = key + "-close"
            }, HttpStatusCode.OK);
            Assert.Equal(0m, close.GetProperty("variance").GetDecimal());
        }
        Assert.Equal(79m, expectedStock);
        Assert.Equal(2m, expectedWarehouse);
        Assert.Equal(30m, expectedCredit);
        Assert.Equal(800m, expectedSupplier);
        Assert.Equal(2650m, totalNetCashSales);
        Assert.Equal(120m, totalCollections);
        Assert.Equal(60m, totalCashIn);
        Assert.Equal(40m, totalCashOut);
        var supplierLedger = await month.GetFromJsonAsync<JsonElement>(root + "/suppliers/" + supplier + "/ledger");
        var supplierTotals = Assert.Single(supplierLedger.GetProperty("totals").EnumerateArray());
        Assert.Equal(1200m, supplierTotals.GetProperty("billed").GetDecimal());
        Assert.Equal(400m, supplierTotals.GetProperty("paid").GetDecimal());
        Assert.Equal(expectedSupplier, supplierTotals.GetProperty("outstanding").GetDecimal());
        var warehouseRecon = await month.GetFromJsonAsync<JsonElement>(root + "/stock/locations/" + warehouse + "/reconciliation/" + pid);
        Assert.Equal("Matched", warehouseRecon.GetProperty("valueStatus").GetString());
        Assert.Equal(2m, warehouseRecon.GetProperty("recordedQuantity").GetDecimal());
        Assert.Equal(60m, warehouseRecon.GetProperty("recordedValue").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(36, await db.RetailCashSales.CountAsync(x => x.BusinessId == monthId));
            Assert.Equal(16, await db.RetailCashReturns.CountAsync(x => x.BusinessId == monthId));
            Assert.Equal(30, await db.RetailCashRegisterSessions.CountAsync(x => x.BusinessId == monthId && x.ClosedAtUtc != null));
            Assert.Equal(6, await db.RetailCreditPayments.CountAsync(x => x.BusinessId == monthId));
            Assert.Equal(4, await db.RetailPurchaseOrders.CountAsync(x => x.BusinessId == monthId));
            Assert.Equal(81m, await db.RetailStockBalances.Where(x => x.BusinessId == monthId).SumAsync(x => x.Quantity));
            Assert.Equal(2430m, await db.RetailStockBalances.Where(x => x.BusinessId == monthId).SumAsync(x => x.InventoryValue));
        }
        // Existing return recovery must remain available even when new refunds are disabled.
        var lastSale = await month.GetFromJsonAsync<JsonElement>(root + "/cash-sales/receipt?locationId=" + shop + "&requestKey=month-cycle-30-sale");
        var lastSaleId = lastSale.GetProperty("id").GetInt64();
        var refundLineId = lastSale.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var refundUrl = root + "/cash-sales/business-receipts/" + lastSaleId + "/returns";
        var replay = new { locationId = shop, requestKey = "month-cycle-30-refund", reason = "Customer returned sellable rice",
            expectedRefund = 25m, cashRefundConfirmed = true,
            lines = new[] { new { lineId = refundLineId, quantity = 0.5m, restock = true } } };
        var currentSettings = await month.GetFromJsonAsync<JsonElement>(root + "/billing-settings");
        Assert.True(currentSettings.GetProperty("returnsEnabled").GetBoolean());
        Assert.True(currentSettings.GetProperty("cashRefundEnabled").GetBoolean());
        var refundSettings = new { cashSalesEnabled = true, creditSalesEnabled = true,
            cashRefundEnabled = false, returnsEnabled = true,
            expectedRevision = currentSettings.GetProperty("revision").GetInt32(), reason = "Disable cash refunds for test" };
        Assert.Equal(HttpStatusCode.OK, (await Put(month, root + "/billing-settings", refundSettings)).StatusCode);
        var savedRefundSettings = await month.GetFromJsonAsync<JsonElement>(root + "/billing-settings");
        Assert.False(savedRefundSettings.GetProperty("cashRefundEnabled").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(month, refundUrl, replay with { requestKey = "month-refund-disabled" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(month, refundUrl, replay)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(month, root + "/billing-settings", refundSettings with {
            returnsEnabled = false, cashRefundEnabled = true,
            expectedRevision = savedRefundSettings.GetProperty("revision").GetInt32() })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(month, refundUrl, replay with { requestKey = "month-return-disabled" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(month, refundUrl, replay)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await kirana.GetAsync(stockRoot)).StatusCode);
        output.WriteLine($"30 compressed trading cycles | stock {expectedStock + expectedWarehouse}, value 2430, credit {expectedCredit}, supplier {expectedSupplier}, elapsed {monthTimer.Elapsed.TotalSeconds:F1}s");
    }

    private static async Task RegisterAndLogin(HttpClient client, string email)
    {
        Assert.Equal(HttpStatusCode.OK, (await Post(client, "/api/auth/register",
            new { email, password = "TestPassword123!" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(client, "/api/auth/login",
            new { email, password = "TestPassword123!" })).StatusCode);
    }

    private static async Task<HttpResponseMessage> Put(HttpClient client, string path, object body)
    {
        var tokenResponse = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Put, path)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-CSRF-TOKEN", tokenResponse.GetProperty("token").GetString()!);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, string path, object body)
    {
        var tokenResponse = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        var token = tokenResponse.GetProperty("token").GetString()!;

        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-CSRF-TOKEN", token);
        return await client.SendAsync(request);
    }
}
