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
public sealed record ProviderPaymentNotice(string EventId, string ProviderPaymentId);
