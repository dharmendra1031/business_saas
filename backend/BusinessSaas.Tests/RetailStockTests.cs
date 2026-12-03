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

public sealed class RetailStockTests
{
    [Fact]
    public async Task Opening_posts_once_and_preserves_tenant_location_and_ledger()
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

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await owner.GetAsync("/api/businesses/1/stock/locations/1")).StatusCode);

        await Register(owner, "stock-owner@example.test");
        await Register(other, "stock-other@example.test");
        await Register(manager, "stock-manager@example.test");
        await Register(cashier, "stock-cashier@example.test");

        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner, "Stock Shop", "stock-owner-20261112");
        var otherBusinessId = await BusinessFixtures.SeedAsync(factory.Services, other, "Other Stock Shop", "stock-other-20261112");

        var category = await CreateId(owner, $"/api/businesses/{businessId}/categories",
            new { name = "Beverages" });
        var unit = await CreateId(owner, $"/api/businesses/{businessId}/units",
            new { code = "PCS", name = "Pieces" });
        var product = await CreateId(owner, $"/api/businesses/{businessId}/products",
            new { name = "Water bottle", sku = "STOCK-100", categoryId = category, unitId = unit,
                salePrice = 20m, taxClassification = "", isActive = true });
        var foreignCategory = await CreateId(other, $"/api/businesses/{otherBusinessId}/categories",
            new { name = "Foreign Category" });
        var foreignUnit = await CreateId(other, $"/api/businesses/{otherBusinessId}/units",
            new { code = "EA", name = "Each" });
        var foreignProduct = await CreateId(other, $"/api/businesses/{otherBusinessId}/products",
            new { name = "Foreign product", sku = "OTHER-100", categoryId = foreignCategory,
                unitId = foreignUnit, salePrice = 1m, taxClassification = "" });

        long locationId;
        long secondLocationId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            locationId = await db.BusinessLocations.Where(x => x.BusinessId == businessId)
                .Select(x => x.Id).SingleAsync();

            var second = new BusinessLocation
            {
                BusinessId = businessId, Code = "BR-2", Name = "Second Branch", IsPrimary = false
            };
            db.BusinessLocations.Add(second);
            var managerId = await db.Users.Where(x => x.Email == "stock-manager@example.test")
                .Select(x => x.Id).SingleAsync();
            var cashierId = await db.Users.Where(x => x.Email == "stock-cashier@example.test")
                .Select(x => x.Id).SingleAsync();
            db.BusinessUsers.AddRange(
                new BusinessUser { BusinessId = businessId, UserId = managerId, RoleCode = "Manager" },
                new BusinessUser { BusinessId = businessId, UserId = cashierId, RoleCode = "Cashier" });
            await db.SaveChangesAsync();
            await BusinessFixtures.AssignPrimaryStaffLocationsAsync(db);
            secondLocationId = second.Id;
        }

        var path = $"/api/businesses/{businessId}/stock/locations/{locationId}";
        var opening = path + "/opening";

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await manager.GetAsync($"/api/businesses/{businessId}/stock/locations/{secondLocationId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await owner.GetAsync($"/api/businesses/{businessId}/stock/locations/{secondLocationId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(other, HttpMethod.Post, opening, new { productId = product, quantity = 5m })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(owner, HttpMethod.Post, opening, new { productId = foreignProduct, quantity = 5m })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(cashier, HttpMethod.Post, opening, new { productId = product, quantity = 5m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(owner, HttpMethod.Post, opening, new { productId = product, quantity = -1m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(owner, HttpMethod.Post, opening, new { productId = product, quantity = 3.1234m })).StatusCode);

        var posted = await Send(manager, HttpMethod.Post, opening,
            new { productId = product, quantity = 12.125m });
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        var movement = await posted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(12.125m, movement.GetProperty("balanceAfter").GetDecimal());

        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(owner, HttpMethod.Post, opening, new { productId = product, quantity = 99m })).StatusCode);

        var stock = await owner.GetFromJsonAsync<JsonElement>(path + "?page=1&search=stock-100");
        Assert.Equal(1, stock.GetProperty("total").GetInt32());
        Assert.True(stock.GetProperty("items")[0].GetProperty("hasStockRecord").GetBoolean());
        Assert.Equal(12.125m, stock.GetProperty("items")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal("PCS", stock.GetProperty("items")[0].GetProperty("unitCode").GetString());

        var lookup = $"/api/businesses/{businessId}/products?code=STOCK-100&status=active&locationId=";
        var primaryLookup = await manager.GetFromJsonAsync<JsonElement>(lookup + locationId);
        Assert.Equal(1, primaryLookup.GetProperty("total").GetInt32());
        Assert.Equal(12.125m, primaryLookup.GetProperty("items")[0].GetProperty("availableStock").GetDecimal());
        var secondaryLookup = await owner.GetFromJsonAsync<JsonElement>(lookup + secondLocationId);
        Assert.Equal(0m, secondaryLookup.GetProperty("items")[0].GetProperty("availableStock").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(lookup + secondLocationId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(lookup + locationId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(lookup + locationId)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync(lookup + "0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(lookup + "0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(lookup + "0")).StatusCode);
        var noLocation = await owner.GetFromJsonAsync<JsonElement>($"/api/businesses/{businessId}/products?code=STOCK-100");
        Assert.Equal(JsonValueKind.Null, noLocation.GetProperty("items")[0].GetProperty("availableStock").ValueKind);

        var history = await owner.GetFromJsonAsync<JsonElement>(
            path + $"/movements?productId={product}&page=1");
        Assert.Equal(1, history.GetProperty("total").GetInt32());
        Assert.Equal("Opening", history.GetProperty("items")[0].GetProperty("sourceType").GetString());
        Assert.Equal(12.125m, history.GetProperty("items")[0].GetProperty("quantityChange").GetDecimal());
        Assert.Equal("PCS", history.GetProperty("items")[0].GetProperty("unitCode").GetString());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.RetailStockBalances.CountAsync(x =>
                x.BusinessId == businessId && x.ProductId == product));
            Assert.Equal(1, await db.RetailStockMovements.CountAsync(x =>
                x.BusinessId == businessId && x.ProductId == product));
        }

        var adjustments = path + "/adjustments";
        var adjustRequest = new
        {
            productId = product,
            systemQuantity = 12.125m,
            countedQuantity = 10m,
            reason = "Damage",
            remarks = "Physical damage confirmed"
        };

        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(other, HttpMethod.Post, adjustments, adjustRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(cashier, HttpMethod.Post, adjustments, adjustRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(owner, HttpMethod.Post, adjustments,
                new { productId = foreignProduct, systemQuantity = 12.125m,
                    countedQuantity = 10m, reason = "Damage" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(owner, HttpMethod.Post, adjustments,
                new { productId = product, systemQuantity = 99m,
                    countedQuantity = 10m, reason = "Damage" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(owner, HttpMethod.Post, adjustments,
                new { productId = product, systemQuantity = 12.125m,
                    countedQuantity = -1m, reason = "Damage" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(owner, HttpMethod.Post, adjustments,
                new { productId = product, systemQuantity = 12.125m,
                    countedQuantity = 10m, reason = "Unknown Reason" })).StatusCode);

        var submitted = await Send(manager, HttpMethod.Post, adjustments, adjustRequest);
        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        var adjustmentId = (await submitted.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        Assert.True(adjustmentId > 0);
        var submittedRetry = await Send(manager, HttpMethod.Post, adjustments, adjustRequest);
        Assert.Equal(HttpStatusCode.OK, submittedRetry.StatusCode);
        Assert.Equal(adjustmentId, (await submittedRetry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());

        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(manager, HttpMethod.Post, adjustments + "/" + adjustmentId + "/review",
                new { approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(manager, HttpMethod.Post, adjustments + "/" + adjustmentId + "/post",
                new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(owner, HttpMethod.Post, adjustments + "/" + adjustmentId + "/post",
                new { })).StatusCode);

        var rejection = await Send(owner, HttpMethod.Post, adjustments,
            new { productId = product, systemQuantity = 12.125m,
                countedQuantity = 8m, reason = "Loss" });
        Assert.Equal(HttpStatusCode.Created, rejection.StatusCode);
        var rejectedId = (await rejection.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(owner, HttpMethod.Post, adjustments + "/" + rejectedId + "/review",
                new { approve = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Send(owner, HttpMethod.Post, adjustments + "/" + rejectedId + "/review",
                new { approve = false, remarks = "Count was not verified" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(owner, HttpMethod.Post, adjustments + "/" + rejectedId + "/post",
                new { })).StatusCode);

        var beforeApproval = await owner.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(12.125m, beforeApproval.GetProperty("items")[0]
            .GetProperty("quantity").GetDecimal());

        Assert.Equal(HttpStatusCode.OK,
            (await Send(owner, HttpMethod.Post, adjustments + "/" + adjustmentId + "/review",
                new { approve = true, remarks = "Count verified" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(owner, HttpMethod.Post, adjustments + "/" + adjustmentId + "/review",
                new { approve = true })).StatusCode);
        var approvedRetry = await Send(manager, HttpMethod.Post, adjustments, adjustRequest);
        Assert.Equal(HttpStatusCode.OK, approvedRetry.StatusCode);
        Assert.Equal(adjustmentId, (await approvedRetry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());

        Assert.Equal(HttpStatusCode.OK,
            (await Send(owner, HttpMethod.Post, adjustments + "/" + adjustmentId + "/post",
                new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Send(owner, HttpMethod.Post, adjustments + "/" + adjustmentId + "/post",
                new { })).StatusCode);

        var afterPosting = await owner.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(10m, afterPosting.GetProperty("items")[0]
            .GetProperty("quantity").GetDecimal());

        // Two approved vouchers against the same saved balance cannot both post.
        var stale = await Send(owner, HttpMethod.Post, adjustments,
            new { productId = product, systemQuantity = 10m,
                countedQuantity = 7m, reason = "Physical Count" });
        var fresh = await Send(owner, HttpMethod.Post, adjustments,
            new { productId = product, systemQuantity = 10m,
                countedQuantity = 8m, reason = "Physical Count" });
        Assert.Equal(HttpStatusCode.Created, stale.StatusCode);
        Assert.Equal(HttpStatusCode.Created, fresh.StatusCode);
        var staleId = (await stale.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        var freshId = (await fresh.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        foreach (var id in new[] { staleId, freshId })
            Assert.Equal(HttpStatusCode.OK,
                (await Send(owner, HttpMethod.Post, adjustments + "/" + id + "/review",
                    new { approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Send(owner, HttpMethod.Post, adjustments + "/" + freshId + "/post",
                new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(owner, HttpMethod.Post, adjustments + "/" + staleId + "/post",
                new { })).StatusCode);

        var adjustmentsPage = await manager.GetFromJsonAsync<JsonElement>(adjustments + "?page=1");
        Assert.Equal(4, adjustmentsPage.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.GetAsync(adjustments)).StatusCode);

        var finalStock = await owner.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(8m, finalStock.GetProperty("items")[0]
            .GetProperty("quantity").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(3, await db.RetailStockMovements.CountAsync(x =>
                x.BusinessId == businessId && x.ProductId == product));
            Assert.Equal(2, await db.RetailStockAdjustments.CountAsync(x =>
                x.BusinessId == businessId && x.Status == "Posted"));
            Assert.Equal(1, await db.RetailStockAdjustments.CountAsync(x =>
                x.BusinessId == businessId && x.Status == "Rejected"));
            Assert.Equal(1, await db.RetailStockAdjustments.CountAsync(x =>
                x.BusinessId == businessId && x.Status == "Approved"));
        }

        var transfers = $"/api/businesses/{businessId}/stock/transfers";
        var transferRequest = new { fromLocationId = locationId, toLocationId = secondLocationId,
            reason = "Replenish branch", requestKey = "stock-transfer-test-001", dispatchNow = false,
            lines = new[] { new { productId = product, quantity = 1m } } };
        Assert.Equal(HttpStatusCode.NotFound, (await Send(cashier, HttpMethod.Post, transfers, transferRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, HttpMethod.Post, transfers, transferRequest)).StatusCode);
        var draftBalance = (await owner.GetFromJsonAsync<JsonElement>(path + "?search=stock-100")).GetProperty("items")[0].GetProperty("quantity").GetDecimal();
        var savedDraft = await Send(manager, HttpMethod.Post, transfers, new {
            fromLocationId = locationId, toLocationId = secondLocationId, reason = "Save draft before submission",
            requestKey = "stock-transfer-draft-001", saveDraft = true,
            lines = new[] { new { productId = product, quantity = 1m } }
        });
        Assert.Equal(HttpStatusCode.OK, savedDraft.StatusCode);
        var draftBody = await savedDraft.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Draft", draftBody.GetProperty("status").GetString());
        var draftId = draftBody.GetProperty("id").GetInt64();
        var draftPath = transfers + "/" + draftId;
        // Reproduce the former nested AsNoTracking query shape on the actual SQLite provider.
        // Tracking is a query-wide EF Core setting, not just a setting on the location subquery.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var locations = db.BusinessLocations.AsNoTracking().Where(x => x.BusinessId == businessId);
            var query = db.RetailStockTransfers.Where(x => x.BusinessId == businessId &&
                locations.Any(l => l.Id == x.FromLocationId || l.Id == x.ToLocationId));
            var untracked = await query.SingleAsync(x => x.Id == draftId);
            Assert.Equal(EntityState.Detached, db.Entry(untracked).State);
            var tracked = await query.AsTracking().SingleAsync(x => x.Id == draftId);
            Assert.Equal(EntityState.Unchanged, db.Entry(tracked).State);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, HttpMethod.Post, draftPath + "/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, HttpMethod.Post, draftPath + "/dispatch", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, HttpMethod.Post, draftPath + "/submit", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(manager, HttpMethod.Post, draftPath + "/submit", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(manager, HttpMethod.Post, draftPath + "/submit", new { })).StatusCode);
        Assert.Equal("Requested", (await owner.GetFromJsonAsync<JsonElement>(draftPath)).GetProperty("transfer").GetProperty("status").GetString());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal("Requested", await db.RetailStockTransfers.Where(x => x.BusinessId == businessId && x.Id == draftId)
                .Select(x => x.Status).SingleAsync());
        }
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, HttpMethod.Post, draftPath + "/cancel", new { })).StatusCode);
        Assert.Equal(draftBalance, (await owner.GetFromJsonAsync<JsonElement>(path + "?search=stock-100")).GetProperty("items")[0].GetProperty("quantity").GetDecimal());
        var requested = await Send(manager, HttpMethod.Post, transfers, transferRequest);
        Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        var transferId = (await requested.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var transferPath = transfers + "/" + transferId;
        Assert.Equal(HttpStatusCode.NotFound, (await Send(manager, HttpMethod.Post, transferPath + "/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, HttpMethod.Post, transferPath + "/approve", new { })).StatusCode);
        var beforeTransfer = (await owner.GetFromJsonAsync<JsonElement>(path + "?search=stock-100")).GetProperty("items")[0].GetProperty("quantity").GetDecimal();
        Assert.Equal(HttpStatusCode.OK, (await Send(manager, HttpMethod.Post, transferPath + "/dispatch", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(manager, HttpMethod.Post, transferPath + "/dispatch", new { })).StatusCode);
        var inTransit = await owner.GetFromJsonAsync<JsonElement>(transferPath);
        var transferLineId = inTransit.GetProperty("lines")[0].GetProperty("id").GetInt64();
        Assert.Equal(1m, inTransit.GetProperty("lines")[0].GetProperty("remaining").GetDecimal());
        var received = new { lineId = transferLineId, quantity = 0.5m, kind = "Received", reason = "",
            expectedRemaining = 1m, requestKey = "stock-transfer-receive-001" };
        Assert.Equal(HttpStatusCode.NotFound, (await Send(manager, HttpMethod.Post, transferPath + "/receive", received)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, HttpMethod.Post, transferPath + "/receive", received)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, HttpMethod.Post, transferPath + "/receive", received)).StatusCode);
        var partial = await owner.GetFromJsonAsync<JsonElement>(transferPath);
        Assert.Equal(0.5m, partial.GetProperty("lines")[0].GetProperty("remaining").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, HttpMethod.Post, transferPath + "/receive",
            received with { requestKey = "stock-transfer-receive-over", quantity = 1m, expectedRemaining = 0.5m })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, HttpMethod.Post, transferPath + "/receive",
            received with { requestKey = "stock-transfer-receive-002", expectedRemaining = 0.5m })).StatusCode);
        var completed = await owner.GetFromJsonAsync<JsonElement>(transferPath);
        Assert.Equal("Completed", completed.GetProperty("transfer").GetProperty("status").GetString());
        Assert.Equal(0m, completed.GetProperty("lines")[0].GetProperty("remaining").GetDecimal());
        Assert.Equal(beforeTransfer - 1m, (await owner.GetFromJsonAsync<JsonElement>(path + "?search=stock-100")).GetProperty("items")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal(1m, (await owner.GetFromJsonAsync<JsonElement>($"/api/businesses/{businessId}/stock/locations/{secondLocationId}?search=stock-100")).GetProperty("items")[0].GetProperty("quantity").GetDecimal());

        var bulkProduct = await CreateId(owner, $"/api/businesses/{businessId}/products",
            new { name = "ZZ Bulk opening test", sku = "STOCK-BULK", categoryId = category, unitId = unit, salePrice = 30m, taxClassification = "" });
        var otherBulkProduct = await CreateId(owner, $"/api/businesses/{businessId}/products",
            new { name = "ZZ Bulk opening second", sku = "STOCK-BULK-2", categoryId = category, unitId = unit, salePrice = 30m, taxClassification = "" });
        var secondPath = $"/api/businesses/{businessId}/stock/locations/{secondLocationId}";
        var bulkPath = secondPath + "/opening/bulk";
        var bulkPayload = new { items = new[] {
            new { productId = otherBulkProduct, quantity = 2.125m, openingUnitCost = 4.20m },
            new { productId = bulkProduct, quantity = 3m, openingUnitCost = 10m }
        }};
        Assert.Equal(HttpStatusCode.NotFound, (await Send(manager, HttpMethod.Post, bulkPath, bulkPayload)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, HttpMethod.Post, bulkPath, bulkPayload)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(cashier, HttpMethod.Post, bulkPath, bulkPayload)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(owner, HttpMethod.Post, bulkPath,
            new { items = new[] { new { productId = bulkProduct, quantity = 1m, openingUnitCost = -1m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(owner, HttpMethod.Post, bulkPath,
            new { items = new[] { new { productId = bulkProduct, quantity = 3m, openingUnitCost = 10m },
                new { productId = foreignProduct, quantity = 1m, openingUnitCost = 1m } } })).StatusCode);
        var uninitialized = await owner.GetFromJsonAsync<JsonElement>(secondPath + "?openingOnly=true&search=STOCK-BULK");
        Assert.Equal(2, uninitialized.GetProperty("total").GetInt32());
        var bulkPosted = await Send(owner, HttpMethod.Post, bulkPath, bulkPayload);
        Assert.Equal(HttpStatusCode.OK, bulkPosted.StatusCode);
        var bulkBody = await bulkPosted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, bulkBody.GetProperty("created").GetInt32());
        Assert.Equal(38.93m, bulkBody.GetProperty("totalOpeningValue").GetDecimal());
        var bulkReplay = await Send(owner, HttpMethod.Post, bulkPath, bulkPayload);
        Assert.Equal(HttpStatusCode.OK, bulkReplay.StatusCode);
        Assert.Equal(0, (await bulkReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("created").GetInt32());
        var bulkHistory = await owner.GetFromJsonAsync<JsonElement>(secondPath + $"/movements?productId={bulkProduct}");
        Assert.Equal(1, bulkHistory.GetProperty("total").GetInt32());
        Assert.Equal(10m, bulkHistory.GetProperty("items")[0].GetProperty("openingUnitCost").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, HttpMethod.Post, bulkPath,
            new { items = new[] { new { productId = bulkProduct, quantity = 3m, openingUnitCost = 99m } } })).StatusCode);

        // Known cost transfer: source 3 @ 10, destination already 2 @ 20.
        var mainOpening = await Send(owner, HttpMethod.Post, opening,
            new { productId = bulkProduct, quantity = 2m, openingUnitCost = 20m });
        Assert.Equal(HttpStatusCode.Created, mainOpening.StatusCode);
        var valuedTransfer = await Send(owner, HttpMethod.Post, transfers, new {
            fromLocationId = secondLocationId, toLocationId = locationId, reason = "Valued transfer",
            requestKey = "stock-valued-transfer-001", dispatchNow = true,
            lines = new[] { new { productId = bulkProduct, quantity = 2m } }
        });
        Assert.Equal(HttpStatusCode.OK, valuedTransfer.StatusCode);
        var valuedId = (await valuedTransfer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var valuedPath = transfers + "/" + valuedId;
        var valuedDetail = await owner.GetFromJsonAsync<JsonElement>(valuedPath);
        var valuedLine = valuedDetail.GetProperty("lines")[0];
        Assert.Equal(20m, valuedLine.GetProperty("dispatchedValue").GetDecimal());
        Assert.Equal(20m, valuedLine.GetProperty("remainingValue").GetDecimal());
        var valuedLineId = valuedLine.GetProperty("id").GetInt64();
        var valuedReceive = new { lineId = valuedLineId, quantity = 0.75m, kind = "Received", reason = "",
            expectedRemaining = 2m, requestKey = "stock-valued-receive-001" };
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, HttpMethod.Post, valuedPath + "/receive", valuedReceive)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, HttpMethod.Post, valuedPath + "/receive", valuedReceive)).StatusCode);
        var afterPartial = await owner.GetFromJsonAsync<JsonElement>(valuedPath);
        Assert.Equal(12.50m, afterPartial.GetProperty("lines")[0].GetProperty("remainingValue").GetDecimal());
        Assert.Equal(7.50m, afterPartial.GetProperty("history")[0].GetProperty("allocatedValue").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, HttpMethod.Post, valuedPath + "/receive",
            valuedReceive with { quantity = 0.5m, kind = "Returned", reason = "Physically returned", expectedRemaining = 1.25m, requestKey = "stock-valued-return-002" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, HttpMethod.Post, valuedPath + "/receive",
            valuedReceive with { quantity = 0.75m, kind = "Damaged", reason = "Damaged goods", expectedRemaining = 0.75m, requestKey = "stock-valued-damage-003" })).StatusCode);
        var valuedDone = await owner.GetFromJsonAsync<JsonElement>(valuedPath);
        Assert.Equal("Completed", valuedDone.GetProperty("transfer").GetProperty("status").GetString());
        Assert.Equal(0m, valuedDone.GetProperty("lines")[0].GetProperty("remainingValue").GetDecimal());
        var costSource = await owner.GetFromJsonAsync<JsonElement>(secondPath + "?search=STOCK-BULK");
        var costDestination = await owner.GetFromJsonAsync<JsonElement>(path + "?search=STOCK-BULK");
        var sourceBalance = costSource.GetProperty("items").EnumerateArray().Single(v => v.GetProperty("id").GetInt64() == bulkProduct);
        var destBalance = costDestination.GetProperty("items").EnumerateArray().Single(v => v.GetProperty("id").GetInt64() == bulkProduct);
        Assert.Equal(15m, sourceBalance.GetProperty("inventoryValue").GetDecimal());
        Assert.Equal(47.50m, destBalance.GetProperty("inventoryValue").GetDecimal());
        Assert.Equal(2.75m, destBalance.GetProperty("quantity").GetDecimal());
        Assert.Equal(70m, sourceBalance.GetProperty("inventoryValue").GetDecimal() +
            destBalance.GetProperty("inventoryValue").GetDecimal() +
            valuedDone.GetProperty("history").EnumerateArray().Single(v => v.GetProperty("kind").GetString() == "Damaged").GetProperty("allocatedValue").GetDecimal());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var subscription = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == businessId);
            subscription.TrialEndsAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Send(owner, HttpMethod.Post,
                $"/api/businesses/{businessId}/stock/locations/{secondLocationId}/opening",
                new { productId = product, quantity = 1m })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Send(owner, HttpMethod.Post, adjustments + "/" + adjustmentId + "/post", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Send(manager, HttpMethod.Post, adjustments + "/" + adjustmentId + "/review",
                new { approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(other, HttpMethod.Post, adjustments + "/" + adjustmentId + "/post", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(path)).StatusCode);
    }

    private static async Task Register(HttpClient client, string email)
    {
        Assert.Equal(HttpStatusCode.OK,
            (await Send(client, HttpMethod.Post, "/api/auth/register",
                new { email, password = "TestPassword123!" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await Send(client, HttpMethod.Post, "/api/auth/login",
                new { email, password = "TestPassword123!" })).StatusCode);
    }

    private static async Task<long> CreateId(HttpClient client, string path, object body)
    {
        var response = await Send(client, HttpMethod.Post, path, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client,
        HttpMethod method, string path, object body)
    {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString()!);
        return await client.SendAsync(request);
    }
}
