using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Data;

public sealed class AppUser : IdentityUser<long>
{
    public bool IsActive { get; set; } = true;
}

public sealed class PlatformAuditEvent
{
    public long Id { get; set; }
    public long ActorUserId { get; set; }
    public string Action { get; set; } = "";
    public string TargetType { get; set; } = "";
    public long? TargetId { get; set; }
    public string? Reason { get; set; }
    public string? PreviousValue { get; set; }
    public string? NewValue { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}


public sealed class PlatformModulePolicy
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string ReleaseState { get; set; } = "Available";
    public int Revision { get; set; }
    public long UpdatedByUserId { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class PlatformMaintenanceWindow
{
    public long Id { get; set; }
    public string Mode { get; set; } = "NoticeOnly";
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public bool IsCancelled { get; set; }
    public string Reason { get; set; } = "";
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class PlatformAnnouncement
{
    public long Id { get; set; }
    public string Level { get; set; } = "Information";
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public bool IsArchived { get; set; }
    public string Reason { get; set; } = "";
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class BusinessType
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsSupported { get; set; }
    // Installed capability remains IsSupported; policy only controls new provisioning.
    public string ReleaseState { get; set; } = "Available";
    public int ReleaseRevision { get; set; }
}

public sealed class Business
{
    public long Id { get; set; }
    public long BusinessTypeId { get; set; }
    // Optional classification only; it does not enable a module or alter billing.
    public long? BusinessSubtypeId { get; set; }
    public long CreatedByUserId { get; set; }
    public string CreationKey { get; set; } = "";
    public string Name { get; set; } = "";
    public string CountryCode { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public string TimeZoneId { get; set; } = "";
    // Owner-managed Retail payment methods. Credit stays off until its ledger is released.
    public bool CashSalesEnabled { get; set; } = true;
    public bool CashRegisterEnabled { get; set; } = true;
    public bool CreditSalesEnabled { get; set; }
    public bool ReturnsEnabled { get; set; } = true;
    public bool CashRefundEnabled { get; set; } = true;
    public bool UpiRefundEnabled { get; set; }
    // Saved preferences only until the complete payment workflow is released.
    public bool UpiPaymentsEnabled { get; set; }
    public bool PartialPaymentsEnabled { get; set; }
    public int BillingSettingsRevision { get; set; }
    // Default for future product creation; never changes existing products implicitly.
    public string DefaultInventoryMode { get; set; } = "StockManaged";
    public bool AllowProductPriceEditing { get; set; }
    public bool PreventSellingBelowCost { get; set; }
    public bool EnableDiscount { get; set; }
    public string DiscountType { get; set; } = "FixedAmount";
    public decimal MaximumDiscountLimit { get; set; }
    // Retail receipt layout: presentation only. Monetary/legal fields cannot be suppressed.
    public string? ReceiptLegalName { get; set; }
    public bool ReceiptShowLegalName { get; set; } = true;
    public string? ReceiptAddress { get; set; }
    public bool ReceiptShowAddress { get; set; } = true;
    public string? ReceiptPhone { get; set; }
    public bool ReceiptShowPhone { get; set; } = true;
    public string? ReceiptEmail { get; set; }
    public bool ReceiptShowEmail { get; set; } = true;
    public byte[]? ReceiptLogo { get; set; }
    public bool ReceiptShowLogo { get; set; } = true;
    public int ReceiptPrintCopies { get; set; } = 1;
    public bool ReceiptAutoOpen { get; set; }
    public string ReceiptPaperSize { get; set; } = "Thermal80";
    public bool ReceiptShowTime { get; set; } = true;
    public bool ReceiptShowUnitPrice { get; set; } = true;
    public bool ReceiptShowCashReceived { get; set; } = true;
    public bool ReceiptShowChange { get; set; } = true;
    public bool ReceiptShowBranch { get; set; } = true;
    public bool ReceiptShowSku { get; set; } = true;
    public bool ReceiptShowUnit { get; set; } = true;
    public bool ReceiptShowCustomerName { get; set; } = true;
    public bool ReceiptShowCustomerPhone { get; set; } = true;
    public bool ReceiptShowCustomerAddress { get; set; } = true;
    public bool ReceiptShowFooter { get; set; } = true;
    public string ReceiptFooterText { get; set; } = "Thank you for shopping!";
    public int ReceiptSettingsRevision { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class BusinessUser
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public long UserId { get; set; }
    public string RoleCode { get; set; } = "Owner";
}

public sealed class BusinessUserLocation
{
    public long BusinessUserId { get; set; }
    public long LocationId { get; set; }
}

public sealed class SubscriptionPlanDraft
{
    public long Id { get; set; }
    public string PlanCode { get; set; } = "";
    public int Revision { get; set; } = 1;
    public string? CurrencyCode { get; set; }
    public decimal? MonthlyPrice { get; set; }
    public decimal? QuarterlyPrice { get; set; }
    public decimal? YearlyPrice { get; set; }
    public int? MaxLocations { get; set; }
    public int? MaxUsers { get; set; }
    public int? MaxProducts { get; set; }
    public long UpdatedByUserId { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class PublishedPlanVersion
{
    public long Id { get; set; }
    public string PlanCode { get; set; } = "";
    public int Version { get; set; }
    public int SourceDraftRevision { get; set; }
    public string CurrencyCode { get; set; } = "";
    public decimal MonthlyPrice { get; set; }
    public decimal QuarterlyPrice { get; set; }
    public decimal YearlyPrice { get; set; }
    public int? MaxLocations { get; set; }
    public int? MaxUsers { get; set; }
    public int? MaxProducts { get; set; }
    public long PublishedByUserId { get; set; }
    public DateTime PublishedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class SubscriptionBillingDraft
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public long PublishedPlanVersionId { get; set; }
    public string PlanCode { get; set; } = "";
    public string BillingCycle { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal Amount { get; set; }
    public string RequestKey { get; set; } = "";
    public DateOnly? PeriodStartDate { get; set; }
    public DateOnly? PeriodEndDate { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class SubscriptionPaymentRequest
{
    public long Id { get; set; }
    public long BillingDraftId { get; set; }
    public long BusinessId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public decimal Amount { get; set; }
    public string RequestKey { get; set; } = "";
    public string Status { get; set; } = "AwaitingGateway";
    public string? ProviderOrderId { get; set; }
    public DateTime? OrderCreatedAtUtc { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class SubscriptionPayment
{
    public long Id { get; set; }
    public long PaymentRequestId { get; set; }
    public string? ProviderPaymentId { get; set; }
    public string? ProviderOrderId { get; set; }
    public string PaymentMethod { get; set; } = "Razorpay";
    public string? CashReceiptReference { get; set; }
    public string CurrencyCode { get; set; } = "";
    public decimal Amount { get; set; }
    public string ActivationStatus { get; set; } = "Review";
    public DateTime CapturedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class SubscriptionRefund
{
    public long Id { get; set; }
    public long SubscriptionPaymentId { get; set; }
    public string ProviderRefundId { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal Amount { get; set; }
    public string Status { get; set; } = "Processed";
    public DateTime ObservedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class RazorpayWebhookEvent
{
    public long Id { get; set; }
    public string EventId { get; set; } = "";
    public long SubscriptionPaymentId { get; set; }
    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class BusinessSubscription
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public string PlanCode { get; set; } = "STARTER";
    public string Status { get; set; } = "Trial";
    public string? StatusBeforeSuspension { get; set; }
    public DateTime TrialEndsAtUtc { get; set; }
    public DateTime? PaidStartsAtUtc { get; set; }
    public DateTime? PaidEndsAtUtc { get; set; }
    public long? PaidPlanVersionId { get; set; }
}

public sealed class BusinessLocation
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public string Code { get; set; } = "MAIN";
    public string Name { get; set; } = "Main Shop";
    public bool IsPrimary { get; set; } = true;
}

public sealed class RetailCategory
{
    public long Id { get; set; }
    public long? GlobalCategoryId { get; set; }
    public long BusinessId { get; set; }
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public long? ParentId { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class RetailBrand
{
    public long Id { get; set; }
    public long? GlobalBrandId { get; set; }
    public long BusinessId { get; set; }
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class RetailUnit
{
    public long Id { get; set; }
    public long? GlobalUnitId { get; set; }
    public long BusinessId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class RetailProduct
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public long? GlobalProductId { get; set; }
    public long CategoryId { get; set; }
    public long UnitId { get; set; }
    public long? BrandId { get; set; }
    public string Name { get; set; } = "";
    public string Sku { get; set; } = "";
    public string? Barcode { get; set; }
    public string? ImageUrl { get; set; }
    public decimal SalePrice { get; set; }
    public string InventoryMode { get; set; } = "StockManaged";
    // Optional owner-configured cost per base unit, not an inventory valuation.
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal? UntrackedUnitCost { get; set; }
    public decimal? ReorderLevel { get; set; }
    public string TaxClassification { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public List<RetailProductUnit> Conversions { get; set; } = [];
}

public sealed class RetailProductUnit
{
    public long ProductId { get; set; }
    public long UnitId { get; set; }
    public decimal Factor { get; set; }
    public decimal? SalePrice { get; set; }
}

public sealed class RetailSupplier
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class RetailCustomer
{
    public decimal CreditLimit { get; set; }
    public string? Address { get; set; }
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class RetailStockBalance
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public long LocationId { get; set; }
    public long ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? InventoryValue { get; set; }
}

public sealed class RetailStockMovement
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public long LocationId { get; set; }
    public long ProductId { get; set; }
    public long ActorUserId { get; set; }
    public string SourceType { get; set; } = "";
    public long? SourceId { get; set; }
    public string? Reason { get; set; }
    public decimal QuantityChange { get; set; }
    public decimal BalanceAfter { get; set; }
    public decimal? OpeningUnitCost { get; set; }
    public decimal? MovementValue { get; set; }
    public DateTime PostedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class RetailStockAdjustment
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public long LocationId { get; set; }
    public long ProductId { get; set; }
    public long RequestedByUserId { get; set; }
    public long? ReviewedByUserId { get; set; }
    public long? PostedByUserId { get; set; }
    public decimal SystemQuantity { get; set; }
    public decimal CountedQuantity { get; set; }
    public string Reason { get; set; } = "";
    public string? Remarks { get; set; }
    public string? ReviewRemarks { get; set; }
    public decimal? PostedUnitCost { get; set; }
    public string? CostEvidence { get; set; }
    public string Status { get; set; } = "Pending Approval";
    public DateTime RequestedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAtUtc { get; set; }
    public DateTime? PostedAtUtc { get; set; }
}

public sealed class RetailPurchaseOrder
{
    public long Id { get; set; }
    public string? CreationKey { get; set; }
    public long BusinessId { get; set; }
    public long LocationId { get; set; }
    public long SupplierId { get; set; }
    public long CreatedByUserId { get; set; }
    public long? ApprovedByUserId { get; set; }
    public string Status { get; set; } = "Draft";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ApprovedAtUtc { get; set; }
}

public sealed class RetailPurchaseOrderLine
{
    public long Id { get; set; }
    public long PurchaseOrderId { get; set; }
    public long ProductId { get; set; }
    public decimal? ExpectedSalePrice { get; set; }
    public decimal? ProposedSalePrice { get; set; }
    public decimal OrderedQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public long? SelectedUnitId { get; set; }
    public string? SelectedUnitCode { get; set; }
    public decimal? ConversionFactor { get; set; }
}

public sealed class RetailReceiving
{
    public long Id { get; set; }
    public string? CreationKey { get; set; }
    public long BusinessId { get; set; }
    public long PurchaseOrderId { get; set; }
    public long CreatedByUserId { get; set; }
    public long? PostedByUserId { get; set; }
    public string Status { get; set; } = "Draft";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? PostedAtUtc { get; set; }
}

public sealed class RetailReceivingLine
{
    public long Id { get; set; }
    public long ReceivingId { get; set; }
    public long PurchaseOrderLineId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? PreviousSalePrice { get; set; }
    public decimal? ResultingSalePrice { get; set; }
    public string? SalePriceOutcome { get; set; }
}

public sealed class RetailPurchaseReturn
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public long ReceivingLineId { get; set; }
    public long ActorUserId { get; set; }
    public decimal Quantity { get; set; }
    public string RequestKey { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTime PostedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class RetailSupplierDocument
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public long SupplierId { get; set; }
    public long ReceivingId { get; set; }
    public long ActorUserId { get; set; }
    public long? PurchaseReturnId { get; set; }
    public string Kind { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal Amount { get; set; }
    public string Reference { get; set; } = "";
    public string RequestKey { get; set; } = "";
    public DateTime PostedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class RetailHeldBill
{
    public int? PricingRevision { get; set; }
    public decimal DiscountAmount { get; set; }
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public long LocationId { get; set; }
    public long ActorUserId { get; set; }
    public long? CustomerId { get; set; }
    public string RequestKey { get; set; } = "";
    public string Status { get; set; } = "Held";
    public string ItemsJson { get; set; } = "";
    public decimal Total { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string? ResolutionKey { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
}

public sealed class RetailStockTransfer
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public long FromLocationId { get; set; }
    public long ToLocationId { get; set; }
    public long RequestedByUserId { get; set; }
    public long? ApprovedByUserId { get; set; }
    public long? DispatchedByUserId { get; set; }
    public string RequestKey { get; set; } = "";
    public string? CreationIntent { get; set; }
    public string Status { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTime RequestedAtUtc { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public DateTime? DispatchedAtUtc { get; set; }
}

public sealed class RetailStockTransferLine
{
    public long Id { get; set; }
    public long TransferId { get; set; }
    public long ProductId { get; set; }
    public decimal Quantity { get; set; }
    public string UnitCode { get; set; } = "";
}

public sealed class RetailStockTransferReceipt
{
    public long Id { get; set; }
    public long TransferLineId { get; set; }
    public long BusinessId { get; set; }
    public long ActorUserId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? AllocatedValue { get; set; }
    public string Kind { get; set; } = "";
    public string RequestKey { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTime PostedAtUtc { get; set; }
}

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityUserContext<AppUser, long>(options)
{
    public DbSet<PlatformAuditEvent> PlatformAuditEvents => Set<PlatformAuditEvent>();
    public DbSet<PlatformModulePolicy> PlatformModulePolicies => Set<PlatformModulePolicy>();
    public DbSet<PlatformMaintenanceWindow> PlatformMaintenanceWindows => Set<PlatformMaintenanceWindow>();
    public DbSet<PlatformAnnouncement> PlatformAnnouncements => Set<PlatformAnnouncement>();
    public DbSet<BusinessType> BusinessTypes => Set<BusinessType>();
    public DbSet<BusinessSubtype> BusinessSubtypes => Set<BusinessSubtype>();
    public DbSet<Business> Businesses => Set<Business>();
    public DbSet<BusinessIdentifier> BusinessIdentifiers => Set<BusinessIdentifier>();
    public DbSet<BusinessUser> BusinessUsers => Set<BusinessUser>();
    public DbSet<BusinessUserLocation> BusinessUserLocations => Set<BusinessUserLocation>();
    public DbSet<BusinessSubscription> BusinessSubscriptions => Set<BusinessSubscription>();
    public DbSet<SubscriptionPlanDraft> SubscriptionPlanDrafts => Set<SubscriptionPlanDraft>();
    public DbSet<PublishedPlanVersion> PublishedPlanVersions => Set<PublishedPlanVersion>();
    public DbSet<SubscriptionBillingDraft> SubscriptionBillingDrafts => Set<SubscriptionBillingDraft>();
    public DbSet<SubscriptionPaymentRequest> SubscriptionPaymentRequests => Set<SubscriptionPaymentRequest>();
    public DbSet<SubscriptionPayment> SubscriptionPayments => Set<SubscriptionPayment>();
    public DbSet<SubscriptionRefund> SubscriptionRefunds => Set<SubscriptionRefund>();
    public DbSet<BillingTaxProfile> BillingTaxProfiles => Set<BillingTaxProfile>();
    public DbSet<BillingDocumentDraft> BillingDocumentDrafts => Set<BillingDocumentDraft>();
    public DbSet<RazorpayWebhookEvent> RazorpayWebhookEvents => Set<RazorpayWebhookEvent>();
    public DbSet<BusinessLocation> BusinessLocations => Set<BusinessLocation>();

    public DbSet<RetailCategory> RetailCategories => Set<RetailCategory>();
    public DbSet<RetailBrand> RetailBrands => Set<RetailBrand>();
    public DbSet<RetailUnit> RetailUnits => Set<RetailUnit>();
    public DbSet<RetailHeldBill> RetailHeldBills => Set<RetailHeldBill>();
    public DbSet<RetailCashSale> RetailCashSales => Set<RetailCashSale>();
    public DbSet<RetailCashReturn> RetailCashReturns => Set<RetailCashReturn>();
    public DbSet<RetailCreditPayment> RetailCreditPayments => Set<RetailCreditPayment>();
    public DbSet<RetailCashRegisterSession> RetailCashRegisterSessions => Set<RetailCashRegisterSession>();
    public DbSet<RetailCashRegisterMovement> RetailCashRegisterMovements => Set<RetailCashRegisterMovement>();
    public DbSet<GlobalCategory> GlobalCategories => Set<GlobalCategory>();
    public DbSet<GlobalBrand> GlobalBrands => Set<GlobalBrand>();
    public DbSet<GlobalUnit> GlobalUnits => Set<GlobalUnit>();
    public DbSet<GlobalProduct> GlobalProducts => Set<GlobalProduct>();
    public DbSet<StarterTemplate> StarterTemplates => Set<StarterTemplate>();
    public DbSet<StarterTemplateProduct> StarterTemplateProducts => Set<StarterTemplateProduct>();
    public DbSet<RetailProduct> RetailProducts => Set<RetailProduct>();
    public DbSet<RetailProductUnit> RetailProductUnits => Set<RetailProductUnit>();
    public DbSet<RetailSupplier> RetailSuppliers => Set<RetailSupplier>();
    public DbSet<RetailCustomer> RetailCustomers => Set<RetailCustomer>();
    public DbSet<RetailStockBalance> RetailStockBalances => Set<RetailStockBalance>();
    public DbSet<RetailStockMovement> RetailStockMovements => Set<RetailStockMovement>();
    public DbSet<RetailStockTransfer> RetailStockTransfers => Set<RetailStockTransfer>();
    public DbSet<RetailStockTransferLine> RetailStockTransferLines => Set<RetailStockTransferLine>();
    public DbSet<RetailStockTransferReceipt> RetailStockTransferReceipts => Set<RetailStockTransferReceipt>();
    public DbSet<RetailStockAdjustment> RetailStockAdjustments => Set<RetailStockAdjustment>();
    public DbSet<RetailPurchaseOrder> RetailPurchaseOrders => Set<RetailPurchaseOrder>();
    public DbSet<RetailPurchaseOrderLine> RetailPurchaseOrderLines => Set<RetailPurchaseOrderLine>();
    public DbSet<RetailReceiving> RetailReceivings => Set<RetailReceiving>();
    public DbSet<RetailReceivingLine> RetailReceivingLines => Set<RetailReceivingLine>();
    public DbSet<RetailPurchaseReturn> RetailPurchaseReturns => Set<RetailPurchaseReturn>();
    public DbSet<RetailSupplierDocument> RetailSupplierDocuments => Set<RetailSupplierDocument>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>().Property(x => x.IsActive).HasDefaultValue(true);

        builder.Entity<PlatformAuditEvent>(entity =>
        {
            entity.Property(x => x.Action).HasMaxLength(60).IsRequired();
            entity.Property(x => x.TargetType).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(250);
            entity.Property(x => x.PreviousValue).HasMaxLength(3000);
            entity.Property(x => x.NewValue).HasMaxLength(3000);
            entity.HasIndex(x => new { x.CreatedAtUtc, x.Id });
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PlatformModulePolicy>(entity =>
        {
            entity.Property(x => x.Code).HasMaxLength(40).IsRequired();
            entity.Property(x => x.ReleaseState).HasMaxLength(24).IsRequired();
            entity.HasIndex(x => x.Code).IsUnique();
        });

        builder.Entity<PlatformMaintenanceWindow>(entity =>
        {
            entity.Property(x => x.Mode).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Message).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.StartUtc, x.EndUtc });
        });

        builder.Entity<PlatformAnnouncement>(entity =>
        {
            entity.Property(x => x.Level).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Message).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.StartUtc, x.EndUtc });
        });

        builder.Entity<BusinessType>(entity =>
        {
            entity.HasIndex(x => x.Code).IsUnique();
            entity.Property(x => x.Code).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
            entity.Property(x => x.ReleaseState).HasMaxLength(24).IsRequired();
            entity.HasData(new BusinessType
            {
                Id = 1,
                Code = "RETAIL",
                Name = "General Retail Shop",
                IsSupported = true
            },
            new BusinessType { Id = 2, Code = "RESTAURANT", Name = "Food & Restaurant", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 3, Code = "SALON", Name = "Salon & Spa", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 4, Code = "WHOLESALE", Name = "Wholesale & Distribution", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 5, Code = "MANUFACTURING", Name = "Manufacturing", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 6, Code = "REPAIR", Name = "Service & Repair", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 7, Code = "HEALTHCARE", Name = "Healthcare", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 8, Code = "CONSTRUCTION", Name = "Construction", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 9, Code = "HOSPITALITY", Name = "Hotel & Hospitality", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 10, Code = "EDUCATION", Name = "Education", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 11, Code = "RENTAL", Name = "Rental Business", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 12, Code = "FITNESS", Name = "Fitness & Wellness", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 13, Code = "PROFESSIONAL_SERVICES", Name = "Professional Services", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 14, Code = "LAUNDRY", Name = "Laundry & Dry Cleaning", IsSupported = false, ReleaseState = "Coming Soon" },
            new BusinessType { Id = 15, Code = "TAILORING", Name = "Tailoring & Boutique", IsSupported = false, ReleaseState = "Coming Soon" });
        });

        builder.Entity<BusinessSubtype>(entity =>
        {
            entity.Property(x => x.Code).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
            entity.HasAlternateKey(x => new { x.Id, x.BusinessTypeId });
            entity.HasIndex(x => new { x.BusinessTypeId, x.Code }).IsUnique();
            entity.HasOne<BusinessType>().WithMany()
                .HasForeignKey(x => x.BusinessTypeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasData(
                new BusinessSubtype { Id = 1L, BusinessTypeId = 1L, Code = "RET-01", Name = "Kirana / Grocery Store", IsActive = true },
                new BusinessSubtype { Id = 2L, BusinessTypeId = 1L, Code = "RET-02", Name = "Supermarket", IsActive = true },
                new BusinessSubtype { Id = 3L, BusinessTypeId = 1L, Code = "RET-03", Name = "Departmental Store", IsActive = true },
                new BusinessSubtype { Id = 4L, BusinessTypeId = 1L, Code = "RET-04", Name = "Garments & Clothing", IsActive = true },
                new BusinessSubtype { Id = 5L, BusinessTypeId = 1L, Code = "RET-05", Name = "Footwear Shop", IsActive = true },
                new BusinessSubtype { Id = 6L, BusinessTypeId = 1L, Code = "RET-06", Name = "Electronics Shop", IsActive = true },
                new BusinessSubtype { Id = 7L, BusinessTypeId = 1L, Code = "RET-07", Name = "Mobile & Accessories", IsActive = true },
                new BusinessSubtype { Id = 8L, BusinessTypeId = 1L, Code = "RET-08", Name = "Hardware Shop", IsActive = true },
                new BusinessSubtype { Id = 9L, BusinessTypeId = 1L, Code = "RET-09", Name = "Electrical Shop", IsActive = true },
                new BusinessSubtype { Id = 10L, BusinessTypeId = 1L, Code = "RET-10", Name = "Cosmetics Shop", IsActive = true },
                new BusinessSubtype { Id = 11L, BusinessTypeId = 1L, Code = "RET-11", Name = "Stationery & Book Shop", IsActive = true },
                new BusinessSubtype { Id = 12L, BusinessTypeId = 1L, Code = "RET-12", Name = "Automobile Spare Parts", IsActive = true },
                new BusinessSubtype { Id = 13L, BusinessTypeId = 1L, Code = "RET-13", Name = "Furniture Shop", IsActive = true },
                new BusinessSubtype { Id = 14L, BusinessTypeId = 1L, Code = "RET-14", Name = "Jewellery Shop", IsActive = true },
                new BusinessSubtype { Id = 15L, BusinessTypeId = 1L, Code = "RET-15", Name = "Sports & Toys Shop", IsActive = true },
                new BusinessSubtype { Id = 16L, BusinessTypeId = 1L, Code = "RET-16", Name = "Gift Shop", IsActive = true },
                new BusinessSubtype { Id = 17L, BusinessTypeId = 1L, Code = "RET-17", Name = "Fruits & Vegetables", IsActive = true },
                new BusinessSubtype { Id = 18L, BusinessTypeId = 1L, Code = "RET-18", Name = "Dairy Shop", IsActive = true },
                new BusinessSubtype { Id = 19L, BusinessTypeId = 1L, Code = "RET-19", Name = "General Store", IsActive = true },
                new BusinessSubtype { Id = 20L, BusinessTypeId = 1L, Code = "RET-20", Name = "Other Retail Shop", IsActive = true },
                new BusinessSubtype { Id = 101L, BusinessTypeId = 2L, Code = "FOOD-01", Name = "Food & Snacks Shop", IsActive = true },
                new BusinessSubtype { Id = 102L, BusinessTypeId = 2L, Code = "FOOD-02", Name = "Sweet & Namkeen Shop", IsActive = true },
                new BusinessSubtype { Id = 103L, BusinessTypeId = 2L, Code = "FOOD-03", Name = "Bakery", IsActive = true },
                new BusinessSubtype { Id = 104L, BusinessTypeId = 2L, Code = "FOOD-04", Name = "Cafe", IsActive = true },
                new BusinessSubtype { Id = 105L, BusinessTypeId = 2L, Code = "FOOD-05", Name = "Restaurant", IsActive = true },
                new BusinessSubtype { Id = 106L, BusinessTypeId = 2L, Code = "FOOD-06", Name = "Food Stall", IsActive = true },
                new BusinessSubtype { Id = 201L, BusinessTypeId = 3L, Code = "SAL-01", Name = "Men's Salon", IsActive = true },
                new BusinessSubtype { Id = 202L, BusinessTypeId = 3L, Code = "SAL-02", Name = "Beauty Parlour", IsActive = true },
                new BusinessSubtype { Id = 203L, BusinessTypeId = 3L, Code = "SAL-03", Name = "Unisex Salon", IsActive = true },
                new BusinessSubtype { Id = 204L, BusinessTypeId = 3L, Code = "SAL-04", Name = "Spa", IsActive = true },
                new BusinessSubtype { Id = 301L, BusinessTypeId = 4L, Code = "WHL-01", Name = "FMCG Distributor", IsActive = true },
                new BusinessSubtype { Id = 302L, BusinessTypeId = 4L, Code = "WHL-02", Name = "Garments Wholesale", IsActive = true },
                new BusinessSubtype { Id = 303L, BusinessTypeId = 4L, Code = "WHL-03", Name = "Electronics Wholesale", IsActive = true },
                new BusinessSubtype { Id = 304L, BusinessTypeId = 4L, Code = "WHL-04", Name = "Hardware Distributor", IsActive = true },
                new BusinessSubtype { Id = 401L, BusinessTypeId = 5L, Code = "MFG-01", Name = "Food Manufacturing", IsActive = true },
                new BusinessSubtype { Id = 402L, BusinessTypeId = 5L, Code = "MFG-02", Name = "Garments Manufacturing", IsActive = true },
                new BusinessSubtype { Id = 403L, BusinessTypeId = 5L, Code = "MFG-03", Name = "Furniture Manufacturing", IsActive = true },
                new BusinessSubtype { Id = 404L, BusinessTypeId = 5L, Code = "MFG-04", Name = "Industrial Manufacturing", IsActive = true },
                new BusinessSubtype { Id = 501L, BusinessTypeId = 6L, Code = "REP-01", Name = "Mobile Repair", IsActive = true },
                new BusinessSubtype { Id = 502L, BusinessTypeId = 6L, Code = "REP-02", Name = "Computer Repair", IsActive = true },
                new BusinessSubtype { Id = 503L, BusinessTypeId = 6L, Code = "REP-03", Name = "Automobile Garage", IsActive = true },
                new BusinessSubtype { Id = 601L, BusinessTypeId = 7L, Code = "HLT-01", Name = "Clinic", IsActive = true },
                new BusinessSubtype { Id = 602L, BusinessTypeId = 7L, Code = "HLT-02", Name = "Pharmacy", IsActive = true },
                new BusinessSubtype { Id = 603L, BusinessTypeId = 7L, Code = "HLT-03", Name = "Diagnostic Centre", IsActive = true },
                new BusinessSubtype { Id = 701L, BusinessTypeId = 8L, Code = "CON-01", Name = "Civil Contractor", IsActive = true },
                new BusinessSubtype { Id = 702L, BusinessTypeId = 8L, Code = "CON-02", Name = "Builder", IsActive = true },
                new BusinessSubtype { Id = 703L, BusinessTypeId = 8L, Code = "CON-03", Name = "Interior Contractor", IsActive = true },
                new BusinessSubtype { Id = 801L, BusinessTypeId = 9L, Code = "HOS-01", Name = "Hotel", IsActive = true },
                new BusinessSubtype { Id = 802L, BusinessTypeId = 9L, Code = "HOS-02", Name = "Guest House", IsActive = true },
                new BusinessSubtype { Id = 803L, BusinessTypeId = 9L, Code = "HOS-03", Name = "Resort", IsActive = true },
                new BusinessSubtype { Id = 804L, BusinessTypeId = 9L, Code = "HOS-04", Name = "Hostel", IsActive = true },
                new BusinessSubtype { Id = 901L, BusinessTypeId = 10L, Code = "EDU-01", Name = "School", IsActive = true },
                new BusinessSubtype { Id = 902L, BusinessTypeId = 10L, Code = "EDU-02", Name = "Coaching Centre", IsActive = true },
                new BusinessSubtype { Id = 903L, BusinessTypeId = 10L, Code = "EDU-03", Name = "Training Institute", IsActive = true },
                new BusinessSubtype { Id = 1001L, BusinessTypeId = 11L, Code = "RNT-01", Name = "Vehicle Rental", IsActive = true },
                new BusinessSubtype { Id = 1002L, BusinessTypeId = 11L, Code = "RNT-02", Name = "Equipment Rental", IsActive = true },
                new BusinessSubtype { Id = 1003L, BusinessTypeId = 11L, Code = "RNT-03", Name = "Furniture Rental", IsActive = true },
                new BusinessSubtype { Id = 1101L, BusinessTypeId = 12L, Code = "FIT-01", Name = "Gym", IsActive = true },
                new BusinessSubtype { Id = 1102L, BusinessTypeId = 12L, Code = "FIT-02", Name = "Yoga Centre", IsActive = true },
                new BusinessSubtype { Id = 1103L, BusinessTypeId = 12L, Code = "FIT-03", Name = "Fitness Studio", IsActive = true },
                new BusinessSubtype { Id = 1201L, BusinessTypeId = 13L, Code = "PRO-01", Name = "IT Company", IsActive = true },
                new BusinessSubtype { Id = 1202L, BusinessTypeId = 13L, Code = "PRO-02", Name = "Consultancy", IsActive = true },
                new BusinessSubtype { Id = 1203L, BusinessTypeId = 13L, Code = "PRO-03", Name = "Accounting Firm", IsActive = true },
                new BusinessSubtype { Id = 1301L, BusinessTypeId = 14L, Code = "LND-01", Name = "Laundry Shop", IsActive = true },
                new BusinessSubtype { Id = 1302L, BusinessTypeId = 14L, Code = "LND-02", Name = "Dry Cleaning", IsActive = true },
                new BusinessSubtype { Id = 1303L, BusinessTypeId = 14L, Code = "LND-03", Name = "Commercial Laundry", IsActive = true },
                new BusinessSubtype { Id = 1401L, BusinessTypeId = 15L, Code = "TLR-01", Name = "Men's Tailor", IsActive = true },
                new BusinessSubtype { Id = 1402L, BusinessTypeId = 15L, Code = "TLR-02", Name = "Ladies Tailor", IsActive = true },
                new BusinessSubtype { Id = 1403L, BusinessTypeId = 15L, Code = "TLR-03", Name = "Boutique", IsActive = true });
        });

        builder.Entity<Business>(entity =>
        {
            entity.Property(x => x.DefaultInventoryMode).HasMaxLength(24).HasDefaultValue("StockManaged").IsRequired();
            entity.ToTable(t => t.HasCheckConstraint("CK_Businesses_DefaultInventoryMode",
                "[DefaultInventoryMode] IN ('StockManaged', 'Untracked')"));
            entity.Property(x => x.DiscountType).HasMaxLength(24).HasDefaultValue("FixedAmount");
            entity.Property(x => x.MaximumDiscountLimit).HasPrecision(18, 2);
            entity.Property(x => x.Name).HasMaxLength(150).IsRequired();
            entity.Property(x => x.CreationKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.CountryCode).HasMaxLength(2).IsRequired();
            entity.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(x => x.TimeZoneId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ReceiptLegalName).HasMaxLength(150);
            entity.Property(x => x.ReceiptAddress).HasMaxLength(300);
            entity.Property(x => x.ReceiptPhone).HasMaxLength(25);
            entity.Property(x => x.ReceiptEmail).HasMaxLength(254);
            entity.Property(x => x.ReceiptLogo).HasMaxLength(32768);
            entity.Property(x => x.ReceiptPaperSize).HasMaxLength(12).IsRequired();
            entity.Property(x => x.ReceiptFooterText).HasMaxLength(120).IsRequired();
            entity.HasIndex(x => new { x.CreatedByUserId, x.CreationKey }).IsUnique();
            entity.HasOne<BusinessType>().WithMany()
                .HasForeignKey(x => x.BusinessTypeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BusinessSubtype>().WithMany()
                .HasForeignKey(x => new { x.BusinessSubtypeId, x.BusinessTypeId })
                .HasPrincipalKey(x => new { x.Id, x.BusinessTypeId }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<BusinessUser>(entity =>
        {
            entity.HasIndex(x => new { x.BusinessId, x.UserId }).IsUnique();
            entity.Property(x => x.RoleCode).HasMaxLength(20).IsRequired();
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<BusinessUserLocation>(entity =>
        {
            entity.HasKey(x => new { x.BusinessUserId, x.LocationId });
            entity.HasOne<BusinessUser>().WithMany().HasForeignKey(x => x.BusinessUserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<BusinessLocation>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SubscriptionPlanDraft>(entity =>
        {
            entity.HasIndex(x => x.PlanCode).IsUnique();
            entity.Property(x => x.PlanCode).HasMaxLength(30).IsRequired();
            entity.Property(x => x.CurrencyCode).HasMaxLength(3);
            entity.Property(x => x.MonthlyPrice).HasPrecision(18, 2);
            entity.Property(x => x.QuarterlyPrice).HasPrecision(18, 2);
            entity.Property(x => x.YearlyPrice).HasPrecision(18, 2);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PublishedPlanVersion>(entity =>
        {
            entity.HasIndex(x => new { x.PlanCode, x.Version }).IsUnique();
            entity.Property(x => x.PlanCode).HasMaxLength(30).IsRequired();
            entity.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(x => x.MonthlyPrice).HasPrecision(18, 2);
            entity.Property(x => x.QuarterlyPrice).HasPrecision(18, 2);
            entity.Property(x => x.YearlyPrice).HasPrecision(18, 2);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.PublishedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SubscriptionBillingDraft>(entity =>
        {
            entity.Property(x => x.PlanCode).HasMaxLength(30).IsRequired();
            entity.Property(x => x.BillingCycle).HasMaxLength(12).IsRequired();
            entity.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(x => x.RequestKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.BusinessId, x.RequestKey }).IsUnique();
            entity.HasIndex(x => new { x.BusinessId, x.PeriodStartDate })
                .IsUnique().HasFilter("[PeriodStartDate] IS NOT NULL");
            entity.Property(x => x.PeriodStartDate).HasColumnType("date");
            entity.Property(x => x.PeriodEndDate).HasColumnType("date");
            entity.HasIndex(x => new { x.CreatedAtUtc, x.Id });
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<PublishedPlanVersion>().WithMany()
                .HasForeignKey(x => x.PublishedPlanVersionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SubscriptionPaymentRequest>(entity =>
        {
            entity.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.RequestKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(24).IsRequired();
            entity.Property(x => x.ProviderOrderId).HasMaxLength(80);
            entity.HasIndex(x => x.ProviderOrderId).IsUnique()
                .HasFilter("[ProviderOrderId] IS NOT NULL");
            entity.HasIndex(x => x.BillingDraftId).IsUnique();
            entity.HasIndex(x => new { x.BusinessId, x.RequestKey }).IsUnique();
            entity.HasIndex(x => new { x.CreatedAtUtc, x.Id });
            entity.HasOne<SubscriptionBillingDraft>().WithMany()
                .HasForeignKey(x => x.BillingDraftId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SubscriptionPayment>(entity =>
        {
            entity.Property(x => x.ProviderPaymentId).HasMaxLength(80);
            entity.Property(x => x.ProviderOrderId).HasMaxLength(80);
            entity.Property(x => x.PaymentMethod).HasMaxLength(16).IsRequired();
            entity.Property(x => x.CashReceiptReference).HasMaxLength(80);
            entity.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.ActivationStatus).HasMaxLength(24).IsRequired();
            entity.HasIndex(x => x.PaymentRequestId).IsUnique();
            entity.HasIndex(x => x.ProviderPaymentId).IsUnique().HasFilter("[ProviderPaymentId] IS NOT NULL");
            entity.HasIndex(x => x.CashReceiptReference).IsUnique().HasFilter("[CashReceiptReference] IS NOT NULL");
            entity.HasOne<SubscriptionPaymentRequest>().WithMany()
                .HasForeignKey(x => x.PaymentRequestId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SubscriptionRefund>(entity =>
        {
            entity.Property(x => x.ProviderRefundId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(24).IsRequired();
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.HasIndex(x => x.ProviderRefundId).IsUnique();
            entity.HasIndex(x => x.SubscriptionPaymentId);
            entity.HasOne<SubscriptionPayment>().WithMany()
                .HasForeignKey(x => x.SubscriptionPaymentId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RazorpayWebhookEvent>(entity =>
        {
            entity.Property(x => x.EventId).HasMaxLength(100).IsRequired();
            entity.HasIndex(x => x.EventId).IsUnique();
            entity.HasOne<SubscriptionPayment>().WithMany()
                .HasForeignKey(x => x.SubscriptionPaymentId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<BillingTaxProfile>(entity =>
        {
            entity.Property(x => x.IssuerName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.IssuerAddress).HasMaxLength(300).IsRequired();
            entity.Property(x => x.IssuerGstin).HasMaxLength(15).IsRequired();
            entity.Property(x => x.IssuerStateCode).HasMaxLength(2).IsRequired();
            entity.Property(x => x.RecipientName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.RecipientAddress).HasMaxLength(300).IsRequired();
            entity.Property(x => x.RecipientGstin).HasMaxLength(15);
            entity.Property(x => x.RecipientStateCode).HasMaxLength(2).IsRequired();
            entity.Property(x => x.ServiceCode).HasMaxLength(8).IsRequired();
            entity.Property(x => x.ServiceDescription).HasMaxLength(160).IsRequired();
            entity.Property(x => x.InvoiceSeries).HasMaxLength(5).IsRequired();
            entity.Property(x => x.GstRate).HasPrecision(5, 2);
            entity.HasIndex(x => x.BusinessId).IsUnique();
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<BillingDocumentDraft>(entity =>
        {
            entity.Property(x => x.DocumentType).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
            entity.Property(x => x.DocumentNumber).HasMaxLength(16);
            entity.Property(x => x.TaxSnapshotJson).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(x => x.GrossAmount).HasPrecision(18, 2);
            entity.Property(x => x.TaxableAmount).HasPrecision(18, 2);
            entity.Property(x => x.CgstAmount).HasPrecision(18, 2);
            entity.Property(x => x.SgstAmount).HasPrecision(18, 2);
            entity.Property(x => x.IgstAmount).HasPrecision(18, 2);
            entity.HasIndex(x => x.BusinessId);
            entity.HasIndex(x => new { x.SubscriptionPaymentId, x.DocumentType }).IsUnique().HasFilter("[DocumentType] = 'Invoice'");
            entity.HasIndex(x => x.SubscriptionRefundId).IsUnique().HasFilter("[SubscriptionRefundId] IS NOT NULL");
            entity.HasIndex(x => x.OriginalDocumentId);
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SubscriptionPayment>().WithMany()
                .HasForeignKey(x => x.SubscriptionPaymentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SubscriptionRefund>().WithMany()
                .HasForeignKey(x => x.SubscriptionRefundId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BillingDocumentDraft>().WithMany()
                .HasForeignKey(x => x.OriginalDocumentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BillingTaxProfile>().WithMany()
                .HasForeignKey(x => x.BillingTaxProfileId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<BusinessSubscription>(entity =>
        {
            entity.HasIndex(x => x.BusinessId).IsUnique();
            entity.Property(x => x.PlanCode).HasMaxLength(30).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
            entity.Property(x => x.StatusBeforeSuspension).HasMaxLength(20);
            // SQL Server datetime2 and SQLite do not store DateTimeKind. These values are UTC.
            entity.Property(x => x.TrialEndsAtUtc).HasConversion(
                value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
            entity.Property(x => x.PaidStartsAtUtc).HasConversion(
                value => value, value => value.HasValue
                    ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : null);
            entity.Property(x => x.PaidEndsAtUtc).HasConversion(
                value => value, value => value.HasValue
                    ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : null);
            entity.HasOne<PublishedPlanVersion>().WithMany()
                .HasForeignKey(x => x.PaidPlanVersionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<BusinessLocation>(entity =>
        {
            entity.HasAlternateKey(x => new { x.BusinessId, x.Id });
            entity.HasIndex(x => new { x.BusinessId, x.Code }).IsUnique();
            entity.Property(x => x.Code).HasMaxLength(30).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });
        // Verified identifiers only; unverified claims must not reserve a number.
        builder.Entity<BusinessIdentifier>(entity =>
        {
            entity.Property(x => x.CountryCode).HasMaxLength(2).IsRequired();
            entity.Property(x => x.Kind).HasMaxLength(16).IsRequired();
            entity.Property(x => x.NormalizedNumber).HasMaxLength(64).IsRequired();
            entity.Property(x => x.VerificationReference).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.CountryCode, x.Kind, x.NormalizedNumber }).IsUnique();
            entity.HasIndex(x => new { x.BusinessId, x.Kind });
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BusinessLocation>().WithMany()
                .HasForeignKey(x => new { x.BusinessId, x.LocationId })
                .HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.VerifiedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(t => t.HasCheckConstraint("CK_BusinessIdentifiers_Scope",
                "[CountryCode] = 'IN' AND (([Kind] = 'FSSAI' AND [LocationId] IS NOT NULL) OR ([Kind] IN ('GSTIN','UDYAM') AND [LocationId] IS NULL))"));
        });
        builder.Entity<RetailCategory>(entity =>
        {
            entity.HasIndex(x => new { x.BusinessId, x.GlobalCategoryId }).IsUnique().HasFilter("[GlobalCategoryId] IS NOT NULL");
            entity.HasOne<GlobalCategory>().WithMany().HasForeignKey(x => x.GlobalCategoryId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.Property(x => x.NameKey).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => new { x.BusinessId, x.NameKey }).IsUnique().HasFilter("[ParentId] IS NULL");
            entity.HasIndex(x => new { x.BusinessId, x.ParentId, x.NameKey }).IsUnique().HasFilter("[ParentId] IS NOT NULL");
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<RetailCategory>().WithMany()
                .HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RetailBrand>(entity =>
        {
            entity.HasIndex(x => new { x.BusinessId, x.GlobalBrandId }).IsUnique().HasFilter("[GlobalBrandId] IS NOT NULL");
            entity.HasOne<GlobalBrand>().WithMany().HasForeignKey(x => x.GlobalBrandId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.Property(x => x.NameKey).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => new { x.BusinessId, x.NameKey }).IsUnique();
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RetailUnit>(entity =>
        {
            entity.HasIndex(x => new { x.BusinessId, x.GlobalUnitId }).IsUnique().HasFilter("[GlobalUnitId] IS NOT NULL");
            entity.HasOne<GlobalUnit>().WithMany().HasForeignKey(x => x.GlobalUnitId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.Code).HasMaxLength(12).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(60).IsRequired();
            entity.Property(x => x.NameKey).HasMaxLength(60).IsRequired();
            entity.HasIndex(x => new { x.BusinessId, x.Code }).IsUnique();
            entity.HasIndex(x => new { x.BusinessId, x.NameKey }).IsUnique();
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<GlobalCategory>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.Property(x => x.NameKey).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => x.NameKey).IsUnique().HasFilter("[ParentId] IS NULL");
            entity.HasIndex(x => new { x.ParentId, x.NameKey }).IsUnique().HasFilter("[ParentId] IS NOT NULL");
            entity.HasOne<GlobalCategory>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<GlobalBrand>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.Property(x => x.NameKey).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => x.NameKey).IsUnique();
        });

        builder.Entity<GlobalUnit>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(60).IsRequired();
            entity.Property(x => x.NameKey).HasMaxLength(60).IsRequired();
            entity.HasIndex(x => x.NameKey).IsUnique();
            entity.Property(x => x.Code).HasMaxLength(12).IsRequired();
            entity.HasIndex(x => x.Code).IsUnique();
        });

        builder.Entity<StarterTemplate>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
            entity.Property(x => x.NameKey).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Revision).IsConcurrencyToken();
            entity.HasIndex(x => x.NameKey).IsUnique();
        });
        builder.Entity<StarterTemplateProduct>(entity =>
        {
            entity.HasKey(x => new { x.StarterTemplateId, x.GlobalProductId });
            entity.HasOne<StarterTemplate>().WithMany().HasForeignKey(x => x.StarterTemplateId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<GlobalProduct>().WithMany().HasForeignKey(x => x.GlobalProductId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<GlobalProduct>(entity =>
        {
            entity.HasOne<GlobalCategory>().WithMany().HasForeignKey(x => x.GlobalCategoryId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<GlobalBrand>().WithMany().HasForeignKey(x => x.GlobalBrandId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<GlobalUnit>().WithMany().HasForeignKey(x => x.GlobalUnitId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.Revision).IsConcurrencyToken();
            entity.Property(x => x.Name).HasMaxLength(150).IsRequired();
            entity.Property(x => x.NameKey).HasMaxLength(150).IsRequired();
            entity.Property(x => x.Barcode).HasMaxLength(14);
            entity.Property(x => x.ImageUrl).HasMaxLength(2048);
            entity.Property(x => x.Brand).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Category).HasMaxLength(80).IsRequired();
            entity.Property(x => x.PackSize).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Unit).HasMaxLength(20).IsRequired();
            entity.HasIndex(x => x.Barcode).IsUnique().HasFilter("[Barcode] IS NOT NULL");
            entity.HasIndex(x => new { x.NameKey, x.Id });
            entity.Property<string>("BrandKey").HasMaxLength(80)
                .HasComputedColumnSql("UPPER([Brand])", stored: true);
            entity.Property<string>("PackSizeKey").HasMaxLength(40)
                .HasComputedColumnSql("UPPER([PackSize])", stored: true);
            entity.HasIndex("NameKey", "BrandKey", "PackSizeKey", "Unit")
                .IsUnique().HasFilter("[Barcode] IS NULL");
            entity.HasIndex("NameKey", "GlobalBrandId", "PackSizeKey", "GlobalUnitId")
                .IsUnique().HasFilter("[Barcode] IS NULL AND [GlobalUnitId] IS NOT NULL AND [GlobalBrandId] IS NOT NULL");
            entity.HasIndex("NameKey", "PackSizeKey", "GlobalUnitId")
                .IsUnique().HasFilter("[Barcode] IS NULL AND [GlobalUnitId] IS NOT NULL AND [GlobalBrandId] IS NULL AND [Brand] = ''");
        });

        builder.Entity<RetailProduct>(entity =>
        {
            entity.Property(x => x.InventoryMode).HasMaxLength(24).HasDefaultValue("StockManaged").IsRequired();
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailProducts_InventoryMode",
                "[InventoryMode] IN ('StockManaged', 'Untracked')"));
            entity.Property(x => x.UntrackedUnitCost).HasPrecision(18, 2);
            if (Database.IsSqlServer())
                entity.ToTable(t => t.HasCheckConstraint("CK_RetailProducts_UntrackedUnitCost",
                    "[UntrackedUnitCost] IS NULL OR ([InventoryMode] = 'Untracked' AND [UntrackedUnitCost] >= 0 AND [UntrackedUnitCost] <= 9999999999.99)"));
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailProducts_ReorderLevel",
                "[ReorderLevel] IS NULL OR [ReorderLevel] >= 0"));
            entity.Property(x => x.ReorderLevel).HasPrecision(18, 3);
            entity.Property(x => x.Name).HasMaxLength(150).IsRequired();
            entity.Property(x => x.Sku).HasMaxLength(50).IsRequired();
            entity.Property(x => x.ImageUrl).HasMaxLength(2048);
            entity.Property(x => x.Barcode).HasMaxLength(64);
            entity.Property(x => x.SalePrice).HasPrecision(18, 2);
            entity.Property(x => x.TaxClassification).HasMaxLength(30).IsRequired();
            entity.HasIndex(x => new { x.BusinessId, x.Name, x.Id });
            entity.HasIndex(x => new { x.BusinessId, x.Sku }).IsUnique();
            entity.HasIndex(x => new { x.BusinessId, x.GlobalProductId })
                .IsUnique().HasFilter("[GlobalProductId] IS NOT NULL");
            entity.HasOne<GlobalProduct>().WithMany()
                .HasForeignKey(x => x.GlobalProductId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => new { x.BusinessId, x.Barcode })
                .IsUnique().HasFilter("[Barcode] IS NOT NULL");
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<RetailCategory>().WithMany()
                .HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailUnit>().WithMany()
                .HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailBrand>().WithMany()
                .HasForeignKey(x => x.BrandId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RetailProductUnit>(entity =>
        {
            entity.ToTable("RetailProductUnits", t => t.HasCheckConstraint("CK_RetailProductUnits_Factor",
                "[Factor] > 0 AND [Factor] <= 9999999.999"));
            entity.HasKey(x => new { x.ProductId, x.UnitId });
            entity.Property(x => x.Factor).HasPrecision(18, 3);
            entity.Property(x => x.SalePrice).HasPrecision(18, 2);
            entity.HasOne<RetailProduct>().WithMany(x => x.Conversions)
                .HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<RetailUnit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RetailSupplier>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.NameKey).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Phone).HasMaxLength(25).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(160).IsRequired();
            entity.HasIndex(x => new { x.BusinessId, x.NameKey }).IsUnique();
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RetailCustomer>(entity =>
        {
            entity.Property(x => x.CreditLimit).HasPrecision(18, 2);
            entity.Property(x => x.Address).HasMaxLength(300);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.NameKey).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Phone).HasMaxLength(25).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(160).IsRequired();
            entity.HasIndex(x => new { x.BusinessId, x.NameKey });
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<RetailStockBalance>(entity =>
        {
            entity.ToTable(x => x.HasCheckConstraint("CK_RetailStockBalances_Quantity", "[Quantity] >= 0"));
            entity.Property(x => x.Quantity).HasPrecision(18, 3);
            entity.Property(x => x.InventoryValue).HasPrecision(24, 2);
            entity.HasIndex(x => new { x.BusinessId, x.LocationId, x.ProductId }).IsUnique();
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BusinessLocation>().WithMany()
                .HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailProduct>().WithMany()
                .HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RetailHeldBill>(entity =>
        {
            entity.Property(x => x.DiscountAmount).HasPrecision(18, 2);
            entity.Property(x => x.RequestKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ResolutionKey).HasMaxLength(80);
            entity.Property(x => x.Status).HasMaxLength(12).IsRequired();
            entity.Property(x => x.ItemsJson).HasMaxLength(40000).IsRequired();
            entity.Property(x => x.Total).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.BusinessId, x.ActorUserId, x.RequestKey }).IsUnique();
            entity.HasIndex(x => new { x.BusinessId, x.ActorUserId, x.LocationId, x.Status, x.Id });
            entity.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BusinessLocation>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailCustomer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailHeldBills_State", "[Total] > 0 AND (([Status] = 'Held' AND [ResolutionKey] IS NULL AND [ResolvedAtUtc] IS NULL) OR ([Status] IN ('Resumed','Cancelled') AND [ResolutionKey] IS NOT NULL AND [ResolvedAtUtc] IS NOT NULL))"));
        });
        builder.Entity<RetailCashSale>(entity =>
        {
            entity.Property(x => x.DiscountAmount).HasPrecision(18, 2);
            entity.Property(x => x.PricingPolicy).HasMaxLength(160);
            entity.HasOne<RetailCashRegisterSession>().WithMany().HasForeignKey(x => x.RegisterSessionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.MerchantLegalName).HasMaxLength(150);
            entity.Property(x => x.MerchantAddress).HasMaxLength(300);
            entity.Property(x => x.MerchantPhone).HasMaxLength(25);
            entity.Property(x => x.MerchantEmail).HasMaxLength(254);
            entity.Property(x => x.CustomerName).HasMaxLength(120);
            entity.Property(x => x.CustomerPhone).HasMaxLength(25);
            entity.Property(x => x.CustomerAddress).HasMaxLength(300);
            entity.Property(x => x.MerchantLogo).HasMaxLength(32768);
            entity.Property(x => x.BusinessName).HasMaxLength(150);
            entity.Property(x => x.LocationName).HasMaxLength(120);
            entity.Property(x => x.TimeZoneId).HasMaxLength(80);
            entity.Property(x => x.RequestKey).HasMaxLength(80);
            entity.Property(x => x.CurrencyCode).HasMaxLength(3);
            entity.Property(x => x.Total).HasPrecision(18, 2);
            entity.Property(x => x.Tendered).HasPrecision(18, 2);
            entity.Property(x => x.InitialCashAmount).HasPrecision(18, 2);
            entity.Property(x => x.InitialUpiAmount).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.BusinessId, x.PostedAtUtc, x.Id });
            entity.HasIndex(x => new { x.BusinessId, x.CustomerId, x.CreditDueDate });
            entity.HasIndex(x => new { x.BusinessId, x.CashierId, x.RequestKey }).IsUnique();
            entity.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BusinessLocation>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CashierId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RetailCashSaleLine>(entity =>
        {
            entity.Property(x => x.InventoryMode).HasMaxLength(24).HasDefaultValue("StockManaged").IsRequired();
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailCashSaleLine_InventoryMode",
                "[InventoryMode] IN ('StockManaged', 'Untracked')"));
            entity.Property(x => x.UntrackedUnitCost).HasPrecision(18, 2);
            if (Database.IsSqlServer())
                entity.ToTable(t => t.HasCheckConstraint("CK_RetailCashSaleLine_UntrackedUnitCost",
                    "[UntrackedUnitCost] IS NULL OR ([InventoryMode] = 'Untracked' AND [UntrackedUnitCost] >= 0 AND [UntrackedUnitCost] <= 9999999999.99)"));
            entity.Property(x => x.ProductSku).HasMaxLength(50);
            entity.Property(x => x.UnitCode).HasMaxLength(12);
            entity.Property(x => x.BaseUnitCode).HasMaxLength(12);
            entity.Property(x => x.ConversionFactor).HasPrecision(18, 3);
            entity.Property(x => x.LineTotal).HasPrecision(18, 2);
            entity.Property(x => x.OriginalUnitPrice).HasPrecision(18, 2);
            entity.Property(x => x.AllocatedDiscount).HasPrecision(18, 2);
            // SQL Server stores decimals numerically. SQLite test storage uses TEXT affinity,
            // where comparing decimal text to numeric literals would reject valid sales.
            // The API validates three-decimal quantities on both providers.
            if (Database.IsSqlServer())
                entity.ToTable(x => x.HasCheckConstraint("CK_RetailCashSaleLine_Quantity",
                    "[Quantity] >= 0.001 AND [Quantity] <= 1000000"));
            entity.Property(x => x.Quantity).HasPrecision(18, 3);
            entity.Property(x => x.ProductName).HasMaxLength(200);
            entity.Property(x => x.UnitPrice).HasPrecision(18, 2);
            entity.HasOne<RetailProduct>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailCashSale>().WithMany(x => x.Lines).HasForeignKey(x => x.SaleId);
        });

        builder.Entity<RetailCashRegisterMovement>(entity =>
        {
            entity.Property(x => x.RequestKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.Reason).HasMaxLength(200).IsRequired();
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailCashRegisterMovements_Amount", "[Amount] > 0"));
            entity.HasIndex(x => new { x.RegisterSessionId, x.RequestKey }).IsUnique();
            entity.HasOne<RetailCashRegisterSession>().WithMany().HasForeignKey(x => x.RegisterSessionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RetailCashRegisterSession>(entity =>
        {
            entity.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(x => x.RequestKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.OpeningCash).HasPrecision(18, 2);
            entity.Property(x => x.ClosingExpectedCash).HasPrecision(18, 2);
            entity.Property(x => x.ClosingActualCash).HasPrecision(18, 2);
            entity.Property(x => x.ClosingRequestKey).HasMaxLength(80);
            entity.Property(x => x.ClosingReason).HasMaxLength(200);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ClosedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_RetailCashRegisterSessions_AmountsAndDates",
                    "[OpeningCash] >= 0 AND ([ClosedAtUtc] IS NULL OR [ClosedAtUtc] >= [OpenedAtUtc])");
                t.HasCheckConstraint("CK_RetailCashRegisterSessions_Closing", "[ClosingExpectedCash] IS NULL AND [ClosingActualCash] IS NULL AND [ClosedByUserId] IS NULL AND [ClosingRequestKey] IS NULL AND [ClosingReason] IS NULL OR ([ClosedAtUtc] IS NOT NULL AND [ClosingExpectedCash] IS NOT NULL AND [ClosingActualCash] IS NOT NULL AND [ClosingActualCash] >= 0 AND [ClosedByUserId] IS NOT NULL AND [ClosingRequestKey] IS NOT NULL AND [ClosingReason] IS NOT NULL)");
            });
            entity.HasIndex(x => new { x.BusinessId, x.RequestKey }).IsUnique();
            entity.HasIndex(x => new { x.BusinessId, x.LocationId, x.ActorUserId })
                .IsUnique().HasFilter("[ClosedAtUtc] IS NULL");
            entity.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BusinessLocation>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RetailCreditPayment>(entity =>
        {
            entity.Property(x => x.Method).HasMaxLength(8).HasDefaultValue("Cash").IsRequired();
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailCreditPayment_Method",
                "[Method] IN ('Cash', 'UPI') AND ([Method] = 'Cash' OR [RegisterSessionId] IS NULL)"));
            entity.HasOne<RetailCashRegisterSession>().WithMany().HasForeignKey(x => x.RegisterSessionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.RequestKey).HasMaxLength(80);
            entity.HasIndex(x => new { x.BusinessId, x.RequestKey }).IsUnique();
            entity.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailCashSale>().WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<RetailCashReturn>(entity =>
        {
            entity.HasOne<RetailCashRegisterSession>().WithMany().HasForeignKey(x => x.RegisterSessionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.RequestKey).HasMaxLength(80);
            entity.Property(x => x.Reason).HasMaxLength(200);
            entity.Property(x => x.Total).HasPrecision(18, 2);
            entity.Property(x => x.NetCashSettlement).HasPrecision(18, 2);
            entity.Property(x => x.NetUpiSettlement).HasPrecision(18, 2);
            entity.Property(x => x.ExchangeAppliedAmount).HasPrecision(18, 2);
            entity.Property(x => x.CashRefundAmount).HasPrecision(18, 2);
            entity.Property(x => x.UpiRefundAmount).HasPrecision(18, 2);
            entity.Property(x => x.CreditAdjustmentAmount).HasPrecision(18, 2);
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailCashReturns_Allocation",
                "([NetUpiSettlement] IS NULL AND [ExchangeAppliedAmount] IS NULL AND (([CashRefundAmount] IS NULL AND [UpiRefundAmount] IS NULL AND [CreditAdjustmentAmount] IS NULL) OR ([CashRefundAmount] IS NOT NULL AND [UpiRefundAmount] IS NOT NULL AND [CreditAdjustmentAmount] IS NOT NULL AND [ReplacementSaleId] IS NULL AND [CashRefundAmount] >= 0 AND [UpiRefundAmount] >= 0 AND [CreditAdjustmentAmount] >= 0 AND [CashRefundAmount] + [UpiRefundAmount] + [CreditAdjustmentAmount] = [Total] AND ([CashRefundAmount] > 0 OR [RegisterSessionId] IS NULL)))) OR ([NetUpiSettlement] IS NOT NULL AND [ExchangeAppliedAmount] IS NOT NULL AND [ReplacementSaleId] IS NOT NULL AND [NetCashSettlement] IS NOT NULL AND [CashRefundAmount] IS NOT NULL AND [UpiRefundAmount] IS NOT NULL AND [CreditAdjustmentAmount] IS NOT NULL AND [ExchangeAppliedAmount] >= 0 AND [CreditAdjustmentAmount] >= 0 AND [CashRefundAmount] >= 0 AND [UpiRefundAmount] >= 0 AND [CashRefundAmount] = CASE WHEN [NetCashSettlement] < 0 THEN -[NetCashSettlement] ELSE 0 END AND [UpiRefundAmount] = CASE WHEN [NetUpiSettlement] < 0 THEN -[NetUpiSettlement] ELSE 0 END AND (([NetCashSettlement] >= 0 AND [NetUpiSettlement] >= 0) OR ([NetCashSettlement] <= 0 AND [NetUpiSettlement] <= 0)) AND [ExchangeAppliedAmount] + [CreditAdjustmentAmount] + [CashRefundAmount] + [UpiRefundAmount] = [Total] AND ([NetCashSettlement] <> 0 OR [RegisterSessionId] IS NULL))"));
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailCashReturns_ExchangeLink",
                "([ReplacementSaleId] IS NULL AND [NetCashSettlement] IS NULL) OR ([ReplacementSaleId] IS NOT NULL AND [NetCashSettlement] IS NOT NULL AND [ReplacementSaleId] <> [SaleId])"));
            entity.HasIndex(x => x.ReplacementSaleId).IsUnique().HasFilter("[ReplacementSaleId] IS NOT NULL");
            entity.HasIndex(x => new { x.BusinessId, x.PostedAtUtc, x.Id });
            entity.HasIndex(x => new { x.BusinessId, x.RequestKey }).IsUnique();
            entity.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailCashSale>().WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailCashSale>().WithMany().HasForeignKey(x => x.ReplacementSaleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<RetailCashReturnLine>(entity =>
        {
            entity.ToTable("RetailCashReturnLines");
            entity.Property(x => x.Quantity).HasPrecision(18, 3);
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.ReturnId, x.SaleLineId }).IsUnique();
            entity.HasOne<RetailCashReturn>().WithMany(x => x.Lines).HasForeignKey(x => x.ReturnId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailCashSaleLine>().WithMany().HasForeignKey(x => x.SaleLineId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RetailStockTransfer>(entity =>
        {
            entity.Property(x => x.RequestKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.CreationIntent).HasMaxLength(8);
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.BusinessId, x.RequestKey }).IsUnique();
            entity.HasIndex(x => new { x.BusinessId, x.FromLocationId, x.Id });
            entity.HasIndex(x => new { x.BusinessId, x.ToLocationId, x.Id });
            entity.HasIndex(x => x.FromLocationId);
            entity.HasIndex(x => x.ToLocationId);
            entity.HasIndex(x => x.RequestedByUserId);
            entity.HasIndex(x => x.ApprovedByUserId);
            entity.HasIndex(x => x.DispatchedByUserId);
            entity.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BusinessLocation>().WithMany().HasForeignKey(x => x.FromLocationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BusinessLocation>().WithMany().HasForeignKey(x => x.ToLocationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.DispatchedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailStockTransfers_Valid", "[FromLocationId] <> [ToLocationId] AND [Status] IN ('Draft','Requested','Approved','InTransit','Completed','Cancelled')"));
        });

        builder.Entity<RetailStockTransferLine>(entity =>
        {
            entity.Property(x => x.Quantity) .HasPrecision(18, 3);
            entity.Property(x => x.UnitCode).HasMaxLength(12).IsRequired();
            entity.HasIndex(x => new { x.TransferId, x.ProductId }).IsUnique();
            entity.HasIndex(x => x.ProductId);
            entity.HasOne<RetailStockTransfer>().WithMany().HasForeignKey(x => x.TransferId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailProduct>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailStockTransferLines_Valid", "[Quantity] > 0"));
        });

        builder.Entity<RetailStockTransferReceipt>(entity =>
        {
            entity.Property(x => x.Quantity) .HasPrecision(18, 3);
            entity.Property(x => x.AllocatedValue).HasPrecision(24, 2);
            entity.Property(x => x.Kind).HasMaxLength(12).IsRequired();
            entity.Property(x => x.RequestKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.BusinessId, x.RequestKey }).IsUnique();
            entity.HasIndex(x => x.TransferLineId);
            entity.HasIndex(x => x.ActorUserId);
            entity.HasOne<RetailStockTransferLine>().WithMany().HasForeignKey(x => x.TransferLineId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailStockTransferReceipts_Valid", "[Quantity] > 0 AND [Kind] IN ('Received','Damaged','Missing','Returned')"));
        });

        builder.Entity<RetailStockMovement>(entity =>
        {
            entity.Property(x => x.SourceType).HasMaxLength(30).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(200);
            entity.Property(x => x.QuantityChange).HasPrecision(18, 3);
            entity.Property(x => x.BalanceAfter).HasPrecision(18, 3);
            entity.Property(x => x.OpeningUnitCost).HasPrecision(18, 2);
            entity.Property(x => x.MovementValue).HasPrecision(24, 2);
            entity.HasIndex(x => new { x.BusinessId, x.LocationId, x.ProductId, x.Id });
            entity.HasIndex(x => new { x.BusinessId, x.LocationId, x.ProductId, x.SourceType })
                .IsUnique().HasFilter("[SourceType] = 'Opening'");
            entity.HasIndex(x => new { x.BusinessId, x.SourceType, x.SourceId })
                .IsUnique().HasFilter("[SourceId] IS NOT NULL");
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BusinessLocation>().WithMany()
                .HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailProduct>().WithMany()
                .HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<RetailStockAdjustment>(entity =>
        {
            entity.Property(x => x.PostedUnitCost).HasPrecision(18, 4);
            entity.Property(x => x.CostEvidence).HasMaxLength(500);
            entity.Property(x => x.SystemQuantity).HasPrecision(18, 3);
            entity.Property(x => x.CountedQuantity).HasPrecision(18, 3);
            entity.Property(x => x.Reason).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Remarks).HasMaxLength(500);
            entity.Property(x => x.ReviewRemarks).HasMaxLength(500);
            entity.Property(x => x.Status).HasMaxLength(25).IsRequired();
            entity.HasIndex(x => new { x.BusinessId, x.LocationId, x.Id });
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BusinessLocation>().WithMany()
                .HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailProduct>().WithMany()
                .HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.PostedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<RetailPurchaseOrder>(entity =>
        {
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
            entity.Property(x => x.CreationKey).HasMaxLength(80);
            entity.HasIndex(x => new { x.BusinessId, x.Status });
            entity.HasIndex(x => new { x.BusinessId, x.CreatedByUserId, x.CreationKey })
                .IsUnique().HasFilter("[CreationKey] IS NOT NULL");
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<BusinessLocation>().WithMany()
                .HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailSupplier>().WithMany()
                .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RetailPurchaseOrderLine>(entity =>
        {
            entity.Property(x => x.ExpectedSalePrice).HasPrecision(18, 2);
            entity.Property(x => x.ProposedSalePrice).HasPrecision(18, 2);
            entity.Property(x => x.OrderedQuantity).HasPrecision(18, 3);
            entity.Property(x => x.SelectedUnitCode).HasMaxLength(12);
            entity.Property(x => x.ConversionFactor).HasPrecision(18, 3);
            entity.Property(x => x.UnitCost).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.PurchaseOrderId, x.ProductId }).IsUnique()
                .HasFilter("[SelectedUnitId] IS NULL");
            entity.HasIndex(x => new { x.PurchaseOrderId, x.ProductId, x.SelectedUnitId }).IsUnique()
                .HasFilter("[SelectedUnitId] IS NOT NULL");
            entity.HasOne<RetailPurchaseOrder>().WithMany()
                .HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailProduct>().WithMany()
                .HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RetailReceiving>(entity =>
        {
            entity.Property(x => x.Status).HasMaxLength(20).IsRequired();
            entity.Property(x => x.CreationKey).HasMaxLength(80);
            entity.HasIndex(x => new { x.BusinessId, x.PurchaseOrderId, x.Status });
            entity.HasIndex(x => new { x.BusinessId, x.PurchaseOrderId, x.CreatedByUserId, x.CreationKey })
                .IsUnique().HasFilter("[CreationKey] IS NOT NULL");
            entity.HasOne<Business>().WithMany()
                .HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailPurchaseOrder>().WithMany()
                .HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.PostedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RetailSupplierDocument>(entity =>
        {
            entity.Property(x => x.Kind).HasMaxLength(12).IsRequired();
            entity.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(x => x.Reference).HasMaxLength(120).IsRequired();
            entity.Property(x => x.RequestKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.BusinessId, x.RequestKey }).IsUnique();
            entity.HasIndex(x => new { x.BusinessId, x.SupplierId, x.Kind, x.Reference }).IsUnique();
            entity.HasIndex(x => x.ReceivingId).IsUnique().HasFilter("[Kind] = 'Invoice'");
            entity.HasIndex(x => x.PurchaseReturnId).IsUnique().HasFilter("[PurchaseReturnId] IS NOT NULL");
            entity.HasIndex(x => x.SupplierId);
            entity.HasIndex(x => x.ActorUserId);
            entity.HasIndex(x => new { x.ReceivingId, x.Kind });
            entity.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailSupplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailReceiving>().WithMany().HasForeignKey(x => x.ReceivingId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailPurchaseReturn>().WithMany().HasForeignKey(x => x.PurchaseReturnId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailSupplierDocuments_KindAmount", "[Amount] > 0 AND (([Kind] = 'CreditNote' AND [PurchaseReturnId] IS NOT NULL) OR ([Kind] IN ('Invoice', 'Payment') AND [PurchaseReturnId] IS NULL))"));
        });

        builder.Entity<RetailPurchaseReturn>(entity =>
        {
            entity.Property(x => x.Quantity).HasPrecision(18, 3);
            entity.Property(x => x.RequestKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.BusinessId, x.RequestKey }).IsUnique();
            entity.HasIndex(x => new { x.ReceivingLineId, x.BusinessId });
            entity.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailReceivingLine>().WithMany().HasForeignKey(x => x.ReceivingLineId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(t => t.HasCheckConstraint("CK_RetailPurchaseReturns_Quantity", "[Quantity] > 0"));
        });

        builder.Entity<RetailReceivingLine>(entity =>
        {
            entity.Property(x => x.PreviousSalePrice).HasPrecision(18, 2);
            entity.Property(x => x.ResultingSalePrice).HasPrecision(18, 2);
            entity.Property(x => x.SalePriceOutcome).HasMaxLength(24);
            entity.Property(x => x.Quantity).HasPrecision(18, 3);
            entity.HasIndex(x => new { x.ReceivingId, x.PurchaseOrderLineId }).IsUnique();
            entity.HasOne<RetailReceiving>().WithMany()
                .HasForeignKey(x => x.ReceivingId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<RetailPurchaseOrderLine>().WithMany()
                .HasForeignKey(x => x.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
        });

    }
}
