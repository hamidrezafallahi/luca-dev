using Application.Commands;
using Microsoft.EntityFrameworkCore;
using Application.Common;
using Application.Common.Interfaces;
using Common;
using MediatR;
using Microsoft.AspNetCore.Http;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;

    public class CartCommandHandler(ICartRepository _repo, ICartItemRepository _itemRepo, IProductOfferRepository _offerRepo, IHttpContextAccessor _accessor, IUserRepository _users, IUnitOfWork _unitOfWork) : 
        IRequestHandler<UpdateCartCommand, ServiceResult<IdDto>>,
        IRequestHandler<AddOrUpdateCartItemCommand, ServiceResult<CartReadModel>>,
        IRequestHandler<UpdateCartItemCommand, ServiceResult<IdDto>>,
        IRequestHandler<DecreaseCartItemCommand, ServiceResult<CartReadModel>>,
        IRequestHandler<ActiveCartItemCommand, ServiceResult<IdDto>>,
        IRequestHandler<DeleteCartItemCommand, ServiceResult<IdDto>>,
        IRequestHandler<SyncCartCommand, ServiceResult<CartReadModel>>,
        IRequestHandler<CreateCartCommand, ServiceResult<IdDto>>,
        IRequestHandler<ClearCartCommand, ServiceResult<IdDto>>,
        IRequestHandler<ActiveCartCommand, ServiceResult<IdDto>>,
        IRequestHandler<DeleteCartCommand, ServiceResult<IdDto>>
    {
    // Serialize the existing REST writes with MCP compare-and-set and checkout.
    // The core handlers retain their existing auth, envelopes and business behavior.
    private async Task<ServiceResult<T>> WithCartLock<T>(Func<Task<ServiceResult<T>>> work, CancellationToken ct, int? staffCartId = null) where T : class
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<T>.Unauthorized();
        var ownerId = actor.Id;
        if (staffCartId.HasValue)
        {
            if (!CustomerAccess.IsCommerceStaff(actor)) return CustomerAccess.CommerceDenied<T>();
            var owner = await _repo.Query(c => c.Id == staffCartId.Value).AsNoTracking()
                .Select(c => (int?)c.UserId).SingleOrDefaultAsync(ct);
            if (!owner.HasValue) return CustomerAccess.CommerceDenied<T>();
            ownerId = owner.Value;
        }
        await using var tx = await _unitOfWork.BeginTransactionAsync(ct);
        await _repo.LockOwnerAsync(ownerId, ct);
        var result = await work();
        if (result.IsSuccess)
        {
            var cart = await _repo.Query(c => c.UserId == ownerId).SingleOrDefaultAsync(ct);
            if (cart != null)
            {
                cart.Touch(actor.Id);
                await _repo.SaveChangesAsync(ct);
            }
        }
        // Some historical REST handlers purge invalid rows even on failure.
        // Preserve that behavior; the revision includes the actual remaining items.
        await tx.CommitAsync(ct);
        return result;
    }

    // آیتم‌هایی که محصول/پیشنهادشان حذف شده یا پیدا نمی‌شود، از سبد کاربر پاک می‌شوند
    private static bool IsUnavailable(CartItem i) =>
        i.ProductOffer == null || i.ProductOffer.IsDeleted ||
        i.ProductOffer.Product == null || i.ProductOffer.Product.IsDeleted;

    private static List<CartItem> PurgeUnavailable(Cart cart, int userId)
    {
        var removed = cart.Items.Where(i => !i.IsDeleted && IsUnavailable(i)).ToList();
        foreach (var i in removed) i.Delete(userId);
        return removed;
    }

        public Task<ServiceResult<IdDto>> Handle(UpdateCartCommand request, CancellationToken cancellationToken) =>
        WithCartLock(() => HandleCore(request, cancellationToken), cancellationToken);

    private async Task<ServiceResult<IdDto>> HandleCore(UpdateCartCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            var userId = actor.Id;

            var cart = await _repo.GetByIdWithItemsAsync(request.Id);
            if (cart == null || cart.UserId != actor.Id || !cart.IsActive || cart.Status != CartStatus.Active ||
                (request.UserId != 0 && request.UserId != actor.Id))
                return CustomerAccess.CommerceDenied<IdDto>();

            var now = DateTime.UtcNow;
            var cartItems = new List<CartItem>();

            foreach (var i in request.Items)
            {
                var offer = await _offerRepo.GetByIdAsync(i.ProductOfferId);   // ← i.ProductOfferId
                if (offer == null || !offer.IsActive || offer.ProductId != i.ProductId || i.Quantity <= 0)
                    return ServiceResult<IdDto>.Failed("کالای نامعتبر در سبد خرید.");

                var unitPrice = offer.GetFinalPrice(now);
                var item = CartItem.Create(
                    cart.Id,
                    i.ProductId,
                    i.ProductOfferId,      // ← تغییر
                    unitPrice,
                    i.Quantity,
                    userId
                );
                cartItems.Add(item);
            }

            cart.UpdateItems(cartItems, userId);
            await _repo.SaveChangesAsync(cancellationToken);

            return ServiceResult<IdDto>.Ok(new IdDto { Id = cart.Id });
        }
        public Task<ServiceResult<CartReadModel>> Handle(AddOrUpdateCartItemCommand request, CancellationToken cancellationToken) =>
        WithCartLock(() => HandleCore(request, cancellationToken), cancellationToken);

    private async Task<ServiceResult<CartReadModel>> HandleCore(AddOrUpdateCartItemCommand request, CancellationToken cancellationToken)
        {
            
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<CartReadModel>.Unauthorized();
            var userId = actor.Id;

            var cart = await _repo.GetUserCartAsync(userId);
            if (cart == null)
            {
                cart = Cart.Create(userId, new List<CartItem>(), userId);
                await _repo.AddAsync(cart);
                await _repo.SaveChangesAsync(cancellationToken);
            }

            if (!cart.IsActive || cart.Status != CartStatus.Active) return CustomerAccess.CommerceDenied<CartReadModel>();
            var now = DateTime.UtcNow;
            var purged = PurgeUnavailable(cart, userId);
            var offer = await _offerRepo.GetByIdAsync(request.ProductOfferId);
            if (offer == null || !offer.IsActive || offer.ProductId != request.ProductId || request.Quantity <= 0)
            {
                if (purged.Count > 0) await _itemRepo.SaveChangesAsync(cancellationToken);
                return ServiceResult<CartReadModel>.Failed("پیشنهاد محصول یافت نشد");
            }

            var unitPrice = offer.BasePrice;

            var existingItem = cart.Items.FirstOrDefault(i => !i.IsDeleted && i.ProductId == request.ProductId && i.ProductOfferId == request.ProductOfferId) ?? null;

            if (existingItem == null)
            {
                var newItem = CartItem.Create(cart.Id, request.ProductId, request.ProductOfferId, unitPrice, request.Quantity, userId);
                await _itemRepo.AddAsync(newItem);
            }
            else
            {
                existingItem.UpdateQuantity(existingItem.Quantity + request.Quantity, userId);
            }

            await _itemRepo.SaveChangesAsync(cancellationToken);
            var updatedCart = await _itemRepo.GetUserCartSummaryAsync(userId);
            if (updatedCart != null)
            {
                foreach (var item in updatedCart.Items)
                {
                    if (!string.IsNullOrWhiteSpace(item.MainImage))
                        item.MainImage = item.MainImage;
                }
            }

            return ServiceResult<CartReadModel>.Ok(updatedCart);
        }
    public Task<ServiceResult<IdDto>> Handle(UpdateCartItemCommand request, CancellationToken cancellationToken) =>
        WithCartLock(() => HandleCore(request, cancellationToken), cancellationToken);

    private async Task<ServiceResult<IdDto>> HandleCore(UpdateCartItemCommand request, CancellationToken cancellationToken)
    {
       
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            var userId = actor.Id;
        var cart = await _repo.GetUserCartAsync(userId);
        if (cart == null || !cart.IsActive || cart.Status != CartStatus.Active) return CustomerAccess.CommerceDenied<IdDto>();
        if (request.Id != 0 && !cart.Items.Any(i => i.Id == request.Id && !i.IsDeleted &&
            i.ProductId == request.ProductId && i.ProductOfferId == request.ProductOfferId))
            return CustomerAccess.CommerceDenied<IdDto>();
        var purged = PurgeUnavailable(cart, userId);
        var existingItem = cart.Items.FirstOrDefault(i => !i.IsDeleted && i.ProductId == request.ProductId && i.ProductOfferId == request.ProductOfferId) ?? null;
        if (existingItem == null)
        {
            if (purged.Count == 0) return ServiceResult<IdDto>.Failed("این کالا در سبد خرید شما پیدا نشد.");
            await _itemRepo.SaveChangesAsync(cancellationToken);
            return ServiceResult<IdDto>.Ok(new IdDto { Id = cart.Id });
        }

        if ((request.Id != 0 && request.Id != existingItem.Id) || request.Quantity <= 0)
            return CustomerAccess.CommerceDenied<IdDto>();
        existingItem.Update(request.ProductId,
      request.ProductOfferId,
      request.Quantity,
      userId);

         await _itemRepo.SaveChangesAsync(cancellationToken);

        var updatedCart = await _itemRepo.GetUserCartSummaryAsync(userId);

        if (updatedCart != null)
        {
            foreach (var it in updatedCart.Items)
            {
                if (!string.IsNullOrWhiteSpace(it.MainImage))
                    it.MainImage = it.MainImage;
            }
        }

        return ServiceResult<IdDto>.Ok(new IdDto {Id= updatedCart?.Id });
    }

    public Task<ServiceResult<CartReadModel>> Handle(DecreaseCartItemCommand request, CancellationToken cancellationToken) =>
        WithCartLock(() => HandleCore(request, cancellationToken), cancellationToken);

    private async Task<ServiceResult<CartReadModel>> HandleCore(DecreaseCartItemCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<CartReadModel>.Unauthorized();
            var userId = actor.Id;
            var cart = await _repo.GetUserCartAsync(userId);
            if (cart == null || !cart.IsActive || cart.Status != CartStatus.Active) return CustomerAccess.CommerceDenied<CartReadModel>();

            var purged = PurgeUnavailable(cart, userId);

            var existingItem = cart.Items.FirstOrDefault(i => !i.IsDeleted && i.ProductId == request.ProductId && i.ProductOfferId == request.ProductOfferId) ?? null;
            if (existingItem == null && purged.Count == 0) return ServiceResult<CartReadModel>.Failed("این کالا در سبد خرید شما پیدا نشد.");

            if (existingItem != null)
            {
                if (existingItem.Quantity > 1)
                    existingItem.UpdateQuantity(existingItem.Quantity - 1, userId);
                else
                    existingItem.Delete(userId);
            }

            await _itemRepo.SaveChangesAsync(cancellationToken);

            var updatedCart = await _itemRepo.GetUserCartSummaryAsync(userId);

            if (updatedCart != null)
            {
                foreach (var it in updatedCart.Items)
                {
                    if (!string.IsNullOrWhiteSpace(it.MainImage))
                        it.MainImage = it.MainImage;
                }
            }

            return ServiceResult<CartReadModel>.Ok(updatedCart);
        }
        public Task<ServiceResult<IdDto>> Handle(DeleteCartItemCommand request, CancellationToken cancellationToken) =>
        WithCartLock(() => HandleCore(request, cancellationToken), cancellationToken);

    private async Task<ServiceResult<IdDto>> HandleCore(DeleteCartItemCommand request, CancellationToken cancellationToken)
        {
 
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            var userId = actor.Id;

            var cartItem = await _itemRepo.Query(i => i.Id == request.Id && !i.Cart.IsDeleted &&
                i.Cart.UserId == actor.Id && i.Cart.IsActive && i.Cart.Status == CartStatus.Active)
                .FirstOrDefaultAsync(cancellationToken);
            if (cartItem == null) return CustomerAccess.CommerceDenied<IdDto>();

            cartItem.Delete(userId);

            // هم‌زمان آیتم‌های نامعتبر (محصول حذف‌شده) را هم پاک می‌کنیم
            var cart = await _repo.GetUserCartAsync(userId);
            if (cart != null) PurgeUnavailable(cart, userId);
            await _itemRepo.SaveChangesAsync(cancellationToken);

            var updatedCart = await _itemRepo.GetUserCartSummaryAsync(userId);
            if (updatedCart != null)
            {
                foreach (var item in updatedCart.Items)
                {
                    if (!string.IsNullOrWhiteSpace(item.MainImage))
                        item.MainImage = item.MainImage;
                }
            }

            return ServiceResult<IdDto>.Ok(new IdDto { Id = updatedCart?.Id });
        }
    public Task<ServiceResult<IdDto>> Handle(ActiveCartItemCommand request, CancellationToken cancellationToken) =>
        WithCartLock(() => HandleCore(request, cancellationToken), cancellationToken);

    private async Task<ServiceResult<IdDto>> HandleCore(ActiveCartItemCommand request, CancellationToken cancellationToken)
    {

        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            var userId = actor.Id;

        var cartItem = await _itemRepo.Query(i => i.Id == request.Id && !i.Cart.IsDeleted &&
            i.Cart.UserId == actor.Id && i.Cart.IsActive && i.Cart.Status == CartStatus.Active)
            .FirstOrDefaultAsync(cancellationToken);
        if (cartItem == null) return CustomerAccess.CommerceDenied<IdDto>();

        cartItem.SetActive(request.IsActive, userId);
        await _itemRepo.SaveChangesAsync(cancellationToken);

        var updatedCart = await _itemRepo.GetUserCartSummaryAsync(userId);
        if (updatedCart != null)
        {
            foreach (var item in updatedCart.Items)
            {
                if (!string.IsNullOrWhiteSpace(item.MainImage))
                    item.MainImage = item.MainImage;
            }
        }

        return ServiceResult<IdDto>.Ok(new IdDto {Id=updatedCart?.Id });
    }

    public Task<ServiceResult<CartReadModel>> Handle(SyncCartCommand request, CancellationToken cancellationToken) =>
        WithCartLock(() => HandleCore(request, cancellationToken), cancellationToken);

    private async Task<ServiceResult<CartReadModel>> HandleCore(SyncCartCommand request, CancellationToken cancellationToken)
        {

            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<CartReadModel>.Unauthorized();
            var userId = actor.Id;

            // Persist a new aggregate before adding items through the separate item repository.
            var userCart = await _repo.GetUserCartAsync(userId);
            if (userCart == null)
            {
                userCart = Cart.Create(userId, new List<CartItem>(), userId);
                await _repo.AddAsync(userCart);
                await _repo.SaveChangesAsync(cancellationToken);
            }
            if (!userCart.IsActive || userCart.Status != CartStatus.Active)
                return CustomerAccess.CommerceDenied<CartReadModel>();

            var now = DateTime.UtcNow;

            foreach (var clientItem in request.ClientItems)
            {
                var offer = await _offerRepo.GetByIdAsync(clientItem.ProductOfferId);
                if (offer == null || !offer.IsActive || offer.ProductId != clientItem.ProductId || clientItem.Quantity <= 0) continue;

                var unitPrice = offer.BasePrice;

                var existing = userCart.Items.FirstOrDefault(i => i.ProductOfferId == clientItem.ProductOfferId && !i.IsDeleted);

                if (existing != null)
                {
                    existing.UpdateQuantity(clientItem.Quantity, userId);
                }
                else
                {
                    userCart.AddItem(clientItem.ProductId, clientItem.ProductOfferId, clientItem.Quantity, unitPrice, userId);
                }
            }

            await _itemRepo.SaveChangesAsync(cancellationToken);

            var updatedCart = await _itemRepo.GetUserCartSummaryAsync(userId);
            if (updatedCart != null)
            {
                foreach (var item in updatedCart.Items)
                {
                    if (!string.IsNullOrWhiteSpace(item.MainImage))
                        item.MainImage = item.MainImage;
                }
            }

            return ServiceResult<CartReadModel>.Ok(updatedCart);
        }
    
    public Task<ServiceResult<IdDto>> Handle(CreateCartCommand request, CancellationToken ct) =>
        WithCartLock(() => HandleCore(request, ct), ct);

    private async Task<ServiceResult<IdDto>> HandleCore(CreateCartCommand request, CancellationToken ct)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        if (request.UserId != 0 && request.UserId != actor.Id) return CustomerAccess.CommerceDenied<IdDto>();
        var existing = await _repo.GetUserCartAsync(actor.Id);
        if (existing != null) return ServiceResult<IdDto>.Failed("سبد خرید از قبل وجود دارد.");
        var items = new List<CartItem>();
        foreach (var item in request.Items)
        {
            var offer = await _offerRepo.GetByIdAsync(item.ProductOfferId);
            if (offer == null || !offer.IsActive || offer.ProductId != item.ProductId || item.Quantity <= 0)
                return ServiceResult<IdDto>.Failed("کالای نامعتبر در سبد خرید.");
            items.Add(CartItem.Create(0, offer.ProductId, offer.Id, offer.BasePrice, item.Quantity, actor.Id));
        }
        var cart = Cart.Create(actor.Id, items, actor.Id);
        await _repo.AddAsync(cart);
        await _repo.SaveChangesAsync(ct);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = cart.Id });
    }

    public Task<ServiceResult<IdDto>> Handle(ClearCartCommand request, CancellationToken ct) =>
        WithCartLock(() => HandleCore(request, ct), ct);

    private async Task<ServiceResult<IdDto>> HandleCore(ClearCartCommand request, CancellationToken ct)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        var cart = await _repo.GetUserCartAsync(actor.Id);
        if (cart == null) return ServiceResult<IdDto>.Ok(new IdDto());
        if (!cart.IsActive || cart.Status != CartStatus.Active) return CustomerAccess.CommerceDenied<IdDto>();
        await _repo.ClearCartAsync(actor.Id);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = cart.Id });
    }

    public Task<ServiceResult<IdDto>> Handle(ActiveCartCommand request, CancellationToken ct) =>
        WithCartLock(() => HandleCore(request, ct), ct, request.Id);

    private async Task<ServiceResult<IdDto>> HandleCore(ActiveCartCommand request, CancellationToken ct)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        if (actor == null) return ServiceResult<IdDto>.Unauthorized();
        if (!CustomerAccess.IsCommerceStaff(actor)) return CustomerAccess.CommerceDenied<IdDto>();
        var cart = await _repo.GetByIdAsync(request.Id);
        if (cart == null || cart.Status != CartStatus.Active) return CustomerAccess.CommerceDenied<IdDto>();
        cart.SetActive(request.IsActive, actor.Id);
        await _repo.SaveChangesAsync(ct);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = cart.Id });
    }

    // The existing one-to-one User/Cart constraint prevents safely soft-deleting
    // and recreating a cart. Keep this previously unimplemented route fail-closed.
    public async Task<ServiceResult<IdDto>> Handle(DeleteCartCommand request, CancellationToken ct)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
        return actor == null ? ServiceResult<IdDto>.Unauthorized() : CustomerAccess.CommerceDenied<IdDto>();
    }
}