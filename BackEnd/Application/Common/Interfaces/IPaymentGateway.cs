using Application.Dtos;

namespace Application.Common.Interfaces;

public interface IPaymentGateway
{
    string Code { get; }
    bool CanStart { get; }
    bool SupportsAmount(decimal amount);
    string? CreateCallbackUrl(int orderId);
    // Construct or validate the URL inside the trusted adapter, never in the browser.
    string? GetPaymentUrl(string providerPaymentId);
    bool ShouldVerifyCallback(string status);

    Task<PaymentRequestResult> RequestPaymentAsync(decimal amount, string callbackUrl, string description);
    Task<PaymentVerifyResult> VerifyPaymentAsync(string authority, decimal amount);
}

// Optional capabilities: absence means unsupported, not success. No generic HTTP scripting.
public interface IPaymentStatusGateway
{
    Task<ProviderPaymentObservation> GetPaymentStatusAsync(string providerPaymentId, CancellationToken ct);
    Task<IReadOnlyList<ProviderPaymentObservation>> FindByOrderAsync(string externalOrderId, CancellationToken ct);
}

public interface IPaymentCancellationGateway
{
    Task<ProviderPaymentObservation> CancelPaymentAsync(string providerPaymentId, CancellationToken ct);
}

public interface IPaymentWebhookGateway
{
    // Null means unauthenticated or invalid; even authenticated notices are not settlement evidence.
    ProviderPaymentNotice? AuthenticateWebhook(ReadOnlyMemory<byte> body,
        IReadOnlyDictionary<string, string> headers, DateTimeOffset now);
}

public enum ProviderPaymentState { Unknown, Pending, Confirmed, Failed, Cancelled, Expired }
public sealed record ProviderPaymentObservation(string ProviderPaymentId, string? ExternalOrderId,
    ProviderPaymentState State, decimal? OriginalAmount, decimal? PayableAmount, string? Currency);
public sealed record ProviderPaymentNotice(string EventId, string? ProviderPaymentId,
    string EventType = "", bool IsTest = false, string? MerchantIdentity = null, string? ExternalOrderId = null);

// The application must persist these identities and amounts before enabling bound dispatch.
public sealed record PaymentProviderBinding(string StoreId, string Environment, string ExternalOrderId);
public sealed record BoundPaymentRequest(PaymentProviderBinding Binding, decimal OriginalAmount, string? Description);
public sealed record BoundPaymentEvidence(PaymentProviderBinding Binding, string ProviderPaymentId,
    decimal OriginalAmount, decimal PayableAmount, decimal Fee, string FeePayer, decimal UniqueAdjustment);
public sealed record BoundPaymentObservation(BoundPaymentEvidence Evidence, ProviderPaymentState State,
    string PaymentUrl, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    DateTimeOffset? PaidAt, DateTimeOffset? VerifiedAt, string? ConfirmationSource);
public sealed record BoundPaymentVerification(BoundPaymentObservation Payment, bool Verified,
    bool AlreadyVerified, bool RequiresReconciliation);
public sealed record PaymentProviderHealth(string StoreId, string Environment, bool CanCreatePayments);

public interface IBoundPaymentGateway
{
    PaymentProviderBinding PrepareBinding(int orderId);
    string ConfiguredFeePayer { get; }
    Task<BoundPaymentObservation> CreatePaymentAsync(BoundPaymentRequest request, CancellationToken ct);
    Task<BoundPaymentObservation> GetBoundPaymentAsync(string providerPaymentId, CancellationToken ct);
    Task<IReadOnlyList<BoundPaymentObservation>> FindBoundByOrderAsync(string externalOrderId, CancellationToken ct);
    Task<BoundPaymentVerification> VerifyBoundPaymentAsync(BoundPaymentEvidence expected, CancellationToken ct);
}

// Separate deployment acceptance from the mutable payment-method row.
public interface IPaymentStorefrontRelease
{
    bool ReleaseApproved { get; }
    string Environment { get; }
}

public interface IPaymentProviderHealthGateway
{
    Task<PaymentProviderHealth> CheckConnectionAsync(CancellationToken ct);
}

public interface IPaymentSandboxGateway
{
    Task<BoundPaymentObservation> SimulateAsync(string providerPaymentId, string result, CancellationToken ct);
}

// No raw response, credentials or provider-supplied text in exceptions.
public sealed class PaymentProviderException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

