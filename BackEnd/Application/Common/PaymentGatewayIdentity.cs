namespace Application.Common;

// Shared validation for existing ledger identifiers. URL construction belongs to each adapter.
public static class PaymentGatewayIdentity
{
    public static bool IsAuthority(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 200 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_');
    public static bool IsReference(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 200 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_');
}
