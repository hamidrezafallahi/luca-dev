namespace Application.Common.Interfaces;

// A registered adapter does not imply enablement. Bound dispatch requires an
// explicit deployment release gate, live configuration and an active method row.
public sealed class PaymentProviderResolver
{
    public const string LegacyProviderCode = "Zarinpal";
    private readonly Dictionary<string, IPaymentGateway> _providers;

    public PaymentProviderResolver(IEnumerable<IPaymentGateway> providers)
    {
        _providers = providers.ToDictionary(p => p.Code, StringComparer.Ordinal);
    }

    public IPaymentGateway? FindRegistered(string? code) =>
        code != null && _providers.TryGetValue(code, out var provider) ? provider : null;

    public IPaymentGateway? ResolveForNewPayment(string? code) =>
        FindRegistered(code) is { CanStart: true } provider &&
        (code == LegacyProviderCode || provider is IBoundPaymentGateway &&
            provider is IPaymentStorefrontRelease { ReleaseApproved: true, Environment: "live" }) ? provider : null;

    public IPaymentGateway[] RegisteredProviders() => _providers.Values.OrderBy(p => p.Code).ToArray();

    // Historical records have no provider identity; the old implementation only dispatched
    // through this adapter. Never fall back to the currently selected/default method.
    public IPaymentGateway? ResolveLegacy() => FindRegistered(LegacyProviderCode);

    public string[] AvailableMethodCodes() =>
        _providers.Keys.Where(code => ResolveForNewPayment(code) != null).ToArray();
}
