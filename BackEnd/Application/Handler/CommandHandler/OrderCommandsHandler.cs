using Application.Commands;
using Application.Common;
using Application.Common.Interfaces;
using Application.Dtos;
using Application.Interfaces;
using Common;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Interfaces;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;
using OnlineShop.Domain.Enums;



    public class OrderCommandHandler(
            IOrderRepository _repo,
            IOrderItemRepository _itemRepo,
            IBackgroundJobService _jobService,
            IHttpContextAccessor _accessor,
            IDiscountCodeRepository _dcRepo,
            ICartRepository _cartRepo,
            IUnitOfWork _unitOfWork,
            IUserRepository _users) :
        IRequestHandler<CheckoutCartCommand, ServiceResult<OrderIdDto>>,
        IRequestHandler<DeleteOrderCommand, ServiceResult<IdDto>>,
        IRequestHandler<DeleteOrderItemCommand, ServiceResult<IdDto>>,
        IRequestHandler<ActiveOrderCommand, ServiceResult<IdDto>>,
        IRequestHandler<ActiveOrderItemCommand, ServiceResult<IdDto>>,
        IRequestHandler<AddOrderItemCommand, ServiceResult<IdDto>>,
        IRequestHandler<RemoveOrderItemCommand, ServiceResult<IdDto>>,
        IRequestHandler<ConfirmOrderCommand, ServiceResult<IdDto>>,
        IRequestHandler<PayOrderCommand, ServiceResult<IdDto>>,
        IRequestHandler<CancelOrderCommand, ServiceResult<IdDto>>,
        IRequestHandler<ShipOrderCommand, ServiceResult<IdDto>>,
        IRequestHandler<DeliverOrderCommand, ServiceResult<IdDto>>,
        IRequestHandler<ApplyDiscountCodeCommand, ServiceResult<IdDto>>,
        IRequestHandler<RemoveDiscountCodeCommand, ServiceResult<IdDto>>,
        IRequestHandler<UpdateOrderItemCommand, ServiceResult<IdDto>>
    {


    public async Task<ServiceResult<OrderIdDto>> Handle(CheckoutCartCommand request, CancellationToken cancellationToken)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<OrderIdDto>.Unauthorized();
            var userId = actor.Id;
        var address = await _repo.GetUserAddressByIdAsync(request.ShippingAddressId);
        if (address == null || address.UserId != actor.Id || !address.IsActive || address.IsDeleted)
            return CustomerAccess.CommerceDenied<OrderIdDto>();
        var cart = await _cartRepo.GetUserCartAsync(userId);
        if (cart == null || !cart.IsActive || cart.Status != CartStatus.Active || !cart.Items.Any(i => !i.IsDeleted && i.IsActive))
            return ServiceResult<OrderIdDto>.Failed("سبد خرید فعالی پیدا نشد.");
        DiscountCode? discountCode = null;
        var DiscountAmount = 0m;
        var totalAmount = 0m;
        if (!string.IsNullOrWhiteSpace(request.DiscountCode)) { discountCode = await _dcRepo.Query(dc => dc.Code == request.DiscountCode).FirstOrDefaultAsync();
            if (discountCode == null) return ServiceResult<OrderIdDto>.Failed("کد تخفیف پیدا نشد");
            var now = DateTime.UtcNow;
            if (!(discountCode.StartDate <= now && discountCode.EndDate >= now)) return ServiceResult<OrderIdDto>.Failed("کد تخفیف اعتبار زمانی ندارد");
            if (!discountCode.IsActive) return ServiceResult<OrderIdDto>.Failed("کد تخفیف فعال نیست");
            if (discountCode.UserId != null && discountCode.UserId != actor.Id) return CustomerAccess.CommerceDenied<OrderIdDto>();
            if (!discountCode.IsValid) return ServiceResult<OrderIdDto>.Failed("کد تخفیف معتبر نیست");
            if (discountCode.UsedCount >= discountCode.UsageLimit) return ServiceResult<OrderIdDto>.Failed("تعداد دفعات استفاده از کد تخفیف به اتمام رسیده");
            discountCode.Use(userId); }
        foreach (var item in cart.Items.Where(i => !i.IsDeleted && i.IsActive)) { 
            var bestDiscount = item.ProductOffer.Discounts.Where(pd => !pd.IsDeleted && pd.ProductOfferId == item.ProductOfferId).OrderByDescending(pd => pd.Discount.Priority).FirstOrDefault();
            decimal discountValue = 0;
            if (bestDiscount != null) { 
                discountValue = bestDiscount.Discount.IsPercent ? item.ProductOffer.BasePrice * bestDiscount.Discount.Amount / 100m : bestDiscount.Discount.Amount; }
            DiscountAmount += discountValue * item.Quantity;
            totalAmount += (item.ProductOffer.BasePrice * item.Quantity) - (discountValue * item.Quantity);
        } 
        if (discountCode != null) { decimal codeDiscount = discountCode.IsPercent ? totalAmount * discountCode.Amount / 100m : discountCode.Amount; DiscountAmount += codeDiscount; } 
        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
        var orderId = await _repo.CreateOrderFromCartAsync( userId, request.ShippingAddressId, request.ShippingMethodId, request.PaymentMethodId, request.ShippingCost ?? 0, DiscountAmount, discountCode?.Id );
        if (orderId == 0) return ServiceResult<OrderIdDto>.Failed("سفارش ثبت نشد؛ کالایی برای ثبت سفارش در سبد خرید شما پیدا نشد.");
        // Roll back checkout if scheduling fails. The job ignores orders whose commit fails.
        _jobService.Schedule<IOrderJobService>( job => job.DeleteOrderAfter15Min(orderId, userId), TimeSpan.FromMinutes(15));
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<OrderIdDto>.Ok(new OrderIdDto { OrderId = orderId });
    }
 
        public async Task<ServiceResult<IdDto>> Handle(DeleteOrderCommand request, CancellationToken cancellationToken)
        {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        if (!CustomerAccess.IsCommerceStaff(actor)) return CustomerAccess.CommerceDenied<IdDto>();
        var order = await _repo.GetByIdAsync(request.Id);
        if (order == null || order.Status != OrderStatus.Pending) return CustomerAccess.CommerceDenied<IdDto>();
        // The expiry implementation restores reserved stock under a row lock.
        if (!await _repo.DeleteOrderByUserIdAsJobAsync(order.Id, order.UserId, actor.Id))
            return CustomerAccess.CommerceDenied<IdDto>();
        return ServiceResult<IdDto>.Ok(new IdDto { Id = order.Id });
    }
        public async Task<ServiceResult<IdDto>> Handle(DeleteOrderItemCommand request, CancellationToken cancellationToken)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        return CustomerAccess.CommerceDenied<IdDto>();
    }
        public async Task<ServiceResult<IdDto>> Handle(ActiveOrderCommand request, CancellationToken cancellationToken)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        if (!CustomerAccess.IsCommerceStaff(actor)) return CustomerAccess.CommerceDenied<IdDto>();
        var order = await _repo.GetByIdAsync(request.Id);
        if (order == null || order.Status != OrderStatus.Pending) return CustomerAccess.CommerceDenied<IdDto>();
        order.SetActive(request.IsActive, actor.Id);
        await _repo.SaveChangesAsync(cancellationToken);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = order.Id });
    }
        public async Task<ServiceResult<IdDto>> Handle(ActiveOrderItemCommand request, CancellationToken cancellationToken)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        return CustomerAccess.CommerceDenied<IdDto>();
    }
        public async Task<ServiceResult<IdDto>> Handle(AddOrderItemCommand request, CancellationToken cancellationToken)
        {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        return CustomerAccess.CommerceDenied<IdDto>();
    }
        public async Task<ServiceResult<IdDto>> Handle(RemoveOrderItemCommand request, CancellationToken cancellationToken)
        {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        return CustomerAccess.CommerceDenied<IdDto>();
    }
        public async Task<ServiceResult<IdDto>> Handle(ConfirmOrderCommand request, CancellationToken cancellationToken)
        {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        return CustomerAccess.CommerceDenied<IdDto>();
    }
        public async Task<ServiceResult<IdDto>> Handle(PayOrderCommand request, CancellationToken cancellationToken)
        {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        return CustomerAccess.CommerceDenied<IdDto>();
    }
        public async Task<ServiceResult<IdDto>> Handle(CancelOrderCommand request, CancellationToken cancellationToken)
        {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
        await _repo.LockForUpdateAsync(request.OrderId, cancellationToken);
        var order = await _repo.GetByIdAsync(request.OrderId);
        if (order == null || !CustomerAccess.CanReadCommerce(actor, order.UserId) || order.Status != OrderStatus.Pending) return CustomerAccess.CommerceDenied<IdDto>();
        // Cancel only an unpaid pending order, preserving the cancellation status and
        // returning reservations exactly once. Payment reconciliation is handled in 05C.
        if (!await _repo.CancelPendingOrderAsync(order.Id, order.UserId, actor.Id, cancellationToken))
            return CustomerAccess.CommerceDenied<IdDto>();
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = order.Id });
    }
        public async Task<ServiceResult<IdDto>> Handle(ShipOrderCommand request, CancellationToken cancellationToken)
        {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        if (!CustomerAccess.IsCommerceStaff(actor)) return CustomerAccess.CommerceDenied<IdDto>();
        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
        await _repo.LockForUpdateAsync(request.OrderId, cancellationToken);
        var order = await _repo.GetByIdAsync(request.OrderId);
        if (order == null || order.Status != OrderStatus.Paid) return CustomerAccess.CommerceDenied<IdDto>();
        order.Ship(actor.Id);
        await _repo.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = order.Id });
    }
        public async Task<ServiceResult<IdDto>> Handle(DeliverOrderCommand request, CancellationToken cancellationToken)
        {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        if (!CustomerAccess.IsCommerceStaff(actor)) return CustomerAccess.CommerceDenied<IdDto>();
        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
        await _repo.LockForUpdateAsync(request.OrderId, cancellationToken);
        var order = await _repo.GetByIdAsync(request.OrderId);
        if (order == null || order.Status != OrderStatus.Shipped) return CustomerAccess.CommerceDenied<IdDto>();
        order.Deliver(actor.Id);
        await _repo.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = order.Id });
    }
        public async Task<ServiceResult<IdDto>> Handle(ApplyDiscountCodeCommand request, CancellationToken cancellationToken)
        {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        return CustomerAccess.CommerceDenied<IdDto>();
    }
        public async Task<ServiceResult<IdDto>> Handle(RemoveDiscountCodeCommand request, CancellationToken cancellationToken)
        {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        return CustomerAccess.CommerceDenied<IdDto>();
    }
    
    public async Task<ServiceResult<IdDto>> Handle(UpdateOrderItemCommand request, CancellationToken cancellationToken)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        return CustomerAccess.CommerceDenied<IdDto>();
    }
}  
 