using Application.Dtos;
using Application.Common;
using Application.Queries;
using Common;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;

public class PaymentQueryHandlers(IPaymentRepository _repo,IEntityConfigRepository _configRepo, IHttpContextAccessor _accessor, IUserRepository _users) :
    IRequestHandler<GetAllPaymentsQuery, ServiceResult<ListDto<PaymentDto?>>>,
        IRequestHandler<GetPaymentByIdQuery, ServiceResult<PaymentDto?>>,
        IRequestHandler<GetPaymentsByOrderIdQuery, ServiceResult<IEnumerable<PaymentDto>>>
{
 
    public async Task<ServiceResult<ListDto<PaymentDto?>>> Handle(GetAllPaymentsQuery request, CancellationToken cancellationToken)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<ListDto<PaymentDto?>>.Unauthorized();
        if (!CustomerAccess.IsAccountAdmin(actor)) return CustomerAccess.CommerceDenied<ListDto<PaymentDto?>>();
        int pageNumber = Math.Clamp(request.page ?? 1, 1, 1000000);
        int pageSize = Math.Clamp(request.pageSize ?? 10, 1, 100);
        IQueryable<Payment> query;
        if (request.Q is not null && request.Q.Length > 0)
        {
            if (!request.OnlyActives.HasValue || request.OnlyActives == false)
            {
                query = _repo.Query(b => ((b.TransactionId != null && b.TransactionId.Contains(request.Q)) || (b.ProviderPaymentId != null && b.ProviderPaymentId.Contains(request.Q)) || (b.ExternalOrderId != null && b.ExternalOrderId.Contains(request.Q))));
            }
            else
            {
                query = _repo.Query(b => b.IsActive && (((b.TransactionId != null && b.TransactionId.Contains(request.Q)) || (b.ProviderPaymentId != null && b.ProviderPaymentId.Contains(request.Q)) || (b.ExternalOrderId != null && b.ExternalOrderId.Contains(request.Q)))));
            }
        }
        else
        {
            if (!request.OnlyActives.HasValue || request.OnlyActives == false)
            {

                query = _repo.Query();
            }
            else
            {
                query = _repo.Query(b => b.IsActive);
            }
        }

        if (request.OrderId.HasValue) query = query.Where(p => p.OrderId == request.OrderId.Value);
        if (!string.IsNullOrWhiteSpace(request.ProviderCode)) query = request.ProviderCode == "legacy"
            ? query.Where(p => p.ProviderCode == null) : query.Where(p => p.ProviderCode == request.ProviderCode);
        if (request.Status.HasValue) query = query.Where(p => (int)p.Status == request.Status.Value);
        if (request.ReviewOnly) query = query.Where(p => p.ReconciliationState == Payment.NeedsReview ||
            p.ReconciliationState == Payment.LatePaymentReview || (int)p.Status == 5);
        int totalCount = await query.CountAsync(cancellationToken);
        var pagedBrands = await query.OrderByDescending(p => p.Id)
    .Skip((pageNumber - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
        var paymentsDto = pagedBrands.Select(payment => new PaymentDto
        {
            Id = payment.Id,
            Amount = payment.Amount,
            PaymentDate = payment.PaymentDate,
            TransactionId = payment.GatewayReference ?? payment.TransactionId,
            Status = payment.Status,
            OrderId = payment.OrderId, ProviderCode = payment.ProviderCode, ProviderEnvironment = payment.ProviderEnvironment,
            ProviderPaymentId = payment.ProviderPaymentId, ExternalOrderId = payment.ExternalOrderId,
            ActualPayableAmount = payment.ActualPayableAmount, ProviderFee = payment.ProviderFee,
            FeePayer = payment.RequestedFeePayer, UniqueAmountAdjustment = payment.UniqueAmountAdjustment,
            ReconciliationState = payment.ReconciliationState, ConfirmationSource = payment.ConfirmationSource,
            ProviderExpiresAt = payment.ProviderExpiresAt, ProviderPaidAt = payment.ProviderPaidAt,
            ProviderVerifiedAt = payment.ProviderVerifiedAt, LastReconciledAt = payment.LastReconciledAt
            
            
        }).ToList();

        dynamic? config = null;

        if (request.ByConfig == true)
        {
            config = await _configRepo.GetByEntityNameAsync("Payments");
        }

        var resultDto = new ListDto<PaymentDto>
        {
            Records = paymentsDto,
            ColumnsJson = config?.ColumnsJson,
            ActionsJson = config?.ActionsJson,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize,
        };

         var dto = new PaymentDto
        {
          
        };
        return ServiceResult<ListDto<PaymentDto?>>.Ok(resultDto);
    }
    public async Task<ServiceResult<PaymentDto?>> Handle(GetPaymentByIdQuery request, CancellationToken cancellationToken)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<PaymentDto?>.Unauthorized();
        if (!CustomerAccess.IsAccountAdmin(actor)) return CustomerAccess.CommerceDenied<PaymentDto?>();
        var payment = await _repo.GetByIdAsync(request.Id);
        if (payment == null) return ServiceResult<PaymentDto?>.Failed("پرداخت موردنظر پیدا نشد.");
        var dto = new PaymentDto
        {
            Amount = payment.Amount,
            Id = payment.Id,
            PaymentDate = payment.PaymentDate,
            TransactionId = payment.GatewayReference ?? payment.TransactionId,
            Status = payment.Status,
            OrderId = payment.OrderId, ProviderCode = payment.ProviderCode, ProviderEnvironment = payment.ProviderEnvironment,
            ProviderPaymentId = payment.ProviderPaymentId, ExternalOrderId = payment.ExternalOrderId,
            ActualPayableAmount = payment.ActualPayableAmount, ProviderFee = payment.ProviderFee,
            FeePayer = payment.RequestedFeePayer, UniqueAmountAdjustment = payment.UniqueAmountAdjustment,
            ReconciliationState = payment.ReconciliationState, ConfirmationSource = payment.ConfirmationSource,
            ProviderExpiresAt = payment.ProviderExpiresAt, ProviderPaidAt = payment.ProviderPaidAt,
            ProviderVerifiedAt = payment.ProviderVerifiedAt, LastReconciledAt = payment.LastReconciledAt
        };
        return ServiceResult<PaymentDto?>.Ok(dto);
    }

    public async Task<ServiceResult<IEnumerable<PaymentDto>>> Handle(GetPaymentsByOrderIdQuery request, CancellationToken cancellationToken)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IEnumerable<PaymentDto>>.Unauthorized();
        if (!CustomerAccess.IsAccountAdmin(actor)) return CustomerAccess.CommerceDenied<IEnumerable<PaymentDto>>();
        var payments = await _repo.GetByOrderIdAsync(request.OrderId);
        var dtos = payments.Select(p=> new PaymentDto
        {
            Amount = p.Amount,
            Id = p.Id,
            PaymentDate = p.PaymentDate,
            TransactionId = p.GatewayReference ?? p.TransactionId,
            Status = p.Status,
            OrderId = p.OrderId, ProviderCode = p.ProviderCode, ProviderEnvironment = p.ProviderEnvironment,
            ProviderPaymentId = p.ProviderPaymentId, ExternalOrderId = p.ExternalOrderId,
            ActualPayableAmount = p.ActualPayableAmount, ProviderFee = p.ProviderFee,
            FeePayer = p.RequestedFeePayer, UniqueAmountAdjustment = p.UniqueAmountAdjustment,
            ReconciliationState = p.ReconciliationState, ConfirmationSource = p.ConfirmationSource,
            ProviderExpiresAt = p.ProviderExpiresAt, ProviderPaidAt = p.ProviderPaidAt,
            ProviderVerifiedAt = p.ProviderVerifiedAt, LastReconciledAt = p.LastReconciledAt
        }).ToList();
        return ServiceResult<IEnumerable<PaymentDto>>.Ok(dtos);
    }
}
