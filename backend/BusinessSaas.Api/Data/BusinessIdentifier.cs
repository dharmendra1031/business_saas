namespace BusinessSaas.Api.Data;

// Reserved for independently reviewed identifiers. No public claim endpoint yet.
public sealed class BusinessIdentifier
{
    public long Id { get; set; }
    public long BusinessId { get; set; }
    public long? LocationId { get; set; }
    public string CountryCode { get; set; } = "";
    public string Kind { get; set; } = "";
    public string NormalizedNumber { get; set; } = "";
    public long VerifiedByUserId { get; set; }
    public DateTime VerifiedAtUtc { get; set; }
    public string VerificationReference { get; set; } = "";
}
