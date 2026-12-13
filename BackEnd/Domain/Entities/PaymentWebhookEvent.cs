namespace OnlineShop.Domain.Entities;

// Minimal authenticated notice only. Never persist raw webhook bodies, customer data or secrets.
public sealed class PaymentWebhookEvent
{
    public string ProviderCode { get; private set; } = null!;
    public string MerchantIdentity { get; private set; } = null!;
    public string Environment { get; private set; } = null!;
    public string EventId { get; private set; } = null!;
    public string EventType { get; private set; } = null!;
    public string? ProviderPaymentId { get; private set; }
    public string? ExternalOrderId { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }
}
