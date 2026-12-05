using System.Data;
using System.Net;
using System.Security.Claims;
using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

public static class RetailPurchaseEndpoints
{
    private const int PageSize = 20;
    private const decimal MaxQuantity = 9999999.999m;
    private const decimal MaxCost = 99999999.99m;

    public static void MapRetailPurchaseEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/businesses/{businessId:long}/purchase-orders")
            .RequireAuthorization();

        app.MapGet("/api/businesses/{businessId:long}/purchase-price-history", ReadPriceHistory)
            .RequireAuthorization();
        group.MapGet("/{orderId:long}/receivings/{receivingId:long}/supplier-account", RetailSupplierAccounts.ReadReceiving);
        group.MapPost("/{orderId:long}/receivings/{receivingId:long}/supplier-account", RetailSupplierAccounts.Post);
        group.MapGet("/{orderId:long}/receivings/{receivingId:long}/returns", RetailPurchaseReturns.Read);
        group.MapPost("/{orderId:long}/receivings/{receivingId:long}/returns", RetailPurchaseReturns.Post);

        group.MapGet("", async (long businessId, int? page, bool? draftOnly,
            ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken) =>
        {
            var role = await RetailMasterEndpoints.ReadRole(db, user, businessId, cancellationToken);
            if (role is null) return Results.NotFound();
            var currentPage = page ?? 1;
            if (currentPage is < 1 or > 100000)
                return Results.BadRequest(new { message = "Invalid page." });

            var accessible = StaffLocationAccess.Locations(db, businessId, user);
            var query = from order in db.RetailPurchaseOrders.AsNoTracking()
                        join supplier in db.RetailSuppliers.AsNoTracking()
                            on order.SupplierId equals supplier.Id
                        join location in db.BusinessLocations.AsNoTracking()
                            on order.LocationId equals location.Id
                        where order.BusinessId == businessId && (draftOnly != true || order.Status == "Draft") &&
                              supplier.BusinessId == businessId &&
                              location.BusinessId == businessId &&
                              accessible.Any(x => x.Id == location.Id)
                        select new
                        {
                            order.Id,
                            order.LocationId,
                            LocationName = location.Name,
                            order.SupplierId,
                            SupplierName = supplier.Name,
                            order.Status,
                            order.CreatedAtUtc,
                            order.ApprovedAtUtc
                        };
            var total = await query.CountAsync(cancellationToken);
            var items = await query.OrderByDescending(x => x.Id)
                .Skip((currentPage - 1) * PageSize).Take(PageSize).ToListAsync(cancellationToken);
            return Results.Ok(new { items, total, page = currentPage, pageSize = PageSize });
        });

        group.MapPost("", async (long businessId, CreateOrder request,
            ClaimsPrincipal user, AppDbContext db, IWebHostEnvironment environment, IConfiguration config) =>
        {
            var denied = await RetailStockEndpoints.CheckLocation(db, user,
                businessId, request.LocationId, true);
            if (denied is not null) return denied;

            if (request.SupplierId <= 0 || request.Lines is null ||
                request.Lines.Count is < 1 or > 50 || request.Lines.Any(x => x is null) ||
                request.Lines.Select(x => (x.ProductId, x.UnitId)).Distinct().Count() != request.Lines.Count ||
                request.Lines.Any(x => x.ProductId <= 0 || !ValidQuantity(x.Quantity) ||
                    !ValidCost(x.UnitCost) || !ValidSalePriceProposal(x) || x.UnitId is <= 0 ||
                    x.ExpectedBaseUnitCode is { Length: < 1 or > 12 } ||
                    (x.UnitId is null) != (x.ExpectedFactor is null) ||
                    x.ExpectedFactor is < 0.001m or > 9999999.999m ||
                    x.ExpectedFactor.HasValue && decimal.Round(x.ExpectedFactor.Value, 3) != x.ExpectedFactor.Value))
                return Results.BadRequest(new { message = "Enter 1–50 distinct product/unit lines with valid quantities, costs and selling prices." });
            if (request.Lines.GroupBy(x => x.ProductId).Any(g =>
                g.Select(x => (x.ExpectedSalePrice, x.ProposedSalePrice)).Distinct().Count() != 1))
                return Results.BadRequest(new { message = "Use one base-unit selling price per product, including alternate purchase units." });

            var requestKey = request.RequestKey?.Trim() ?? "";
            if (requestKey.Length is < 12 or > 80)
                return Results.BadRequest(new { message = "Request key must be 12–80 characters." });

            var direct = request.DirectInvoice;
            var invoiceReference = direct?.Reference?.Trim().ToUpperInvariant() ?? "";
            var paymentReference = direct?.PaymentReference?.Trim().ToUpperInvariant() ?? "";
            var total = request.Lines.Sum(x => StockPosting.RoundValue(x.Quantity * x.UnitCost));
            if (direct is not null)
            {
                denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, true,
                    locationId: request.LocationId, ownerOnly: true);
                if (denied is not null) return denied;
                if (!direct.Confirmed || invoiceReference.Length is < 1 or > 120 ||
                    total is <= 0 or > 999999999999.99m ||
                    direct.PaidAmount < 0 || direct.PaidAmount > total ||
                    decimal.Round(direct.PaidAmount, 2) != direct.PaidAmount ||
                    (direct.PaidAmount > 0 ? paymentReference.Length is < 1 or > 120 : paymentReference.Length != 0))
                    return Results.BadRequest(new { message = "Verify invoice reference, total and any already settled payment." });
            }

            var userId = UserId(user);
            var previous = await db.RetailPurchaseOrders.AsNoTracking()
                .FirstOrDefaultAsync(x => x.BusinessId == businessId &&
                    x.CreatedByUserId == userId && x.CreationKey == requestKey);
            if (previous is not null)
                return previous.LocationId == request.LocationId &&
                    previous.SupplierId == request.SupplierId &&
                    await SameOrderLines(db, previous.Id, request.Lines) &&
                    await SameDirectPurchase(db, previous, direct, invoiceReference, paymentReference, total)
                    ? Results.Ok(new { previous.Id, previous.Status })
                    : Results.Conflict(new { message = "Request key is already used for a different purchase order." });

            if (direct is not null && !RetailModule.ReleaseEnabled(environment, config))
                return Results.Conflict(new { message = "Supplier financial posting is not released." });

            await using var transaction = await db.Database.BeginTransactionAsync(
                db.Database.IsSqlServer() && direct is null ? IsolationLevel.RepeatableRead : IsolationLevel.Serializable);
            try
            {
                if (!await db.RetailSuppliers.AsNoTracking().AnyAsync(x =>
                    x.Id == request.SupplierId && x.BusinessId == businessId && x.IsActive))
                    return Results.NotFound();
                if (direct is not null && await db.RetailSupplierDocuments.AnyAsync(x =>
                    x.BusinessId == businessId && x.SupplierId == request.SupplierId &&
                    ((x.Kind == "Invoice" && x.Reference == invoiceReference) ||
                     (direct.PaidAmount > 0 && x.Kind == "Payment" && x.Reference == paymentReference))))
                    return Results.Conflict(new { message = "Supplier invoice or payment reference already recorded." });
                var ids = request.Lines.Select(x => x.ProductId).Distinct().ToArray();
                var products = await db.RetailProducts.AsNoTracking()
                    .Where(x => x.BusinessId == businessId && x.IsActive && ids.Contains(x.Id))
                    .Include(x => x.Conversions).ToDictionaryAsync(x => x.Id);
                if (products.Count != ids.Length)
                    return Results.BadRequest(new { message = "Select active products from this business." });

                if (products.Values.Any(x => x.InventoryMode != "StockManaged"))
                    return Results.Conflict(new { code = "STOCK_MANAGEMENT_REQUIRED",
                        message = "Stock purchase orders require stock-managed products." });

                var baseUnitIds = products.Values.Select(x => x.UnitId).Distinct().ToArray();
                var baseUnits = await db.RetailUnits.AsNoTracking()
                    .Where(x => x.BusinessId == businessId && baseUnitIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.Code);
                var alternateIds = request.Lines.Where(x => x.UnitId.HasValue).Select(x => x.UnitId!.Value).Distinct().ToArray();
                var alternateUnits = await db.RetailUnits.AsNoTracking()
                    .Where(x => x.BusinessId == businessId && x.IsActive && alternateIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id);
                var orderLines = new List<RetailPurchaseOrderLine>();
                foreach (var line in request.Lines)
                {
                    var product = products[line.ProductId];
                    if (line.ExpectedSalePrice.HasValue && product.SalePrice != line.ExpectedSalePrice.Value)
                        return Results.Conflict(new { code = "PURCHASE_SALE_PRICE_CHANGED",
                            message = "Master selling price changed. Reload the product and review the proposed selling price." });
                    if (!baseUnits.TryGetValue(product.UnitId, out var baseCode) ||
                        line.ExpectedBaseUnitCode is not null && line.ExpectedBaseUnitCode != baseCode)
                        return Results.Conflict(new { message = "Base stock unit changed. Refresh the product and verify its quantity and cost." });
                    decimal? factor = null;
                    string? unitCode = null;
                    if (line.UnitId is long alternateId)
                    {
                        var conversion = product.Conversions.SingleOrDefault(x => x.UnitId == alternateId);
                        if (alternateId == product.UnitId || conversion is null ||
                            !alternateUnits.TryGetValue(alternateId, out var alternate))
                            return Results.BadRequest(new { message = "Select an active alternate unit configured for this product." });
                        if (conversion.Factor != line.ExpectedFactor)
                            return Results.Conflict(new { message = "Unit conversion changed. Refresh the product and verify its quantity and cost." });
                        factor = conversion.Factor;
                        unitCode = alternate.Code;
                    }
                    if (!StockPosting.ValidBaseQuantity(line.Quantity, factor ?? 1m))
                        return Results.BadRequest(new { message = "Converted stock quantity must be positive, within the stock limit and exact to three decimals." });
                    orderLines.Add(new RetailPurchaseOrderLine
                    {
                        ProductId = line.ProductId, OrderedQuantity = line.Quantity, UnitCost = line.UnitCost,
                        SelectedUnitId = line.UnitId, SelectedUnitCode = unitCode, ConversionFactor = factor,
                        ExpectedSalePrice = line.ExpectedSalePrice, ProposedSalePrice = line.ProposedSalePrice
                    });
                }

                var order = new RetailPurchaseOrder
                {
                    BusinessId = businessId,
                    LocationId = request.LocationId,
                    SupplierId = request.SupplierId,
                    CreatedByUserId = userId,
                    CreationKey = requestKey
                };
                db.RetailPurchaseOrders.Add(order);
                await db.SaveChangesAsync();
                foreach (var line in orderLines) line.PurchaseOrderId = order.Id;
                db.RetailPurchaseOrderLines.AddRange(orderLines);
                await db.SaveChangesAsync();
                if (direct is not null)
                {
                    var now = DateTime.UtcNow;
                    order.Status = "Closed";
                    order.ApprovedByUserId = userId;
                    order.ApprovedAtUtc = now;
                    var receipt = new RetailReceiving { BusinessId = businessId, PurchaseOrderId = order.Id,
                        CreatedByUserId = userId, PostedByUserId = userId, Status = "Posted",
                        PostedAtUtc = now, CreationKey = DirectReceiptKey(order.Id) };
                    db.RetailReceivings.Add(receipt);
                    await db.SaveChangesAsync();
                    var receiptLines = orderLines.ToDictionary(x => x.Id, x => new RetailReceivingLine {
                        ReceivingId = receipt.Id, PurchaseOrderLineId = x.Id, Quantity = x.OrderedQuantity });
                    db.RetailReceivingLines.AddRange(receiptLines.Values);
                    await db.SaveChangesAsync();
                    foreach (var line in orderLines.OrderBy(x => x.ProductId).ThenBy(x => x.SelectedUnitId))
                        if (await StockPosting.ApplyAsync(db, businessId, order.LocationId, line.ProductId,
                            line.OrderedQuantity * (line.ConversionFactor ?? 1m), "Receiving",
                            receiptLines[line.Id].Id, userId, incomingValue: StockPosting.RoundValue(line.OrderedQuantity * line.UnitCost)) is null)
                            return Results.Conflict(new { message = "Stock conflict. Purchase was not posted." });
                    await ApplyPurchaseSalePrices(db, businessId, orderLines.ToDictionary(x => x.Id),
                        receiptLines.Values, new Dictionary<long, decimal>());
                    var currency = await db.Businesses.Where(x => x.Id == businessId).Select(x => x.CurrencyCode).SingleAsync();
                    db.RetailSupplierDocuments.Add(new RetailSupplierDocument {
                        BusinessId = businessId, SupplierId = order.SupplierId, ReceivingId = receipt.Id,
                        ActorUserId = userId, Kind = "Invoice", CurrencyCode = currency, Amount = total,
                        Reference = invoiceReference, RequestKey = DirectReceiptKey(order.Id) + ":invoice" });
                    if (direct.PaidAmount > 0)
                        db.RetailSupplierDocuments.Add(new RetailSupplierDocument {
                            BusinessId = businessId, SupplierId = order.SupplierId, ReceivingId = receipt.Id,
                            ActorUserId = userId, Kind = "Payment", CurrencyCode = currency, Amount = direct.PaidAmount,
                            Reference = paymentReference, RequestKey = DirectReceiptKey(order.Id) + ":payment" });
                    await db.SaveChangesAsync();
                }
                await transaction.CommitAsync();
                return Results.Created($"/api/businesses/{businessId}/purchase-orders/{order.Id}",
                    new { order.Id, order.Status });
            }
            catch (DbUpdateException error) when (RetailModule.IsDuplicateKey(error))
            {
                await transaction.RollbackAsync();
                db.ChangeTracker.Clear();
                var existing = await db.RetailPurchaseOrders.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.BusinessId == businessId &&
                        x.CreatedByUserId == userId && x.CreationKey == requestKey);
                if (existing is not null && existing.LocationId == request.LocationId &&
                    existing.SupplierId == request.SupplierId &&
                    await SameOrderLines(db, existing.Id, request.Lines) &&
                    await SameDirectPurchase(db, existing, direct, invoiceReference, paymentReference, total))
                    return Results.Ok(new { existing.Id, existing.Status });

                return Results.Conflict(new { message = "Purchase order already exists or the request changed." });
            }
            catch (Exception error) when (StockPosting.IsSqlConflict(error))
            {
                return Results.Conflict(new { message = "Product or order is being updated. Retry the same purchase request." });
            }
        });

        group.MapGet("/{orderId:long}", async (long businessId, long orderId,
            ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken) =>
        {
            var order = await db.RetailPurchaseOrders.AsNoTracking().SingleOrDefaultAsync(x =>
                x.BusinessId == businessId && x.Id == orderId, cancellationToken);
            if (order is null) return Results.NotFound();

            var denied = await RetailStockEndpoints.CheckLocation(db, user,
                businessId, order.LocationId, false, cancellationToken);
            if (denied is not null) return denied;

            var lines = await (from line in db.RetailPurchaseOrderLines.AsNoTracking()
                               join product in db.RetailProducts.AsNoTracking()
                                   on line.ProductId equals product.Id
                               join unit in db.RetailUnits.AsNoTracking()
                                   on product.UnitId equals unit.Id
                               where line.PurchaseOrderId == orderId &&
                                     product.BusinessId == businessId && unit.BusinessId == businessId
                               orderby line.Id
                               select new
                               {
                                   line.Id, line.ProductId, product.Name, product.Sku,
                                   UnitCode = line.SelectedUnitCode ?? unit.Code,
                                   BaseUnitCode = unit.Code, line.SelectedUnitId,
                                   ConversionFactor = line.ConversionFactor ?? 1m,
                                   line.OrderedQuantity, line.UnitCost, product.SalePrice,
                                   line.ExpectedSalePrice, line.ProposedSalePrice
                               }).ToListAsync(cancellationToken);

            var received = await PostedQuantities(db, businessId, orderId, cancellationToken);
            var items = lines.Select(line => new
            {
                line.Id,
                line.ProductId,
                line.Name,
                line.Sku,
                line.UnitCode, line.BaseUnitCode, line.SelectedUnitId, line.ConversionFactor,
                BaseOrderedQuantity = line.OrderedQuantity * line.ConversionFactor,
                BaseReceivedQuantity = received.GetValueOrDefault(line.Id) * line.ConversionFactor,
                line.OrderedQuantity,
                line.UnitCost, line.SalePrice, line.ExpectedSalePrice, line.ProposedSalePrice,
                ReceivedQuantity = received.GetValueOrDefault(line.Id),
                RemainingQuantity = line.OrderedQuantity - received.GetValueOrDefault(line.Id)
            }).ToList();

            var receipts = await db.RetailReceivings.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.PurchaseOrderId == orderId)
                .OrderByDescending(x => x.Id)
                .Select(x => new { x.Id, x.Status, x.CreatedAtUtc, x.PostedAtUtc,
                    Lines = db.RetailReceivingLines.Where(l => l.ReceivingId == x.Id)
                        .OrderBy(l => l.Id).Select(l => new { l.PurchaseOrderLineId, l.Quantity,
                            l.PreviousSalePrice, l.ResultingSalePrice, l.SalePriceOutcome }).ToList() })
                .ToListAsync(cancellationToken);
            var validLineIds = lines.Select(line => line.Id).ToHashSet();
            if (receipts.Any(receipt => receipt.Lines.Any(line => !validLineIds.Contains(line.PurchaseOrderLineId))))
                return Results.Conflict(new { message = "Receiving lines require reconciliation." });

            return Results.Ok(new
            {
                order.Id, order.BusinessId, order.LocationId, order.SupplierId,
                order.Status, order.CreatedAtUtc, order.ApprovedAtUtc,
                Lines = items, Receivings = receipts
            });
        });

        group.MapPut("/{orderId:long}/draft", async (long businessId, long orderId, DraftEdit request,
            ClaimsPrincipal user, AppDbContext db) =>
        {
            if (request.Lines is null || request.Lines.Count is < 1 or > 50 ||
                request.Lines.Any(x => x is null || x.LineId <= 0 || !ValidQuantity(x.Quantity) ||
                    !ValidCost(x.UnitCost) || !ValidQuantity(x.ExpectedQuantity) || !ValidCost(x.ExpectedUnitCost)) ||
                request.Lines.Select(x => x.LineId).Distinct().Count() != request.Lines.Count)
                return Results.BadRequest(new { message = "Enter valid draft quantities and rates." });
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                var order = await db.RetailPurchaseOrders.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.BusinessId == businessId && x.Id == orderId);
                if (order is null) return Results.NotFound();
                var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, true,
                    locationId: order.LocationId, ownerOnly: true);
                if (denied is not null) return denied;
                if (order.Status != "Draft" || await db.RetailReceivings.AnyAsync(x =>
                    x.BusinessId == businessId && x.PurchaseOrderId == orderId))
                    return Results.Conflict(new { message = "Only an unreceived draft can be edited." });
                var lines = await db.RetailPurchaseOrderLines.Where(x => x.PurchaseOrderId == orderId)
                    .ToDictionaryAsync(x => x.Id);
                if (lines.Count != request.Lines.Count || request.Lines.Any(x => !lines.ContainsKey(x.LineId)))
                    return Results.Conflict(new { message = "Draft lines changed. Refresh before editing." });
                if (request.Lines.Any(x => !StockPosting.ValidBaseQuantity(x.Quantity, lines[x.LineId].ConversionFactor ?? 1m)))
                    return Results.BadRequest(new { message = "Quantity cannot be represented exactly in the base stock unit." });
                // A lost response can safely be retried without a second write.
                if (request.Lines.All(x => lines[x.LineId].OrderedQuantity == x.Quantity &&
                    lines[x.LineId].UnitCost == x.UnitCost))
                    return Results.Ok(new { id = orderId, status = "Draft" });
                if (request.Lines.Any(x => lines[x.LineId].OrderedQuantity != x.ExpectedQuantity ||
                    lines[x.LineId].UnitCost != x.ExpectedUnitCost))
                    return Results.Conflict(new { message = "Draft changed. Refresh before editing." });
                foreach (var item in request.Lines)
                {
                    lines[item.LineId].OrderedQuantity = item.Quantity;
                    lines[item.LineId].UnitCost = item.UnitCost;
                }
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                return Results.Ok(new { id = orderId, status = "Draft" });
            }
            catch (Exception error) when (StockPosting.IsSqlConflict(error))
            {
                return Results.Conflict(new { message = "Draft is being updated. Refresh and verify." });
            }
        });

        group.MapPost("/{orderId:long}/cancel", async (long businessId, long orderId,
            ClaimsPrincipal user, AppDbContext db) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                var order = await db.RetailPurchaseOrders.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.BusinessId == businessId && x.Id == orderId);
                if (order is null) return Results.NotFound();
                var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, true,
                    locationId: order.LocationId, ownerOnly: true);
                if (denied is not null) return denied;
                if (order.Status == "Cancelled") return Results.Ok(new { id = orderId, status = "Cancelled" });
                if (order.Status != "Draft" || await db.RetailReceivings.AnyAsync(x =>
                    x.BusinessId == businessId && x.PurchaseOrderId == orderId))
                    return Results.Conflict(new { message = "Only an unreceived draft can be cancelled." });
                var updated = await db.RetailPurchaseOrders.Where(x => x.Id == orderId &&
                    x.BusinessId == businessId && x.Status == "Draft")
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "Cancelled"));
                if (updated != 1) return Results.Conflict(new { message = "Draft changed. Refresh." });
                await transaction.CommitAsync();
                return Results.Ok(new { id = orderId, status = "Cancelled" });
            }
            catch (Exception error) when (StockPosting.IsSqlConflict(error))
            {
                return Results.Conflict(new { message = "Draft is being updated. Refresh and verify." });
            }
        });

        group.MapPost("/{orderId:long}/approve", async (long businessId, long orderId,
            ClaimsPrincipal user, AppDbContext db) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
            var order = await db.RetailPurchaseOrders.AsNoTracking().SingleOrDefaultAsync(x =>
                x.BusinessId == businessId && x.Id == orderId);
            if (order is null) return Results.NotFound();
            var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, true,
                locationId: order.LocationId, ownerOnly: true);
            if (denied is not null) return denied;

            if (!await db.RetailSuppliers.AsNoTracking().AnyAsync(x =>
                    x.Id == order.SupplierId && x.BusinessId == businessId && x.IsActive))
                return Results.Conflict(new { message = "Supplier is no longer active." });

            var productIds = await db.RetailPurchaseOrderLines.AsNoTracking()
                .Where(x => x.PurchaseOrderId == orderId)
                .Select(x => x.ProductId).Distinct().ToArrayAsync();
            if (productIds.Length == 0 || await db.RetailProducts.AsNoTracking().CountAsync(x =>
                    x.BusinessId == businessId && x.IsActive && x.InventoryMode == "StockManaged" && productIds.Contains(x.Id)) != productIds.Length)
                return Results.Conflict(new { message = "An ordered product is no longer active or stock-managed." });

            var updated = await db.RetailPurchaseOrders
                .Where(x => x.Id == orderId && x.BusinessId == businessId && x.Status == "Draft")
                .ExecuteUpdateAsync(set => set
                    .SetProperty(x => x.Status, "Approved")
                    .SetProperty(x => x.ApprovedByUserId, UserId(user))
                    .SetProperty(x => x.ApprovedAtUtc, DateTime.UtcNow));
            if (updated != 1) return Results.Conflict(new { message = "Only draft orders can be approved." });
            await transaction.CommitAsync();
            return Results.Ok(new { id = orderId, status = "Approved" });
            }
            catch (Exception error) when (StockPosting.IsSqlConflict(error))
            {
                return Results.Conflict(new { message = "Draft is being updated. Refresh and verify." });
            }
        });

        group.MapPost("/{orderId:long}/receivings", async (long businessId, long orderId,
            CreateReceiving request, ClaimsPrincipal user, AppDbContext db) =>
        {
            var order = await db.RetailPurchaseOrders.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == orderId && x.BusinessId == businessId);
            if (order is null) return Results.NotFound();
            var denied = await RetailStockEndpoints.CheckLocation(db, user,
                businessId, order.LocationId, true);
            if (denied is not null) return denied;

            if (request.Lines is null || request.Lines.Count is < 1 or > 50 ||
                request.Lines.Any(x => x is null || x.PurchaseOrderLineId <= 0 || !ValidQuantity(x.Quantity)) ||
                request.Lines.Select(x => x.PurchaseOrderLineId).Distinct().Count() != request.Lines.Count)
                return Results.BadRequest(new { message = "Enter distinct PO lines with positive receiving quantities." });

            var requestKey = request.RequestKey?.Trim() ?? "";
            if (requestKey.Length is < 12 or > 80)
                return Results.BadRequest(new { message = "Request key must be 12–80 characters." });

            var userId = UserId(user);
            var previous = await db.RetailReceivings.AsNoTracking()
                .FirstOrDefaultAsync(x => x.BusinessId == businessId &&
                    x.PurchaseOrderId == orderId && x.CreatedByUserId == userId &&
                    x.CreationKey == requestKey);
            if (previous is not null)
                return await SameReceivingLines(db, previous.Id, request.Lines)
                    ? Results.Ok(new { previous.Id, previous.Status })
                    : Results.Conflict(new { message = "Request key is already used for a different receiving." });

            if (order.Status != "Approved")
                return Results.Conflict(new { message = "Only approved, open purchase orders can be received." });

            var lines = await db.RetailPurchaseOrderLines.AsNoTracking()
                .Where(x => x.PurchaseOrderId == orderId).ToDictionaryAsync(x => x.Id);
            var received = await PostedQuantities(db, businessId, orderId);
            foreach (var line in request.Lines)
            {
                if (!lines.TryGetValue(line.PurchaseOrderLineId, out var ordered))
                    return Results.BadRequest(new { message = "Invalid purchase order line." });
                if (!await db.RetailProducts.AsNoTracking().AnyAsync(x => x.BusinessId == businessId &&
                    x.Id == ordered.ProductId && x.InventoryMode == "StockManaged"))
                    return Results.Conflict(new { code = "STOCK_MANAGEMENT_REQUIRED",
                        message = "Receiving requires stock-managed products." });
                if (!StockPosting.ValidBaseQuantity(line.Quantity, ordered.ConversionFactor ?? 1m))
                    return Results.BadRequest(new { message = "Receiving quantity cannot be represented exactly in the base stock unit." });
                if (line.Quantity > ordered.OrderedQuantity - received.GetValueOrDefault(ordered.Id))
                    return Results.Conflict(new { message = "Receiving exceeds the remaining ordered quantity." });
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            var receipt = new RetailReceiving
            {
                BusinessId = businessId, PurchaseOrderId = orderId,
                CreatedByUserId = userId, CreationKey = requestKey
            };
            db.RetailReceivings.Add(receipt);
            try
            {
                await db.SaveChangesAsync();
                db.RetailReceivingLines.AddRange(request.Lines.Select(x => new RetailReceivingLine
                {
                    ReceivingId = receipt.Id,
                    PurchaseOrderLineId = x.PurchaseOrderLineId,
                    Quantity = x.Quantity
                }));
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch (DbUpdateException error) when (RetailModule.IsDuplicateKey(error))
            {
                await transaction.RollbackAsync();
                db.ChangeTracker.Clear();
                var existing = await db.RetailReceivings.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.BusinessId == businessId &&
                        x.PurchaseOrderId == orderId && x.CreatedByUserId == userId &&
                        x.CreationKey == requestKey);
                if (existing is not null && await SameReceivingLines(db, existing.Id, request.Lines))
                    return Results.Ok(new { existing.Id, existing.Status });

                return Results.Conflict(new { message = "Receiving already exists or the request changed." });
            }
            return Results.Created($"/api/businesses/{businessId}/purchase-orders/{orderId}",
                new { receipt.Id, receipt.Status });
        });

        group.MapPost("/{orderId:long}/receivings/{receivingId:long}/post",
            async (long businessId, long orderId, long receivingId,
                ClaimsPrincipal user, AppDbContext db) =>
        {
            var order = await db.RetailPurchaseOrders.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == orderId && x.BusinessId == businessId);
            if (order is null) return Results.NotFound();
            var denied = await RetailStockEndpoints.CheckLocation(db, user,
                businessId, order.LocationId, true);
            if (denied is not null) return denied;

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                var receipt = await db.RetailReceivings.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.Id == receivingId && x.BusinessId == businessId &&
                    x.PurchaseOrderId == orderId);
                if (receipt is null) return Results.NotFound();
                if (receipt.Status == "Posted")
                    return Results.Ok(new { receipt.Id, receipt.Status });
                if (receipt.Status != "Draft" || order.Status != "Approved")
                    return Results.Conflict(new { message = "This receiving cannot be posted." });

                var allLines = await db.RetailPurchaseOrderLines.AsNoTracking()
                    .Where(x => x.PurchaseOrderId == orderId).ToDictionaryAsync(x => x.Id);
                var receiptLines = await db.RetailReceivingLines
                    .Where(x => x.ReceivingId == receivingId).OrderBy(x => x.PurchaseOrderLineId)
                    .ToListAsync();
                if (receiptLines.Count == 0 || receiptLines.Any(x => !allLines.ContainsKey(x.PurchaseOrderLineId)))
                    return Results.Conflict(new { message = "Receiving lines are invalid." });

                var received = await PostedQuantities(db, businessId, orderId);
                foreach (var line in receiptLines)
                {
                    var ordered = allLines[line.PurchaseOrderLineId];
                    if (!ValidQuantity(line.Quantity) ||
                        !StockPosting.ValidBaseQuantity(line.Quantity, ordered.ConversionFactor ?? 1m) ||
                        line.Quantity > ordered.OrderedQuantity - received.GetValueOrDefault(ordered.Id) ||
                        !await db.RetailProducts.AsNoTracking().AnyAsync(x =>
                            x.Id == ordered.ProductId && x.BusinessId == businessId && x.IsActive && x.InventoryMode == "StockManaged"))
                        return Results.Conflict(new { message = "Receiving exceeds the remaining order or the product is inactive or not stock-managed." });
                }

                foreach (var line in receiptLines.OrderBy(x => allLines[x.PurchaseOrderLineId].ProductId))
                {
                    var ordered = allLines[line.PurchaseOrderLineId];
                    // Allocate the rounded PO line value cumulatively. Splitting a line
                    // into several receipts must not create or lose minor currency units.
                    var priorQuantity = received.GetValueOrDefault(ordered.Id);
                    var incomingValue = StockPosting.RoundValue((priorQuantity + line.Quantity) * ordered.UnitCost)
                        - StockPosting.RoundValue(priorQuantity * ordered.UnitCost);
                    var balance = await StockPosting.ApplyAsync(db, businessId,
                        order.LocationId, ordered.ProductId, line.Quantity * (ordered.ConversionFactor ?? 1m), "Receiving",
                        line.Id, UserId(user), incomingValue: incomingValue);
                    if (balance is null)
                        return Results.Conflict(new { message = "Stock conflict. Refresh and retry." });
                }

                if (allLines.Values.Any(x => x.ProposedSalePrice.HasValue) && order.ApprovedByUserId is null)
                    return Results.Conflict(new { message = "Selling price proposals require owner approval." });
                await ApplyPurchaseSalePrices(db, businessId, allLines, receiptLines, received);
                await db.SaveChangesAsync();
                var postedAt = DateTime.UtcNow;
                var updated = await db.RetailReceivings
                    .Where(x => x.Id == receivingId && x.BusinessId == businessId &&
                        x.PurchaseOrderId == orderId && x.Status == "Draft")
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(x => x.Status, "Posted")
                        .SetProperty(x => x.PostedByUserId, UserId(user))
                        .SetProperty(x => x.PostedAtUtc, postedAt));
                if (updated != 1)
                    return Results.Conflict(new { message = "Receiving was already processed." });

                var receivedNow = receiptLines.ToDictionary(x => x.PurchaseOrderLineId, x => x.Quantity);
                var completed = allLines.Values.All(line =>
                    received.GetValueOrDefault(line.Id) + receivedNow.GetValueOrDefault(line.Id)
                        == line.OrderedQuantity);
                if (completed)
                {
                    await db.RetailPurchaseOrders
                        .Where(x => x.Id == orderId && x.BusinessId == businessId && x.Status == "Approved")
                        .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "Closed"));
                }

                await transaction.CommitAsync();
                return Results.Ok(new { receipt.Id, status = "Posted", orderClosed = completed });
            }
            catch (Exception error) when (StockPosting.IsSqlConflict(error))
            {
                return Results.Conflict(new { message = "Another receiving updated this order. Refresh and retry." });
            }

        });
    }

    private static async Task<IResult> ReadPriceHistory(long businessId, long locationId, long supplierId,
        string? productIds, bool? compare, int? page, ClaimsPrincipal user, AppDbContext db, CancellationToken ct)
    {
        var denied = await RetailStockEndpoints.CheckLocation(db, user, businessId, locationId, false, ct);
        if (denied is not null) return denied;
        if (productIds is null || productIds.Length > 1100 || supplierId <= 0 ||
            page is < 1 or > 100000) return Results.BadRequest();
        var ids = new HashSet<long>();
        foreach (var value in productIds.Split(','))
            if (!long.TryParse(value, out var id) || id <= 0 || !ids.Add(id) || ids.Count > 50)
                return Results.BadRequest();
        if (compare == true && ids.Count != 1) return Results.BadRequest();
        if (!await db.RetailSuppliers.AsNoTracking().AnyAsync(x => x.BusinessId == businessId && x.Id == supplierId, ct))
            return Results.NotFound();

        var products = await db.RetailProducts.AsNoTracking().Where(x => x.BusinessId == businessId && ids.Contains(x.Id))
            .Select(x => new { x.Id, x.SalePrice, Stock = db.RetailStockBalances.Where(b =>
                b.BusinessId == businessId && b.LocationId == locationId && b.ProductId == x.Id)
                .Select(b => (decimal?)b.Quantity).FirstOrDefault() ?? 0m }).ToListAsync(ct);
        if (products.Count != ids.Count) return Results.NotFound();

        // History is restricted to the selected accessible location; drafts and unposted receipts never qualify.
        var history = from l in db.RetailReceivingLines.AsNoTracking()
                      join r in db.RetailReceivings.AsNoTracking() on l.ReceivingId equals r.Id
                      join o in db.RetailPurchaseOrders.AsNoTracking() on r.PurchaseOrderId equals o.Id
                      join ordered in db.RetailPurchaseOrderLines.AsNoTracking() on l.PurchaseOrderLineId equals ordered.Id
                      join supplier in db.RetailSuppliers.AsNoTracking() on o.SupplierId equals supplier.Id
                      join product in db.RetailProducts.AsNoTracking() on ordered.ProductId equals product.Id
                      join unit in db.RetailUnits.AsNoTracking() on product.UnitId equals unit.Id
                      where r.BusinessId == businessId && r.Status == "Posted" && r.PostedAtUtc != null &&
                            o.BusinessId == businessId && o.LocationId == locationId &&
                            ordered.PurchaseOrderId == o.Id && ids.Contains(ordered.ProductId) &&
                            product.BusinessId == businessId && unit.BusinessId == businessId &&
                            supplier.BusinessId == businessId && (compare == true || o.SupplierId == supplierId)
                      select new { l.Id, ordered.ProductId, o.SupplierId, SupplierName = supplier.Name,
                          r.PostedAtUtc, l.Quantity, ordered.UnitCost,
                          Factor = ordered.ConversionFactor ?? 1m, UnitCode = ordered.SelectedUnitCode ?? unit.Code };
        // One latest posted line per product and supplier, with a stable tie break for mixed-unit receipts.
        var latest = history.Where(x => !history.Any(y => y.ProductId == x.ProductId &&
            y.SupplierId == x.SupplierId && (y.PostedAtUtc > x.PostedAtUtc ||
            y.PostedAtUtc == x.PostedAtUtc && y.Id > x.Id)));
        var rows = await latest.OrderByDescending(x => x.PostedAtUtc).ThenByDescending(x => x.Id)
            .Skip(compare == true ? ((page ?? 1) - 1) * 20 : 0)
            .Take(compare == true ? 21 : 50).ToListAsync(ct);
        var rowIds = rows.Select(x => x.Id).ToArray();
        var values = await db.RetailStockMovements.AsNoTracking().Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && x.SourceType == "Receiving" && x.SourceId.HasValue && rowIds.Contains(x.SourceId.Value))
            .ToDictionaryAsync(x => x.SourceId!.Value, x => x.MovementValue, ct);
        return Results.Ok(new { products, items = rows.Take(compare == true ? 20 : 50).Select(x => new {
            x.ProductId, x.SupplierId, x.SupplierName, x.PostedAtUtc, x.Quantity, x.UnitCost, x.Factor, x.UnitCode,
            amount = values.GetValueOrDefault(x.Id) ?? StockPosting.RoundValue(x.Quantity * x.UnitCost), baseRate = x.UnitCost / x.Factor
        }), hasMore = compare == true && rows.Count > 20 });
    }

    private static string DirectReceiptKey(long orderId) => $"direct-purchase:{orderId}";

    private static async Task<bool> SameDirectPurchase(AppDbContext db, RetailPurchaseOrder order,
        DirectPurchaseInvoice? direct, string invoiceReference, string paymentReference, decimal total)
    {
        var key = DirectReceiptKey(order.Id);
        var receipt = await db.RetailReceivings.AsNoTracking().SingleOrDefaultAsync(x =>
            x.BusinessId == order.BusinessId && x.PurchaseOrderId == order.Id && x.CreationKey == key);
        if (direct is null) return receipt is null;
        if (receipt is null || receipt.Status != "Posted" || order.Status != "Closed") return false;
        var docs = await db.RetailSupplierDocuments.AsNoTracking().Where(x =>
            x.BusinessId == order.BusinessId && x.SupplierId == order.SupplierId && x.ReceivingId == receipt.Id &&
            (x.RequestKey == key + ":invoice" || x.RequestKey == key + ":payment")).ToListAsync();
        return docs.Any(x => x.Kind == "Invoice" && x.RequestKey == key + ":invoice" &&
            x.Reference == invoiceReference && x.Amount == total) &&
            (direct.PaidAmount == 0 ? !docs.Any(x => x.RequestKey == key + ":payment") :
            docs.Any(x => x.Kind == "Payment" && x.RequestKey == key + ":payment" &&
                x.Reference == paymentReference && x.Amount == direct.PaidAmount));
    }

    private static bool ValidSalePriceProposal(OrderLine line)
    {
        static bool Valid(decimal value) => value is >= 0m and <= 9999999999.99m && decimal.Round(value, 2) == value;
        return line.ExpectedSalePrice is null && line.ProposedSalePrice is null ||
            line.ExpectedSalePrice is decimal expected && line.ProposedSalePrice is decimal proposed &&
            Valid(expected) && Valid(proposed) && proposed > 0m && proposed != expected;
    }

    // Apply one base-unit proposal per product at its first posted receipt.
    // A newer master price is retained and its outcome recorded.
    private static async Task ApplyPurchaseSalePrices(AppDbContext db, long businessId,
        Dictionary<long, RetailPurchaseOrderLine> ordered, IEnumerable<RetailReceivingLine> receiptLines,
        Dictionary<long, decimal> previouslyReceived)
    {
        var receivedProducts = ordered.Values.Where(x => previouslyReceived.GetValueOrDefault(x.Id) > 0m)
            .Select(x => x.ProductId).ToHashSet();
        var proposals = receiptLines.OrderBy(x => x.PurchaseOrderLineId)
            .Where(x => ordered[x.PurchaseOrderLineId].ProposedSalePrice.HasValue &&
                !receivedProducts.Contains(ordered[x.PurchaseOrderLineId].ProductId))
            .GroupBy(x => ordered[x.PurchaseOrderLineId].ProductId).Select(g => g.First()).ToArray();
        if (proposals.Length == 0) return;
        var ids = proposals.Select(x => ordered[x.PurchaseOrderLineId].ProductId).ToArray();
        var products = await db.RetailProducts.Where(x => x.BusinessId == businessId && ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id);
        foreach (var line in proposals)
        {
            var proposal = ordered[line.PurchaseOrderLineId];
            var product = products[proposal.ProductId];
            line.PreviousSalePrice = product.SalePrice;
            if (product.SalePrice == proposal.ProposedSalePrice)
                line.SalePriceOutcome = "AlreadyCurrent";
            else if (product.SalePrice != proposal.ExpectedSalePrice)
                line.SalePriceOutcome = "SkippedPriceChanged";
            else
            {
                product.SalePrice = proposal.ProposedSalePrice!.Value;
                line.SalePriceOutcome = "Applied";
            }
            line.ResultingSalePrice = product.SalePrice;
        }
    }

    private static async Task<bool> SameOrderLines(AppDbContext db, long orderId, List<OrderLine> lines)
    {
        // A posted order prevents its product's base unit from changing.
        var saved = await (from item in db.RetailPurchaseOrderLines.AsNoTracking()
                           join product in db.RetailProducts on item.ProductId equals product.Id
                           join unit in db.RetailUnits on product.UnitId equals unit.Id
                           where item.PurchaseOrderId == orderId
                           select new { item.ProductId, item.OrderedQuantity, item.UnitCost,
                               item.SelectedUnitId, item.ConversionFactor, item.ExpectedSalePrice, item.ProposedSalePrice,
                               BaseUnitCode = unit.Code })
            .ToDictionaryAsync(x => new { x.ProductId, x.SelectedUnitId });
        return saved.Count == lines.Count && lines.All(line =>
            saved.TryGetValue(new { line.ProductId, SelectedUnitId = line.UnitId }, out var item) &&
            item.OrderedQuantity == line.Quantity && item.UnitCost == line.UnitCost &&
            item.SelectedUnitId == line.UnitId && item.ConversionFactor == line.ExpectedFactor &&
            item.ExpectedSalePrice == line.ExpectedSalePrice && item.ProposedSalePrice == line.ProposedSalePrice &&
            (line.ExpectedBaseUnitCode is null || item.BaseUnitCode == line.ExpectedBaseUnitCode));
    }

    private static async Task<bool> SameReceivingLines(AppDbContext db, long receivingId, List<ReceivingLine> lines)
    {
        var saved = await db.RetailReceivingLines.AsNoTracking()
            .Where(x => x.ReceivingId == receivingId).ToDictionaryAsync(x => x.PurchaseOrderLineId);
        return saved.Count == lines.Count && lines.All(line =>
            saved.TryGetValue(line.PurchaseOrderLineId, out var item) &&
            item.Quantity == line.Quantity);
    }

    private static async Task<Dictionary<long, decimal>> PostedQuantities(
        AppDbContext db, long businessId, long orderId, CancellationToken cancellationToken = default)
    {
        return await (from line in db.RetailReceivingLines.AsNoTracking()
                      join receipt in db.RetailReceivings.AsNoTracking()
                          on line.ReceivingId equals receipt.Id
                      where receipt.BusinessId == businessId &&
                            receipt.PurchaseOrderId == orderId && receipt.Status == "Posted"
                      group line by line.PurchaseOrderLineId into values
                      select new { LineId = values.Key, Total = values.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.LineId, x => x.Total, cancellationToken);
    }

    private static bool ValidQuantity(decimal value) =>
        value is > 0 and <= MaxQuantity && decimal.Round(value, 3) == value;

    private static bool ValidCost(decimal value) =>
        value is >= 0 and <= MaxCost && decimal.Round(value, 2) == value;

    private static long UserId(ClaimsPrincipal user) =>
        long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private sealed record DraftLineEdit(long LineId, decimal Quantity, decimal UnitCost, decimal ExpectedQuantity, decimal ExpectedUnitCost);
    private sealed record DraftEdit(List<DraftLineEdit>? Lines);
    private sealed record OrderLine(long ProductId, decimal Quantity, decimal UnitCost,
        long? UnitId = null, decimal? ExpectedFactor = null, string? ExpectedBaseUnitCode = null,
        decimal? ExpectedSalePrice = null, decimal? ProposedSalePrice = null);
    private sealed record DirectPurchaseInvoice(string? Reference, decimal PaidAmount, string? PaymentReference, bool Confirmed);
    private sealed record CreateOrder(long LocationId, long SupplierId, List<OrderLine>? Lines, string? RequestKey,
        DirectPurchaseInvoice? DirectInvoice = null);
    private sealed record ReceivingLine(long PurchaseOrderLineId, decimal Quantity);
    private sealed record CreateReceiving(List<ReceivingLine>? Lines, string? RequestKey);
}
