using Application.Commands;
using Application.Analytics;
using Application.Common;
using Application.Common.Interfaces;
using Application.Dtos;
using Common;
using Domain.Enums.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;
using OnlineShop.Domain.Interfaces;

namespace Application.Handler.CommandHandler
{
    // ========================= Payment Command Handlers =========================
    public class PaymentCommandHandlers(IHttpContextAccessor _accessor, IUserRepository _users) :
        IRequestHandler<CreatePaymentCommand, ServiceResult<IdDto>>,
        IRequestHandler<MarkPaymentAsPaidCommand, ServiceResult<IdDto>>,
        IRequestHandler<MarkPaymentAsFailedCommand, ServiceResult<IdDto>>,
        IRequestHandler<CancelPaymentCommand, ServiceResult<IdDto>>,
        IRequestHandler<ActivePaymentCommand, ServiceResult<IdDto>>,
        IRequestHandler<DeletePaymentCommand, ServiceResult<IdDto>>
    {
        

        // No caller (including an administrator) may manufacture or erase gateway evidence.
        // Keep legacy routes compatible but fail closed until an independently authorized
        // offline payment/reconciliation workflow is implemented.
        private async Task<ServiceResult<IdDto>> DenyManualMutation()
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            return actor == null ? ServiceResult<IdDto>.Unauthorized() : CustomerAccess.CommerceDenied<IdDto>();
        }
        public Task<ServiceResult<IdDto>> Handle(CreatePaymentCommand request, CancellationToken ct) => DenyManualMutation();
        public Task<ServiceResult<IdDto>> Handle(MarkPaymentAsPaidCommand request, CancellationToken ct) => DenyManualMutation();
        public Task<ServiceResult<IdDto>> Handle(MarkPaymentAsFailedCommand request, CancellationToken ct) => DenyManualMutation();
        public Task<ServiceResult<IdDto>> Handle(CancelPaymentCommand request, CancellationToken ct) => DenyManualMutation();
        public Task<ServiceResult<IdDto>> Handle(ActivePaymentCommand request, CancellationToken ct) => DenyManualMutation();
        public Task<ServiceResult<IdDto>> Handle(DeletePaymentCommand request, CancellationToken ct) => DenyManualMutation();
    }

    // The order row is the serialization boundary shared with cancellation/expiry.
    public class RequestPaymentCommandHandler(
            IOrderRepository _orderRepo,
            IPaymentRepository _paymentRepo,
            IHttpContextAccessor _accessor,
            PaymentProviderResolver _providers,
            IAnalyticsConversions _analytics,
            IUserRepository _users,
            IUnitOfWork _unitOfWork,
            IPaymentMethodRepository _methods) :
        IRequestHandler<RequestPaymentCommand, ServiceResult<PaymentStartDto>>
    {
        public async Task<ServiceResult<PaymentStartDto>> Handle(RequestPaymentCommand request, CancellationToken ct)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<PaymentStartDto>.Unauthorized();
            IPaymentGateway gateway;
            IBoundPaymentGateway? boundGateway = null;
            string callbackUrl;
            Payment payment;
            await using (var transaction = await _unitOfWork.BeginTransactionAsync(ct))
            {
                await _orderRepo.LockForUpdateAsync(request.OrderId, ct);
                var order = await _orderRepo.GetByIdAsync(request.OrderId);
                if (order == null || order.UserId != actor.Id)
                    return CustomerAccess.CommerceDenied<PaymentStartDto>();
                if (!order.IsActive || order.Status != OrderStatus.Pending ||
                    !CheckoutPricing.IsGatewayAmountValid(order.FinalPrice))
                    return ServiceResult<PaymentStartDto>.Failed("این سفارش در وضعیت قابل پرداخت نیست.");
                var attempts = await _paymentRepo.GetPaymentAttemptsAsync(order.Id);
                // Historical bound attempts are resolved by persisted identity, not current method
                // enablement/default. This is inquiry only, never a second create.
                if (attempts.Count == 1 && attempts[0].ProviderCode != null)
                {
                    var existing = attempts[0];
                    if (existing.IsDeleted || !existing.IsActive || existing.Amount != order.FinalPrice ||
                        existing.PaymentMethodId != order.PaymentMethodId ||
                        _providers.FindRegistered(existing.ProviderCode) is not IBoundPaymentGateway historical)
                        return PendingReview();
                    return await new BoundPaymentLifecycle(_orderRepo, _paymentRepo, _unitOfWork, _analytics)
                        .ResumeStartLockedAsync(order, existing, historical, actor.Id,
                            _accessor.HttpContext?.Request.Headers["X-Analytics-Visit"].ToString(), transaction, ct);
                }
                var method = await _methods.GetByIdAsync(order.PaymentMethodId);
                if (method == null || method.IsDeleted || !method.IsActive || !((BaseEntity)method).IsActive || !method.IsOnline)
                    return ServiceResult<PaymentStartDto>.Failed("روش پرداخت معتبر نیست.");

                var selectedGateway = _providers.ResolveForNewPayment(method.Code);
                if (selectedGateway == null || !selectedGateway.SupportsAmount(order.FinalPrice) ||
                    selectedGateway.CreateCallbackUrl(order.Id) is not { } validCallback)
                    return ServiceResult<PaymentStartDto>.Failed("ارائه‌دهنده پرداخت در دسترس نیست.");
                gateway = selectedGateway;
                callbackUrl = validCallback;

                if (attempts.Count > 0)
                {
                    var existing = attempts.Count == 1 ? attempts[0] : null;
                    if (existing != null && existing.ProviderCode == null && !existing.IsDeleted && existing.Status == PaymentStatus.Pending &&
                        existing.Amount == order.FinalPrice && existing.PaymentMethodId == order.PaymentMethodId &&
                        existing.GatewayAuthority is { } authority && gateway.GetPaymentUrl(authority) is { } existingUrl)
                        return ServiceResult<PaymentStartDto>.Ok(new PaymentStartDto
                        {
                            PaymentUrl = existingUrl
                        });
                    return PendingReview();
                }

                if (gateway is IBoundPaymentGateway bound)
                {
                    // Resolver requires a configured live provider and explicit deployment approval.
                    PaymentProviderBinding binding;
                    try { binding = bound.PrepareBinding(order.Id); }
                    catch (PaymentProviderException) { return PendingReview(); }
                    // Storefront is a real commerce ledger, never a sandbox order.
                    if (binding.Environment != "live") return PendingReview();
                    payment = Payment.CreateBound(order.Id, order.FinalPrice, order.PaymentMethodId, actor.Id,
                        gateway.Code, binding.StoreId, binding.Environment, binding.ExternalOrderId, bound.ConfiguredFeePayer);
                    boundGateway = bound;
                }
                else
                {
                    payment = Payment.Create(order.Id, order.FinalPrice, order.PaymentMethodId, actor.Id);
                    payment.MarkDispatchUnknown(actor.Id);
                }
                await _paymentRepo.AddAsync(payment);
                await _paymentRepo.SaveChangesAsync(ct);
                // No network call before the durable reservation commits.
                await transaction.CommitAsync(ct);
            }

            if (boundGateway != null)
                return await new BoundPaymentLifecycle(_orderRepo, _paymentRepo, _unitOfWork, _analytics)
                    .DispatchReservedAsync(payment, boundGateway, actor.Id,
                        _accessor.HttpContext?.Request.Headers["X-Analytics-Visit"].ToString(), ct);

            PaymentRequestResult result;
            try
            {
                result = await gateway.RequestPaymentAsync(payment.Amount, callbackUrl, $"Order #{payment.OrderId}");
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                return PendingReview();
            }
            if (!result.IsSuccess || !PaymentGatewayIdentity.IsAuthority(result.Authority) ||
                gateway.GetPaymentUrl(result.Authority) is not { } paymentUrl)
                return PendingReview();

            await using (var transaction = await _unitOfWork.BeginTransactionAsync(CancellationToken.None))
            {
                await _orderRepo.LockForUpdateAsync(payment.OrderId, CancellationToken.None);
                var order = await _orderRepo.GetByIdAsync(payment.OrderId);
                if (order == null || order.Status != OrderStatus.Pending || order.UserId != actor.Id)
                    return PendingReview();
                var attempts = await _paymentRepo.GetPaymentAttemptsAsync(payment.OrderId);
                if (attempts.Count != 1 || attempts[0].Id != payment.Id || attempts[0].IsDeleted ||
                    attempts[0].Status != PaymentStatus.Unknown)
                    return PendingReview();
                payment = attempts[0];
                payment.BindGatewayAuthority(result.Authority, actor.Id);
                await _paymentRepo.SaveChangesAsync(CancellationToken.None);
                await transaction.CommitAsync(CancellationToken.None);
            }
            await _analytics.CapturePaymentAsync(payment.Id,
                _accessor.HttpContext?.Request.Headers["X-Analytics-Visit"].ToString(), CancellationToken.None);
            return ServiceResult<PaymentStartDto>.Ok(new PaymentStartDto
            {
                PaymentUrl = paymentUrl
            });
        }

        private static ServiceResult<PaymentStartDto> PendingReview() =>
            ServiceResult<PaymentStartDto>.Failed("وضعیت پرداخت نیازمند بررسی است. پرداخت جدید انجام ندهید؛ با پشتیبانی تماس بگیرید.");
    }

    public class VerifyPaymentCommandHandler(
            IOrderRepository _orderRepo,
            IPaymentRepository _paymentRepo,
            ICartRepository _cartRepo,
            IHttpContextAccessor _accessor,
            PaymentProviderResolver _providers,
            IUnitOfWork _unitOfWork,
            IAnalyticsConversions _analytics,
            IUserRepository _users) :
        IRequestHandler<VerifyPaymentCommand, ServiceResult<PaymentVerifyResponseDto>>
    {
        public async Task<ServiceResult<PaymentVerifyResponseDto>> Handle(VerifyPaymentCommand request, CancellationToken ct)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<PaymentVerifyResponseDto>.Unauthorized();
            if (!PaymentGatewayIdentity.IsAuthority(request.Authority))
                return ServiceResult<PaymentVerifyResponseDto>.Failed("شناسه پرداخت معتبر نیست.");
            if (request.ProviderCode != null && request.ProviderCode != PaymentProviderResolver.LegacyProviderCode)
            {
                if (request.OrderId is not > 0 ||
                    _providers.FindRegistered(request.ProviderCode) is not IBoundPaymentGateway bound)
                    return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();
                return await new BoundPaymentLifecycle(_orderRepo, _paymentRepo, _unitOfWork, _analytics)
                    .VerifyOwnedAsync(request.OrderId.Value, request.ProviderCode, request.Authority, bound, actor.Id, ct, request.ExternalOrderId);
            }
            var candidate = await _paymentRepo.FindGatewayAttemptAsync(request.Authority);
            if (candidate == null || (request.OrderId.HasValue && request.OrderId.Value != candidate.OrderId))
                return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();

            await using var transaction = await _unitOfWork.BeginTransactionAsync(ct);
            await _orderRepo.LockForUpdateAsync(candidate.OrderId, ct);
            var order = await _orderRepo.GetOrderWithItemsAsync(candidate.OrderId);
            if (order == null || order.UserId != actor.Id)
                return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();
            var attempts = await _paymentRepo.GetPaymentAttemptsAsync(order.Id);
            // Historical multiple attempts or deleted evidence require operator review.
            var payment = attempts.Count == 1 ? attempts[0] : null;
            if (payment == null || payment.ProviderCode != null || payment.Id != candidate.Id || payment.IsDeleted ||
                payment.Amount != order.FinalPrice || !CheckoutPricing.IsGatewayAmountValid(payment.Amount) ||
                payment.PaymentMethodId != order.PaymentMethodId)
                return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();

            if (payment.GatewayAuthority == null && payment.Status == PaymentStatus.Pending &&
                payment.TransactionId == request.Authority)
                payment.BindGatewayAuthority(request.Authority, actor.Id);
            if (payment.GatewayAuthority != request.Authority)
                return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();
            if (order.Status is OrderStatus.Paid or OrderStatus.Shipped or OrderStatus.Delivered)
            {
                if (payment.Status == PaymentStatus.Success && !string.IsNullOrWhiteSpace(payment.GatewayReference))
                    return Receipt(order, payment);
                return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();
            }
            if (order.Status != OrderStatus.Pending || payment.Status is not (PaymentStatus.Pending or PaymentStatus.Unknown))
                return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();

            // Browser Status is not provider proof, even when it says NOK.
            // Do not invoke verification on NOK; retain reservation for an exact retry/reconciliation.
            var gateway = _providers.ResolveLegacy();
            if (gateway == null || !gateway.ShouldVerifyCallback(request.Status) || !gateway.SupportsAmount(payment.Amount))
                return await UnknownAsync(order, payment, actor.Id, transaction);

            PaymentVerifyResult result;
            try { result = await gateway.VerifyPaymentAsync(request.Authority, payment.Amount); }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                return await UnknownAsync(order, payment, actor.Id, transaction);
            }
            if (!result.IsSuccess || !PaymentGatewayIdentity.IsReference(result.RefId) ||
                await _paymentRepo.IsGatewayReferenceUsedAsync(result.RefId, payment.Id))
                return await UnknownAsync(order, payment, actor.Id, transaction);

            payment.SettleGatewayPayment(request.Authority, result.RefId, actor.Id);
            order.Confirm(actor.Id);
            order.Pay(actor.Id);
            // Checkout already removed the purchased items. Never clear a newer cart here.
            await _paymentRepo.SaveChangesAsync(CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
            await _analytics.ConfirmPaymentAsync(payment.Id, CancellationToken.None);
            return Receipt(order, payment);
        }

        private async Task<ServiceResult<PaymentVerifyResponseDto>> UnknownAsync(Order order, Payment payment, int actorId, IAppTransaction transaction)
        {
            payment.MarkDispatchUnknown(actorId);
            await _paymentRepo.SaveChangesAsync(CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
            return ServiceResult<PaymentVerifyResponseDto>.Ok(new PaymentVerifyResponseDto
            {
                IsSuccess = false, OrderId = order.Id, Amount = payment.Amount, RequiresReconciliation = true,
                ErrorMessage = "وضعیت پرداخت قطعی نیست. پرداخت جدید انجام ندهید؛ وضعیت همین تراکنش را بررسی کنید."
            });
        }

        private static ServiceResult<PaymentVerifyResponseDto> Receipt(Order order, Payment payment) =>
            ServiceResult<PaymentVerifyResponseDto>.Ok(new PaymentVerifyResponseDto
            {
                IsSuccess = true, OrderId = order.Id, TransactionId = payment.GatewayReference!, Amount = payment.Amount
            });
    }
}
