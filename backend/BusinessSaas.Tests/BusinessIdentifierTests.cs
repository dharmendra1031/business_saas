using BusinessSaas.Api.Data;
using BusinessSaas.Api.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class BusinessIdentifierTests
{
    [Theory]
    [InlineData("FSSAI", " 2 1234567890123 ", "21234567890123")]
    [InlineData("GSTIN", "09abcde1234f1z5", "09ABCDE1234F1Z5")]
    [InlineData("UDYAM", "udyam-up-01-1234567", "UDYAM-UP-01-1234567")]
    [InlineData("UDYAM", "UDYAMUP011234567", "UDYAM-UP-01-1234567")]
    public void Normalizes_format_only(string kind, string value, string expected)
    {
        Assert.True(BusinessIdentifierRules.TryNormalize("IN", kind, value, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("IN", "FSSAI", "31234567890123")]
    [InlineData("IN", "FSSAI", "2123456789012")]
    [InlineData("IN", "GSTIN", "09ABCDE1234F1")]
    [InlineData("IN", "UDYAM", "UDYAM-UP-1-1234567")]
    [InlineData("IN", "FSSAI", "２1234567890123")]
    [InlineData("IN", "FSSAI", "2123456789012/3")]
    [InlineData("IN", "SHOP_LICENSE", "123")]
    [InlineData("AE", "FSSAI", "21234567890123")]
    public void Rejects_invalid_or_unsupported_identifiers(string country, string kind, string value)
    {
        Assert.False(BusinessIdentifierRules.TryNormalize(country, kind, value, out _));
    }

    [Fact]
    public async Task Registry_rejects_duplicate_number_wrong_branch_and_missing_scope()
    {
        using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        db.Users.Add(new AppUser { Id = 101, UserName = "reviewer" });
        await db.SaveChangesAsync();
        db.Businesses.AddRange(
            new Business { Id = 1001, Name = "Shop A", BusinessTypeId = 1, CreatedByUserId = 101,
                CreationKey = "identity-test-a", CountryCode = "IN", CurrencyCode = "INR", TimeZoneId = "Asia/Kolkata" },
            new Business { Id = 1002, Name = "Shop B", BusinessTypeId = 1, CreatedByUserId = 101,
                CreationKey = "identity-test-b", CountryCode = "IN", CurrencyCode = "INR", TimeZoneId = "Asia/Kolkata" });
        await db.SaveChangesAsync();
        db.BusinessLocations.AddRange(
            new BusinessLocation { Id = 201, BusinessId = 1001, Name = "A" },
            new BusinessLocation { Id = 202, BusinessId = 1002, Name = "B" });
        await db.SaveChangesAsync();
        BusinessIdentifier Record(long business, long? location, string number, string kind = "FSSAI") =>
            new() { BusinessId = business, LocationId = location, CountryCode = "IN", Kind = kind,
                NormalizedNumber = number, VerifiedByUserId = 101, VerifiedAtUtc = DateTime.UtcNow,
                VerificationReference = "synthetic test evidence" };
        db.BusinessIdentifiers.Add(Record(1001, 201, "21234567890123"));
        db.BusinessIdentifiers.Add(Record(1001, null, "UDYAM-UP-01-1234567", "UDYAM"));
        await db.SaveChangesAsync();
        foreach (var invalid in new[] {
            Record(1002, 202, "21234567890123"),
            Record(1001, 202, "21234567890124"),
            Record(1001, null, "21234567890125"),
            Record(1001, 201, "UDYAM-UP-01-1234568", "UDYAM") })
        {
            db.BusinessIdentifiers.Add(invalid);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            db.Entry(invalid).State = EntityState.Detached;
        }
        Assert.Equal(2, await db.BusinessIdentifiers.CountAsync());
    }
}
