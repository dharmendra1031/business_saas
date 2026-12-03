using System.Data;
using System.Security.Claims;
using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

// Business Owner payment preferences. Never treat an enabled UI switch as payment authorization.
public static class RetailBillingSettingsEndpoints
{
    public static void MapRetailBillingSettings(this WebApplication app)
    {
        var group = app.MapGroup("/api/businesses/{businessId:long}/billing-settings")
            .RequireAuthorization();

        group.MapGet("", async (long businessId, ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment) =>
        {
            if (await OwnerId(db, businessId, user) is null) return Results.NotFound();
            var business = await db.Businesses.AsNoTracking().SingleAsync(x => x.Id == businessId);
            return Results.Ok(View(business, CreditAvailable(config, environment), InventoryPolicy.UntrackedEnabled(config)));
        });

        group.MapPut("", async (long businessId, BillingSettingsRequest request,
            ClaimsPrincipal user, AppDbContext db, IConfiguration config, IWebHostEnvironment environment) =>
        {
            var actorId = await OwnerId(db, businessId, user);
            if (actorId is null) return Results.NotFound();
            if (request.ExpectedRevision < 0 || request.Reason?.Trim().Length is not (>= 10 and <= 200))
                return Results.BadRequest(new { message = "Enter a 10–200 character change reason and valid revision." });
            var creditAvailable = CreditAvailable(config, environment);
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, true, ownerOnly: true);
                if (denied is not null) return denied;
                var business = await db.Businesses.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == businessId);
                if (business is null) return Results.NotFound();
                if (business.BillingSettingsRevision != request.ExpectedRevision)
                    return Results.Conflict(new { code = "BILLING_SETTINGS_CHANGED",
                        message = "Billing settings changed. Reload before saving." });
                if (request.CreditSalesEnabled && !business.CreditSalesEnabled && !creditAvailable)
                    return Results.Conflict(new { code = "CREDIT_NOT_RELEASED",
                        message = "Customer Credit requires both sales and collection release gates." });

                var registerEnabled = request.CashRegisterEnabled ?? business.CashRegisterEnabled;
                var returnsEnabled = request.ReturnsEnabled ?? business.ReturnsEnabled;
                var cashRefundEnabled = request.CashRefundEnabled ?? business.CashRefundEnabled;
                var upiRefundEnabled = request.UpiRefundEnabled ?? business.UpiRefundEnabled;
                var upiEnabled = request.UpiPaymentsEnabled ?? business.UpiPaymentsEnabled;
                var partialEnabled = request.PartialPaymentsEnabled ?? business.PartialPaymentsEnabled;
                // Serialize this preference with register opening and financial posting.
                if (!registerEnabled && business.CashRegisterEnabled &&
                    await db.RetailCashRegisterSessions.AnyAsync(x => x.BusinessId == businessId && x.ClosedAtUtc == null))
                    return Results.Conflict(new { code = "REGISTER_SHIFTS_OPEN",
                        message = "Close all open cash registers in every branch before disabling cash register management." });

                var inventoryMode = request.DefaultInventoryMode ?? business.DefaultInventoryMode;
                var inventoryError = InventoryPolicy.ValidateReleasedMode(inventoryMode, InventoryPolicy.UntrackedEnabled(config));
                if (inventoryError is not null) return inventoryError;

                var allowPriceEditing = request.AllowProductPriceEditing ?? business.AllowProductPriceEditing;
                var preventBelowCost = request.PreventSellingBelowCost ?? business.PreventSellingBelowCost;
                var enableDiscount = request.EnableDiscount ?? business.EnableDiscount;
                var discountType = request.DiscountType ?? business.DiscountType;
                var discountLimit = request.MaximumDiscountLimit ?? business.MaximumDiscountLimit;
                if (discountType is not ("FixedAmount" or "TotalBillPercentage" or "GrossProfitPercentage") ||
                    discountLimit < 0 || discountLimit > (discountType == "FixedAmount" ? 9999999999999999.99m : 100m) ||
                    decimal.Round(discountLimit, 2) != discountLimit)
                    return Results.BadRequest(new { message = "Enter a valid discount type and limit." });

                if (business.CashSalesEnabled == request.CashSalesEnabled &&
                    business.CreditSalesEnabled == request.CreditSalesEnabled &&
                    business.AllowProductPriceEditing == allowPriceEditing &&
                    business.PreventSellingBelowCost == preventBelowCost && business.EnableDiscount == enableDiscount &&
                    business.DiscountType == discountType && business.MaximumDiscountLimit == discountLimit &&
                    business.DefaultInventoryMode == inventoryMode && business.CashRegisterEnabled == registerEnabled &&
                    business.ReturnsEnabled == returnsEnabled && business.CashRefundEnabled == cashRefundEnabled &&
                    business.UpiRefundEnabled == upiRefundEnabled &&
                    business.UpiPaymentsEnabled == upiEnabled && business.PartialPaymentsEnabled == partialEnabled)
                    return Results.Ok(new { settings = View(business, creditAvailable, InventoryPolicy.UntrackedEnabled(config)), unchanged = true });

                var nextRevision = business.BillingSettingsRevision + 1;
                var changed = await db.Businesses.Where(x => x.Id == businessId &&
                        x.BillingSettingsRevision == request.ExpectedRevision)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.CashSalesEnabled, request.CashSalesEnabled)
                        .SetProperty(x => x.CashRegisterEnabled, registerEnabled)
                        .SetProperty(x => x.ReturnsEnabled, returnsEnabled)
                        .SetProperty(x => x.CashRefundEnabled, cashRefundEnabled)
                        .SetProperty(x => x.UpiRefundEnabled, upiRefundEnabled)
                        .SetProperty(x => x.UpiPaymentsEnabled, upiEnabled)
                        .SetProperty(x => x.PartialPaymentsEnabled, partialEnabled)
                        .SetProperty(x => x.CreditSalesEnabled, request.CreditSalesEnabled)
                        .SetProperty(x => x.AllowProductPriceEditing, allowPriceEditing)
                        .SetProperty(x => x.PreventSellingBelowCost, preventBelowCost)
                        .SetProperty(x => x.EnableDiscount, enableDiscount)
                        .SetProperty(x => x.DiscountType, discountType)
                        .SetProperty(x => x.MaximumDiscountLimit, discountLimit)
                        .SetProperty(x => x.DefaultInventoryMode, inventoryMode)
                        .SetProperty(x => x.BillingSettingsRevision, nextRevision));
                if (changed != 1)
                    return Results.Conflict(new { code = "BILLING_SETTINGS_CHANGED",
                        message = "Billing settings changed. Reload before saving." });

                db.PlatformAuditEvents.Add(new PlatformAuditEvent {
                    ActorUserId = actorId.Value, Action = "Business.BillingSettingsChanged",
                    TargetType = "Business", TargetId = businessId,
                    PreviousValue = AuditValue(business.CashSalesEnabled, business.CreditSalesEnabled,
                        business.AllowProductPriceEditing, business.PreventSellingBelowCost, business.EnableDiscount,
                        business.DiscountType, business.MaximumDiscountLimit, business.DefaultInventoryMode, business.CashRegisterEnabled,
                        business.ReturnsEnabled, business.CashRefundEnabled, business.UpiPaymentsEnabled, business.PartialPaymentsEnabled, business.UpiRefundEnabled),
                    NewValue = AuditValue(request.CashSalesEnabled, request.CreditSalesEnabled, allowPriceEditing,
                        preventBelowCost, enableDiscount, discountType, discountLimit, inventoryMode, registerEnabled, returnsEnabled, cashRefundEnabled, upiEnabled, partialEnabled, upiRefundEnabled),
                    Reason = request.Reason.Trim()
                });
                await db.SaveChangesAsync();
                await tx.CommitAsync();

                business.CashSalesEnabled = request.CashSalesEnabled;
                business.CashRegisterEnabled = registerEnabled;
                business.ReturnsEnabled = returnsEnabled;
                business.CashRefundEnabled = cashRefundEnabled;
                business.UpiRefundEnabled = upiRefundEnabled;
                business.UpiPaymentsEnabled = upiEnabled;
                business.PartialPaymentsEnabled = partialEnabled;
                business.CreditSalesEnabled = request.CreditSalesEnabled;
                business.AllowProductPriceEditing = allowPriceEditing;
                business.PreventSellingBelowCost = preventBelowCost;
                business.EnableDiscount = enableDiscount;
                business.DiscountType = discountType;
                business.MaximumDiscountLimit = discountLimit;
                business.DefaultInventoryMode = inventoryMode;
                business.BillingSettingsRevision = nextRevision;
                return Results.Ok(new { settings = View(business, creditAvailable, InventoryPolicy.UntrackedEnabled(config)), unchanged = false });
            }
            catch (Exception error) when (StockPosting.IsSqlConflict(error))
            {
                return Results.Conflict(new { code = "BILLING_SETTINGS_CHANGED",
                    message = "Billing settings or checkout are being updated. Reload before saving." });
            }
        });

        var rendererAvailable = RetailModule.ReleaseEnabled(app.Environment, app.Configuration) && OperatingSystem.IsWindows();
        // A static, source-controlled RDLC consumes these parameters; never edit
        // report XML at runtime and never allow required financial fields to hide.
        var receipt = app.MapGroup("/api/businesses/{businessId:long}/receipt-settings")
            .RequireAuthorization();

        receipt.MapGet("", async (long businessId, ClaimsPrincipal user, AppDbContext db) =>
        {
            if (await OwnerId(db, businessId, user) is null) return Results.NotFound();
            var business = await db.Businesses.AsNoTracking().SingleAsync(x => x.Id == businessId);
            return Results.Ok(ReceiptView(business, rendererAvailable));
        });

        receipt.MapPut("", async (long businessId, ReceiptSettingsRequest request,
            ClaimsPrincipal user, AppDbContext db) =>
        {
            var actor = await OwnerId(db, businessId, user);
            if (actor is null) return Results.NotFound();
            var subscription = await db.BusinessSubscriptions.AsNoTracking()
                .SingleOrDefaultAsync(x => x.BusinessId == businessId);
            if (subscription is null || !SubscriptionAccess.CanOperate(subscription, DateTime.UtcNow))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (request.ExpectedRevision < 0 ||
                request.PaperSize is not ("Thermal80" or "A4") ||
                request.FooterText is null || request.FooterText.Length > 120 ||
                request.FooterText.Any(char.IsControl) ||
                !ValidOptionalText(request.LegalName, 150) ||
                !ValidOptionalText(request.Address, 300) ||
                !ValidOptionalText(request.Phone, 25) ||
                !ValidOptionalText(request.Email, 254) ||
                !ValidEmail(request.Email) ||
                request.PrintCopies is < 1 or > 5 ||
                (request.Logo is { Length: > 0 } && !BusinessSaas.Api.Reports.ReceiptLogo.IsValid(request.Logo)) ||
                request.Reason?.Trim().Length is not (>= 10 and <= 200))
                return Results.BadRequest(new {
                    message = "Check paper size, merchant details, email, PNG logo (32 KB, 384 × 192 maximum), print copies (1–5), footer and the change reason."
                });

            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var business = await db.Businesses.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == businessId);
            if (business is null) return Results.NotFound();
            if (business.ReceiptSettingsRevision != request.ExpectedRevision)
                return Results.Conflict(new {
                    code = "RECEIPT_SETTINGS_CHANGED",
                    message = "Invoice print settings changed. Reload before saving."
                });

            var legalName = UpdateOptionalText(request.LegalName, business.ReceiptLegalName);
            var showLegalName = request.ShowLegalName ?? business.ReceiptShowLegalName;
            var address = UpdateOptionalText(request.Address, business.ReceiptAddress);
            var showAddress = request.ShowAddress ?? business.ReceiptShowAddress;
            var phone = UpdateOptionalText(request.Phone, business.ReceiptPhone);
            var showPhone = request.ShowPhone ?? business.ReceiptShowPhone;
            var email = UpdateOptionalText(request.Email, business.ReceiptEmail);
            var showEmail = request.ShowEmail ?? business.ReceiptShowEmail;
            var showCustomerName = request.ShowCustomerName ?? business.ReceiptShowCustomerName;
            var showCustomerPhone = request.ShowCustomerPhone ?? business.ReceiptShowCustomerPhone;
            var showCustomerAddress = request.ShowCustomerAddress ?? business.ReceiptShowCustomerAddress;
            var logo = request.Logo is null ? business.ReceiptLogo :
                request.Logo.Length == 0 ? null : request.Logo;
            var showLogo = request.ShowLogo ?? business.ReceiptShowLogo;
            var printCopies = request.PrintCopies ?? business.ReceiptPrintCopies;
            var autoOpen = request.AutoOpen ?? business.ReceiptAutoOpen;
            var logoChanged = !(business.ReceiptLogo ?? []).AsSpan().SequenceEqual(logo ?? []);
            var footer = request.FooterText.Trim();
            if (business.ReceiptPaperSize == request.PaperSize &&
                business.ReceiptShowTime == request.ShowTime &&
                business.ReceiptShowUnitPrice == request.ShowUnitPrice &&
                business.ReceiptShowCashReceived == request.ShowCashReceived &&
                business.ReceiptShowChange == request.ShowChange &&
                business.ReceiptShowBranch == (request.ShowBranch ?? business.ReceiptShowBranch) &&
                business.ReceiptShowSku == (request.ShowSku ?? business.ReceiptShowSku) &&
                business.ReceiptShowUnit == (request.ShowUnit ?? business.ReceiptShowUnit) &&
                business.ReceiptShowFooter == request.ShowFooter &&
                business.ReceiptLegalName == legalName && business.ReceiptShowLegalName == showLegalName &&
                business.ReceiptAddress == address && business.ReceiptShowAddress == showAddress &&
                business.ReceiptPhone == phone && business.ReceiptShowPhone == showPhone &&
                business.ReceiptEmail == email && business.ReceiptShowEmail == showEmail &&
                business.ReceiptShowCustomerName == showCustomerName &&
                business.ReceiptShowCustomerPhone == showCustomerPhone &&
                business.ReceiptShowCustomerAddress == showCustomerAddress &&
                !logoChanged && business.ReceiptShowLogo == showLogo &&
                business.ReceiptPrintCopies == printCopies && business.ReceiptAutoOpen == autoOpen &&
                business.ReceiptFooterText == footer)
                return Results.Ok(new { settings = ReceiptView(business, rendererAvailable), unchanged = true });

            var newRevision = business.ReceiptSettingsRevision + 1;
            var changed = await db.Businesses.Where(x => x.Id == businessId &&
                x.ReceiptSettingsRevision == request.ExpectedRevision)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.ReceiptPaperSize, request.PaperSize)
                    .SetProperty(x => x.ReceiptShowTime, request.ShowTime)
                    .SetProperty(x => x.ReceiptShowUnitPrice, request.ShowUnitPrice)
                    .SetProperty(x => x.ReceiptShowCashReceived, request.ShowCashReceived)
                    .SetProperty(x => x.ReceiptShowChange, request.ShowChange)
                    .SetProperty(x => x.ReceiptShowBranch, request.ShowBranch ?? business.ReceiptShowBranch)
                    .SetProperty(x => x.ReceiptShowSku, request.ShowSku ?? business.ReceiptShowSku)
                    .SetProperty(x => x.ReceiptShowUnit, request.ShowUnit ?? business.ReceiptShowUnit)
                    .SetProperty(x => x.ReceiptShowFooter, request.ShowFooter)
                    .SetProperty(x => x.ReceiptLegalName, legalName)
                    .SetProperty(x => x.ReceiptShowLegalName, showLegalName)
                    .SetProperty(x => x.ReceiptAddress, address)
                    .SetProperty(x => x.ReceiptShowAddress, showAddress)
                    .SetProperty(x => x.ReceiptPhone, phone)
                    .SetProperty(x => x.ReceiptShowPhone, showPhone)
                    .SetProperty(x => x.ReceiptEmail, email)
                    .SetProperty(x => x.ReceiptShowEmail, showEmail)
                    .SetProperty(x => x.ReceiptShowCustomerName, showCustomerName)
                    .SetProperty(x => x.ReceiptShowCustomerPhone, showCustomerPhone)
                    .SetProperty(x => x.ReceiptShowCustomerAddress, showCustomerAddress)
                    .SetProperty(x => x.ReceiptLogo, logo)
                    .SetProperty(x => x.ReceiptShowLogo, showLogo)
                    .SetProperty(x => x.ReceiptPrintCopies, printCopies)
                    .SetProperty(x => x.ReceiptAutoOpen, autoOpen)
                    .SetProperty(x => x.ReceiptFooterText, footer)
                    .SetProperty(x => x.ReceiptSettingsRevision, newRevision));
            if (changed != 1)
                return Results.Conflict(new {
                    code = "RECEIPT_SETTINGS_CHANGED",
                    message = "Invoice print settings changed. Reload before saving."
                });

            db.PlatformAuditEvents.Add(new PlatformAuditEvent {
                ActorUserId = actor.Value,
                Action = "Business.ReceiptSettingsChanged",
                TargetType = "Business", TargetId = businessId,
                PreviousValue = $"revision={business.ReceiptSettingsRevision};paper={business.ReceiptPaperSize}",
                // Keep the audit summary inside the existing 100-character limit; no raw contact data.
                NewValue = $"v={newRevision};p={request.PaperSize};flags=" +
                    string.Concat(new[] { request.ShowTime, request.ShowUnitPrice, request.ShowCashReceived,
                        request.ShowChange, request.ShowFooter, request.ShowBranch ?? business.ReceiptShowBranch,
                        request.ShowSku ?? business.ReceiptShowSku, request.ShowUnit ?? business.ReceiptShowUnit,
                        showLegalName, showAddress, showPhone, showEmail, showCustomerName, showCustomerPhone, showCustomerAddress, showLogo }.Select(value => value ? "1" : "0")) +
                    $";copies={printCopies};auto={(autoOpen ? 1 : 0)};logoChanged={(logoChanged ? 1 : 0)};m={business.ReceiptLegalName != legalName || business.ReceiptAddress != address || business.ReceiptPhone != phone || business.ReceiptEmail != email}",
                Reason = request.Reason.Trim()
            });
            await db.SaveChangesAsync();
            var saved = await db.Businesses.AsNoTracking().SingleAsync(x => x.Id == businessId);
            await tx.CommitAsync();
            return Results.Ok(new { settings = ReceiptView(saved, rendererAvailable), unchanged = false });
        });
    }

    private static object ReceiptView(Business business, bool rendererAvailable) => new {
        paperSize = business.ReceiptPaperSize,
        showTime = business.ReceiptShowTime,
        showUnitPrice = business.ReceiptShowUnitPrice,
        showCashReceived = business.ReceiptShowCashReceived,
        showChange = business.ReceiptShowChange,
        showBranch = business.ReceiptShowBranch,
        showSku = business.ReceiptShowSku,
        showUnit = business.ReceiptShowUnit,
        showFooter = business.ReceiptShowFooter,
        legalName = business.ReceiptLegalName ?? "",
        showLegalName = business.ReceiptShowLegalName,
        address = business.ReceiptAddress ?? "",
        showAddress = business.ReceiptShowAddress,
        phone = business.ReceiptPhone ?? "",
        showPhone = business.ReceiptShowPhone,
        email = business.ReceiptEmail ?? "",
        showEmail = business.ReceiptShowEmail,
        showCustomerName = business.ReceiptShowCustomerName,
        showCustomerPhone = business.ReceiptShowCustomerPhone,
        showCustomerAddress = business.ReceiptShowCustomerAddress,
        logo = business.ReceiptLogo is null ? "" : Convert.ToBase64String(business.ReceiptLogo),
        showLogo = business.ReceiptShowLogo,
        printCopies = business.ReceiptPrintCopies,
        autoOpen = business.ReceiptAutoOpen,
        footerText = business.ReceiptFooterText,
        revision = business.ReceiptSettingsRevision,
        // Business name, receipt ID, date, product/qty, line total, payable total
        // are statutory/transaction-critical and NOT configurable.
        mandatoryFields = new[] { "Business name", "Receipt number", "Date",
            "Items and quantities", "Line totals", "Total payable" },
        rendererAvailable
    };

    private sealed record ReceiptSettingsRequest(
        string PaperSize, bool ShowTime, bool ShowUnitPrice,
        bool ShowCashReceived, bool ShowChange, bool ShowFooter,
        string FooterText, int ExpectedRevision, string? Reason,
        bool? ShowBranch = null, bool? ShowSku = null, bool? ShowUnit = null,
        string? LegalName = null, bool? ShowLegalName = null,
        string? Address = null, bool? ShowAddress = null,
        string? Phone = null, bool? ShowPhone = null,
        string? Email = null, bool? ShowEmail = null,
        bool? ShowCustomerName = null, bool? ShowCustomerPhone = null, bool? ShowCustomerAddress = null,
        byte[]? Logo = null, bool? ShowLogo = null, int? PrintCopies = null, bool? AutoOpen = null);

    // Missing values preserve existing preferences; clearing a blank field is a no-op.
    private static string? UpdateOptionalText(string? requested, string? existing)
    {
        if (requested is null) return existing;
        var trimmed = requested.Trim();
        return trimmed.Length == 0 && string.IsNullOrEmpty(existing) ? existing : trimmed;
    }

    private static bool ValidOptionalText(string? value, int maxLength) =>
        value is null || (value.Length <= maxLength && !value.Any(char.IsControl));

    private static bool ValidEmail(string? value) => string.IsNullOrWhiteSpace(value) ||
        (System.Net.Mail.MailAddress.TryCreate(value.Trim(), out var address) &&
            string.Equals(address.Address, value.Trim(), StringComparison.OrdinalIgnoreCase));

    internal static bool CreditAvailable(IConfiguration config, IWebHostEnvironment environment) =>
        RetailModule.ReleaseEnabled(environment, config) && config.GetValue<bool>("RetailCredit:PostingEnabled") &&
        config.GetValue<bool>("RetailCredit:CollectionsEnabled");

    private static object View(Business business, bool creditAvailable, bool inventoryModesAvailable) => new {
        inventoryModesAvailable,
        cashSalesEnabled = business.CashSalesEnabled,
        cashRegisterEnabled = business.CashRegisterEnabled,
        business.ReturnsEnabled,
        business.CashRefundEnabled,
        business.UpiRefundEnabled,
        upiRefundAvailable = false,
        business.UpiPaymentsEnabled,
        business.PartialPaymentsEnabled,
        // Saving a preference never authorizes unreleased payment posting.
        upiAvailable = false,
        partialPaymentsAvailable = false,
        creditSalesEnabled = business.CreditSalesEnabled,
        business.AllowProductPriceEditing,
        business.PreventSellingBelowCost,
        business.EnableDiscount,
        business.DiscountType,
        business.MaximumDiscountLimit,
        business.DefaultInventoryMode,
        creditAvailable,
        revision = business.BillingSettingsRevision,
        salesPaused = !business.CashSalesEnabled && !(business.CreditSalesEnabled && creditAvailable)
    };

    internal static async Task<long?> OwnerId(AppDbContext db, long businessId, ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return null;
        return await (from membership in db.BusinessUsers.AsNoTracking()
                      join business in RetailModule.Workspaces(db)
                          on membership.BusinessId equals business.Id
                      where membership.BusinessId == businessId && membership.UserId == actor &&
                            membership.RoleCode == "Owner"
                      select (long?)membership.UserId).SingleOrDefaultAsync(cancellationToken);
    }

    private static string AuditValue(bool cash, bool credit, bool edit, bool protect, bool discount,
        string type, decimal limit, string inventoryMode, bool registerEnabled, bool returnsEnabled, bool cashRefundEnabled, bool upiEnabled, bool partialEnabled, bool upiRefundEnabled) => FormattableString.Invariant(
        $"cash={cash};credit={credit};edit={edit};protect={protect};discount={discount};{type}={limit};inventory={inventoryMode};cashRegister={registerEnabled};returns={returnsEnabled};cashRefund={cashRefundEnabled};upi={upiEnabled};partial={partialEnabled};upiRefund={upiRefundEnabled}");

    private sealed record BillingSettingsRequest(bool CashSalesEnabled, bool CreditSalesEnabled,
        int ExpectedRevision, string? Reason, bool? AllowProductPriceEditing, bool? PreventSellingBelowCost,
        bool? EnableDiscount, string? DiscountType, decimal? MaximumDiscountLimit, string? DefaultInventoryMode = null, bool? CashRegisterEnabled = null, bool? ReturnsEnabled = null, bool? CashRefundEnabled = null, bool? UpiPaymentsEnabled = null, bool? PartialPaymentsEnabled = null, bool? UpiRefundEnabled = null);
}
