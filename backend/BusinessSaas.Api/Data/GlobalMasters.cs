namespace BusinessSaas.Api.Data;

public sealed class GlobalCategory
{
    public long Id { get; set; }
    public long? ParentId { get; set; }
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class GlobalBrand
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class GlobalUnit
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public bool IsActive { get; set; } = true;
}
