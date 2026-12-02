using System.Data;
using System.Security.Claims;
using System.Text.Json;
using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

public static class GlobalProductEndpoints
{
    public static void MapGlobalProductEndpoints(this WebApplication app)
    {
        app.MapGlobalMasterEndpoints();
        app.MapStarterTemplateEndpoints();
        var platform = app.MapGroup("/api/platform/global-products").RequireAuthorization();
        platform.MapGet("", async (string? search, string? barcode, long? afterId, ClaimsPrincipal user,
            IConfiguration configuration, AppDbContext db, CancellationToken ct) =>
        {
            if (!PlatformOwner.IsOwner(user, configuration)) return Results.Forbid();
            return await Search(db.GlobalProducts.AsNoTracking(), search, barcode, afterId, ct);
        });

        platform.MapPost("", (ProductRequest request, ClaimsPrincipal user, IConfiguration configuration,
            AppDbContext db, CancellationToken ct) => PlatformOwner.IsOwner(user, configuration)
                ? Save(db, null, request, long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), ct) : Task.FromResult<IResult>(Results.Forbid()));

        platform.MapPut("/{id:long}", (long id, ProductRequest request, ClaimsPrincipal user,
            IConfiguration configuration, AppDbContext db, CancellationToken ct) =>
            PlatformOwner.IsOwner(user, configuration)
                ? Save(db, id, request, long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), ct) : Task.FromResult<IResult>(Results.Forbid()));

        app.MapGet("/api/businesses/{businessId:long}/global-products", async (long businessId,
            string? search, string? barcode, long? afterId, bool? availableOnly, ClaimsPrincipal user, AppDbContext db,
            CancellationToken ct) =>
        {
            var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, false, ct);
            if (denied is not null) return denied;
            if (string.IsNullOrWhiteSpace(search) && string.IsNullOrWhiteSpace(barcode))
                return Results.BadRequest(new { message = "Enter a product name or barcode." });
            var query = db.GlobalProducts.AsNoTracking().Where(x => x.IsActive);
            if (availableOnly == true)
                query = query.Where(x => !db.RetailProducts.Any(local => local.BusinessId == businessId && local.GlobalProductId == x.Id));
            return await Search(query, search, barcode, afterId, ct);
        }).RequireAuthorization();
        app.MapPost("/api/businesses/{businessId:long}/global-products/{globalId:long}/adopt", Adopt).RequireAuthorization();
        app.MapPost("/api/businesses/{businessId:long}/global-products/bulk-adopt", BulkAdopt).RequireAuthorization();
        app.MapPost("/api/businesses/{businessId:long}/global-products/match-barcodes", MatchBarcodes).RequireAuthorization();
    }

    private const int MaxBulkRows = 50;
    private sealed record BarcodeMatchRequest(string?[]? Barcodes);

    private static async Task<IResult> MatchBarcodes(long businessId, BarcodeMatchRequest request,
        ClaimsPrincipal user, AppDbContext db, CancellationToken ct)
    {
        var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, false, ct);
        if (denied is not null) return denied;
        var input = request.Barcodes;
        if (input is null || input.Length is < 1 or > MaxBulkRows ||
            input.Any(x => x is { Length: > 32 }))
            return Results.BadRequest(new { message = "Supply 1–50 barcode values." });
        var codes = input.Select(CanonicalBarcode).ToArray();
        var valid = codes.OfType<string>().Distinct().ToArray();
        var products = await db.GlobalProducts.AsNoTracking()
            .Where(x => x.Barcode != null && valid.Contains(x.Barcode))
            .Select(x => new { x.Id, x.Name, x.Barcode, x.Brand, x.Category, x.PackSize, x.Unit, x.Revision, x.IsActive, x.ImageUrl,
                Adopted = db.RetailProducts.Any(local => local.BusinessId == businessId && local.GlobalProductId == x.Id) })
            .ToListAsync(ct);
        var byCode = products.ToDictionary(x => x.Barcode!);
        var seen = new HashSet<string>();
        var items = codes.Select((code, index) =>
        {
            var product = code is null ? null : byCode.GetValueOrDefault(code);
            var status = code is null ? "invalid" : !seen.Add(code) ? "duplicate" :
                product is null ? "not-found" : !product.IsActive ? "inactive" : product.Adopted ? "already-adopted" : "matched";
            return new { index, barcode = input[index], status, product = status == "matched" ? product : null };
        });
        return Results.Ok(new { items });
    }

    private sealed record AdoptedRow(long Id, bool IsActive, decimal SalePrice);
    private sealed record AdoptionError(string Message);
    private sealed record BulkRow(long GlobalProductId, decimal? SalePrice, int ExpectedRevision, bool LinkExisting = false);
    private sealed record BulkRequest(BulkRow?[]? Items);
    private sealed record BulkResult(long GlobalProductId, long Id, decimal SalePrice, bool Created);

    private static async Task<IResult> Adopt(long businessId, long globalId, AdoptionRequest request,
        ClaimsPrincipal user, AppDbContext db, IConfiguration config, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, true, ct);
            if (denied is not null) return denied;
            var remaining = await RetailProductEndpoints.RemainingProductSlots(db, businessId, ct);
            var defaultMode = await InventoryPolicy.ReadDefault(db, businessId, ct);
            var canOverrideDefault = !request.RequireStockManaged || defaultMode == "StockManaged" ||
                await RetailMasterEndpoints.ReadRole(db, user, businessId, ct) == "Owner";
            var result = await AdoptCore(businessId, globalId, request, db, remaining, defaultMode,
                config.GetValue<bool>(InventoryPolicy.CheckoutTestSetting), ct, canOverrideDefault);
            if ((result as IValueHttpResult)?.Value is AdoptedRow)
                await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception error) when (StockPosting.IsSqlConflict(error) ||
            error is DbUpdateException update && RetailModule.IsDuplicateKey(update))
        {
            return Results.Conflict(new { message = "Product or masters are being updated. Retry the same catalogue selection." });
        }
    }

    // One bounded transaction, shared adoption rules, no inventory writes.
    private static async Task<IResult> BulkAdopt(long businessId, BulkRequest request,
        ClaimsPrincipal user, AppDbContext db, IConfiguration config, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, true, ct);
            if (denied is not null) return denied;
            var rows = request.Items;
            if (rows is null || rows.Length is < 1 or > MaxBulkRows ||
                rows.Any(x => x is null || x.GlobalProductId <= 0 || x.ExpectedRevision < 0 || !ValidOptionalPrice(x.SalePrice)) ||
                rows.Select(x => x!.GlobalProductId).Distinct().Count() != rows.Length)
                return Results.BadRequest(new { message = "Select 1–50 distinct products with valid optional selling prices." });

            var remaining = await RetailProductEndpoints.RemainingProductSlots(db, businessId, ct);
            var defaultMode = await InventoryPolicy.ReadDefault(db, businessId, ct);
            var items = new List<BulkResult>(rows.Length);
            // Deterministic order reduces lock inversion when different batches overlap.
            foreach (var row in rows.Select(x => x!).OrderBy(x => x.GlobalProductId))
            {
                var result = await AdoptCore(businessId, row.GlobalProductId,
                    new AdoptionRequest(row.SalePrice, row.ExpectedRevision, row.LinkExisting), db, remaining, defaultMode, config.GetValue<bool>(InventoryPolicy.CheckoutTestSetting), ct);
                if ((result as IValueHttpResult)?.Value is not AdoptedRow saved || !saved.IsActive)
                {
                    var message = ((result as IValueHttpResult)?.Value as AdoptionError)?.Message
                        ?? "Product is unavailable or inactive.";
                    return Results.Conflict(new { productId = row.GlobalProductId, message = message + " No products in this batch were added." });
                }
                var created = (result as IStatusCodeHttpResult)?.StatusCode == StatusCodes.Status201Created;
                if (created && remaining.HasValue) remaining--;
                items.Add(new BulkResult(row.GlobalProductId, saved.Id, saved.SalePrice, created));
            }
            await transaction.CommitAsync(ct);
            return Results.Ok(new { items, created = items.Count(x => x.Created), retained = items.Count(x => !x.Created) });
        }
        catch (Exception error) when (StockPosting.IsSqlConflict(error) ||
            error is DbUpdateException update && RetailModule.IsDuplicateKey(update))
        {
            return Results.Conflict(new { message = "Concurrent catalogue update. No products in this batch were added. Retry the same selection." });
        }
    }

    private static async Task<IResult> AdoptCore(long businessId, long globalId, AdoptionRequest request,
        AppDbContext db, int? remaining, string defaultMode, bool isolatedAcceptance, CancellationToken ct,
        bool canOverrideDefault = false)
    {
        var existing = await db.RetailProducts.AsNoTracking().SingleOrDefaultAsync(x =>
            x.BusinessId == businessId && x.GlobalProductId == globalId, ct);
        if (existing is not null)
        {
            if (request.RequireStockManaged && existing.InventoryMode != "StockManaged")
                return Results.Conflict(new AdoptionError("This catalogue product is already linked as a non-stock product. It cannot be purchased."));
            return Results.Ok(new AdoptedRow(existing.Id, existing.IsActive, existing.SalePrice));
        }
        if (!ValidOptionalPrice(request.SalePrice))
            return Results.BadRequest(new AdoptionError("Enter a non-negative selling price with at most two decimals, or leave it unset."));
        var global = await db.GlobalProducts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == globalId && x.IsActive, ct);
        if (global is null) return Results.NotFound();
        if (request.ExpectedRevision != global.Revision)
            return Results.Conflict(new AdoptionError("Catalogue product changed. Search again."));
        if (global.Unit.Length is < 1 or > 12 || !global.Unit.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-'))
            return Results.Conflict(new AdoptionError("Catalogue stock unit needs review."));
        var codes = BarcodeForms(global.Barcode);
        var matches = await db.RetailProducts.Where(x => x.BusinessId == businessId &&
            (x.Barcode != null && codes.Contains(x.Barcode) || codes.Contains(x.Sku)))
            .Take(2).ToListAsync(ct);
        if (matches.Count != 0)
        {
            var local = matches[0];
            if (!request.LinkExisting || matches.Count != 1 || local.GlobalProductId != null || !local.IsActive ||
                local.Barcode == null || !codes.Contains(local.Barcode) ||
                !await db.RetailUnits.AnyAsync(x => x.Id == local.UnitId && x.BusinessId == businessId &&
                    x.IsActive && x.Code == global.Unit, ct))
                return Results.Conflict(new AdoptionError("Local code already exists. Review barcode and unit before linking."));
            if (request.RequireStockManaged && local.InventoryMode != "StockManaged")
                return Results.Conflict(new AdoptionError("The matching local product is non-stock. It cannot be purchased."));
            local.GlobalProductId = globalId;
            local.ImageUrl ??= global.ImageUrl;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new AdoptedRow(local.Id, local.IsActive, local.SalePrice));
        }
        if (request.RequireStockManaged && defaultMode != "StockManaged")
        {
            if (!canOverrideDefault)
                return Results.Conflict(new AdoptionError("Ask the Owner to create this stock-managed product before purchasing."));
            defaultMode = "StockManaged";
        }
        if (InventoryPolicy.ValidateReleasedMode(defaultMode, isolatedAcceptance) is not null)
            return Results.Conflict(new AdoptionError("The business default inventory mode is not released."));
        if (global.Barcode is null && await db.RetailProducts.AnyAsync(x => x.BusinessId == businessId &&
            x.Name.ToUpper() == global.NameKey, ct))
            return Results.Conflict(new AdoptionError("A local product has the same name. Review the identity first."));
        if (remaining is <= 0)
            return Results.Conflict(new AdoptionError("The product limit of this business's paid plan has been reached."));
        var globalUnit = global.GlobalUnitId.HasValue
            ? await db.GlobalUnits.SingleOrDefaultAsync(x => x.Id == global.GlobalUnitId && x.IsActive, ct) : null;
        if (globalUnit is null) return Results.Conflict(new AdoptionError("Catalogue stock unit needs master review."));
        var unit = await db.RetailUnits.SingleOrDefaultAsync(x => x.BusinessId == businessId && x.GlobalUnitId == globalUnit.Id, ct)
            ?? await db.RetailUnits.SingleOrDefaultAsync(x => x.BusinessId == businessId && x.Code == globalUnit.Code, ct);
        if (unit is null)
        {
            var unitName = globalUnit.Name;
            if (await db.RetailUnits.AnyAsync(x => x.BusinessId == businessId && x.NameKey == globalUnit.NameKey, ct))
                return Results.Conflict(new AdoptionError("Local unit name conflicts with the catalogue unit."));
            unit = new RetailUnit { BusinessId = businessId, Code = globalUnit.Code, Name = unitName, NameKey = globalUnit.NameKey };
            db.RetailUnits.Add(unit);
        }
        if (!unit.IsActive || unit.Code != globalUnit.Code || (unit.GlobalUnitId != null && unit.GlobalUnitId != globalUnit.Id))
            return Results.Conflict(new AdoptionError("Resolve the matching local unit first."));
        unit.GlobalUnitId = globalUnit.Id;
        RetailCategory? category = null;
        if (global.GlobalCategoryId.HasValue)
        {
            var chain = new List<GlobalCategory>();
            for (var categoryId = global.GlobalCategoryId; categoryId.HasValue;)
            {
                var node = await db.GlobalCategories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == categoryId && x.IsActive, ct);
                if (node is null || chain.Count == 3 || chain.Any(x => x.Id == node.Id))
                    return Results.Conflict(new AdoptionError("Catalogue classification needs review."));
                chain.Add(node); categoryId = node.ParentId;
            }
            chain.Reverse();
            long? parentId = null;
            foreach (var node in chain)
            {
                category = await db.RetailCategories.SingleOrDefaultAsync(x => x.BusinessId == businessId && x.GlobalCategoryId == node.Id, ct)
                    ?? await db.RetailCategories.SingleOrDefaultAsync(x => x.BusinessId == businessId && x.ParentId == parentId && x.NameKey == node.NameKey, ct);
                if (category is null)
                {
                    category = new RetailCategory { BusinessId = businessId, ParentId = parentId, Name = node.Name, NameKey = node.NameKey };
                    db.RetailCategories.Add(category);
                }
                if (!category.IsActive || category.ParentId != parentId || (category.GlobalCategoryId != null && category.GlobalCategoryId != node.Id))
                    return Results.Conflict(new AdoptionError("Resolve the matching local category before adoption."));
                category.GlobalCategoryId = node.Id;
                await db.SaveChangesAsync(ct);
                parentId = category.Id;
            }
        }
        else
        {
            if (global.Category.Length >= 2) return Results.Conflict(new AdoptionError("Catalogue category needs master review."));
            category = await db.RetailCategories.SingleOrDefaultAsync(x => x.BusinessId == businessId && x.ParentId == null && x.NameKey == "GENERAL", ct);
            if (category is null)
            {
                category = new RetailCategory { BusinessId = businessId, Name = "General", NameKey = "GENERAL" };
                db.RetailCategories.Add(category);
            }
            if (!category.IsActive) return Results.Conflict(new AdoptionError("Activate the General category first."));
        }
        RetailBrand? brand = null;
        if (global.GlobalBrandId.HasValue)
        {
            var globalBrand = await db.GlobalBrands.AsNoTracking().SingleOrDefaultAsync(x => x.Id == global.GlobalBrandId && x.IsActive, ct);
            if (globalBrand is null) return Results.Conflict(new AdoptionError("Catalogue brand needs review."));
            brand = await db.RetailBrands.SingleOrDefaultAsync(x => x.BusinessId == businessId && x.GlobalBrandId == globalBrand.Id, ct)
                ?? await db.RetailBrands.SingleOrDefaultAsync(x => x.BusinessId == businessId && x.NameKey == globalBrand.NameKey, ct);
            if (brand is null)
            {
                brand = new RetailBrand { BusinessId = businessId, Name = globalBrand.Name, NameKey = globalBrand.NameKey };
                db.RetailBrands.Add(brand);
            }
            if (!brand.IsActive || (brand.GlobalBrandId != null && brand.GlobalBrandId != globalBrand.Id))
                return Results.Conflict(new AdoptionError("Resolve the matching local brand first."));
            brand.GlobalBrandId = globalBrand.Id;
        }
        else if (global.Brand.Length >= 2) return Results.Conflict(new AdoptionError("Catalogue brand needs master review."));
        await db.SaveChangesAsync(ct);
        var product = new RetailProduct
        {
            BusinessId = businessId, GlobalProductId = globalId, Name = global.Name, Barcode = global.Barcode,
            ImageUrl = global.ImageUrl,
            Sku = "AUTO-" + Guid.NewGuid().ToString("N"), UnitId = unit.Id, CategoryId = category!.Id,
            BrandId = brand?.Id, SalePrice = request.SalePrice ?? 0m, InventoryMode = defaultMode
        };
        db.RetailProducts.Add(product);
        await db.SaveChangesAsync(ct);
        product.Sku = $"AUTO-{product.Id}";
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/businesses/{businessId}/products/{product.Id}",
            new AdoptedRow(product.Id, product.IsActive, product.SalePrice));
    }

    internal static string[] BarcodeForms(string? value)
    {
        var canonical = CanonicalBarcode(value);
        return canonical is null ? [] : new[] { 8, 12, 13, 14 }.Where(length =>
            canonical[..(14 - length)].All(ch => ch == '0'))
            .Select(length => canonical[(14 - length)..]).ToArray();
    }

    private static bool ValidOptionalPrice(decimal? price) =>
        price is null || (price.Value >= 0m && price.Value <= 9999999999.99m &&
            decimal.Round(price.Value, 2) == price.Value);

    private sealed record AdoptionRequest(decimal? SalePrice, int ExpectedRevision, bool LinkExisting = false, bool RequireStockManaged = false);

    private static async Task<IResult> Save(AppDbContext db, long? id, ProductRequest request, long actorId, CancellationToken ct)
    {
        var name = GlobalMasterEndpoints.Clean(request.Name);
        var brand = GlobalMasterEndpoints.Clean(request.Brand);
        var category = GlobalMasterEndpoints.Clean(request.Category);
        var packSize = GlobalMasterEndpoints.Clean(request.PackSize);
        var unit = GlobalMasterEndpoints.Clean(request.Unit).ToUpperInvariant();
        var key = name.ToUpperInvariant();
        var barcode = CanonicalBarcode(request.Barcode);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            GlobalCategory? categoryMaster = null;
            GlobalBrand? brandMaster = null;
            GlobalUnit? unitMaster = null;
            if (request.GlobalCategoryId.HasValue)
            {
                categoryMaster = await db.GlobalCategories.SingleOrDefaultAsync(x => x.Id == request.GlobalCategoryId && x.IsActive, ct);
                if (categoryMaster is null) return Results.BadRequest(new { message = "Select an active global category." });
                category = categoryMaster.Name;
            }
            if (request.GlobalBrandId.HasValue)
            {
                brandMaster = await db.GlobalBrands.SingleOrDefaultAsync(x => x.Id == request.GlobalBrandId && x.IsActive, ct);
                if (brandMaster is null) return Results.BadRequest(new { message = "Select an active global brand." });
                brand = brandMaster.Name;
            }
            if (request.GlobalUnitId.HasValue)
            {
                unitMaster = await db.GlobalUnits.SingleOrDefaultAsync(x => x.Id == request.GlobalUnitId && x.IsActive, ct);
                if (unitMaster is null) return Results.BadRequest(new { message = "Select an active global unit." });
                unit = unitMaster.Code;
            }
            if (name.Length is < 2 or > 150 || key.Length > 150 || brand.Length is 1 or > 80 ||
                category.Length is 1 or > 80 || packSize.Length > 40 || !GlobalMasterEndpoints.ValidUnit(unit) ||
                (!string.IsNullOrWhiteSpace(request.Barcode) && barcode is null))
                return Results.BadRequest(new { message = "Enter a valid product name, unit and optional GTIN." });

            var product = id.HasValue
                ? await db.GlobalProducts.SingleOrDefaultAsync(x => x.Id == id.Value, ct)
                : new GlobalProduct { CreatedAtUtc = DateTime.UtcNow };
            if (product is null) return Results.NotFound();
            if (id.HasValue && (request.IsActive is null || request.ExpectedRevision is null))
                return Results.BadRequest(new { message = "Select the product status and reload its revision." });
            if (id.HasValue && product.Revision != request.ExpectedRevision)
                return Results.Conflict(new { message = "Product changed elsewhere. Reload before editing." });
            // Freeze pack identity before tenant adoption exists; corrections require an explicit future workflow.
            if (id.HasValue && (product.Barcode != barcode ||
                !string.Equals(product.PackSize, packSize, StringComparison.OrdinalIgnoreCase) || product.Unit != unit))
                return Results.Conflict(new { message = "Barcode, pack size and stock unit are fixed. Create a distinct product or request an audited correction." });
            // Old clients sending unchanged labels must not flatten an existing hierarchy.
            if (id.HasValue && request.GlobalCategoryId is null && product.GlobalCategoryId.HasValue &&
                string.Equals(product.Category, category, StringComparison.OrdinalIgnoreCase))
            {
                categoryMaster = await db.GlobalCategories.SingleOrDefaultAsync(x => x.Id == product.GlobalCategoryId && x.IsActive, ct);
                if (categoryMaster is null) return Results.Conflict(new { message = "Select an active category." });
            }
            var previous = id.HasValue ? AuditValue(product) : null;
            var others = db.GlobalProducts.Where(x => x.Id != product.Id);
            if (barcode != null && await others.AnyAsync(x => x.Barcode == barcode, ct))
                return Results.Conflict(new { message = "This manufacturer barcode already exists." });
            if (barcode is null && await others.AnyAsync(x => x.Barcode == null && x.NameKey == key &&
                EF.Property<string>(x, "BrandKey") == brand.ToUpperInvariant() &&
                EF.Property<string>(x, "PackSizeKey") == packSize.ToUpperInvariant() && x.Unit == unit, ct))
                return Results.Conflict(new { message = "A matching product already exists. Review the catalogue." });

            if (categoryMaster is null && category.Length >= 2)
            {
                var categoryKey = category.ToUpperInvariant();
                categoryMaster = await db.GlobalCategories.SingleOrDefaultAsync(x => x.ParentId == null && x.NameKey == categoryKey, ct);
                if (categoryMaster is null)
                {
                    categoryMaster = new GlobalCategory { Name = category, NameKey = categoryKey };
                    db.GlobalCategories.Add(categoryMaster);
                }
                if (!categoryMaster.IsActive) return Results.Conflict(new { message = "Select an active category." });
            }
            if (brandMaster is null && brand.Length >= 2)
            {
                var brandKey = brand.ToUpperInvariant();
                brandMaster = await db.GlobalBrands.SingleOrDefaultAsync(x => x.NameKey == brandKey, ct);
                if (brandMaster is null)
                {
                    brandMaster = new GlobalBrand { Name = brand, NameKey = brandKey };
                    db.GlobalBrands.Add(brandMaster);
                }
                if (!brandMaster.IsActive) return Results.Conflict(new { message = "Select an active brand." });
            }
            if (unitMaster is null)
            {
                unitMaster = await db.GlobalUnits.SingleOrDefaultAsync(x => x.Code == unit, ct);
                if (unitMaster is null)
                {
                    var unitName = unit.Length == 1 ? unit + " UNIT" : unit;
                    if (await db.GlobalUnits.AnyAsync(x => x.NameKey == unitName, ct))
                        return Results.Conflict(new { message = "Unit name already exists. Select the global unit." });
                    unitMaster = new GlobalUnit { Code = unit, Name = unitName, NameKey = unitName };
                    db.GlobalUnits.Add(unitMaster);
                }
                if (!unitMaster.IsActive) return Results.Conflict(new { message = "Select an active unit." });
            }
            await db.SaveChangesAsync(ct);
            product.GlobalCategoryId = categoryMaster?.Id;
            product.GlobalBrandId = brandMaster?.Id;
            product.GlobalUnitId = unitMaster.Id;
            category = categoryMaster?.Name ?? category;
            brand = brandMaster?.Name ?? brand;
            product.Name = name;
            product.NameKey = key;
            product.Barcode = barcode;
            product.Brand = brand;
            product.Category = category;
            product.PackSize = packSize;
            product.Unit = unit;
            product.IsActive = request.IsActive ?? true;
            var current = AuditValue(product);
            if (id.HasValue && previous == current)
                return Results.Ok(new { product.Id, product.Revision });
            product.Revision++;
            if (!id.HasValue) db.GlobalProducts.Add(product);
            await db.SaveChangesAsync(ct);
            db.PlatformAuditEvents.Add(new PlatformAuditEvent
            {
                ActorUserId = actorId,
                Action = id.HasValue ? "GlobalProduct.Updated" : "GlobalProduct.Created",
                TargetType = "GlobalProduct", TargetId = product.Id,
                PreviousValue = previous, NewValue = current
            });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return id.HasValue ? Results.Ok(new { product.Id, product.Revision }) :
                Results.Created($"/api/platform/global-products?afterId={product.Id - 1}", new { product.Id, product.Revision });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Conflict(new { message = "Product changed elsewhere. Reload before editing." });
        }
        catch (Exception error) when (StockPosting.IsSqlConflict(error) || error is DbUpdateException update && RetailModule.IsDuplicateKey(update))
        {
            return Results.Conflict(new { message = "A matching product or manufacturer barcode already exists, or catalogue changed concurrently. Review the catalogue." });
        }
    }

    private static string AuditValue(GlobalProduct product) => JsonSerializer.Serialize(new
    {
        product.Name, product.Barcode, product.Brand, product.Category,
        product.PackSize, product.Unit, product.IsActive, product.GlobalCategoryId, product.GlobalBrandId, product.GlobalUnitId
    });

    private static async Task<IResult> Search(IQueryable<GlobalProduct> query, string? search,
        string? barcode, long? afterId, CancellationToken ct)
    {
        var term = GlobalMasterEndpoints.Clean(search).ToUpperInvariant();
        var code = CanonicalBarcode(barcode);
        if (term.Length > 150 || afterId is < 0 ||
            (!string.IsNullOrWhiteSpace(barcode) && code is null))
            return Results.BadRequest(new { message = "Invalid catalogue search." });
        if (code != null) query = query.Where(x => x.Barcode == code);
        if (term.Length > 0) query = query.Where(x => x.NameKey.StartsWith(term));
        if (afterId.HasValue) query = query.Where(x => x.Id > afterId.Value);
        var items = await query.OrderBy(x => x.Id).Take(21)
            .Select(x => new { x.Id, x.Name, x.Barcode, x.Brand, x.Category, x.PackSize, x.Unit, x.IsActive, x.Revision, x.ImageUrl, x.GlobalCategoryId, x.GlobalBrandId, x.GlobalUnitId })
            .ToListAsync(ct);
        var hasMore = items.Count > 20;
        if (hasMore) items.RemoveAt(20);
        return Results.Ok(new { items, nextAfterId = hasMore ? items[^1].Id : (long?)null });
    }

    // GTIN-8, UPC-A, EAN-13 and GTIN-14 share a canonical 14-digit identity.
    private static string? CanonicalBarcode(string? value)
    {
        var code = value?.Trim() ?? "";
        if (code.Length is not (8 or 12 or 13 or 14) || code.Any(c => !char.IsAsciiDigit(c)) ||
            code.All(c => c == '0')) return null;
        var sum = 0;
        for (var i = code.Length - 2; i >= 0; i--)
            sum += (code[i] - '0') * ((code.Length - 2 - i) % 2 == 0 ? 3 : 1);
        return (10 - sum % 10) % 10 == code[^1] - '0' ? code.PadLeft(14, '0') : null;
    }

    private sealed record ProductRequest(string? Name, string? Barcode, string? Brand,
        string? Category, string? PackSize, string? Unit, bool? IsActive = null, int? ExpectedRevision = null,
        long? GlobalCategoryId = null, long? GlobalBrandId = null, long? GlobalUnitId = null);
}
