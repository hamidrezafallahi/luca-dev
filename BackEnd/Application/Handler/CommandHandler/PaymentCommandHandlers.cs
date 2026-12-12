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
using Microsoft.Extensions.Configuration;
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

    // ================= Start Payment Handler =================
    public class RequestPaymentCommandHandler(
            IOrderRepository _orderRepo,
            IPaymentRepository _paymentRepo,
            IHttpContextAccessor _accessor,
            IPaymentGateway _gateway,
            IConfiguration _configuration,
            IAnalyticsConversions _analytics,
            IUserRepository _users) :
        IRequestHandler<RequestPaymentCommand, ServiceResult<PaymentStartDto>>
    {
        public async Task<ServiceResult<PaymentStartDto>> Handle(RequestPaymentCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<PaymentStartDto>.Unauthorized();
            var userId = actor.Id;

            var order = await _orderRepo.GetByIdAsync(request.OrderId);
            if (order == null || order.UserId != userId)
                return CustomerAccess.CommerceDenied<PaymentStartDto>();

            if (!order.IsActive || order.Status != OrderStatus.Pending || !CheckoutPricing.IsGatewayAmountValid(order.FinalPrice))
                return ServiceResult<PaymentStartDto>.Failed("این سفارش در وضعیت قابل پرداخت نیست.");

            var payment = Payment.Create(order.Id, order.FinalPrice, order.PaymentMethodId, userId);
            await _paymentRepo.AddAsync(payment);
            await _paymentRepo.SaveChangesAsync(cancellationToken);

            var callbackBase = _configuration["Zarinpal:CallbackUrl"]
                ?? "http://localhost:3000/fa/payment";
            var separator = callbackBase.Contains('?', StringComparison.Ordinal) ? "&" : "?";
            var callbackUrl = $"{callbackBase}{separator}orderId={order.Id}";

            var gatewayResult = await _gateway.RequestPaymentAsync(
                payment.Amount,
                callbackUrl: callbackUrl,
                description: $"Order #{payment.OrderId}"
            );

            if (!gatewayResult.IsSuccess || string.IsNullOrWhiteSpace(gatewayResult.Authority))
            {
                payment.MarkAsFailed(gatewayResult.Authority ?? string.Empty, userId);
                await _paymentRepo.SaveChangesAsync(cancellationToken);
                return ServiceResult<PaymentStartDto>.Failed(
                    gatewayResult.ErrorMessage ?? "درخواست پرداخت به درگاه انجام نشد.");
            }

            payment.SetTransactionId(gatewayResult.Authority, userId);
            await _paymentRepo.SaveChangesAsync(cancellationToken);
            await _analytics.CapturePaymentAsync(payment.Id,
                _accessor.HttpContext?.Request.Headers["X-Analytics-Visit"].ToString(), cancellationToken);

            return ServiceResult<PaymentStartDto>.Ok(new PaymentStartDto
            {
                PaymentUrl = gatewayResult.PaymentUrl
            });
        }
    }

    // ================= Verify Payment Handler =================
    public class VerifyPaymentCommandHandler(
            IOrderRepository _orderRepo,
            IPaymentRepository _paymentRepo,
            ICartRepository _cartRepo,
            IHttpContextAccessor _accessor,
            IPaymentGateway _gateway,
            IUnitOfWork _unitOfWork,
            IAnalyticsConversions _analytics,
            IUserRepository _users) :
        IRequestHandler<VerifyPaymentCommand, ServiceResult<PaymentVerifyResponseDto>>
    {
        public async Task<ServiceResult<PaymentVerifyResponseDto>> Handle(
            VerifyPaymentCommand request,
            CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<PaymentVerifyResponseDto>.Unauthorized();
            var userId = actor.Id;

            if (string.IsNullOrWhiteSpace(request.Authority) || request.Authority.Length > 200)
                return ServiceResult<PaymentVerifyResponseDto>.Failed("شناسهٔ پرداخت از درگاه دریافت نشد.");

            var payment = await _paymentRepo.GetByTransactionIdAsync(request.Authority);

            // After a successful verify, TransactionId becomes gateway RefId.
            // Callback refresh still sends Authority — fall back via orderId.
            if (payment == null && request.OrderId.HasValue)
            {
                var orderPayments = await _paymentRepo.GetByOrderIdAsync(request.OrderId.Value);
                payment = orderPayments
                    .OrderByDescending(p => p.PaymentDate)
                    .FirstOrDefault(p =>
                        p.Status == PaymentStatus.Success ||
                        p.TransactionId == request.Authority);
            }

            if (payment == null || (request.OrderId.HasValue && request.OrderId.Value != payment.OrderId))
                return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();

            // Keep expiry from deleting the order while the gateway verifies this payment.
            await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
            await _orderRepo.LockForUpdateAsync(payment.OrderId, cancellationToken);
            var order = await _orderRepo.GetOrderWithItemsAsync(payment.OrderId);
            if (order == null || order.UserId != userId)
                return CustomerAccess.CommerceDenied<PaymentVerifyResponseDto>();
            if (payment.Amount != order.FinalPrice || !CheckoutPricing.IsGatewayAmountValid(payment.Amount) || payment.PaymentMethodId != order.PaymentMethodId)
                return ServiceResult<PaymentVerifyResponseDto>.Failed("مبلغ یا روش پرداخت با سفارش مطابقت ندارد.");

            if (order.Status == OrderStatus.Paid)
            {
                // A concurrent callback may have settled this payment while we waited for the lock.
                var settledPayment = await _paymentRepo.Query(p => p.Id == payment.Id && p.Status == PaymentStatus.Success)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(cancellationToken);
                if (settledPayment != null)
                {
                    return ServiceResult<PaymentVerifyResponseDto>.Ok(new PaymentVerifyResponseDto
                    {
                        IsSuccess = true,
                        OrderId = order.Id,
                        TransactionId = settledPayment.TransactionId ?? request.Authority,
                        Amount = settledPayment.Amount
                    });
                }
            }

            if (order.Status != OrderStatus.Pending)
                return ServiceResult<PaymentVerifyResponseDto>.Failed("این سفارش در وضعیت قابل پرداخت نیست.");

            var isOkStatus = string.Equals(request.Status, "OK", StringComparison.OrdinalIgnoreCase);
            if (!isOkStatus)
            {
                payment.MarkAsFailed(request.Authority, userId);
                await _paymentRepo.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                return ServiceResult<PaymentVerifyResponseDto>.Ok(new PaymentVerifyResponseDto
                {
                    IsSuccess = false,
                    OrderId = order.Id,
                    TransactionId = request.Authority,
                    Amount = payment.Amount,
                    ErrorMessage = "پرداخت لغو شد یا در درگاه ناموفق بود."
                });
            }

            var verifyResult = await _gateway.VerifyPaymentAsync(request.Authority, payment.Amount);
            if (!verifyResult.IsSuccess)
            {
                payment.MarkAsFailed(request.Authority, userId);
                await _paymentRepo.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                return ServiceResult<PaymentVerifyResponseDto>.Ok(new PaymentVerifyResponseDto
                {
                    IsSuccess = false,
                    OrderId = order.Id,
                    TransactionId = request.Authority,
                    Amount = payment.Amount,
                    ErrorMessage = verifyResult.ErrorMessage ?? "تأیید پرداخت از درگاه انجام نشد."
                });
            }

            payment.MarkAsPaid(verifyResult.RefId, userId);
            order.Confirm(userId);
            order.Pay(userId);
            await _cartRepo.ClearCartAsync(userId);

            await _paymentRepo.SaveChangesAsync(CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
            await _analytics.ConfirmPaymentAsync(payment.Id, CancellationToken.None);

            return ServiceResult<PaymentVerifyResponseDto>.Ok(new PaymentVerifyResponseDto
            {
                IsSuccess = true,
                OrderId = order.Id,
                TransactionId = verifyResult.RefId,
                Amount = payment.Amount
            });
        }
    }
}
