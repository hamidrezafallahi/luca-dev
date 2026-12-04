namespace Application.Analytics;

public interface IAnalyticsConversions
{
    Task CapturePaymentAsync(int paymentId, string? visitToken, CancellationToken cancellationToken);
    Task ConfirmPaymentAsync(int paymentId, CancellationToken cancellationToken);
    Task RecordLeadAsync(int requestId, string? visitToken, CancellationToken cancellationToken);
}
