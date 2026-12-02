namespace BusinessSaas.Api.Data;

// Catalogue classification is independent of installed capabilities and release policy.
public sealed class BusinessSubtype
{
    public long Id { get; set; }
    public long BusinessTypeId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}
