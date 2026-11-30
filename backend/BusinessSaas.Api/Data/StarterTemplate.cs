namespace BusinessSaas.Api.Data;

public sealed class StarterTemplate
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public int Revision { get; set; }
}

public sealed class StarterTemplateProduct
{
    public long StarterTemplateId { get; set; }
    public long GlobalProductId { get; set; }
}
