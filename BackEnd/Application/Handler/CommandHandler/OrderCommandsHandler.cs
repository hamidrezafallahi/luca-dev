using Application.Commands;
using Application.Capabilities.Customer;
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
            IUserRepository _users,
            IShippingMethodRepository _shipping,
            IPaymentMethodRepository _paymentMethods,
            PaymentProviderResolver _paymentProviders) :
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
        if (request.ApprovedFingerprint != null && (request.ApprovedCustomerId != userId || actor.RoleId != 6))
            return CustomerAccess.CommerceDenied<OrderIdDto>();
        if (request.DiscountCode?.Length > 50)
            return ServiceResult<OrderIdDto>.Failed("کد تخفیف نامعتبر است.");
        var code = string.IsNullOrWhiteSpace(request.DiscountCode) ? null : request.DiscountCode.Trim().ToUpperInvariant();
        // Reject foreign address before touching checkout state. Recheck under lock.
        var address = await _repo.GetUserAddressByIdAsync(request.ShippingAddressId);
        if (address == null || address.UserId != userId || !address.IsActive || address.IsDeleted)
            return CustomerAccess.CommerceDenied<OrderIdDto>();

        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
        await _cartRepo.LockOwnerAsync(userId, cancellationToken);
        await _repo.LockCheckoutAsync(userId, request.ShippingAddressId, request.ShippingMethodId,
            request.PaymentMethodId, code, cancellationToken);
        address = await _repo.GetUserAddressByIdAsync(request.ShippingAddressId);
        if (address == null || address.UserId != userId || !address.IsActive || address.IsDeleted)
            return CustomerAccess.CommerceDenied<OrderIdDto>();

        var shipping = await _shipping.GetByIdAsync(request.ShippingMethodId);
        var payment = await _paymentMethods.GetByIdAsync(request.PaymentMethodId);
        if (shipping == null || !shipping.IsActive || shipping.IsDeleted ||
            payment == null || !payment.IsActive || !((BaseEntity)payment).IsActive || payment.IsDeleted || !payment.IsOnline)
            return ServiceResult<OrderIdDto>.Failed("روش ارسال یا پرداخت آنلاین معتبر نیست.");
        var gateway = _paymentProviders.ResolveForNewPayment(payment.Code);
        if (gateway == null)
            return ServiceResult<OrderIdDto>.Failed("ارائه‌دهنده پرداخت در دسترس نیست.");
        var cart = await _cartRepo.GetUserCartAsync(userId);
        if (cart == null || !cart.IsActive || cart.Status != CartStatus.Active)
            return ServiceResult<OrderIdDto>.Failed("سبد خرید فعالی پیدا نشد.");

        DiscountCode? discount = null;
        if (code != null)
        {
            var matches = await _dcRepo.Query(x => x.Code == code).Take(2).ToListAsync(cancellationToken);
            if (matches.Count != 1)
                return ServiceResult<OrderIdDto>.Failed("کد تخفیف معتبر نیست.");
            discount = matches[0];
            if (discount.UserId.HasValue && discount.UserId != userId)
                return CustomerAccess.CommerceDenied<OrderIdDto>();
        }
        var now = DateTime.UtcNow;
        var quote = CheckoutPricing.Calculate(cart.Items, shipping.Price, discount, userId, now);
        if (quote == null || !gateway.SupportsAmount(quote.Final))
            return ServiceResult<OrderIdDto>.Failed("موجودی، قیمت یا تخفیف سبد خرید معتبر نیست؛ لطفاً سبد را بررسی کنید.");
        if (request.ApprovedFingerprint != null && (cart.Items.Count > 100 ||
            CheckoutReviewEvidence.Fingerprint(userId, cart, address, shipping, payment, code, quote, now) != request.ApprovedFingerprint))
            return ServiceResult<OrderIdDto>.Failed("سبد یا مبلغ سفارش تغییر کرده است؛ تأیید مجدد لازم است.");
        // ShippingCost and DiscountAmount remain accepted for REST compatibility only.
        // Never use them for a monetary write.
        discount?.Use(userId);
        var orderId = await _repo.CreateOrderFromCartAsync(userId, address.Id, shipping.Id,
            payment.Id, quote.Shipping, quote.Discount, discount?.Id);
        if (orderId == 0) return ServiceResult<OrderIdDto>.Failed("سفارش ثبت نشد؛ سبد خرید را دوباره بررسی کنید.");
        var order = await _repo.GetByIdAsync(orderId);
        if (order == null || order.FinalPrice != quote.Final || order.TotalPrice != quote.Items)
            return ServiceResult<OrderIdDto>.Failed("مبلغ سفارش تغییر کرده است؛ لطفاً دوباره تلاش کنید.");
        _jobService.Schedule<IOrderJobService>(job => job.DeleteOrderAfter15Min(orderId, userId), TimeSpan.FromMinutes(15));
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<OrderIdDto>.Ok(new OrderIdDto
        {
            OrderId = orderId, ItemsTotal = quote.Items, ShippingCost = quote.Shipping,
            DiscountAmount = quote.Discount, FinalAmount = quote.Final,
            AddressName = address.Name, ShippingMethodTitle = shipping.Title, PaymentMethodTitle = payment.Title
        });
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
        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
        await _repo.LockForUpdateAsync(request.Id, cancellationToken);
        var order = await _repo.GetByIdAsync(request.Id);
        if (order == null || order.Status != OrderStatus.Pending ||
            await _repo.HasPaymentAttemptAsync(order.Id, cancellationToken))
            return CustomerAccess.CommerceDenied<IdDto>();
        order.SetActive(request.IsActive, actor.Id);
        await _repo.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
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
 