using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BusinessSaas.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class RetailPurchaseTests
{
    [Fact]
    public async Task Partial_receiving_posts_once_and_rejects_over_receiving_and_other_business()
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
        using var other = factory.CreateClient();
        using var manager = factory.CreateClient();
        using var cashier = factory.CreateClient();
        await Register(owner, "purchase-owner@example.test");
        await Register(other, "purchase-other@example.test");
        await Register(manager, "purchase-manager@example.test");
        await Register(cashier, "purchase-cashier@example.test");

        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner,
            "Purchase Shop", "purchase-shop-20261113");
        var otherBusinessId = await BusinessFixtures.SeedAsync(factory.Services, other,
            "Another Purchase Shop", "purchase-other-20261113");

        long locationId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            locationId = await db.BusinessLocations.Where(x => x.BusinessId == businessId)
                .Select(x => x.Id).SingleAsync();
            var managerId = await db.Users.Where(x => x.Email == "purchase-manager@example.test")
                .Select(x => x.Id).SingleAsync();
            var cashierId = await db.Users.Where(x => x.Email == "purchase-cashier@example.test")
                .Select(x => x.Id).SingleAsync();
            db.BusinessUsers.AddRange(
                new BusinessUser { BusinessId = businessId, UserId = managerId, RoleCode = "Manager" },
                new BusinessUser { BusinessId = businessId, UserId = cashierId, RoleCode = "Cashier" });
            await db.SaveChangesAsync();
            await BusinessFixtures.AssignPrimaryStaffLocationsAsync(db);
        }

        var categoryId = await CreateId(owner, $"/api/businesses/{businessId}/categories",
            new { name = "Food" });
        var unitId = await CreateId(owner, $"/api/businesses/{businessId}/units",
            new { code = "PCS", name = "Pieces" });
        var productId = await CreateId(owner, $"/api/businesses/{businessId}/products", new
        {
            name = "Rice bag", sku = "RICE-01", categoryId, unitId,
            salePrice = 150m, taxClassification = ""
        });
        var supplierId = await CreateId(owner, $"/api/businesses/{businessId}/suppliers",
            new { name = "Wholesaler", phone = "9999999999", email = "" });
        var otherSupplierId = await CreateId(other,
            $"/api/businesses/{otherBusinessId}/suppliers",
            new { name = "Other Supplier", phone = "9999999998", email = "" });

        var orders = $"/api/businesses/{businessId}/purchase-orders";
        var valid = new
        {
            locationId, supplierId, requestKey = "purchase-access-check-20261117",
            lines = new[] { new { productId, quantity = 100m, unitCost = 80m } }
        };
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(owner, orders, new
            {
                locationId, supplierId,
                lines = new[] { new { productId, quantity = 100m, unitCost = 80m } }
            })).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(other, orders, valid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(cashier, orders, valid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(owner, orders, new
            {
                locationId, supplierId = otherSupplierId,
                requestKey = "purchase-foreign-supplier-20261117",
                lines = new[] { new { productId, quantity = 100m, unitCost = 80m } }
            })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(owner, orders, new
            {
                locationId, supplierId,
                lines = new[] { new { productId, quantity = -1m, unitCost = 80m } }
            })).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(owner, orders, new { locationId, supplierId,
                requestKey = "purchase-null-line-regression", lines = new object?[] { null } })).StatusCode);

        var keyedOrder = new
        {
            locationId, supplierId, requestKey = "purchase-order-retry-20261116",
            lines = new[] { new { productId, quantity = 100m, unitCost = 80m, expectedSalePrice = 150m, proposedSalePrice = 170m } }
        };
        var orderId = await CreateId(manager, orders, keyedOrder);
        var retryOrder = await Send(manager, orders, keyedOrder);
        Assert.Equal(HttpStatusCode.OK, retryOrder.StatusCode);
        Assert.Equal(orderId, (await retryOrder.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(manager, orders, new
            {
                locationId, supplierId, requestKey = keyedOrder.requestKey,
                lines = new[] { new { productId, quantity = 99m, unitCost = 80m } }
            })).StatusCode);

        var orderPath = orders + "/" + orderId;

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(orderPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(manager, orderPath + "/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(manager, orderPath + "/receivings",
                new
                {
                    requestKey = "purchase-before-approval-20261117",
                    lines = new[] { new { purchaseOrderLineId = 1, quantity = 40m } }
                })).StatusCode);

        var before = await manager.GetFromJsonAsync<JsonElement>(orderPath);
        var orderLineId = before.GetProperty("lines")[0].GetProperty("id").GetInt64();
        Assert.Equal("Draft", before.GetProperty("status").GetString());
        Assert.Equal("PCS", before.GetProperty("lines")[0].GetProperty("unitCode").GetString());
        Assert.Equal(150m, before.GetProperty("lines")[0].GetProperty("salePrice").GetDecimal());
        Assert.Equal(170m, before.GetProperty("lines")[0].GetProperty("proposedSalePrice").GetDecimal());

        Assert.Equal(HttpStatusCode.OK,
            (await Send(owner, orderPath + "/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(owner, orderPath + "/approve", new { })).StatusCode);

        var receipts = orderPath + "/receivings";
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(manager, receipts, new
            {
                lines = new[] { new { purchaseOrderLineId = orderLineId, quantity = 40m } }
            })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(manager, receipts, new {
                requestKey = "receiving-null-line-regression", lines = new object?[] { null }
            })).StatusCode);
        var keyedReceipt40 = new
        {
            requestKey = "purchase-receiving-retry-20261116",
            lines = new[] { new { purchaseOrderLineId = orderLineId, quantity = 40m } }
        };
        var receipt40 = await CreateId(manager, receipts, keyedReceipt40);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(other, receipts, keyedReceipt40)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(cashier, receipts, keyedReceipt40)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(other, receipts + "/" + receipt40 + "/post", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(cashier, receipts + "/" + receipt40 + "/post", new { })).StatusCode);
        var retryReceiving = await Send(manager, receipts, keyedReceipt40);
        Assert.Equal(HttpStatusCode.OK, retryReceiving.StatusCode);
        Assert.Equal(receipt40, (await retryReceiving.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(manager, receipts, new
            {
                requestKey = keyedReceipt40.requestKey,
                lines = new[] { new { purchaseOrderLineId = orderLineId, quantity = 41m } }
            })).StatusCode);

        var beforePost = await owner.GetFromJsonAsync<JsonElement>(orderPath);
        var draftLine = beforePost.GetProperty("receivings")[0].GetProperty("lines")[0];
        Assert.Equal(orderLineId, draftLine.GetProperty("purchaseOrderLineId").GetInt64());
        Assert.Equal(40m, draftLine.GetProperty("quantity").GetDecimal());
        Assert.Equal(0m, beforePost.GetProperty("lines")[0]
            .GetProperty("receivedQuantity").GetDecimal());
        Assert.Equal(150m, beforePost.GetProperty("lines")[0].GetProperty("salePrice").GetDecimal());

        Assert.Equal(HttpStatusCode.OK,
            (await Send(manager, receipts + "/" + receipt40 + "/post", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Send(owner, receipts + "/" + receipt40 + "/post", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Send(manager, receipts, keyedReceipt40)).StatusCode);

        var partial = await owner.GetFromJsonAsync<JsonElement>(orderPath);
        Assert.Equal("Approved", partial.GetProperty("status").GetString());
        Assert.Equal(40m, partial.GetProperty("lines")[0].GetProperty("receivedQuantity").GetDecimal());
        Assert.Equal(60m, partial.GetProperty("lines")[0].GetProperty("remainingQuantity").GetDecimal());
        Assert.Equal(170m, partial.GetProperty("lines")[0].GetProperty("salePrice").GetDecimal());
        var priceAudit = partial.GetProperty("receivings")[0].GetProperty("lines")[0];
        Assert.Equal("Applied", priceAudit.GetProperty("salePriceOutcome").GetString());
        Assert.Equal(150m, priceAudit.GetProperty("previousSalePrice").GetDecimal());
        Assert.Equal(170m, priceAudit.GetProperty("resultingSalePrice").GetDecimal());
        // A newer master price must survive later partial receiving and a replay.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var product = await db.RetailProducts.SingleAsync(x => x.BusinessId == businessId && x.Id == productId);
            product.SalePrice = 180m;
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(owner, receipts,
                new
                {
                    requestKey = "purchase-over-receiving-20261117",
                    lines = new[] { new { purchaseOrderLineId = orderLineId, quantity = 70m } }
                })).StatusCode);

        var receipt60 = await CreateId(owner, receipts,
            new
            {
                requestKey = "purchase-final-receiving-20261117",
                lines = new[] { new { purchaseOrderLineId = orderLineId, quantity = 60m } }
            });
        Assert.Equal(HttpStatusCode.OK,
            (await Send(owner, receipts + "/" + receipt60 + "/post", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Send(owner, receipts + "/" + receipt60 + "/post", new { })).StatusCode);

        var completed = await owner.GetFromJsonAsync<JsonElement>(orderPath);
        Assert.Equal("Closed", completed.GetProperty("status").GetString());
        Assert.Equal(100m, completed.GetProperty("lines")[0].GetProperty("receivedQuantity").GetDecimal());
        Assert.Equal(180m, completed.GetProperty("lines")[0].GetProperty("salePrice").GetDecimal());
        Assert.Equal(0m, completed.GetProperty("lines")[0].GetProperty("remainingQuantity").GetDecimal());

        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(owner, receipts,
                new
                {
                    requestKey = "purchase-after-close-20261117",
                    lines = new[] { new { purchaseOrderLineId = orderLineId, quantity = 1m } }
                })).StatusCode);

        var stockPage = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{businessId}/stock/locations/{locationId}");
        Assert.Equal(100m, stockPage.GetProperty("items")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal("PCS", stockPage.GetProperty("items")[0].GetProperty("unitCode").GetString());

        // The inventory screen must show the same two posted receivings as the
        // database ledger, without exposing them across business or cashier roles.
        var movementsUrl =
            $"/api/businesses/{businessId}/stock/locations/{locationId}/movements?productId={productId}";
        var postedMovements = await owner.GetFromJsonAsync<JsonElement>(movementsUrl);
        Assert.Equal(2, postedMovements.GetProperty("total").GetInt32());
        var movementRows = postedMovements.GetProperty("items");
        Assert.Equal(2, movementRows.GetArrayLength());
        Assert.All(movementRows.EnumerateArray(), row =>
            Assert.Equal("PCS", row.GetProperty("unitCode").GetString()));
        Assert.All(movementRows.EnumerateArray(), row =>
        {
            Assert.Equal("Receiving", row.GetProperty("sourceType").GetString());
            Assert.True(row.GetProperty("sourceId").GetInt64() > 0);
        });
        Assert.Equal(60m, movementRows[0].GetProperty("quantityChange").GetDecimal());
        Assert.Equal(100m, movementRows[0].GetProperty("balanceAfter").GetDecimal());
        Assert.Equal(40m, movementRows[1].GetProperty("quantityChange").GetDecimal());
        Assert.Equal(40m, movementRows[1].GetProperty("balanceAfter").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(movementsUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(movementsUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(movementsUrl)).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.RetailStockMovements.CountAsync(x =>
                x.BusinessId == businessId && x.ProductId == productId &&
                x.SourceType == "Receiving"));
            Assert.Equal(2, await db.RetailReceivings.CountAsync(x =>
                x.BusinessId == businessId && x.Status == "Posted"));
            Assert.Equal(100m, await db.RetailStockBalances
                .Where(x => x.BusinessId == businessId && x.ProductId == productId)
                .Select(x => x.Quantity).SingleAsync());
        }

        var reconciliationUrl = $"/api/businesses/{businessId}/stock/locations/{locationId}/reconciliation/{productId}";
        var reconciliation = await owner.GetFromJsonAsync<JsonElement>(reconciliationUrl);
        Assert.Equal("Matched", reconciliation.GetProperty("status").GetString());
        Assert.Equal(100m, reconciliation.GetProperty("recordedQuantity").GetDecimal());
        Assert.Equal(100m, reconciliation.GetProperty("ledgerQuantity").GetDecimal());
        Assert.Equal(0m, reconciliation.GetProperty("difference").GetDecimal());
        Assert.Equal(2, reconciliation.GetProperty("movementCount").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(reconciliationUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(reconciliationUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(reconciliationUrl)).StatusCode);

        var sales = $"/api/businesses/{businessId}/cash-sales";
        var cashSale = new { locationId, productId, quantity = 3, expectedUnitPrice = 180m,
            tendered = 600m, requestKey = "cash-receipt-retry-001" };
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, sales, cashSale)).StatusCode);
        var lookup = await cashier.GetFromJsonAsync<JsonElement>($"{sales}/products?locationId={locationId}&search=RICE");
        Assert.Equal(productId, lookup[0].GetProperty("id").GetInt64());
        Assert.Equal(180m, lookup[0].GetProperty("salePrice").GetDecimal());
        using var stalePrice = await Send(cashier, sales, cashSale with { expectedUnitPrice = 150m });
        Assert.Equal(HttpStatusCode.BadRequest, stalePrice.StatusCode);
        Assert.Equal("CASH_SALE_BASKET_CHANGED",
            (await stalePrice.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var postedSale = await Send(cashier, sales, cashSale);
        Assert.Equal(HttpStatusCode.OK, postedSale.StatusCode);
        var receipt = await postedSale.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(540m, receipt.GetProperty("total").GetDecimal());
        var receiptByIdPath = $"{sales}/receipts/{receipt.GetProperty("id").GetInt64()}?locationId={locationId}";
        var savedReceipt = await cashier.GetFromJsonAsync<JsonElement>(receiptByIdPath);
        Assert.Equal(receipt.GetProperty("id").GetInt64(), savedReceipt.GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(receiptByIdPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(receiptByIdPath)).StatusCode);
        var historyPath = $"{sales}/receipts?locationId={locationId}";
        var cashierHistory = await cashier.GetFromJsonAsync<JsonElement>(historyPath);
        Assert.Equal(receipt.GetProperty("id").GetInt64(),
            cashierHistory.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.False(cashierHistory.GetProperty("hasMore").GetBoolean());
        var ownerHistory = await owner.GetFromJsonAsync<JsonElement>(historyPath);
        Assert.Empty(ownerHistory.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(historyPath)).StatusCode);
        var businessHistoryPath = $"{sales}/business-receipts?locationId={locationId}";
        var businessHistory = await owner.GetFromJsonAsync<JsonElement>(
            $"{businessHistoryPath}&receiptId={receipt.GetProperty("id").GetInt64()}");
        Assert.Equal(receipt.GetProperty("id").GetInt64(),
            businessHistory.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(businessHistoryPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(businessHistoryPath)).StatusCode);
        var businessReceiptPath = $"{sales}/business-receipts/{receipt.GetProperty("id").GetInt64()}?locationId={locationId}";
        var businessReceipt = await owner.GetFromJsonAsync<JsonElement>(businessReceiptPath);
        Assert.Equal(540m, businessReceipt.GetProperty("total").GetDecimal());
        Assert.Equal(DateTimeKind.Utc, businessReceipt.GetProperty("postedAtUtc").GetDateTime().Kind);
        var localSaleDate = businessReceipt.GetProperty("postedAtUtc").GetDateTime().AddMinutes(330).Date;
        var datedHistory = await owner.GetFromJsonAsync<JsonElement>(
            $"{businessHistoryPath}&postedDate={localSaleDate:yyyy-MM-dd}");
        Assert.Single(datedHistory.GetProperty("items").EnumerateArray());
        var previousDate = await owner.GetFromJsonAsync<JsonElement>(
            $"{businessHistoryPath}&postedDate={localSaleDate.AddDays(-1):yyyy-MM-dd}");
        Assert.Empty(previousDate.GetProperty("items").EnumerateArray());
        var reportPath = $"{sales}/daily-report?locationId={locationId}&date={localSaleDate:yyyy-MM-dd}";
        var report = await owner.GetFromJsonAsync<JsonElement>(reportPath);
        Assert.Equal(1, report.GetProperty("totals")[0].GetProperty("receiptCount").GetInt32());
        Assert.Equal(540m, report.GetProperty("totals")[0].GetProperty("salesTotal").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(reportPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(reportPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(businessReceiptPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(businessReceiptPath)).StatusCode);
        var replay = await Send(cashier, sales, cashSale);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(receipt.GetProperty("id").GetInt64(),
            (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(cashier, sales,
            cashSale with { quantity = 2 })).StatusCode);
        var insufficientStock = await Send(cashier, sales,
            cashSale with { requestKey = "cash-out-of-stock-001", quantity = 98, tendered = 20000m });
        Assert.Equal(HttpStatusCode.BadRequest, insufficientStock.StatusCode);
        var stockReview = await insufficientStock.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("CASH_SALE_BASKET_CHANGED", stockReview.GetProperty("code").GetString());
        Assert.Equal(productId, stockReview.GetProperty("productId").GetInt64());
        // A replayed receipt does not create a second cash movement.
        var afterSaleMovements = await owner.GetFromJsonAsync<JsonElement>(movementsUrl);
        Assert.Equal(3, afterSaleMovements.GetProperty("total").GetInt32());
        var cashMovement = afterSaleMovements.GetProperty("items")[0];
        Assert.Equal("CashSaleLine", cashMovement.GetProperty("sourceType").GetString());
        Assert.True(cashMovement.GetProperty("sourceId").GetInt64() > 0);
        Assert.Equal(-3m, cashMovement.GetProperty("quantityChange").GetDecimal());
        Assert.Equal(97m, cashMovement.GetProperty("balanceAfter").GetDecimal());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Single(await db.RetailCashSales.Where(x => x.BusinessId == businessId).ToListAsync());
            Assert.Equal(97m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            Assert.Equal(1, await db.RetailStockMovements.CountAsync(x =>
                x.BusinessId == businessId && x.SourceType == "CashSaleLine"));
        }

        var oilId = await CreateId(owner, $"/api/businesses/{businessId}/products", new
        {
            name = "Cooking oil", sku = "OIL-01", categoryId, unitId, salePrice = 40m, taxClassification = ""
        });
        var basket = new { locationId, requestKey = "cash-two-products-001", tendered = 400m,
            lines = new[] { new { productId, quantity = 2, expectedUnitPrice = 180m },
                            new { productId = oilId, quantity = 1, expectedUnitPrice = 40m } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(cashier, sales, basket)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(97m, await db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
                x.ProductId == productId).Select(x => x.Quantity).SingleAsync());
            Assert.False(await db.RetailCashSales.AnyAsync(x => x.RequestKey == basket.requestKey));
        }
        var opening = await Send(owner, $"/api/businesses/{businessId}/stock/locations/{locationId}/opening",
            new { productId = oilId, quantity = 10m });
        opening.EnsureSuccessStatusCode();
        var basketResult = await Send(cashier, sales, basket);
        basketResult.EnsureSuccessStatusCode();
        var basketReceipt = await basketResult.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(400m, basketReceipt.GetProperty("total").GetDecimal());
        Assert.Equal(2, basketReceipt.GetProperty("lines").GetArrayLength());
        (await Send(cashier, sales, basket)).EnsureSuccessStatusCode();
        var last = await cashier.GetFromJsonAsync<JsonElement>($"{sales}/latest?locationId={locationId}");
        Assert.Equal(basketReceipt.GetProperty("id").GetInt64(), last.GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"{sales}/latest?locationId={locationId}")).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(95m, await db.RetailStockBalances.Where(x => x.ProductId == productId)
                .Select(x => x.Quantity).SingleAsync());
            Assert.Equal(9m, await db.RetailStockBalances.Where(x => x.ProductId == oilId)
                .Select(x => x.Quantity).SingleAsync());
        }

        // Fractional base-unit POS sale uses the same 3-decimal stock ledger precision as receiving.
        var fractionSale = new { locationId, productId, quantity = 0.125m,
            expectedUnitPrice = 180m, tendered = 25m, requestKey = "cash-fractional-20261123" };
        var fractionResponse = await Send(cashier, sales, fractionSale);
        Assert.Equal(HttpStatusCode.OK, fractionResponse.StatusCode);
        var fractionReceipt = await fractionResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(22.50m, fractionReceipt.GetProperty("total").GetDecimal());
        Assert.Equal(0.125m, fractionReceipt.GetProperty("lines")[0].GetProperty("quantity").GetDecimal());
        var replayFraction = await Send(cashier, sales, fractionSale);
        Assert.Equal(HttpStatusCode.OK, replayFraction.StatusCode);
        Assert.Equal(fractionReceipt.GetProperty("id").GetInt64(),
            (await replayFraction.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(cashier, sales,
            fractionSale with { requestKey = "cash-overprecision-20261123", quantity = 0.0001m })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(cashier, sales,
            fractionSale with { quantity = 0.250m })).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(94.875m, await db.RetailStockBalances.Where(x =>
                x.BusinessId == businessId && x.ProductId == productId)
                .Select(x => x.Quantity).SingleAsync());
            Assert.Equal(0.125m, await db.Set<RetailCashSaleLine>().Where(x =>
                x.SaleId == fractionReceipt.GetProperty("id").GetInt64())
                .Select(x => x.Quantity).SingleAsync());
        }

        // Verify exact base-unit flow for weighted goods: PO -> receiving -> ledger ->
        // fractional POS -> receipt -> stock, with no implicit BOX/PCS conversion.
        var kgUnitId = await CreateId(owner, $"/api/businesses/{businessId}/units",
            new { code = "KG", name = "Kilogram" });
        var kgProductId = await CreateId(owner, $"/api/businesses/{businessId}/products", new {
            name = "Loose grain", sku = "GRAIN-KG-01", categoryId, unitId = kgUnitId,
            salePrice = 89.99m, taxClassification = ""
        });
        var kgOrderId = await CreateId(manager, orders, new {
            locationId, supplierId, requestKey = "kg-base-unit-purchase-20261123",
            lines = new[] { new { productId = kgProductId, quantity = 0.625m, unitCost = 42m } }
        });
        var kgOrderPath = orders + "/" + kgOrderId;
        var kgDraft = await owner.GetFromJsonAsync<JsonElement>(kgOrderPath);
        Assert.Equal("KG", kgDraft.GetProperty("lines")[0].GetProperty("unitCode").GetString());
        var kgOrderLineId = kgDraft.GetProperty("lines")[0].GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, kgOrderPath + "/approve", new { })).StatusCode);
        var kgReceivingId = await CreateId(manager, kgOrderPath + "/receivings", new {
            requestKey = "kg-base-unit-receiving-20261123",
            lines = new[] { new { purchaseOrderLineId = kgOrderLineId, quantity = 0.625m } }
        });
        Assert.Equal(HttpStatusCode.OK, (await Send(manager,
            kgOrderPath + "/receivings/" + kgReceivingId + "/post", new { })).StatusCode);
        var kgStockPath = $"/api/businesses/{businessId}/stock/locations/{locationId}";
        var kgStock = await owner.GetFromJsonAsync<JsonElement>(kgStockPath + "?search=GRAIN-KG-01");
        Assert.Equal(0.625m, kgStock.GetProperty("items")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal("KG", kgStock.GetProperty("items")[0].GetProperty("unitCode").GetString());

        var kgSale = new {
            locationId, requestKey = "kg-base-unit-cash-sale-20261123",
            lines = new[] { new { productId = kgProductId, quantity = 0.125m,
                expectedUnitPrice = 89.99m } },
            tendered = 12m
        };
        var kgCheckout = await Send(cashier, sales, kgSale);
        Assert.Equal(HttpStatusCode.OK, kgCheckout.StatusCode);
        var kgReceipt = await kgCheckout.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(11.25m, kgReceipt.GetProperty("total").GetDecimal());
        Assert.Equal(0.125m, kgReceipt.GetProperty("lines")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await Send(cashier, sales, kgSale)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(cashier, sales, new {
            locationId, requestKey = "kg-base-unit-oversell-20261123",
            lines = new[] { new { productId = kgProductId, quantity = 0.501m,
                expectedUnitPrice = 89.99m } },
            tendered = 100m
        })).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0.500m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                    x.ProductId == kgProductId)
                .Select(x => x.Quantity).SingleAsync());
            var kgMovements = await db.RetailStockMovements.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.ProductId == kgProductId)
                .OrderBy(x => x.Id).Select(x => x.QuantityChange).ToListAsync();
            Assert.Equal(new[] { 0.625m, -0.125m }, kgMovements);
        }

        // A fractional product must not reduce stock when the charged line
        // would round down to zero, even alongside other billable items.
        var tinyId = await CreateId(owner, $"/api/businesses/{businessId}/products", new {
            name = "Fractional tiny price", sku = "TINY-FRAC-01",
            categoryId, unitId = kgUnitId, salePrice = 0.01m, taxClassification = ""
        });
        Assert.Equal(HttpStatusCode.Created, (await Send(owner,
            $"/api/businesses/{businessId}/stock/locations/{locationId}/opening",
            new { productId = tinyId, quantity = 1m })).StatusCode);

        var zeroRequest = new {
            locationId, requestKey = "cash-zero-value-20261124", tendered = 1m,
            lines = new[] { new { productId = tinyId, quantity = 0.001m,
                expectedUnitPrice = 0.01m } }
        };
        var zeroResponse = await Send(cashier, sales, zeroRequest);
        Assert.Equal(HttpStatusCode.BadRequest, zeroResponse.StatusCode);
        var zeroError = await zeroResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("CASH_SALE_ZERO_VALUE_LINE", zeroError.GetProperty("code").GetString());
        Assert.Equal(tinyId, zeroError.GetProperty("productId").GetInt64());

        var mixedZeroRequest = new {
            locationId, requestKey = "cash-mixed-zero-value-20261124", tendered = 20m,
            lines = new[] {
                new { productId = kgProductId, quantity = 0.125m, expectedUnitPrice = 89.99m },
                new { productId = tinyId, quantity = 0.001m, expectedUnitPrice = 0.01m }
            }
        };
        var mixedZeroResponse = await Send(cashier, sales, mixedZeroRequest);
        Assert.Equal(HttpStatusCode.BadRequest, mixedZeroResponse.StatusCode);
        Assert.Equal("CASH_SALE_ZERO_VALUE_LINE",
            (await mixedZeroResponse.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("code").GetString());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0.500m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.ProductId == kgProductId)
                .Select(x => x.Quantity).SingleAsync());
            Assert.Equal(1m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.ProductId == tinyId)
                .Select(x => x.Quantity).SingleAsync());
            Assert.False(await db.RetailCashSales.AsNoTracking()
                .AnyAsync(x => x.RequestKey == zeroRequest.requestKey ||
                    x.RequestKey == mixedZeroRequest.requestKey));
            Assert.False(await db.RetailStockMovements.AsNoTracking()
                .AnyAsync(x => x.ProductId == tinyId && x.SourceType == "CashSaleLine"));
        }

        var tinyValid = new {
            locationId, requestKey = "cash-smallest-cent-20261124", tendered = 0.01m,
            lines = new[] { new { productId = tinyId, quantity = 0.500m,
                expectedUnitPrice = 0.01m } }
        };
        var tinyPaid = await Send(cashier, sales, tinyValid);
        Assert.Equal(HttpStatusCode.OK, tinyPaid.StatusCode);
        Assert.Equal(0.01m, (await tinyPaid.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("total").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await Send(cashier, sales, tinyValid)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0.500m, await db.RetailStockBalances.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.ProductId == tinyId)
                .Select(x => x.Quantity).SingleAsync());
            Assert.Equal(1, await db.RetailStockMovements.AsNoTracking()
                .CountAsync(x => x.BusinessId == businessId && x.ProductId == tinyId &&
                    x.SourceType == "CashSaleLine"));
        }

        // Owner-only persisted payment settings: no false credit enablement, no
        // new cash sale while disabled, and historical/idempotent receipt preserved.
        var settingsPath = $"/api/businesses/{businessId}/billing-settings";
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(settingsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(settingsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(settingsPath)).StatusCode);
        var originalSettings = await owner.GetFromJsonAsync<JsonElement>(settingsPath);
        Assert.True(originalSettings.GetProperty("cashSalesEnabled").GetBoolean());
        Assert.False(originalSettings.GetProperty("creditSalesEnabled").GetBoolean());
        Assert.False(originalSettings.GetProperty("creditAvailable").GetBoolean());
        Assert.Equal(0, originalSettings.GetProperty("revision").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await Put(manager, settingsPath,
            new { cashSalesEnabled = false, creditSalesEnabled = false,
                expectedRevision = 0, reason = "Manager may not change billing" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(other, settingsPath,
            new { cashSalesEnabled = false, creditSalesEnabled = false,
                expectedRevision = 0, reason = "Cross business change blocked" })).StatusCode);

        var prematureCredit = await Put(owner, settingsPath, new {
            cashSalesEnabled = true, creditSalesEnabled = true, expectedRevision = 0,
            reason = "Customer credit needs ledger first"
        });
        Assert.Equal(HttpStatusCode.Conflict, prematureCredit.StatusCode);
        Assert.Equal("CREDIT_NOT_RELEASED",
            (await prematureCredit.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("code").GetString());
        var cashOff = await Put(owner, settingsPath, new {
            cashSalesEnabled = false, creditSalesEnabled = false, expectedRevision = 0,
            reason = "Pause new cash sales until register review"
        });
        Assert.Equal(HttpStatusCode.OK, cashOff.StatusCode);
        Assert.Equal(1, (await cashOff.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("settings").GetProperty("revision").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, settingsPath,
            new { cashSalesEnabled = true, creditSalesEnabled = false,
                expectedRevision = 0, reason = "Old settings edit must not overwrite" })).StatusCode);
        var disabledDashboard = await cashier.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{businessId}/dashboard");
        Assert.False(disabledDashboard.GetProperty("cashPaymentEnabled").GetBoolean());
        var deniedSale = await Send(cashier, sales,
            cashSale with { requestKey = "cash-disabled-by-owner-20261124" });
        Assert.Equal(HttpStatusCode.Conflict, deniedSale.StatusCode);
        Assert.Equal("CASH_SALES_DISABLED",
            (await deniedSale.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Send(cashier, sales, cashSale)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await cashier.GetAsync($"{sales}/receipt?locationId={locationId}&requestKey={cashSale.requestKey}")).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.RetailCashSales.AsNoTracking().AnyAsync(x =>
                x.BusinessId == businessId && x.RequestKey == "cash-disabled-by-owner-20261124"));
            Assert.Equal(1, await db.PlatformAuditEvents.AsNoTracking().CountAsync(x =>
                x.TargetType == "Business" && x.TargetId == businessId &&
                x.Action == "Business.BillingSettingsChanged"));
        }
        var cashOn = await Put(owner, settingsPath, new {
            cashSalesEnabled = true, creditSalesEnabled = false, expectedRevision = 1,
            reason = "Resume cash payment at the cashier register"
        });
        Assert.Equal(HttpStatusCode.OK, cashOn.StatusCode);
        Assert.True((await cashier.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{businessId}/dashboard"))
            .GetProperty("cashPaymentEnabled").GetBoolean());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var business = await db.Businesses.SingleAsync(x => x.Id == businessId);
            business.CreditSalesEnabled = true;
            await db.SaveChangesAsync();
        }
        var pricingSave = await Put(owner, settingsPath, new {
            cashSalesEnabled = true, creditSalesEnabled = true, expectedRevision = 2,
            allowProductPriceEditing = true, reason = "Allow owner to adjust selling prices"
        });
        Assert.Equal(HttpStatusCode.OK, pricingSave.StatusCode);
        var updatedBilling = await owner.GetFromJsonAsync<JsonElement>(settingsPath);
        Assert.True(updatedBilling.GetProperty("allowProductPriceEditing").GetBoolean());
        Assert.True(updatedBilling.GetProperty("creditSalesEnabled").GetBoolean());
        Assert.False(updatedBilling.GetProperty("creditAvailable").GetBoolean());
        Assert.False((await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{businessId}/dashboard"))
            .GetProperty("creditPaymentEnabled").GetBoolean());

        // Static RDLC layout settings are owner-only, tenant-scoped and audited.
        // No report is rendered by these routes.
        var printPath = $"/api/businesses/{businessId}/receipt-settings";
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(printPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(printPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(printPath)).StatusCode);
        var defaults = await owner.GetFromJsonAsync<JsonElement>(printPath);
        Assert.Equal("Thermal80", defaults.GetProperty("paperSize").GetString());
        Assert.True(defaults.GetProperty("showUnitPrice").GetBoolean());
        Assert.Equal(0, defaults.GetProperty("revision").GetInt32());
        Assert.Equal(OperatingSystem.IsWindows(), defaults.GetProperty("rendererAvailable").GetBoolean());
        Assert.Contains(defaults.GetProperty("mandatoryFields").EnumerateArray(),
            element => element.GetString() == "Total payable");

        var desired = new {
            paperSize = "A4", showTime = false, showUnitPrice = false,
            showCashReceived = false, showChange = false, showFooter = true,
            footerText = "Thank you for visiting.", expectedRevision = 0,
            reason = "Owner selected a simplified printed receipt"
        };
        Assert.Equal(HttpStatusCode.NotFound, (await Put(manager, printPath, desired)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(other, printPath, desired)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, printPath, new {
            paperSize = "Unknown", desired.showTime, desired.showUnitPrice,
            desired.showCashReceived, desired.showChange, desired.showFooter,
            desired.footerText, desired.expectedRevision, desired.reason
        })).StatusCode);
        var savedPrint = await Put(owner, printPath, desired);
        Assert.Equal(HttpStatusCode.OK, savedPrint.StatusCode);
        var currentPrint = await owner.GetFromJsonAsync<JsonElement>(printPath);
        Assert.Equal("A4", currentPrint.GetProperty("paperSize").GetString());
        Assert.Equal(1, currentPrint.GetProperty("revision").GetInt32());
        Assert.False(currentPrint.GetProperty("showUnitPrice").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, printPath, desired)).StatusCode);
        var samePrint = await Put(owner, printPath, new {
            desired.paperSize, desired.showTime, desired.showUnitPrice,
            desired.showCashReceived, desired.showChange, desired.showFooter,
            desired.footerText, expectedRevision = 1, desired.reason
        });
        Assert.Equal(HttpStatusCode.OK, samePrint.StatusCode);
        Assert.True((await samePrint.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("unchanged").GetBoolean());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.PlatformAuditEvents.AsNoTracking().CountAsync(x =>
                x.TargetType == "Business" && x.TargetId == businessId &&
                x.Action == "Business.ReceiptSettingsChanged"));
        }

        var returnsPath = receipts + "/" + receipt40 + "/returns";
        var eligible = await owner.GetFromJsonAsync<JsonElement>(returnsPath);
        var receivingLineId = eligible.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var purchaseReturn = new { receivingLineId, quantity = 1m, expectedReturned = 0m,
            requestKey = "purchase-return-test-20261128", reason = "Damaged packaging" };
        Assert.Equal(HttpStatusCode.NotFound, (await Send(manager, returnsPath, purchaseReturn)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, returnsPath, purchaseReturn)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, returnsPath,
            purchaseReturn with { quantity = 41m })).StatusCode);
        var returnResponse = await Send(owner, returnsPath, purchaseReturn);
        Assert.Equal(HttpStatusCode.OK, returnResponse.StatusCode);
        var returnedId = (await returnResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var retryReturn = await Send(owner, returnsPath, purchaseReturn);
        Assert.Equal(HttpStatusCode.OK, retryReturn.StatusCode);
        Assert.Equal(returnedId, (await retryReturn.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, returnsPath,
            purchaseReturn with { quantity = 2m })).StatusCode);
        var accountPath = receipts + "/" + receipt40 + "/supplier-account";
        var beforeInvoice = await owner.GetFromJsonAsync<JsonElement>(accountPath);
        Assert.Equal(3200m, beforeInvoice.GetProperty("receivedValue").GetDecimal());
        var pendingCredit = Assert.Single(beforeInvoice.GetProperty("returns").EnumerateArray());
        Assert.Equal(returnedId, pendingCredit.GetProperty("id").GetInt64());
        Assert.Equal("PCS", pendingCredit.GetProperty("unitCode").GetString());
        Assert.Equal(80m, pendingCredit.GetProperty("expectedCredit").GetDecimal());
        var invoice = new { kind = "Invoice", amount = 3200m, reference = "SUP-INV-001",
            requestKey = "supplier-invoice-test-001", purchaseReturnId = (long?)null, expectedOutstanding = 0m, confirmed = true };
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, accountPath, invoice)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(manager, accountPath, invoice)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, accountPath, invoice)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, accountPath, invoice)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, accountPath, invoice with
            { requestKey = "supplier-invoice-test-002", expectedOutstanding = 3200m })).StatusCode);
        var credit = invoice with { kind = "CreditNote", amount = 80m, reference = "SUP-CN-001",
            requestKey = "supplier-credit-test-001", purchaseReturnId = (long?)returnedId, expectedOutstanding = 3200m };
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, accountPath, credit)).StatusCode);
        var payment = invoice with { kind = "Payment", amount = 2000m, reference = "BANK-001",
            requestKey = "supplier-payment-test-001", expectedOutstanding = 3120m };
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, accountPath, payment)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, accountPath, payment)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, accountPath, payment with
            { requestKey = "supplier-payment-test-002", reference = "BANK-002", amount = 1121m, expectedOutstanding = 1120m })).StatusCode);
        var account = await owner.GetFromJsonAsync<JsonElement>(accountPath);
        Assert.Equal(1120m, account.GetProperty("outstanding").GetDecimal());
        Assert.Equal(3200m, account.GetProperty("receivedValue").GetDecimal());
        Assert.Empty(account.GetProperty("returns").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, accountPath, credit with {
            requestKey = "supplier-credit-duplicate-return", reference = "SUP-CN-002", expectedOutstanding = 1120m
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, accountPath, payment with {
            requestKey = "supplier-payment-stale-balance", reference = "BANK-STALE", amount = 100m, expectedOutstanding = 3120m
        })).StatusCode);
        var supplierLedger = $"/api/businesses/{businessId}/suppliers/{supplierId}/ledger";
        var ledger = await owner.GetFromJsonAsync<JsonElement>(supplierLedger);
        Assert.Equal(1120m, ledger.GetProperty("totals")[0].GetProperty("outstanding").GetDecimal());
        Assert.Equal(3, ledger.GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(supplierLedger)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(supplierLedger)).StatusCode);

        var afterReturn = await owner.GetFromJsonAsync<JsonElement>(returnsPath);
        Assert.Equal(1m, afterReturn.GetProperty("lines")[0].GetProperty("returned").GetDecimal());
        Assert.Equal(39m, afterReturn.GetProperty("lines")[0].GetProperty("remaining").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var movement = await db.RetailStockMovements.SingleAsync(x => x.BusinessId == businessId &&
                x.SourceType == "PurchaseReturn" && x.SourceId == returnedId);
            Assert.Equal(-1m, movement.QuantityChange);
            Assert.Equal(40m, await db.RetailReceivingLines.Where(x => x.Id == receivingLineId)
                .Select(x => x.Quantity).SingleAsync());
        }

        // The master price was updated after the original order. A new order must
        // reject that stale proposal without consuming its request key.
        var draftRequest = keyedOrder with { requestKey = "purchase-edit-draft-001" };
        using (var staleDraft = await Send(owner, orders, draftRequest))
        {
            Assert.Equal(HttpStatusCode.Conflict, staleDraft.StatusCode);
            Assert.Equal("PURCHASE_SALE_PRICE_CHANGED",
                (await staleDraft.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
        var draftOrderId = await CreateId(owner, orders, draftRequest with {
            lines = new[] { draftRequest.lines[0] with { expectedSalePrice = 180m, proposedSalePrice = 190m } }
        });
        var draftPath = orders + "/" + draftOrderId;
        var draftDetail = await owner.GetFromJsonAsync<JsonElement>(draftPath);
        var draftLineId = draftDetail.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var draftChange = new { lines = new[] { new { lineId = draftLineId, quantity = 12m, unitCost = 90m,
            expectedQuantity = 100m, expectedUnitCost = 80m } } };
        Assert.Equal(HttpStatusCode.NotFound, (await Put(manager, draftPath + "/draft", draftChange)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(other, draftPath + "/draft", draftChange)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, draftPath + "/draft", draftChange)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, draftPath + "/draft", draftChange)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, draftPath + "/draft", new {
            lines = new[] { draftChange.lines[0] with { quantity = 13m } }
        })).StatusCode);
        var edited = (await owner.GetFromJsonAsync<JsonElement>(draftPath)).GetProperty("lines")[0];
        Assert.Equal(12m, edited.GetProperty("orderedQuantity").GetDecimal());
        Assert.Equal(90m, edited.GetProperty("unitCost").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await Send(manager, draftPath + "/cancel", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, draftPath + "/cancel", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, draftPath + "/cancel", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, draftPath + "/draft", draftChange)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, draftPath + "/approve", new { })).StatusCode);
        Assert.Equal("Cancelled", (await owner.GetFromJsonAsync<JsonElement>(draftPath)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, orderPath + "/cancel", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner, orderPath + "/draft", draftChange)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.RetailReceivings.AnyAsync(x => x.BusinessId == businessId && x.PurchaseOrderId == draftOrderId));
        }

        var directBox = await CreateId(owner, $"/api/businesses/{businessId}/units", new { code = "DBOX", name = "Direct purchase box" });
        var directProduct = await CreateId(owner, $"/api/businesses/{businessId}/products", new {
            name = "Direct purchase rice", sku = "DIRECT-RICE", categoryId, unitId, salePrice = 150m, taxClassification = "",
            conversions = new[] { new { unitId = directBox, factor = 10m } }
        });
        var direct = new { locationId, supplierId, requestKey = "direct-purchase-test-001",
            lines = new[] {
                new { productId = directProduct, quantity = 1m, unitCost = 800m, unitId = (long?)directBox, expectedFactor = (decimal?)10m, expectedSalePrice = 150m, proposedSalePrice = 175m },
                new { productId = directProduct, quantity = 2m, unitCost = 90m, unitId = (long?)null, expectedFactor = (decimal?)null, expectedSalePrice = 150m, proposedSalePrice = 175m }
            },
            directInvoice = new { reference = "DIRECT-INV-001", paidAmount = 300m, paymentReference = "DIRECT-PAY-001", confirmed = true } };
        Assert.Equal(HttpStatusCode.NotFound, (await Send(manager, orders, direct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(owner, orders, direct with {
            directInvoice = direct.directInvoice with { paidAmount = 981m }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(owner, orders, direct with {
            lines = new[] { direct.lines[0], direct.lines[0] }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(owner, orders, direct with {
            lines = new[] { direct.lines[1], direct.lines[1] }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(owner, orders, direct with {
            lines = new[] { direct.lines[0], direct.lines[1] with { proposedSalePrice = 176m } }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, orders, direct with {
            lines = direct.lines.Select(x => x with { expectedSalePrice = 149m }).ToArray()
        })).StatusCode);
        var directId = await CreateId(owner, orders, direct);
        var directReplay = await Send(owner, orders, direct with { lines = direct.lines.Reverse().ToArray() });
        Assert.Equal(HttpStatusCode.OK, directReplay.StatusCode);
        Assert.Equal(directId, (await directReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, orders, direct with {
            requestKey = "direct-purchase-duplicate-invoice"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, orders, direct with {
            directInvoice = direct.directInvoice with { paidAmount = 200m }
        })).StatusCode);
        var directDetail = await owner.GetFromJsonAsync<JsonElement>(orders + "/" + directId);
        Assert.Equal("Closed", directDetail.GetProperty("status").GetString());
        var directReceipt = Assert.Single(directDetail.GetProperty("receivings").EnumerateArray());
        Assert.Equal("Posted", directReceipt.GetProperty("status").GetString());
        Assert.All(directDetail.GetProperty("lines").EnumerateArray(), x =>
            Assert.Equal(175m, x.GetProperty("salePrice").GetDecimal()));
        var directPriceAudit = Assert.Single(directReceipt.GetProperty("lines").EnumerateArray()
            .Where(x => x.GetProperty("salePriceOutcome").ValueKind == JsonValueKind.String));
        Assert.Equal("Applied", directPriceAudit.GetProperty("salePriceOutcome").GetString());
        Assert.Equal(150m, directPriceAudit.GetProperty("previousSalePrice").GetDecimal());
        Assert.Equal(175m, directPriceAudit.GetProperty("resultingSalePrice").GetDecimal());
        var directAccount = await owner.GetFromJsonAsync<JsonElement>(orders + "/" + directId + "/receivings/" +
            directReceipt.GetProperty("id").GetInt64() + "/supplier-account");
        Assert.Equal(980m, directAccount.GetProperty("receivedValue").GetDecimal());
        Assert.Equal(980m, directAccount.GetProperty("billed").GetDecimal());
        Assert.Equal(300m, directAccount.GetProperty("paid").GetDecimal());
        Assert.Equal(680m, directAccount.GetProperty("outstanding").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var balance = await db.RetailStockBalances.SingleAsync(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == directProduct);
            Assert.Equal(12m, balance.Quantity);
            Assert.Equal(980m, balance.InventoryValue);
            var directMovements = await db.RetailStockMovements.Where(x => x.BusinessId == businessId && x.ProductId == directProduct).ToListAsync();
            Assert.Equal(2, directMovements.Count);
            Assert.Equal(12m, directMovements.Sum(x => x.QuantityChange));
            Assert.Equal(980m, directMovements.Sum(x => x.MovementValue));
        }

        // Returning a carton uses the captured receiving factor and rate,
        // even after the product conversion is changed.
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, $"/api/businesses/{businessId}/products/" + directProduct, new {
            name = "Direct purchase rice", sku = "DIRECT-RICE", categoryId, unitId, salePrice = 160m,
            taxClassification = "", isActive = true, conversions = new[] { new { unitId = directBox, factor = 8m } }
        })).StatusCode);
        var directReceiptPath = orders + "/" + directId + "/receivings/" + directReceipt.GetProperty("id").GetInt64();
        var directReturnPath = directReceiptPath + "/returns";
        var directReturnLines = (await owner.GetFromJsonAsync<JsonElement>(directReturnPath)).GetProperty("lines").EnumerateArray().ToArray();
        var boxReturnLine = directReturnLines.Single(x => x.GetProperty("unitCode").GetString() == "DBOX");
        Assert.Equal(10m, boxReturnLine.GetProperty("factor").GetDecimal());
        Assert.Equal(800m, boxReturnLine.GetProperty("unitCost").GetDecimal());
        Assert.Equal("PCS", boxReturnLine.GetProperty("baseUnitCode").GetString());
        var directReturnRequest = new { receivingLineId = boxReturnLine.GetProperty("id").GetInt64(),
            quantity = 1m, expectedReturned = 0m, requestKey = "direct-box-return-test-001", reason = "Return original carton" };
        using var directBoxReturn = await Send(owner, directReturnPath, directReturnRequest);
        Assert.Equal(HttpStatusCode.OK, directBoxReturn.StatusCode);
        var directBoxReturnId = (await directBoxReturn.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var priceHistoryPath = $"/api/businesses/{businessId}/purchase-price-history?locationId={locationId}&supplierId={supplierId}&productIds={directProduct}";
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(priceHistoryPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(priceHistoryPath)).StatusCode);
        var priceHistory = await owner.GetFromJsonAsync<JsonElement>(priceHistoryPath);
        var lastPrice = Assert.Single(priceHistory.GetProperty("items").EnumerateArray());
        Assert.Equal(supplierId, lastPrice.GetProperty("supplierId").GetInt64());
        Assert.Equal(2m, lastPrice.GetProperty("quantity").GetDecimal());
        Assert.Equal(90m, lastPrice.GetProperty("baseRate").GetDecimal());
        Assert.Equal(180m, lastPrice.GetProperty("amount").GetDecimal());
        var priceHistoryProduct = Assert.Single(priceHistory.GetProperty("products").EnumerateArray());
        Assert.Equal(2m, priceHistoryProduct.GetProperty("stock").GetDecimal());
        Assert.Equal(160m, priceHistoryProduct.GetProperty("salePrice").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(priceHistoryPath)).StatusCode);
        var priceComparison = await owner.GetFromJsonAsync<JsonElement>(priceHistoryPath + "&compare=true");
        Assert.Single(priceComparison.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, directReturnPath, directReturnRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, directReturnPath, directReturnRequest with {
            requestKey = "direct-box-return-excess-001", expectedReturned = 1m
        })).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var balance = await db.RetailStockBalances.SingleAsync(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.ProductId == directProduct);
            Assert.Equal(2m, balance.Quantity);
            Assert.Equal(163.33m, balance.InventoryValue);
            var movement = await db.RetailStockMovements.SingleAsync(x => x.BusinessId == businessId &&
                x.SourceType == "PurchaseReturn" && x.SourceId == directBoxReturnId);
            Assert.Equal(-10m, movement.QuantityChange);
            Assert.Equal(-816.67m, movement.MovementValue);
        }
        var afterBoxReturn = await owner.GetFromJsonAsync<JsonElement>(directReceiptPath + "/supplier-account");
        Assert.Equal(680m, afterBoxReturn.GetProperty("outstanding").GetDecimal());
        var boxCredit = Assert.Single(afterBoxReturn.GetProperty("returns").EnumerateArray());
        Assert.Equal(800m, boxCredit.GetProperty("expectedCredit").GetDecimal());
        var boxCreditRequest = new { kind = "CreditNote", amount = 800m, reference = "DIRECT-CN-001",
            requestKey = "direct-box-credit-test-001", purchaseReturnId = directBoxReturnId, expectedOutstanding = 680m, confirmed = true };
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, directReceiptPath + "/supplier-account", boxCreditRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, directReceiptPath + "/supplier-account", boxCreditRequest)).StatusCode);
        Assert.Equal(-120m, (await owner.GetFromJsonAsync<JsonElement>(directReceiptPath + "/supplier-account"))
            .GetProperty("outstanding").GetDecimal());

        var comparisonSupplierId = await CreateId(owner, $"/api/businesses/{businessId}/suppliers",
            new { name = "Comparison supplier", phone = "9999999987", email = "" });
        // A later draft is not a purchase price and must never replace the posted history.
        var comparisonOrder = new {
            locationId, supplierId = comparisonSupplierId, requestKey = "comparison-posted-order-001",
            lines = new[] { new { productId = directProduct, quantity = 1m, unitCost = 640m,
                unitId = (long?)directBox, expectedFactor = (decimal?)8m } },
            directInvoice = new { reference = "COMPARE-INV-001", paidAmount = 0m, paymentReference = "", confirmed = true }
        };
        await CreateId(owner, orders, comparisonOrder);
        await CreateId(owner, orders, new {
            locationId, supplierId = comparisonSupplierId, requestKey = "comparison-unposted-draft-001",
            lines = new[] { new { productId = directProduct, quantity = 1m, unitCost = 1m } }
        });
        var allPriceRows = (await owner.GetFromJsonAsync<JsonElement>(priceHistoryPath + "&compare=true"))
            .GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, allPriceRows.Length);
        var comparisonRow = allPriceRows.Single(x => x.GetProperty("supplierId").GetInt64() == comparisonSupplierId);
        Assert.Equal(80m, comparisonRow.GetProperty("baseRate").GetDecimal());
        Assert.Equal(640m, comparisonRow.GetProperty("amount").GetDecimal());
        Assert.Equal(8m, comparisonRow.GetProperty("factor").GetDecimal());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var subscription = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == businessId);
            subscription.TrialEndsAtUtc = DateTime.UtcNow.AddMinutes(-2);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Put(owner, printPath, new {
                desired.paperSize, desired.showTime, desired.showUnitPrice,
                desired.showCashReceived, desired.showChange, desired.showFooter,
                desired.footerText, expectedRevision = 1, desired.reason
            })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(printPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(owner, settingsPath, new {
            cashSalesEnabled = false, creditSalesEnabled = false, expectedRevision = 2,
            reason = "Expired business cannot change payment settings"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(settingsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Send(owner, orders, valid)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(orders)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(cashier, sales,
            cashSale with { requestKey = "cash-expired-trial-001" })).StatusCode);
        var receiptPath = $"{sales}/receipt?locationId={locationId}&requestKey={cashSale.requestKey}";
        Assert.Equal(HttpStatusCode.OK, (await cashier.GetAsync(receiptPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(receiptPath)).StatusCode);
    }

    private static async Task Register(HttpClient client, string email)
    {
        Assert.Equal(HttpStatusCode.OK,
            (await Send(client, "/api/auth/register",
                new { email, password = "TestPassword123!" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await Send(client, "/api/auth/login",
                new { email, password = "TestPassword123!" })).StatusCode);
    }

    private static async Task<long> CreateId(HttpClient client, string path, object body)
    {
        var response = await Send(client, path, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("id").GetInt64();
    }

    private static async Task<HttpResponseMessage> Put(HttpClient client,
        string path, object body)
    {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Put, path)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString()!);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client,
        string path, object body)
    {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString()!);
        return await client.SendAsync(request);
    }
}
