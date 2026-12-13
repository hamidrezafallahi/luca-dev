using Domain.Enums;
using Domain.Enums.Domain.Enums;

namespace Application.Dtos
{
    public class PaymentDto
    {
        public int Id { get; set; }
        public int OrderId { get; set; }
        public decimal Amount { get; set; }
        public PaymentMethodDto PaymentMethod { get; set; }
        public string? TransactionId { get; set; }
        public PaymentStatus Status { get; set; }
        public DateTime PaymentDate { get; set; }
        public string? ProviderCode { get; set; }
        public string? ProviderEnvironment { get; set; }
        public string? ProviderPaymentId { get; set; }
        public string? ExternalOrderId { get; set; }
        public decimal? ActualPayableAmount { get; set; }
        public decimal? ProviderFee { get; set; }
        public string? FeePayer { get; set; }
        public decimal? UniqueAmountAdjustment { get; set; }
        public int? ReconciliationState { get; set; }
        public string? ConfirmationSource { get; set; }
        public DateTimeOffset? ProviderExpiresAt { get; set; }
        public DateTimeOffset? ProviderPaidAt { get; set; }
        public DateTimeOffset? ProviderVerifiedAt { get; set; }
        public DateTimeOffset? LastReconciledAt { get; set; }

    }
    public class PaymentStartDto
    {
        public string PaymentUrl { get; set; } = string.Empty;
        public string? ProviderCode { get; set; }
        public decimal? OriginalAmount { get; set; }
        public decimal? ActualPayableAmount { get; set; }
        public decimal? ProviderFee { get; set; }
        public string? FeePayer { get; set; }
        public decimal? UniqueAmountAdjustment { get; set; }
        public DateTimeOffset? ExpiresAt { get; set; }
    }

    public class PaymentVerifyResponseDto
    {
        public bool IsSuccess { get; set; }
        public int OrderId { get; set; }
        public string TransactionId { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string? ErrorMessage { get; set; }
        public bool RequiresReconciliation { get; set; }
        public string? Outcome { get; set; }
        public decimal? ActualPayableAmount { get; set; }
    }

    public class PaymentRequestResult
    {
        public bool IsSuccess { get; set; }
        public string Authority { get; set; } = default!;
        public string PaymentUrl { get; set; } = default!;
        public string? ErrorMessage { get; set; }
    }

    public class PaymentVerifyResult
    {
        public bool IsSuccess { get; set; }
        public string RefId { get; set; } = default!;
        public string? ErrorMessage { get; set; }
    }

}