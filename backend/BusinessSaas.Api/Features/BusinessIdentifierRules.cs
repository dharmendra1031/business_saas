using System.Text.RegularExpressions;

namespace BusinessSaas.Api.Features;

internal static class BusinessIdentifierRules
{
    // Syntax only, not issuer verification or proof of ownership.
    internal static bool TryNormalize(string? country, string? kind, string? number, out string normalized)
    {
        normalized = "";
        if (!string.Equals(country?.Trim(), "IN", StringComparison.OrdinalIgnoreCase) ||
            number is null || number.Length > 128) return false;
        if (number.Any(c => !(c is >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z' or ' ' or '-')))
            return false;
        var value = number.Replace(" ", "").ToUpperInvariant();
        switch (kind?.Trim().ToUpperInvariant())
        {
            case "FSSAI":
                if (!Regex.IsMatch(value, @"\A[12][0-9]{13}\z")) return false;
                break;
            case "GSTIN":
                // Regular PAN-based business registrations; special cases require review.
                if (!Regex.IsMatch(value, @"\A[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]\z")) return false;
                break;
            case "UDYAM":
                if (Regex.IsMatch(value, @"\AUDYAM[A-Z]{2}[0-9]{9}\z"))
                    value = $"{value[..5]}-{value[5..7]}-{value[7..9]}-{value[9..]}";
                if (!Regex.IsMatch(value, @"\AUDYAM-[A-Z]{2}-[0-9]{2}-[0-9]{7}\z")) return false;
                break;
            default:
                return false;
        }
        normalized = value;
        return true;
    }
}
