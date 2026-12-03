using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BusinessSaas.Api.Data;
using BusinessSaas.Api.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class RetailProductTests
{
    [Fact]
    public async Task Products_validate_codes_price_masters_and_tenant_access()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(connection));
            });
        });

        using var owner = factory.CreateClient();
        using var manager = factory.CreateClient();
        using var cashier = factory.CreateClient();
        using var other = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await owner.GetAsync("/api/businesses/1/products")).StatusCode);

        await Register(owner, "product-owner@example.test");
        await Register(manager, "product-manager@example.test");
        await Register(cashier, "product-cashier@example.test");
        await Register(other, "product-other@example.test");

        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner, "Product Retail A", "product-retail-a-20261112");
        var otherBusinessId = await BusinessFixtures.SeedAsync(factory.Services, other, "Product Retail B", "product-retail-b-20261112");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var managerId = await db.Users.Where(x => x.Email == "product-manager@example.test")
                .Select(x => x.Id).SingleAsync();
            var cashierId = await db.Users.Where(x => x.Email == "product-cashier@example.test")
                .Select(x => x.Id).SingleAsync();
            db.BusinessUsers.AddRange(
                new BusinessUser { BusinessId = businessId, UserId = managerId, RoleCode = "Manager" },
                new BusinessUser { BusinessId = businessId, UserId = cashierId, RoleCode = "Cashier" });
            await db.SaveChangesAsync();
            await BusinessFixtures.AssignPrimaryStaffLocationsAsync(db);
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.GlobalProducts.AddRange(
                new GlobalProduct { Name = "Maggi 70g", NameKey = "MAGGI 70G",
                    Barcode = "08901234567890", Brand = "Maggi", Category = "Noodles",
                    PackSize = "70g", Unit = "PCS", CreatedAtUtc = DateTime.UtcNow },
                new GlobalProduct { Name = "Maggi retired", NameKey = "MAGGI RETIRED",
                    Unit = "PCS", IsActive = false, CreatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var cataloguePath = $"/api/businesses/{businessId}/global-products";
        var catalogue = await owner.GetFromJsonAsync<JsonElement>(cataloguePath + "?search=maggi");
        Assert.Single(catalogue.GetProperty("items").EnumerateArray());
        Assert.Equal("Maggi 70g", catalogue.GetProperty("items")[0].GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(cataloguePath + "?search=maggi")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(cataloguePath + "?search=maggi")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(owner, "/api/platform/global-products",
            new { name = "Unauthorized", unit = "PCS" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync(cataloguePath + "?barcode=123")).StatusCode);

        var defaultOptions = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{businessId}/products/options");
        var generalId = defaultOptions.GetProperty("categories").EnumerateArray()
            .Single(x => x.GetProperty("name").GetString() == "General")
            .GetProperty("id").GetInt64();
        var itemId = defaultOptions.GetProperty("units").EnumerateArray()
            .Single(x => x.GetProperty("code").GetString() == "ITEM")
            .GetProperty("id").GetInt64();
        Assert.True(generalId > 0 && itemId > 0);

        var categoryId = await CreateId(owner, $"/api/businesses/{businessId}/categories",
            new { name = "Stationery" });
        var unitId = await CreateId(owner, $"/api/businesses/{businessId}/units",
            new { code = "PCS", name = "Pieces" });
        var foreignCategory = await CreateId(other,
            $"/api/businesses/{otherBusinessId}/categories", new { name = "Other Category" });
        var foreignUnit = await CreateId(other,
            $"/api/businesses/{otherBusinessId}/units", new { code = "EA", name = "Each" });
        var categoriesPath = $"/api/businesses/{businessId}/categories";
        var brandsPath = $"/api/businesses/{businessId}/brands";
        var groupId = await CreateId(owner, categoriesPath, new { name = "Clothing" });
        var subgroupId = await CreateId(owner, categoriesPath,
            new { name = "Menswear", parentId = groupId });
        var leafId = await CreateId(manager, categoriesPath,
            new { name = "Shirts", parentId = subgroupId });
        var foreignParent = await CreateId(other,
            $"/api/businesses/{otherBusinessId}/categories", new { name = "Foreign Group" });

        // One tenant-scoped category tree is presented as three separate master tabs.
        var groupPage = await owner.GetFromJsonAsync<JsonElement>(categoriesPath + "?level=1");
        Assert.Contains(groupPage.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt64() == groupId);
        Assert.DoesNotContain(groupPage.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt64() == subgroupId);
        var subgroupPage = await manager.GetFromJsonAsync<JsonElement>(
            categoriesPath + "?level=2&parentId=" + groupId);
        Assert.Single(subgroupPage.GetProperty("items").EnumerateArray());
        Assert.Equal(subgroupId, subgroupPage.GetProperty("items")[0].GetProperty("id").GetInt64());
        var categoryPage = await owner.GetFromJsonAsync<JsonElement>(
            categoriesPath + "?level=3&parentId=" + subgroupId);
        Assert.Single(categoryPage.GetProperty("items").EnumerateArray());
        Assert.Equal(leafId, categoryPage.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await owner.GetAsync(categoriesPath + "?level=4")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.GetAsync(categoriesPath + "?level=2&parentId=" + groupId)).StatusCode);


        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, categoriesPath, new { name = "Too Deep", parentId = leafId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, categoriesPath, new { name = "Foreign Child", parentId = foreignParent })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Put(owner, categoriesPath + "/" + groupId,
                new { name = "Clothing", isActive = true, parentId = subgroupId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Put(owner, categoriesPath + "/" + groupId,
                new { name = "Clothing", isActive = true, parentId = leafId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Put(owner, categoriesPath + "/" + groupId,
                new { name = "Clothing", isActive = true, parentId = groupId })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Put(owner, categoriesPath + "/" + groupId,
                new { name = "Clothing", isActive = false, parentId = (long?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Post(other, categoriesPath, new { name = "Wrong Tenant" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Post(cashier, brandsPath, new { name = "Cashier Brand" })).StatusCode);

        var brandId = await CreateId(manager, brandsPath, new { name = "Raymond" });
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(owner, brandsPath, new { name = " RAYMOND " })).StatusCode);
        var foreignBrandId = await CreateId(other,
            $"/api/businesses/{otherBusinessId}/brands", new { name = "Other Label" });
        var allOptions = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{businessId}/products/options");
        Assert.Equal(subgroupId, allOptions.GetProperty("categories").EnumerateArray()
            .Single(x => x.GetProperty("id").GetInt64() == leafId)
            .GetProperty("parentId").GetInt64());
        Assert.Contains(allOptions.GetProperty("brands").EnumerateArray(),
            x => x.GetProperty("id").GetInt64() == brandId);

        var path = $"/api/businesses/{businessId}/products";

        object Product(string sku = "PEN-100", string? barcode = "890000010001",
            long? category = null, long? unit = null, decimal price = 12.50m,
            bool? isActive = null, long? brand = null) => new
        {
            name = "Blue pen", sku, barcode,
            categoryId = category ?? categoryId, unitId = unit ?? unitId,
            brandId = brand, salePrice = price, taxClassification = "EXEMPT", isActive
        };

        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, path, Product(price: 12.345m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, path, Product(price: -1m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, path, Product(sku: "bad sku"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, path, Product(category: foreignCategory))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, path, Product(unit: foreignUnit))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, path, Product(brand: foreignBrandId))).StatusCode);

        var brandedId = await CreateId(owner, path,
            Product(sku: "SHIRT-001", barcode: null, category: leafId, brand: brandId));
        var branded = await owner.GetFromJsonAsync<JsonElement>(path + "/" + brandedId);
        Assert.Equal(brandId, branded.GetProperty("brandId").GetInt64());
        Assert.Equal("Raymond", branded.GetProperty("brandName").GetString());
        var groupProducts = await owner.GetFromJsonAsync<JsonElement>(
            path + "?categoryId=" + groupId);
        Assert.Contains(groupProducts.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt64() == brandedId);
        var subgroupProducts = await owner.GetFromJsonAsync<JsonElement>(
            path + "?categoryId=" + subgroupId);
        Assert.Contains(subgroupProducts.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt64() == brandedId);

        Assert.Equal(HttpStatusCode.OK,
            (await Put(owner, brandsPath + "/" + brandId,
                new { name = "Raymond", isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, path, Product(sku: "SHIRT-002", barcode: null,
                category: leafId, brand: brandId))).StatusCode);
        var stillReadable = await owner.GetFromJsonAsync<JsonElement>(path + "/" + brandedId);
        Assert.Equal(brandId, stillReadable.GetProperty("brandId").GetInt64());
        // A retired brand stays attached to historical products during a price edit.
        Assert.Equal(HttpStatusCode.OK,
            (await Put(owner, path + "/" + brandedId, Product(sku: "SHIRT-001",
                barcode: null, category: leafId, brand: brandId,
                price: 19.25m, isActive: true))).StatusCode);
        var brandedAfterEdit = await owner.GetFromJsonAsync<JsonElement>(path + "/" + brandedId);
        Assert.Equal(brandId, brandedAfterEdit.GetProperty("brandId").GetInt64());
        Assert.Equal(19.25m, brandedAfterEdit.GetProperty("salePrice").GetDecimal());

        var quick = await Post(owner, path, new
        {
            name = "Quick product", sku = "", barcode = (string?)null,
            categoryId = generalId, unitId = itemId, salePrice = 20.50m,
            taxClassification = ""
        });
        Assert.Equal(HttpStatusCode.Created, quick.StatusCode);
        var quickId = (await quick.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        var quickDetails = await owner.GetFromJsonAsync<JsonElement>(path + "/" + quickId);
        Assert.Equal($"AUTO-{quickId}", quickDetails.GetProperty("sku").GetString());
        Assert.Equal(generalId, quickDetails.GetProperty("categoryId").GetInt64());
        Assert.Equal(itemId, quickDetails.GetProperty("unitId").GetInt64());

        // Base unit is editable before any order, stock balance or sale uses the product.
        Assert.Equal(HttpStatusCode.OK,
            (await Put(owner, path + "/" + quickId, new
            {
                name = "Quick product", sku = $"AUTO-{quickId}", barcode = (string?)null,
                categoryId = generalId, unitId, salePrice = 20.50m,
                taxClassification = "", isActive = true
            })).StatusCode);
        Assert.Equal(unitId, (await owner.GetFromJsonAsync<JsonElement>(path + "/" + quickId))
            .GetProperty("unitId").GetInt64());

        var first = await Post(owner, path, Product());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var productId = (await first.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        Assert.True(productId > 0);

        // Inventory configuration is visible, but untracked sales are not yet released.
        var billingPath = $"/api/businesses/{businessId}/billing-settings";
        var initialBilling = await owner.GetFromJsonAsync<JsonElement>(billingPath);
        Assert.Equal("StockManaged", initialBilling.GetProperty("defaultInventoryMode").GetString());
        Assert.Equal("StockManaged", defaultOptions.GetProperty("defaultInventoryMode").GetString());
        object BillingMode(string mode) => new {
            cashSalesEnabled = initialBilling.GetProperty("cashSalesEnabled").GetBoolean(),
            creditSalesEnabled = initialBilling.GetProperty("creditSalesEnabled").GetBoolean(),
            expectedRevision = initialBilling.GetProperty("revision").GetInt32(),
            reason = "Verify inventory release protection", defaultInventoryMode = mode
        };
        Assert.Equal(HttpStatusCode.NotFound, (await Put(manager, billingPath, BillingMode("Untracked"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(cashier, billingPath, BillingMode("Untracked"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(other, billingPath, BillingMode("Untracked"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, billingPath, BillingMode("RecipeBased"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, billingPath, BillingMode("Untracked"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, billingPath, BillingMode("StockManaged"))).StatusCode);
        var retainedBilling = await owner.GetFromJsonAsync<JsonElement>(billingPath);
        Assert.Equal(initialBilling.GetProperty("revision").GetInt32(), retainedBilling.GetProperty("revision").GetInt32());
        Assert.Equal("StockManaged", retainedBilling.GetProperty("defaultInventoryMode").GetString());

        object ModeProduct(string mode, bool edit) => new {
            name = "Blue pen", sku = edit ? "PEN-100" : "MODE-TEST",
            barcode = edit ? "890000010001" : null,
            categoryId, unitId, salePrice = 12.50m, taxClassification = "EXEMPT",
            isActive = true, inventoryMode = mode
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, path, ModeProduct("RecipeBased", false))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, path, ModeProduct("Untracked", false))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(manager, path, ModeProduct("Untracked", false))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, path + "/" + productId, ModeProduct("Untracked", true))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(manager, path + "/" + productId, ModeProduct("Untracked", true))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(other, path + "/" + productId, ModeProduct("Untracked", true))).StatusCode);
        Assert.Equal("StockManaged", (await owner.GetFromJsonAsync<JsonElement>(path + "/" + productId))
            .GetProperty("inventoryMode").GetString());
        Assert.Equal(0, (await owner.GetFromJsonAsync<JsonElement>(path + "?code=MODE-TEST")).GetProperty("total").GetInt32());

        var barcodeMatch = await owner.GetFromJsonAsync<JsonElement>(path + "?code=890000010001&status=active");
        Assert.Equal(1, barcodeMatch.GetProperty("total").GetInt32());
        Assert.Equal(productId, barcodeMatch.GetProperty("items")[0].GetProperty("id").GetInt64());
        var exactSku = await owner.GetFromJsonAsync<JsonElement>(path + "?code=PEN-100&status=active");
        Assert.Equal(productId, exactSku.GetProperty("items")[0].GetProperty("id").GetInt64());

        var boxId = await CreateId(owner, $"/api/businesses/{businessId}/units",
            new { code = "BOX", name = "Box" });
        object WithConversions(params object[] conversions) => new {
            name = "Blue pen", sku = "PEN-100", barcode = "890000010001",
            categoryId, unitId, salePrice = 12.50m, taxClassification = "EXEMPT", isActive = true, conversions
        };
        object Conversion(long unit, decimal factor) => new { unitId = unit, factor };
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, path + "/" + productId,
            WithConversions(Conversion(unitId, 12m)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, path + "/" + productId,
            WithConversions(Conversion(foreignUnit, 12m)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, path + "/" + productId,
            WithConversions(Conversion(boxId, 0.0001m)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, path + "/" + productId,
            WithConversions(Conversion(boxId, 12m), Conversion(boxId, 24m)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, path + "/" + productId,
            WithConversions(Conversion(boxId, 12m)))).StatusCode);
        var conversions = (await owner.GetFromJsonAsync<JsonElement>(path + "/" + productId)).GetProperty("conversions");
        Assert.Equal(boxId, conversions[0].GetProperty("unitId").GetInt64());
        Assert.Equal(12m, conversions[0].GetProperty("factor").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, path + "/" + productId,
            Product(unit: itemId, isActive: true))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, $"/api/businesses/{businessId}/units/{boxId}",
            new { code = "CASE", name = "Box", isActive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, path + "/" + productId,
            Product(isActive: true))).StatusCode);
        Assert.Equal(12m, (await owner.GetFromJsonAsync<JsonElement>(path + "/" + productId))
            .GetProperty("conversions")[0].GetProperty("factor").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, path + "/" + productId,
            WithConversions())).StatusCode);
        Assert.Empty((await owner.GetFromJsonAsync<JsonElement>(path + "/" + productId))
            .GetProperty("conversions").EnumerateArray());

        // A referenced master unit code is a stock quantity identity, not a cosmetic label.
        Assert.Equal(HttpStatusCode.Conflict,
            (await Put(owner, $"/api/businesses/{businessId}/units/{unitId}",
                new { code = "PACK", name = "Pack", isActive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Put(owner, $"/api/businesses/{businessId}/units/{unitId}",
                new { code = "PCS", name = "Individual Pieces", isActive = true })).StatusCode);

        // Keeping an already assigned inactive unit must not block normal product edits.
        Assert.Equal(HttpStatusCode.OK,
            (await Put(owner, $"/api/businesses/{businessId}/units/{unitId}",
                new { code = "PCS", name = "Individual Pieces", isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Put(owner, path + "/" + productId, Product(isActive: true))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, path, Product(sku: "PEN-INACTIVE-UNIT", barcode: null))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Put(owner, $"/api/businesses/{businessId}/units/{unitId}",
                new { code = "PCS", name = "Individual Pieces", isActive = true })).StatusCode);

        long locationId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            locationId = await db.BusinessLocations.Where(x => x.BusinessId == businessId)
                .Select(x => x.Id).SingleAsync();
        }
        var supplierId = await CreateId(owner, $"/api/businesses/{businessId}/suppliers",
            new { name = "Unit Test Supplier", phone = "9999999990", email = "" });
        var orderId = await CreateId(owner, $"/api/businesses/{businessId}/purchase-orders",
            new
            {
                locationId, supplierId, requestKey = "test-product-used-unit-20261123",
                lines = new[] { new { productId, quantity = 2.5m, unitCost = 10m } }
            });
        var orderDetail = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{businessId}/purchase-orders/{orderId}");
        Assert.Equal("PCS", orderDetail.GetProperty("lines")[0].GetProperty("unitCode").GetString());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Put(owner, path + "/" + productId, Product(unit: itemId, isActive: true))).StatusCode);
        Assert.Equal(unitId, (await owner.GetFromJsonAsync<JsonElement>(path + "/" + productId))
            .GetProperty("unitId").GetInt64());

        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(owner, path, Product(sku: "pen-100", barcode: "890000010002"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(owner, path, Product(sku: "PEN-200", barcode: "890000010001"))).StatusCode);

        var lookupResponse = await owner.GetAsync(path + "/lookup?barcode=890000010001");
        Assert.True(lookupResponse.IsSuccessStatusCode, await lookupResponse.Content.ReadAsStringAsync());
        var found = await lookupResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(productId, found.GetProperty("id").GetInt64());
        Assert.Equal("EXEMPT", found.GetProperty("taxClassification").GetString());
        Assert.Equal(12.50m, found.GetProperty("salePrice").GetDecimal());

        var filtered = await owner.GetFromJsonAsync<JsonElement>(
            path + "?page=1&search=pen-100&status=active");
        Assert.Equal(1, filtered.GetProperty("total").GetInt32());
        Assert.Equal(productId, filtered.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync(path + "?page=0")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(path + "/options")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path + "/" + productId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(other, path + "/" + productId, Product())).StatusCode);

        var changed = await Put(manager, path + "/" + productId,
            Product(sku: "PEN-101", barcode: "890000010001", price: 14.25m, isActive: false));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.GetAsync(path + "/lookup?barcode=890000010001")).StatusCode);

        var inactive = await owner.GetFromJsonAsync<JsonElement>(
            path + "?page=1&status=inactive");
        Assert.Equal(1, inactive.GetProperty("total").GetInt32());
        Assert.False(inactive.GetProperty("items")[0].GetProperty("isActive").GetBoolean());

        Assert.Equal(HttpStatusCode.Created,
            (await Post(other, $"/api/businesses/{otherBusinessId}/products",
                Product(category: foreignCategory, unit: foreignUnit))).StatusCode);

        var second = await Post(owner, path, Product(sku: "PEN-202", barcode: null));
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var third = await Post(owner, path, Product(sku: "PEN-203", barcode: null));
        Assert.Equal(HttpStatusCode.Created, third.StatusCode);

        // Deactivated masters cannot be selected for active new products.
        Assert.Equal(HttpStatusCode.OK,
            (await Put(owner, $"/api/businesses/{businessId}/categories/{categoryId}",
                new { name = "Stationery", isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, path, Product(sku: "PEN-300", barcode: null))).StatusCode);
        var activeProductWithRetiredCategory = (await second.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK,
            (await Put(owner, path + "/" + activeProductWithRetiredCategory,
                Product(sku: "PEN-202", barcode: null,
                    price: 17.50m, isActive: true))).StatusCode);
        Assert.Equal(17.50m, (await owner.GetFromJsonAsync<JsonElement>(
                path + "/" + activeProductWithRetiredCategory))
            .GetProperty("salePrice").GetDecimal());

        // A private product uses the same GTIN identity for creation, purchase lookup and POS scans.
        var privateBarcodeId = await CreateId(owner, path, new
        {
            name = "Private barcode pack", sku = "PRIVATE-GTIN", barcode = "036000291452",
            categoryId = generalId, unitId = itemId, salePrice = 30m, taxClassification = ""
        });
        foreach (var alias in new[] { "036000291452", "0036000291452", "00036000291452" })
        {
            var purchaseLookup = await owner.GetFromJsonAsync<JsonElement>(path + "?code=" + alias + "&status=active");
            Assert.Equal(1, purchaseLookup.GetProperty("total").GetInt32());
            Assert.Equal(privateBarcodeId, purchaseLookup.GetProperty("items")[0].GetProperty("id").GetInt64());
            var barcodeLookup = await owner.GetFromJsonAsync<JsonElement>(path + "/lookup?barcode=" + alias);
            Assert.Equal(privateBarcodeId, barcodeLookup.GetProperty("id").GetInt64());
            var posLookup = await owner.GetFromJsonAsync<JsonElement>(
                $"/api/businesses/{businessId}/cash-sales/products?locationId={locationId}&search={alias}&exact=true");
            Assert.Single(posLookup.EnumerateArray());
            Assert.Equal(privateBarcodeId, posLookup[0].GetProperty("id").GetInt64());
            Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, path,
                Product(sku: "PRIVATE-DUPLICATE", barcode: alias, category: generalId, unit: itemId))).StatusCode);
        }

        // Bind this business to a paid plan with exactly one remaining product slot.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var plan = new PublishedPlanVersion
            {
                PlanCode = "STARTER", Version = 1, SourceDraftRevision = 1,
                CurrencyCode = "INR", MonthlyPrice = 100, QuarterlyPrice = 300, YearlyPrice = 1200,
                MaxLocations = 1, MaxUsers = 5,
                MaxProducts = 1 + await db.RetailProducts.CountAsync(x => x.BusinessId == businessId),
                PublishedByUserId = await db.Users.Where(x => x.Email == "product-owner@example.test")
                    .Select(x => x.Id).SingleAsync()
            };
            db.PublishedPlanVersions.Add(plan);
            await db.SaveChangesAsync();
            var subscription = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == businessId);
            subscription.Status = "Active";
            subscription.PaidPlanVersionId = plan.Id;
            subscription.PaidStartsAtUtc = DateTime.UtcNow.AddDays(-1);
            subscription.PaidEndsAtUtc = DateTime.UtcNow.AddDays(20);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Created,
            (await Post(owner, path, Product(sku: "QUOTA-LAST", barcode: null, category: generalId, unit: itemId))).StatusCode);
        var exceeded = await Post(owner, path, Product(sku: "QUOTA-OVER", barcode: null, category: generalId, unit: itemId));
        Assert.Equal(HttpStatusCode.Conflict, exceeded.StatusCode);
        Assert.Equal("PLAN_PRODUCT_LIMIT_REACHED", (await exceeded.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, path + "/" + activeProductWithRetiredCategory,
            Product(sku: "PEN-202", barcode: null, price: 18m, isActive: true))).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var subscription = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == businessId);
            subscription.Status = "Trial";
            subscription.PaidPlanVersionId = null;
            subscription.PaidStartsAtUtc = null;
            subscription.PaidEndsAtUtc = null;
            subscription.TrialEndsAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(owner, path, Product(sku: "PEN-400", barcode: null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Put(manager, path + "/" + productId,
                Product(sku: "PEN-101", isActive: true))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData("A4")]
    [InlineData("Thermal80")]
    [Trait("Renderer", "Windows")]
    public async Task Food_01_posted_mixed_receipt_renders_through_authorized_pdf_endpoint(string paper)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("RetailInventory:UntrackedCheckoutTestEnabled", "true");
            builder.UseSetting("RetailCashRegister:LinkingEnabled", "false");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(connection));
            });
        });
        using var owner = factory.CreateClient();
        using var stranger = factory.CreateClient();
        await Register(owner, "food-print-owner@example.test");
        await Register(stranger, "food-print-stranger@example.test");
        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner,
            "Food & Snacks Print Acceptance", "food-print-acceptance", 2);
        long locationId, trackedId, untrackedId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var business = await db.Businesses.SingleAsync(x => x.Id == businessId);
            business.BusinessSubtypeId = 101;
            business.ReceiptPaperSize = paper;
            RetailModule.AddBusinessDefaults(db, businessId);
            await db.SaveChangesAsync();
            locationId = await db.BusinessLocations.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            var categoryId = await db.RetailCategories.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            var unitId = await db.RetailUnits.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            var tracked = new RetailProduct { BusinessId = businessId, CategoryId = categoryId, UnitId = unitId,
                Name = "Cold Drink", Sku = "FOOD-PRINT-STOCK", SalePrice = 10m, InventoryMode = "StockManaged" };
            var untracked = new RetailProduct { BusinessId = businessId, CategoryId = categoryId, UnitId = unitId,
                Name = "Samosa", Sku = "FOOD-PRINT-SAMOSA", SalePrice = 15m, InventoryMode = "Untracked", UntrackedUnitCost = 8m };
            db.RetailProducts.AddRange(tracked, untracked);
            await db.SaveChangesAsync();
            trackedId = tracked.Id;
            untrackedId = untracked.Id;
        }
        var prefix = $"/api/businesses/{businessId}";
        using var opening = await Post(owner, prefix + "/stock/locations/" + locationId + "/opening/bulk",
            new { items = new[] { new { productId = trackedId, quantity = 5m, openingUnitCost = 4m } } });
        Assert.True(opening.IsSuccessStatusCode, await opening.Content.ReadAsStringAsync());
        using var posted = await Post(owner, prefix + "/cash-sales", new {
            locationId, requestKey = "food-print-mixed-sale", tendered = 25m,
            lines = new[] {
                new { productId = trackedId, quantity = 1m, expectedUnitPrice = 10m, expectedInventoryMode = "StockManaged" },
                new { productId = untrackedId, quantity = 1m, expectedUnitPrice = 15m, expectedInventoryMode = "Untracked" }
            }
        });
        Assert.True(posted.IsSuccessStatusCode, await posted.Content.ReadAsStringAsync());
        var receipt = await posted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(25m, receipt.GetProperty("total").GetDecimal());
        var path = prefix + "/cash-sales/business-receipts/" + receipt.GetProperty("id").GetInt64() + "/pdf?locationId=" + locationId;
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path)).StatusCode);
        using var pdf = await owner.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.AsSpan().StartsWith("%PDF-"u8));
        Assert.True(bytes.Length > 1000);
    }

    [Fact]
    public async Task Isolated_untracked_cash_checkout_posts_financial_history_without_stock_and_preserves_atomicity()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("RetailInventory:UntrackedCheckoutTestEnabled", "true");
            builder.UseSetting("RetailCashRegister:LinkingEnabled", "false");
            builder.UseSetting("RetailReturns:PostingEnabled", "true");
            builder.UseSetting("RetailExchanges:PostingEnabled", "true");
            builder.UseSetting("RetailCredit:PostingEnabled", "true");
            builder.UseSetting("RetailCredit:CollectionsEnabled", "true");
            builder.UseSetting("RetailCredit:ReturnsEnabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(connection));
            });
        });
        using var owner = factory.CreateClient();
        using var stranger = factory.CreateClient();
        await Register(owner, "inventory-checkout-owner@example.test");
        await Register(stranger, "inventory-checkout-stranger@example.test");
        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner,
            "Inventory acceptance", "inventory-checkout-fixture");
        long locationId, untrackedId, trackedId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            locationId = await db.BusinessLocations.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            var categoryId = await db.RetailCategories.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            var unitId = await db.RetailUnits.Where(x => x.BusinessId == businessId).Select(x => x.Id).SingleAsync();
            // Fixture only: public product APIs must still refuse to activate Untracked.
            var untracked = new RetailProduct { BusinessId = businessId, Name = "Service", Sku = "SERVICE-1",
                CategoryId = categoryId, UnitId = unitId, SalePrice = 20m, InventoryMode = "Untracked" };
            var tracked = new RetailProduct { BusinessId = businessId, Name = "Product", Sku = "STOCK-1",
                CategoryId = categoryId, UnitId = unitId, SalePrice = 10m };
            db.RetailProducts.AddRange(untracked, tracked);
            await db.SaveChangesAsync();
            untrackedId = untracked.Id;
            trackedId = tracked.Id;
        }
        var productsPath = $"/api/businesses/{businessId}/products";
        var billingPath = $"/api/businesses/{businessId}/billing-settings";
        var beforeMode = await owner.GetFromJsonAsync<JsonElement>(billingPath);
        Assert.True(beforeMode.GetProperty("inventoryModesAvailable").GetBoolean());
        object DefaultMode(JsonElement current, string mode) => new {
            cashSalesEnabled = current.GetProperty("cashSalesEnabled").GetBoolean(),
            creditSalesEnabled = current.GetProperty("creditSalesEnabled").GetBoolean(),
            expectedRevision = current.GetProperty("revision").GetInt32(),
            reason = "Verify isolated default mode", defaultInventoryMode = mode
        };
        Assert.Equal(HttpStatusCode.NotFound, (await Put(stranger, billingPath, DefaultMode(beforeMode, "Untracked"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, billingPath, DefaultMode(beforeMode, "Untracked"))).StatusCode);
        var options = await owner.GetFromJsonAsync<JsonElement>(productsPath + "/options");
        Assert.True(options.GetProperty("canConfigureInventory").GetBoolean());
        Assert.Equal("Untracked", options.GetProperty("defaultInventoryMode").GetString());
        var master = await owner.GetFromJsonAsync<JsonElement>(productsPath + "/" + trackedId);
        var inheritedId = await CreateId(owner, productsPath, new {
            name = "Default service", sku = "DEFAULT-SERVICE", categoryId = master.GetProperty("categoryId").GetInt64(),
            unitId = master.GetProperty("unitId").GetInt64(), salePrice = 15m, untrackedUnitCost = 5m
        });
        var inherited = await owner.GetFromJsonAsync<JsonElement>(productsPath + "/" + inheritedId);
        Assert.Equal("Untracked", inherited.GetProperty("inventoryMode").GetString());
        Assert.Equal(5m, inherited.GetProperty("untrackedUnitCost").GetDecimal());
        // Purchase lookups must filter before pagination; the full product master is unchanged.
        var purchaseItems = await owner.GetFromJsonAsync<JsonElement>(productsPath + "?status=active&stockManagedOnly=true");
        Assert.Contains(purchaseItems.GetProperty("items").EnumerateArray(),
            row => row.GetProperty("id").GetInt64() == trackedId);
        Assert.All(purchaseItems.GetProperty("items").EnumerateArray(),
            row => Assert.Equal("StockManaged", row.GetProperty("inventoryMode").GetString()));
        var excluded = await owner.GetFromJsonAsync<JsonElement>(productsPath + "?code=DEFAULT-SERVICE&stockManagedOnly=true");
        Assert.Equal(0, excluded.GetProperty("total").GetInt32());
        var visible = await owner.GetFromJsonAsync<JsonElement>(productsPath + "?code=DEFAULT-SERVICE");
        Assert.Equal(1, visible.GetProperty("total").GetInt32());
        long globalStockId, globalServiceId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var unit = new GlobalUnit { Code = "ACCPUR", Name = "Acceptance purchase unit", NameKey = "ACCEPTANCE PURCHASE UNIT" };
            db.GlobalUnits.Add(unit);
            await db.SaveChangesAsync();
            var stockGlobal = new GlobalProduct { Name = "Acceptance global ingredient", NameKey = "ACCEPTANCE GLOBAL INGREDIENT",
                Unit = unit.Code, GlobalUnitId = unit.Id, Category = "", Brand = "", Revision = 1, CreatedAtUtc = DateTime.UtcNow };
            var serviceGlobal = new GlobalProduct { Name = "Acceptance global service", NameKey = "ACCEPTANCE GLOBAL SERVICE",
                Unit = unit.Code, GlobalUnitId = unit.Id, Category = "", Brand = "", Revision = 1, CreatedAtUtc = DateTime.UtcNow };
            db.GlobalProducts.AddRange(stockGlobal, serviceGlobal);
            await db.SaveChangesAsync();
            globalStockId = stockGlobal.Id;
            globalServiceId = serviceGlobal.Id;
        }
        var globalPath = $"/api/businesses/{businessId}/global-products/";
        var purchaseAdoption = new { salePrice = (decimal?)null, expectedRevision = 1, requireStockManaged = true };
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, globalPath + globalStockId + "/adopt", purchaseAdoption)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, globalPath + globalStockId + "/adopt",
            new { salePrice = -1m, expectedRevision = 1, requireStockManaged = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, globalPath + globalStockId + "/adopt",
            new { salePrice = 1.001m, expectedRevision = 1, requireStockManaged = true })).StatusCode);
        var ingredientId = await CreateId(owner, globalPath + globalStockId + "/adopt", purchaseAdoption);
        Assert.Equal(0m, (await owner.GetFromJsonAsync<JsonElement>(productsPath + "/" + ingredientId))
            .GetProperty("salePrice").GetDecimal());
        Assert.Equal("StockManaged", (await owner.GetFromJsonAsync<JsonElement>(productsPath + "/" + ingredientId))
            .GetProperty("inventoryMode").GetString());
        var serviceId = await CreateId(owner, globalPath + globalServiceId + "/adopt", new { salePrice = 10m, expectedRevision = 1 });
        Assert.Equal("Untracked", (await owner.GetFromJsonAsync<JsonElement>(productsPath + "/" + serviceId))
            .GetProperty("inventoryMode").GetString());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(owner, globalPath + globalServiceId + "/adopt", purchaseAdoption)).StatusCode);
        Assert.Equal("Untracked", (await owner.GetFromJsonAsync<JsonElement>(productsPath + "/" + serviceId))
            .GetProperty("inventoryMode").GetString());
        var current = await owner.GetFromJsonAsync<JsonElement>(billingPath);
        Assert.Equal("Untracked", current.GetProperty("defaultInventoryMode").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, billingPath, DefaultMode(current, "StockManaged"))).StatusCode);
        // Restore fixture pricing revision for the existing isolated checkout assertions.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var business = await db.Businesses.SingleAsync(x => x.Id == businessId);
            business.BillingSettingsRevision = beforeMode.GetProperty("revision").GetInt32();
            await db.SaveChangesAsync();
        }
        var productDetails = await owner.GetFromJsonAsync<JsonElement>(productsPath + "/" + trackedId);
        object ChangeMode(string mode, string expected, string reason = "Verify safe inventory transition") => new {
            name = "Product", sku = "STOCK-1",
            categoryId = productDetails.GetProperty("categoryId").GetInt64(),
            unitId = productDetails.GetProperty("unitId").GetInt64(),
            salePrice = 10m, isActive = true, taxClassification = "",
            inventoryMode = mode, expectedInventoryMode = expected, inventoryChangeReason = reason
        };
        var editPath = productsPath + "/" + trackedId;
        Assert.Equal(HttpStatusCode.NotFound, (await Put(stranger, editPath, ChangeMode("Untracked", "StockManaged"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, editPath, ChangeMode("Untracked", "Untracked"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, editPath, ChangeMode("Untracked", "StockManaged", "short"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, editPath, ChangeMode("Untracked", "StockManaged"))).StatusCode);
        Assert.Equal("Untracked", (await owner.GetFromJsonAsync<JsonElement>(editPath)).GetProperty("inventoryMode").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, editPath, ChangeMode("StockManaged", "Untracked"))).StatusCode);
        Assert.Equal("StockManaged", (await owner.GetFromJsonAsync<JsonElement>(editPath)).GetProperty("inventoryMode").GetString());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.PlatformAuditEvents.CountAsync(x =>
                x.Action == "Product.InventoryModeChanged" && x.TargetId == trackedId));
        }

        var stockPath = $"/api/businesses/{businessId}/stock/locations/{locationId}";
        var stockList = await owner.GetFromJsonAsync<JsonElement>(stockPath);
        Assert.DoesNotContain(stockList.GetProperty("items").EnumerateArray(),
            row => row.GetProperty("id").GetInt64() == untrackedId);
        Assert.Contains(stockList.GetProperty("items").EnumerateArray(),
            row => row.GetProperty("id").GetInt64() == trackedId);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, stockPath + "/opening",
            new { productId = untrackedId, quantity = 2m, openingUnitCost = 4m })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, stockPath + "/opening/bulk",
            new { items = new[] { new { productId = trackedId, quantity = 2m, openingUnitCost = 4m },
                new { productId = untrackedId, quantity = 2m, openingUnitCost = 4m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, stockPath + "/adjustments",
            new { productId = untrackedId, systemQuantity = 0m, countedQuantity = 1m, reason = "Physical Count" })).StatusCode);
        var supplierId = await CreateId(owner, $"/api/businesses/{businessId}/suppliers",
            new { name = "Inventory test supplier", phone = "9999999983", email = "" });
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, $"/api/businesses/{businessId}/purchase-orders",
            new { locationId, supplierId, requestKey = "untracked-purchase-reject-001",
                lines = new[] { new { productId = untrackedId, quantity = 1m, unitCost = 4m } } })).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var actorId = await db.BusinessUsers.Where(x => x.BusinessId == businessId && x.RoleCode == "Owner")
                .Select(x => x.UserId).SingleAsync();
            await using var tx = await db.Database.BeginTransactionAsync();
            Assert.Null(await BusinessSaas.Api.Features.StockPosting.ApplyAsync(db, businessId, locationId,
                untrackedId, 1m, "Adjustment", 1, actorId, incomingValue: 4m));
            await tx.CommitAsync();
            Assert.False(await db.RetailStockBalances.AnyAsync(x => x.BusinessId == businessId));
            Assert.False(await db.RetailStockMovements.AnyAsync(x => x.BusinessId == businessId));
        }
        var path = $"/api/businesses/{businessId}/cash-sales";
        object Line(long id, decimal qty, decimal price) => new { productId = id, quantity = qty, expectedUnitPrice = price,
            expectedInventoryMode = id == untrackedId ? "Untracked" : "StockManaged" };
        object Bill(string key, decimal tendered, params object[] lines) => new { locationId, requestKey = key, tendered, lines };
        using var staleMode = await Post(owner, path, Bill("stale-inventory-mode-001", 20m,
            new { productId = untrackedId, quantity = 1m, expectedUnitPrice = 20m, expectedInventoryMode = "StockManaged" }));
        Assert.Equal(HttpStatusCode.BadRequest, staleMode.StatusCode);
        Assert.Equal("CASH_SALE_BASKET_CHANGED", (await staleMode.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var unpricedSale = await Post(owner, path, Bill("unpriced-ingredient-reject-001", 10m, Line(ingredientId, 1m, 10m)));
        Assert.Equal(HttpStatusCode.BadRequest, unpricedSale.StatusCode);
        Assert.Equal("CASH_SALE_BASKET_CHANGED", (await unpricedSale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var service = Bill("untracked-sale-fixture-001", 60m, Line(untrackedId, 3m, 20m));
        Assert.Equal(HttpStatusCode.NotFound, (await Post(stranger, path, service)).StatusCode);
        using var first = await Post(owner, path, service);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var receipt = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(60m, receipt.GetProperty("total").GetDecimal());
        Assert.Equal("Untracked", receipt.GetProperty("lines")[0].GetProperty("inventoryMode").GetString());
        using var replay = await Post(owner, path, service);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(receipt.GetProperty("id").GetInt64(),
            (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());

        var mixed = Bill("mixed-sale-fixture-002", 30m, Line(untrackedId, 1m, 20m), Line(trackedId, 1m, 10m));
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, path, mixed)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.RetailCashSales.CountAsync(x => x.BusinessId == businessId));
            Assert.False(await db.RetailStockBalances.AnyAsync(x => x.BusinessId == businessId));
            Assert.False(await db.RetailStockMovements.AnyAsync(x => x.BusinessId == businessId));
            Assert.Equal("Untracked", await db.Set<RetailCashSaleLine>().Select(x => x.InventoryMode).SingleAsync());
            db.RetailStockBalances.Add(new RetailStockBalance { BusinessId = businessId, LocationId = locationId,
                ProductId = trackedId, Quantity = 2m, InventoryValue = 8m });
            await db.SaveChangesAsync();
        }
        using var blockedTransition = await Put(owner, editPath, ChangeMode("Untracked", "StockManaged"));
        Assert.Equal(HttpStatusCode.Conflict, blockedTransition.StatusCode);
        Assert.Equal("INVENTORY_MODE_HISTORY_EXISTS", (await blockedTransition.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());

        using var mixedResponse = await Post(owner, path, mixed);
        Assert.Equal(HttpStatusCode.OK, mixedResponse.StatusCode);
        Assert.Equal(30m, (await mixedResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.RetailCashSales.CountAsync(x => x.BusinessId == businessId));
            Assert.False(await db.RetailStockBalances.AnyAsync(x => x.ProductId == untrackedId));
            Assert.False(await db.RetailStockMovements.AnyAsync(x => x.ProductId == untrackedId));
            Assert.Equal(1m, await db.RetailStockBalances.Where(x => x.ProductId == trackedId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(1, await db.RetailStockMovements.CountAsync(x => x.ProductId == trackedId));
            var shop = await db.Businesses.SingleAsync(x => x.Id == businessId);
            shop.PreventSellingBelowCost = true;
            await db.SaveChangesAsync();
        }
        using var unknownCost = await Post(owner, path, new {
            locationId, requestKey = "untracked-cost-fixture-003", tendered = 20m, pricingRevision = 0,
            lines = new[] { Line(untrackedId, 1m, 20m) }
        });
        Assert.Equal(HttpStatusCode.Conflict, unknownCost.StatusCode);
        Assert.Equal("INVENTORY_COST_UNKNOWN", (await unknownCost.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());
        var receiptId = receipt.GetProperty("id").GetInt64();
        using var estimate = await Post(owner, path + "/business-receipts/" + receiptId + "/return-estimate",
            new { locationId, lines = new[] { new { lineId = receipt.GetProperty("lines")[0].GetProperty("id").GetInt64(), quantity = 1m } } });
        Assert.Equal(HttpStatusCode.OK, estimate.StatusCode);
        Assert.False((await estimate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("lines")[0]
            .GetProperty("canRestock").GetBoolean());

        // Owner-configured cost does not require a stock balance and is never sent in receipts.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var product = await db.RetailProducts.SingleAsync(x => x.Id == untrackedId);
            product.UntrackedUnitCost = 12m;
            var shop = await db.Businesses.SingleAsync(x => x.Id == businessId);
            shop.EnableDiscount = true;
            shop.DiscountType = "GrossProfitPercentage";
            shop.MaximumDiscountLimit = 50m;
            await db.SaveChangesAsync();
        }
        object CostSale(string key, decimal discount, decimal tendered) => new {
            locationId, requestKey = key, tendered, pricingRevision = 0, discountAmount = discount,
            lines = new[] { Line(untrackedId, 1m, 20m) }
        };
        using var excessiveDiscount = await Post(owner, path, CostSale("untracked-discount-bad-004", 4.01m, 15.99m));
        Assert.Equal(HttpStatusCode.BadRequest, excessiveDiscount.StatusCode);
        Assert.Equal("DISCOUNT_LIMIT", (await excessiveDiscount.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());
        using var validDiscount = await Post(owner, path, CostSale("untracked-discount-good-005", 4m, 16m));
        Assert.Equal(HttpStatusCode.OK, validDiscount.StatusCode);
        var discountedReceipt = await validDiscount.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(16m, discountedReceipt.GetProperty("total").GetDecimal());
        Assert.False(discountedReceipt.GetProperty("lines")[0].TryGetProperty("untrackedUnitCost", out _));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var postedId = discountedReceipt.GetProperty("id").GetInt64();
            Assert.Equal(12m, await db.Set<RetailCashSaleLine>().Where(x => x.SaleId == postedId)
                .Select(x => x.UntrackedUnitCost).SingleAsync());
            Assert.False(await db.RetailStockMovements.AnyAsync(x => x.ProductId == untrackedId));
            var product = await db.RetailProducts.SingleAsync(x => x.Id == untrackedId);
            product.UntrackedUnitCost = 21m;
            await db.SaveChangesAsync();
        }
        using var belowCost = await Post(owner, path, CostSale("untracked-below-cost-006", 0m, 20m));
        Assert.Equal(HttpStatusCode.Conflict, belowCost.StatusCode);
        Assert.Equal("BELOW_COST", (await belowCost.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());
        long customerId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var postedId = discountedReceipt.GetProperty("id").GetInt64();
            Assert.Equal(12m, await db.Set<RetailCashSaleLine>().Where(x => x.SaleId == postedId)
                .Select(x => x.UntrackedUnitCost).SingleAsync());
            var product = await db.RetailProducts.SingleAsync(x => x.Id == untrackedId);
            product.UntrackedUnitCost = 12m;
            var shop = await db.Businesses.SingleAsync(x => x.Id == businessId);
            shop.PreventSellingBelowCost = false;
            shop.EnableDiscount = false;
            shop.CreditSalesEnabled = true;
            var customer = new RetailCustomer { BusinessId = businessId, Name = "Test customer",
                NameKey = "TEST CUSTOMER", Phone = "9999999982", CreditLimit = 500m };
            db.RetailCustomers.Add(customer);
            await db.SaveChangesAsync();
            customerId = customer.Id;
        }

        var originalLineId = receipt.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var returnPath = path + "/business-receipts/" + receiptId + "/returns";
        object Refund(string key, bool restock) => new { locationId, requestKey = key,
            reason = "Service refund verification", expectedRefund = 20m, cashRefundConfirmed = true,
            lines = new[] { new { lineId = originalLineId, quantity = 1m, restock } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, returnPath, Refund("untracked-restock-bad-007", true))).StatusCode);
        var refund = Refund("untracked-refund-good-008", false);
        using var returned = await Post(owner, returnPath, refund);
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        using var returnedRetry = await Post(owner, returnPath, refund);
        Assert.Equal(HttpStatusCode.OK, returnedRetry.StatusCode);

        var exchangePath = path + "/business-receipts/" + receiptId + "/exchanges";
        var exchangeEstimatePath = path + "/business-receipts/" + receiptId + "/exchange-estimate";
        using var invalidRestock = await Post(owner, exchangeEstimatePath, new {
            locationId,
            returns = new[] { new { lineId = originalLineId, quantity = 1m, restock = true } },
            replacements = new[] { Line(untrackedId, 1m, 20m) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidRestock.StatusCode);
        using var staleReplacement = await Post(owner, exchangeEstimatePath, new {
            locationId,
            returns = new[] { new { lineId = originalLineId, quantity = 1m, restock = false } },
            replacements = new[] { new { productId = untrackedId, quantity = 1m, expectedUnitPrice = 20m,
                expectedInventoryMode = "StockManaged" } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, staleReplacement.StatusCode);
        Assert.Equal("CASH_SALE_BASKET_CHANGED", (await staleReplacement.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var exchange = new { locationId, requestKey = "untracked-exchange-009", reason = "Replace service",
            expectedSettlement = 0m, settlementConfirmed = true,
            returns = new[] { new { lineId = originalLineId, quantity = 1m, restock = false } },
            replacements = new[] { Line(untrackedId, 1m, 20m) } };
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, exchangePath, exchange)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, exchangePath, exchange)).StatusCode);

        var heldPath = $"/api/businesses/{businessId}/held-bills";
        using var draft = await Post(owner, heldPath, new { locationId, requestKey = "untracked-held-010",
            items = new[] { Line(untrackedId, 2m, 20m) } });
        Assert.Equal(HttpStatusCode.OK, draft.StatusCode);
        var draftId = (await draft.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        using var resumed = await Post(owner, heldPath + "/" + draftId + "/resume",
            new { locationId, requestKey = "untracked-resume-011" });
        Assert.Equal(HttpStatusCode.OK, resumed.StatusCode);
        var resumedBody = await resumed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Untracked", resumedBody.GetProperty("products")[0].GetProperty("inventoryMode").GetString());

        var creditPath = $"/api/businesses/{businessId}/credit-sales";
        var creditRequest = new { locationId, customerId, requestKey = "untracked-credit-012",
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)), lines = new[] { Line(untrackedId, 2m, 20m) } };
        using var credit = await Post(owner, creditPath, creditRequest);
        Assert.Equal(HttpStatusCode.OK, credit.StatusCode);
        var creditBody = await credit.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(40m, creditBody.GetProperty("outstanding").GetDecimal());
        var creditReturnPath = creditPath + "/business-invoices/" + creditBody.GetProperty("id").GetInt64() + "/returns";
        using var creditReturn = await Post(owner, creditReturnPath, new { locationId,
            requestKey = "untracked-credit-return-013", reason = "Credit service correction", expectedRefund = 20m,
            cashRefundConfirmed = false, creditAdjustmentConfirmed = true,
            lines = new[] { new { lineId = creditBody.GetProperty("lines")[0].GetProperty("id").GetInt64(), quantity = 1m, restock = false } } });
        Assert.Equal(HttpStatusCode.OK, creditReturn.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.RetailStockMovements.AnyAsync(x => x.ProductId == untrackedId));
            Assert.False(await db.RetailStockBalances.AnyAsync(x => x.ProductId == untrackedId));
            Assert.Equal(3, await db.RetailCashReturns.CountAsync(x => x.BusinessId == businessId));
            Assert.Equal(1m, await db.RetailStockBalances.Where(x => x.ProductId == trackedId).Select(x => x.Quantity).SingleAsync());
        }
    }

    private static async Task Register(HttpClient client, string email)
    {
        Assert.Equal(HttpStatusCode.OK,
            (await Post(client, "/api/auth/register",
                new { email, password = "TestPassword123!" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await Post(client, "/api/auth/login",
                new { email, password = "TestPassword123!" })).StatusCode);
    }

    private static async Task<long> CreateId(HttpClient client, string url, object request)
    {
        var response = await Post(client, url, request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string url, object body) =>
        Send(client, HttpMethod.Post, url, body);

    private static Task<HttpResponseMessage> Put(HttpClient client, string url, object body) =>
        Send(client, HttpMethod.Put, url, body);

    private static async Task<HttpResponseMessage> Send(HttpClient client,
        HttpMethod method, string url, object body)
    {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(method, url)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString()!);
        return await client.SendAsync(request);
    }
}
