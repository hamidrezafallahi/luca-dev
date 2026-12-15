using Application.Analytics;
using Application.Common;
using Application.Common.Interfaces;
using Application.Dtos;
using Common;
using Domain.Enums.Domain.Enums;
using OnlineShop.Domain.Common;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;
using OnlineShop.Domain.Interfaces;

namespace Application.Handler.CommandHandler;

// Shared internal commerce lifecycle; no new endpoint or parallel payment ledger.
// Every mutation is under the same order-row lock as checkout cancellation/expiry.
public sealed class BoundPaymentLifecycle(IOrderRepository orders, IPaymentRepository payments,
    IUnitOfWork unitOfWork, IAnalyticsConversions analytics)
{
    private static PaymentProviderBinding Binding(Payment p) =>
        new(p.MerchantIdentity!, p.ProviderEnvironment!, p.ExternalOrderId!);

    private static BoundPaymentEvidence Evidence(Payment p) =>
        new(Binding(p), p.ProviderPaymentId!, p.Amount, p.ActualPayableAmount!.Value,
            p.ProviderFee!.Value, p.RequestedFeePayer!, p.UniqueAmountAdjustment!.Value);

    private static bool Matches(Payment p, Order o, int? actor) =>
        !o.IsDeleted && o.IsActive && (actor == null || o.UserId == actor) && !p.IsDeleted && p.IsActive &&
        p.ProviderCode != null && p.OrderId == o.Id && p.PaymentMethodId == o.PaymentMethodId &&
        p.Amount == o.FinalPrice && p.Amount > 0;

    private static bool BindingMatches(Payment p, IBoundPaymentGateway gateway) =>
        gateway is IPaymentGateway provider && provider.Code == p.ProviderCode &&
        gateway.PrepareBinding(p.OrderId) == Binding(p);

    private static void Record(Payment p, BoundPaymentObservation observation, int actor)
    {
        var e = observation.Evidence;
        p.RecordBoundEvidence(p.ProviderCode!, e.Binding.StoreId, e.Binding.Environment,
            e.Binding.ExternalOrderId, e.ProviderPaymentId, e.OriginalAmount, e.PayableAmount, e.Fee,
            e.FeePayer, e.UniqueAdjustment, observation.PaymentUrl, observation.CreatedAt, observation.ExpiresAt, actor);
    }

    private static async Task<BoundPaymentObservation> InquireAsync(Payment p, IBoundPaymentGateway gateway, CancellationToken ct)
    {
        if (!BindingMatches(p, gateway)) throw new PaymentProviderException("BINDING_MISMATCH");
        if (p.ProviderPaymentId != null)
            return await gateway.GetBoundPaymentAsync(p.ProviderPaymentId, ct);
        var matches = await gateway.FindBoundByOrderAsync(p.ExternalOrderId!, ct);
        if (matches.Count != 1) throw new PaymentProviderException("RECONCILIATION_REQUIRED");
        return matches[0];
    }

    private static bool ProviderFailure(Exception e) =>
        e is PaymentProviderException or HttpRequestException or OperationCanceledException or DomainException;

    private static ServiceResult<PaymentStartDto> StartReview() =>
        ServiceResult<PaymentStartDto>.Failed("وضعیت پرداخت نیازمند بررسی است. پرداخت جدید انجام ندهید.");

    private static ServiceResult<PaymentVerifyResponseDto> Review(Order order, Payment p) =>
        ServiceResult<PaymentVerifyResponseDto>.Ok(new PaymentVerifyResponseDto
        {
            IsSuccess = false, OrderId = order.Id, Amount = p.Amount, ActualPayableAmount = p.ActualPayableAmount,
            Outcome = p.ReconciliationState switch
            {
                Payment.ReservationReleased => "cancelled",
                Payment.LatePaymentReview => "late_review",
                Payment.AwaitingVerification => "pending",
                _ => "review"
            },
            RequiresReconciliation = p.ReconciliationState != Payment.ReservationReleased,
            ErrorMessage = "وضعیت پرداخت قطعی نیست. پرداخت جدید انجام ندهید."
        });

    private static ServiceResult<PaymentVerifyResponseDto> Receipt(Order order, Payment p) =>
        ServiceResult<PaymentVerifyResponseDto>.Ok(new PaymentVerifyResponseDto
        {
            IsSuccess = true, OrderId = order.Id, Amount = p.Amount, TransactionId = p.ProviderPaymentId!,
            ActualPayableAmount = p.ActualPayableAmount, Outcome = "success"
        });

    private async Task CommitAsync(IAppTransaction transaction)
    {
        await payments.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
    }

    // Only the request handler that committed a NEW Unknown reservation calls this.
    // Retry/recovery paths never call this method. Validate persisted identity before dispatch.
    public async Task<ServiceResult<PaymentStartDto>> DispatchReservedAsync(Payment reserved,
        IBoundPaymentGateway gateway, int actor, string? visitToken, CancellationToken ct)
    {
        // A durable claim under the lock prevents a repeated internal invocation
        // from sending Create twice, including after process restart.
        BoundPaymentRequest dispatch;
        await using (var claimTx = await unitOfWork.BeginTransactionAsync(ct))
        {
            await orders.LockForUpdateAsync(reserved.OrderId, ct);
            var claimOrder = await orders.GetOrderWithItemsAsync(reserved.OrderId);
            var claimAttempts = await payments.GetPaymentAttemptsAsync(reserved.OrderId);
            var claim = claimAttempts.Count == 1 ? claimAttempts[0] : null;
            if (claimOrder == null || claim == null || claim.Id != reserved.Id ||
                !Matches(claim, claimOrder, actor) || claimOrder.Status != OrderStatus.Pending ||
                claim.ProviderEnvironment != "live" || claim.Status != PaymentStatus.Unknown ||
                claim.ReconciliationState != Payment.AwaitingDispatch || claim.ProviderPaymentId != null)
                return StartReview();
            try
            {
                if (!BindingMatches(claim, gateway) || gateway.ConfiguredFeePayer != claim.RequestedFeePayer)
                    return StartReview();
            }
            catch (Exception ex) when (ProviderFailure(ex)) { return StartReview(); }
            claim.ClaimBoundDispatch(actor);
            dispatch = new(Binding(claim), claim.Amount, $"Order #{claim.OrderId}");
            await CommitAsync(claimTx);
        }

        BoundPaymentObservation? observation = null;
        try
        {
            observation = await gateway.CreatePaymentAsync(dispatch, ct);
        }
        catch (Exception ex) when (ProviderFailure(ex))
        {
            // A failed call is ambiguous. Never retry Create; only a subsequent inquiry may repair it.
        }

        await using var tx = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        await orders.LockForUpdateAsync(reserved.OrderId, CancellationToken.None);
        var order = await orders.GetOrderWithItemsAsync(reserved.OrderId);
        var attempts = await payments.GetPaymentAttemptsAsync(reserved.OrderId);
        var payment = attempts.Count == 1 ? attempts[0] : null;
        if (order == null || payment == null || payment.Id != reserved.Id ||
            !Matches(payment, order, actor) || order.Status != OrderStatus.Pending ||
            payment.Status != PaymentStatus.Unknown)
            return StartReview();
        return await StoreStartObservationAsync(order, payment, observation, actor, visitToken, tx);
    }

    // Called with an owned order and its one attempt locked. Even a disabled provider
    // can be queried through its historical binding; a changed account fails closed.
    public async Task<ServiceResult<PaymentStartDto>> ResumeStartLockedAsync(Order order, Payment payment,
        IBoundPaymentGateway gateway, int actor, string? visitToken, IAppTransaction tx, CancellationToken ct)
    {
        if (!Matches(payment, order, actor) || order.Status != OrderStatus.Pending ||
            payment.ProviderEnvironment != "live" || payment.Status != PaymentStatus.Unknown)
            return StartReview();
        BoundPaymentObservation? observation = null;
        try { observation = await InquireAsync(payment, gateway, ct); }
        catch (Exception ex) when (ProviderFailure(ex)) { }
        return await StoreStartObservationAsync(order, payment, observation, actor, visitToken, tx);
    }

    private async Task<ServiceResult<PaymentStartDto>> StoreStartObservationAsync(Order order, Payment payment,
        BoundPaymentObservation? observation, int actor, string? visitToken, IAppTransaction tx)
    {
        // A concurrent inquiry may have already bound valid evidence while Create
        // was in flight. Its successful result must not be overwritten by a lost response.
        if (observation == null && payment.ProviderPaymentId != null &&
            payment.ReconciliationState == Payment.AwaitingVerification)
            return StartReview();
        bool redirect = false;
        try
        {
            if (observation != null)
            {
                Record(payment, observation, actor);
                // Do not hand out an expired, paid or ambiguous payment link.
                redirect = observation.State == ProviderPaymentState.Pending &&
                    observation.ExpiresAt > DateTimeOffset.UtcNow && payment.ReconciliationState == Payment.AwaitingVerification;
            }
        }
        catch (DomainException) { redirect = false; }
        if (!redirect) payment.RequireBoundReview(actor);
        await CommitAsync(tx);
        if (!redirect) return StartReview();
        await analytics.CapturePaymentAsync(payment.Id, visitToken, CancellationToken.None);
        return ServiceResult<PaymentStartDto>.Ok(new PaymentStartDto
        {
            PaymentUrl = payment.ProviderPaymentUrl!, ProviderCode = payment.ProviderCode,
            OriginalAmount = payment.Amount, ActualPayableAmount = payment.ActualPayableAmount,
            ProviderFee = payment.ProviderFee, FeePayer = payment.RequestedFeePayer,
            UniqueAmountAdjustment = payment.UniqueAmountAdjustment, ExpiresAt = payment.ProviderExpiresAt
        });
    }

    public async Task<ServiceResult<PaymentVerifyResponseDto>> VerifyOwnedAsync(int orderId, string providerCode,
        string authority, IBoundPaymentGateway gateway, int actor, CancellationToken ct, string? externalOrderId = null)
    {
        await using var tx = await unitOfWork.BeginTransactionAsync(ct);
        await orders.LockForUpdateAsync(orderId, ct);
        var order = await orders.GetOrderWithItemsAsync(orderId);
        if (order == null || order.UserId != actor || !order.IsActive || order.IsDeleted)
            return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();
        var attempts = await payments.GetPaymentAttemptsAsync(orderId);
        var p = attempts.Count == 1 ? attempts[0] : null;
        if (p == null || !Matches(p, order, actor) || p.ProviderCode != providerCode ||
            (externalOrderId != null && externalOrderId != p.ExternalOrderId) ||
            (p.ProviderPaymentId != null && p.ProviderPaymentId != authority))
            return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();

        if (p.ProviderPaymentId == authority && order.Status == OrderStatus.Cancelled &&
            p.Status == PaymentStatus.Cancelled && p.ReconciliationState is (Payment.ReservationReleased or Payment.LatePaymentReview))
            return Review(order, p);
        return await VerifyLockedAsync(order, p, authority, gateway, actor, tx, ct);
    }

    // Trusted in-process job only. No user impersonation or HTTP request fields.
    // The candidate comes from the persisted ledger and is rechecked under lock.
    public async Task<bool> ReconcileTrustedAsync(Payment candidate, IBoundPaymentGateway gateway,
        string? eventPaymentId, CancellationToken ct, bool paidNotice = false)
    {
        const int systemActor = 0;
        await using var tx = await unitOfWork.BeginTransactionAsync(ct);
        await orders.LockForUpdateAsync(candidate.OrderId, ct);
        var order = await orders.GetOrderWithItemsAsync(candidate.OrderId);
        var attempts = await payments.GetPaymentAttemptsAsync(candidate.OrderId);
        var p = attempts.Count == 1 ? attempts[0] : null;
        if (order == null || p == null || p.Id != candidate.Id || !Matches(p, order, null) ||
            Binding(p) != Binding(candidate) || p.ProviderCode != candidate.ProviderCode ||
            (eventPaymentId != null && p.ProviderPaymentId != null && p.ProviderPaymentId != eventPaymentId))
            return false;
        if (p.ProviderEnvironment != "live") return true; // test events never mutate real commerce
        if (p.Status == PaymentStatus.Success)
        {
            if (p.ReconciliationState != Payment.Settled ||
                order.Status is not (OrderStatus.Paid or OrderStatus.Shipped or OrderStatus.Delivered)) return false;
            await tx.CommitAsync(CancellationToken.None);
            await analytics.ConfirmPaymentAsync(p.Id, CancellationToken.None);
            return true;
        }

        // Expiry/release and late deposit handling are restricted to the trusted job.
        BoundPaymentObservation current;
        try
        {
            current = await InquireAsync(p, gateway, ct);
            if (eventPaymentId != null && current.Evidence.ProviderPaymentId != eventPaymentId) return false;
            Record(p, current, systemActor);
        }
        catch (Exception ex) when (ProviderFailure(ex))
        {
            if (p.Status == PaymentStatus.Unknown)
            {
                p.RequireBoundReview(systemActor);
                await CommitAsync(tx);
            }
            return false;
        }
        // A signed paid notice is not settlement proof, but conflicting terminal
        // inquiry must not release stock while the paid notice remains unresolved.
        if (paidNotice && current.State != ProviderPaymentState.Confirmed)
        {
            if (p.Status == PaymentStatus.Unknown) p.RequireBoundReview(systemActor);
            await CommitAsync(tx);
            return false;
        }
        if (order.Status == OrderStatus.Cancelled && p.Status == PaymentStatus.Cancelled &&
            p.ReconciliationState is (Payment.ReservationReleased or Payment.LatePaymentReview))
        {
            if (current.State == ProviderPaymentState.Confirmed)
            {
                if (current.PaidAt == null) return false;
                p.RecordLateBoundConfirmation(current.Evidence.ProviderPaymentId, current.PaidAt.Value,
                    current.VerifiedAt, current.ConfirmationSource, systemActor);
                await CommitAsync(tx);
            }
            // Never reopen a released order or automatically fulfill/refund a late transfer.
            return true;
        }
        if (order.Status != OrderStatus.Pending || p.Status != PaymentStatus.Unknown) return false;
        if ((current.State is ProviderPaymentState.Expired or ProviderPaymentState.Cancelled) &&
            current.PaidAt == null && current.VerifiedAt == null && current.ConfirmationSource == null &&
            p.ProviderPaidAt == null && p.ProviderVerifiedAt == null &&
            p.ProviderExpiresAt <= DateTimeOffset.UtcNow && orders is IBoundReservationRelease release &&
            (order.DiscountCodeId == null || order.CouponReservationHeld == true) &&
            order.Items.Any(item => !item.IsDeleted))
        {
            p.ReleaseBoundReservation(current.Evidence.ProviderPaymentId, DateTimeOffset.UtcNow, systemActor);
            await release.ReleaseBoundReservationAsync(order, p, systemActor, ct);
            await CommitAsync(tx);
            return true;
        }
        // Reuse the same verification/settlement code as the customer callback.
        var result = await VerifyLockedAsync(order, p, current.Evidence.ProviderPaymentId, gateway,
            systemActor, tx, ct, current);
        return result.Data?.IsSuccess == true ||
            (current.State == ProviderPaymentState.Confirmed && p.ProviderPaidAt != null &&
                p.ReconciliationState == Payment.NeedsReview) ||
            current.State is ProviderPaymentState.Expired or ProviderPaymentState.Cancelled;
    }

    private async Task<ServiceResult<PaymentVerifyResponseDto>> VerifyLockedAsync(Order order, Payment p,
        string authority, IBoundPaymentGateway gateway, int actor,
        IAppTransaction tx, CancellationToken ct, BoundPaymentObservation? observed = null)
    {
        if (order.Status is OrderStatus.Paid or OrderStatus.Shipped or OrderStatus.Delivered)
        {
            if (p.Status != PaymentStatus.Success || p.ReconciliationState != Payment.Settled ||
                p.ProviderEnvironment != "live" || p.ProviderPaymentId != authority)
                return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();
            // Durable conversion PK plus conditional confirmation makes this replay safe;
            // it also repairs a crash between commerce commit and analytics confirmation.
            await tx.CommitAsync(CancellationToken.None);
            await analytics.ConfirmPaymentAsync(p.Id, CancellationToken.None);
            return Receipt(order, p);
        }
        if (order.Status != OrderStatus.Pending || p.Status != PaymentStatus.Unknown)
            return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();

        bool canSettle = false;
        try
        {
            var current = observed ?? await InquireAsync(p, gateway, ct);
            if (current.Evidence.ProviderPaymentId != authority)
                return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();
            Record(p, current, actor);
            // Browser status is intentionally ignored. Only authenticated inquiry and verify count.
            if (current.State == ProviderPaymentState.Confirmed)
            {
                if (current.PaidAt == null) throw new PaymentProviderException("INVALID_RESPONSE");
                // Preserve manual/late/ambiguous evidence; later conflicting evidence cannot
                // silently turn it into automatic confirmation.
                p.RecordBoundConfirmation(authority, current.PaidAt.Value, null, current.ConfirmationSource, actor);
                var verified = await gateway.VerifyBoundPaymentAsync(Evidence(p), ct);
                if (verified.Payment.Evidence != Evidence(p)) throw new PaymentProviderException("BINDING_MISMATCH");
                Record(p, verified.Payment, actor);
                if (verified.Payment.State != ProviderPaymentState.Confirmed || verified.Payment.PaidAt == null)
                    throw new PaymentProviderException("INVALID_RESPONSE");

                p.RecordBoundConfirmation(authority, verified.Payment.PaidAt.Value,
                    verified.Verified ? verified.Payment.VerifiedAt : null, verified.Payment.ConfirmationSource, actor);
                canSettle = verified.Verified && !verified.RequiresReconciliation && verified.Payment.VerifiedAt != null &&
                    p.ProviderEnvironment == "live" && p.ConfirmationSource == "auto" &&
                    p.ProviderPaidAt <= p.ProviderExpiresAt && order.Items.Any(item => !item.IsDeleted);
                if (!canSettle) p.RequireBoundReview(actor);
            }
            else if (current.State != ProviderPaymentState.Pending || current.ExpiresAt <= DateTimeOffset.UtcNow)
                p.RequireBoundReview(actor);
        }
        catch (Exception ex) when (ProviderFailure(ex))
        {
            p.RequireBoundReview(actor);
        }

        if (!canSettle)
        {
            await CommitAsync(tx);
            return Review(order, p);
        }

        // Settlement and order transition share one DB commit. AlreadyVerified is
        // intentionally accepted when verified=true and the entire evidence matches.
        // Do not catch persistence errors as provider errors or emit analytics before commit.
        p.SettleBoundPayment(authority, actor);
        order.Confirm(actor);
        order.Pay(actor);
        await CommitAsync(tx);
        await analytics.ConfirmPaymentAsync(p.Id, CancellationToken.None);
        return Receipt(order, p);
    }
}
