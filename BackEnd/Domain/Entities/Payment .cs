using OnlineShop.Domain.Common;

using Domain.Enums;
using Domain.Enums.Domain.Enums;

namespace OnlineShop.Domain.Entities
{
    public class Payment : BaseEntity
    {
        private Payment() { }

        public int OrderId { get; private set; }
        public Order Order { get; private set; } = default!;

        public DateTime PaymentDate { get; private set; }
        public decimal Amount { get; private set; }
        public int PaymentMethodId { get; private set; }
        public PaymentMethod PaymentMethod { get; private set; } = default!;
        public PaymentStatus Status { get; private set; } = PaymentStatus.Pending;
        public string? TransactionId { get; private set; }
        public string? GatewayAuthority { get; private set; }
        public string? GatewayReference { get; private set; }

        // Null binding denotes an untouched historical/legacy attempt. Amount remains the
        // authoritative original order price; never replace it with a provider's payable amount.
        public string? ProviderCode { get; private set; }
        public string? MerchantIdentity { get; private set; }
        public string? ProviderEnvironment { get; private set; }
        public string? ExternalOrderId { get; private set; }
        public string? ProviderPaymentId { get; private set; }
        public string? ProviderPaymentUrl { get; private set; }
        public string? RequestedFeePayer { get; private set; }
        public decimal? ActualPayableAmount { get; private set; }
        public decimal? ProviderFee { get; private set; }
        public decimal? UniqueAmountAdjustment { get; private set; }
        public DateTimeOffset? ProviderCreatedAt { get; private set; }
        public DateTimeOffset? ProviderExpiresAt { get; private set; }
        public DateTimeOffset? ProviderPaidAt { get; private set; }
        public DateTimeOffset? ProviderVerifiedAt { get; private set; }
        public string? ConfirmationSource { get; private set; }
        public int? ReconciliationState { get; private set; }

        public const int AwaitingDispatch = 1;
        public const int AwaitingVerification = 2;
        public const int NeedsReview = 3;
        public const int Settled = 4;
        public const int DispatchClaimed = 5;
        public const int ReservationReleased = 6;
        public const int LatePaymentReview = 7;
        public DateTimeOffset? LastReconciledAt { get; private set; }

        public static Payment CreateBound(int orderId, decimal originalAmount, int paymentMethodId,
            int actorId, string provider, string merchant, string environment, string externalOrderId, string feePayer)
        {
            if (orderId <= 0 || paymentMethodId <= 0 || originalAmount <= 0 ||
                originalAmount > 9999999999999999.99m || decimal.Round(originalAmount, 2) != originalAmount ||
                !Identifier(provider, 50) || !Identifier(merchant, 200) || !Identifier(externalOrderId, 100) ||
                environment is not ("test" or "live") || feePayer is not ("merchant" or "customer"))
                throw new DomainException("Invalid payment provider binding.");
            var p = Create(orderId, originalAmount, paymentMethodId, actorId);
            p.ProviderCode = provider;
            p.MerchantIdentity = merchant;
            p.ProviderEnvironment = environment;
            p.ExternalOrderId = externalOrderId;
            p.RequestedFeePayer = feePayer;
            p.Status = PaymentStatus.Unknown;
            p.ReconciliationState = AwaitingDispatch;
            return p;
        }

        private static bool Identifier(string? value, int max) =>
            !string.IsNullOrWhiteSpace(value) && value.Length <= max &&
            value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_');

        // Only a trusted application handler may call this with an adapter-validated observation.
        // This records immutable initial evidence, not a financial success or stock release.
        public void RecordBoundEvidence(string provider, string merchant, string environment, string externalOrderId,
            string providerPaymentId, decimal originalAmount, decimal payableAmount, decimal fee,
            string feePayer, decimal adjustment, string paymentUrl, DateTimeOffset createdAt,
            DateTimeOffset expiresAt, int actorId)
        {
            if (ProviderCode == null || ProviderCode != provider || MerchantIdentity != merchant ||
                ProviderEnvironment != environment || ExternalOrderId != externalOrderId ||
                RequestedFeePayer != feePayer || originalAmount != Amount ||
                !Identifier(providerPaymentId, 200) || fee < 0 || adjustment < 0 || payableAmount <= 0 ||
                fee > 9999999999999999.99m || adjustment > 9999999999999999.99m ||
                payableAmount > 9999999999999999.99m ||
                decimal.Round(fee, 2) != fee || decimal.Round(adjustment, 2) != adjustment ||
                decimal.Round(payableAmount, 2) != payableAmount ||
                payableAmount != Amount + adjustment + (feePayer == "customer" ? fee : 0m) ||
                (environment == "test" && fee != 0) ||
                string.IsNullOrWhiteSpace(paymentUrl) || paymentUrl.Length > 500 ||
                !Uri.TryCreate(paymentUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
                expiresAt <= createdAt || createdAt.Offset != TimeSpan.Zero || expiresAt.Offset != TimeSpan.Zero ||
                createdAt.Ticks % 10 != 0 || expiresAt.Ticks % 10 != 0)
                throw new DomainException("Invalid bound payment evidence.");

            if (ProviderPaymentId != null)
            {
                if (ProviderPaymentId != providerPaymentId || ActualPayableAmount != payableAmount ||
                    ProviderFee != fee || UniqueAmountAdjustment != adjustment || ProviderPaymentUrl != paymentUrl ||
                    ProviderCreatedAt != createdAt || ProviderExpiresAt != expiresAt)
                    throw new DomainException("Bound payment evidence cannot change.");
                return; // identical replay, no mutation
            }

            if (Status != PaymentStatus.Unknown || ReconciliationState is not (AwaitingDispatch or DispatchClaimed or NeedsReview))
                throw new DomainException("Invalid payment evidence state.");

            ProviderPaymentId = providerPaymentId;
            ActualPayableAmount = payableAmount;
            ProviderFee = fee;
            UniqueAmountAdjustment = adjustment;
            ProviderPaymentUrl = paymentUrl;
            ProviderCreatedAt = createdAt;
            ProviderExpiresAt = expiresAt;
            ReconciliationState = AwaitingVerification;
            MarkUpdated(actorId);
        }

        public void ClaimBoundDispatch(int actorId)
        {
            if (ProviderCode == null || ProviderEnvironment != "live" || Status != PaymentStatus.Unknown ||
                ReconciliationState != AwaitingDispatch || ProviderPaymentId != null)
                throw new DomainException("Payment dispatch has already been claimed.");
            ReconciliationState = DispatchClaimed;
            MarkUpdated(actorId);
        }

        public void RequireBoundReview(int actorId)
        {
            if (ProviderCode == null || Status != PaymentStatus.Unknown)
                throw new DomainException("Invalid payment review state.");
            if (ReconciliationState == NeedsReview) return;
            ReconciliationState = NeedsReview;
            MarkUpdated(actorId);
        }

        // Persist authenticated confirmation evidence even when manual/late/test evidence
        // cannot authorize fulfillment. A conflicting later observation requires review.
        public void RecordBoundConfirmation(string providerPaymentId, DateTimeOffset paidAt,
            DateTimeOffset? verifiedAt, string? source, int actorId)
        {
            if (ProviderCode == null || ProviderPaymentId != providerPaymentId || Status != PaymentStatus.Unknown ||
                ProviderCreatedAt == null || paidAt < ProviderCreatedAt || paidAt.Offset != TimeSpan.Zero || paidAt.Ticks % 10 != 0 ||
                (verifiedAt != null && (verifiedAt < paidAt || verifiedAt.Value.Offset != TimeSpan.Zero || verifiedAt.Value.Ticks % 10 != 0)))
                throw new DomainException("Invalid bound confirmation evidence.");
            var normalized = source is "auto" or "merchant" or "test" ? source : "unknown";
            if ((ProviderPaidAt != null && ProviderPaidAt != paidAt) ||
                (ProviderVerifiedAt != null && verifiedAt != null && ProviderVerifiedAt != verifiedAt) ||
                (ConfirmationSource != null && ConfirmationSource != normalized))
                throw new DomainException("Conflicting payment confirmation evidence.");
            if (ProviderPaidAt == paidAt && (verifiedAt == null || ProviderVerifiedAt == verifiedAt) &&
                ConfirmationSource == normalized) return;
            ProviderPaidAt = paidAt;
            ProviderVerifiedAt ??= verifiedAt;
            ConfirmationSource = normalized;
            MarkUpdated(actorId);
        }

        // Only called after a matching, successful server-to-server verification.
        // Sandbox and late/manual transfers must never authorize a real order.
        public void SettleBoundPayment(string providerPaymentId, int actorId)
        {
            if (ProviderCode == null || ProviderEnvironment != "live" || Status != PaymentStatus.Unknown ||
                ProviderPaymentId != providerPaymentId || ActualPayableAmount == null ||
                ProviderPaidAt == null || ProviderVerifiedAt == null || ProviderExpiresAt == null ||
                ProviderPaidAt > ProviderExpiresAt || ConfirmationSource != "auto" ||
                ReconciliationState is not (AwaitingVerification or NeedsReview))
                throw new DomainException("Bound payment requires verified live evidence.");
            TransactionId = providerPaymentId;
            PaymentDate = ProviderPaidAt.Value.UtcDateTime;
            Status = PaymentStatus.Success;
            ReconciliationState = Settled;
            MarkUpdated(actorId);
        }

        // The application calls this only for an exact, freshly authenticated
        // terminal unpaid observation after the provider's recorded expiry.
        public void ReleaseBoundReservation(string providerPaymentId, DateTimeOffset now, int actorId)
        {
            if (ProviderCode == null || ProviderEnvironment != "live" || Status != PaymentStatus.Unknown ||
                ProviderPaymentId != providerPaymentId || ProviderExpiresAt == null || now < ProviderExpiresAt ||
                ProviderPaidAt != null || ProviderVerifiedAt != null || ConfirmationSource != null)
                throw new DomainException("Payment reservation cannot be released.");
            Status = PaymentStatus.Cancelled;
            ReconciliationState = ReservationReleased;
            MarkUpdated(actorId);
        }

        public void RecordLateBoundConfirmation(string providerPaymentId, DateTimeOffset paidAt,
            DateTimeOffset? verifiedAt, string? source, int actorId)
        {
            if (ProviderCode == null || ProviderPaymentId != providerPaymentId || Status != PaymentStatus.Cancelled ||
                ReconciliationState is not (ReservationReleased or LatePaymentReview) ||
                ProviderCreatedAt == null || paidAt < ProviderCreatedAt || paidAt.Offset != TimeSpan.Zero ||
                paidAt.Ticks % 10 != 0 ||
                (verifiedAt != null && (verifiedAt < paidAt || verifiedAt.Value.Offset != TimeSpan.Zero ||
                    verifiedAt.Value.Ticks % 10 != 0)))
                throw new DomainException("Invalid late payment evidence.");
            var normalized = source is "auto" or "merchant" or "test" ? source : "unknown";
            if ((ProviderPaidAt != null && ProviderPaidAt != paidAt) ||
                (ProviderVerifiedAt != null && verifiedAt != null && ProviderVerifiedAt != verifiedAt) ||
                (ConfirmationSource != null && ConfirmationSource != normalized))
                throw new DomainException("Conflicting late payment evidence.");
            if (ReconciliationState == LatePaymentReview && ProviderPaidAt == paidAt &&
                (verifiedAt == null || ProviderVerifiedAt == verifiedAt) && ConfirmationSource == normalized) return;
            ProviderPaidAt = paidAt;
            ProviderVerifiedAt ??= verifiedAt;
            ConfirmationSource = normalized;
            ReconciliationState = LatePaymentReview;
            MarkUpdated(actorId);
        }

        private void RequireLegacy()
        {
            if (ProviderCode != null)
                throw new DomainException("Bound payments require provider-aware settlement.");
        }

        // ================= Factory =================
        public static Payment Create(int orderId, decimal amount, int paymentMethodId, int currentUserId)
        {
            if (amount <= 0)
                throw new DomainException("مبلغ پرداخت باید بیشتر از صفر باشد.");

            var payment = new Payment
            {
                OrderId = orderId,
                Amount = amount,
                PaymentMethodId = paymentMethodId,
                PaymentDate = DateTime.UtcNow,
                Status = PaymentStatus.Pending
            };

            payment.MarkCreated(currentUserId);
            return payment;
        }

        // The reservation is committed before the provider call. If the process
        // stops at any point, absence of an authority is NOT proof of failure.
        public void MarkDispatchUnknown(int actorId)
        {
            RequireLegacy();
            if (Status == PaymentStatus.Success || Status == PaymentStatus.Cancelled)
                throw new DomainException("وضعیت پرداخت قابل تغییر نیست.");
            Status = PaymentStatus.Unknown;
            MarkUpdated(actorId);
        }

        public void BindGatewayAuthority(string authority, int actorId)
        {
            RequireLegacy();
            if (Status == PaymentStatus.Success || Status == PaymentStatus.Cancelled ||
                string.IsNullOrWhiteSpace(authority) || authority.Length > 200 ||
                (GatewayAuthority != null && GatewayAuthority != authority))
                throw new DomainException("شناسه درگاه معتبر نیست.");
            GatewayAuthority = authority;
            TransactionId = authority;
            Status = PaymentStatus.Pending;
            MarkUpdated(actorId);
        }

        public void SettleGatewayPayment(string authority, string reference, int actorId)
        {
            RequireLegacy();
            if (GatewayAuthority != authority ||
                Status is not (PaymentStatus.Pending or PaymentStatus.Unknown) ||
                string.IsNullOrWhiteSpace(reference) || reference.Length > 200)
                throw new DomainException("شواهد پرداخت معتبر نیست.");
            GatewayReference = reference;
            MarkAsPaid(reference, actorId);
        }

        // ================= Behaviors =================
        public void MarkAsPaid(string transactionId, int currentUserId)
        {
            RequireLegacy();
            Status = PaymentStatus.Success;
            TransactionId = transactionId;
            PaymentDate = DateTime.UtcNow;
            MarkUpdated(currentUserId);
        }

        public void MarkAsFailed(string transactionId, int currentUserId)
        {
            RequireLegacy();
            Status = PaymentStatus.Failed;
            TransactionId = transactionId;
            PaymentDate = DateTime.UtcNow;
            MarkUpdated(currentUserId);
        }

        public void Cancel(int currentUserId)
        {
            RequireLegacy();
            Status = PaymentStatus.Cancelled;
            MarkUpdated(currentUserId);
        }

      
        public void SetTransactionId(string transactionId, int userId)
        {
            RequireLegacy();
            TransactionId = transactionId;
            MarkUpdated(userId);
        }

    }
}
