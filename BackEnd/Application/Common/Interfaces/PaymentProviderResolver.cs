namespace Application.Common.Interfaces;

// Until PAY-03 stores immutable provider/account/environment on each attempt, only the
// existing single-provider ledger may dispatch. Registering another adapter is not enablement.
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
        code == LegacyProviderCode && FindRegistered(code) is { CanStart: true } provider ? provider : null;

    // Historical records have no provider identity; the old implementation only dispatched
    // through this adapter. Never fall back to the currently selected/default method.
    public IPaymentGateway? ResolveLegacy() => FindRegistered(LegacyProviderCode);

    public string[] AvailableMethodCodes() =>
        _providers.Keys.Where(code => ResolveForNewPayment(code) != null).ToArray();
}
