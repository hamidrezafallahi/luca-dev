namespace Application.Common;

// Existing application is wired to one Zarinpal gateway. Do not follow a provider-supplied redirect URL.
public static class PaymentGatewayIdentity
{
    public static bool IsAuthority(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 200 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_');
    public static bool IsReference(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 200 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_');
    public static string StartUrl(string authority) =>
        IsAuthority(authority) ? "https://www.zarinpal.com/pg/StartPay/" + authority :
            throw new ArgumentException("Invalid gateway authority.", nameof(authority));
}
