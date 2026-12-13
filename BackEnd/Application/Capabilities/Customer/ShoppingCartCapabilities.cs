using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Application.Common;
using Application.Common.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;

namespace Application.Capabilities.Customer;

// No actor, price, owner, cart ID or payment parameters are accepted from the agent.
public sealed record CartLine(int Id, int ProductId, int OfferId, string? Name, string? VariantName, string? VariantValue,
    int Quantity, bool Active, bool Available, decimal? CurrentBaseUnitPrice, decimal StoredUnitPrice);
public sealed record CustomerCartView(string Revision, bool Editable, IReadOnlyList<CartLine> Items);
public sealed record CartValidation(string Revision, bool Valid, string? Reason);
public sealed record CartQuotePreview(string Revision, decimal ItemsTotal, decimal ProductDiscount, decimal CouponDiscount,
    decimal ShippingCost, bool ShippingIncluded, decimal EstimatedTotal, DateTime ObservedAtUtc);
public sealed record CouponValidation(string Revision, bool Valid, decimal DiscountAmount);
public sealed record CartMutationReceipt(string Revision, bool Changed);
public sealed record GetMyCart(int CustomerId) : IRequest<CustomerReadResult<CustomerCartView>>;
public sealed record ValidateMyCart(int CustomerId) : IRequest<CustomerReadResult<CartValidation>>;
public sealed record PreviewMyCart(int CustomerId, int? ShippingMethodId, string? DiscountCode) : IRequest<CustomerReadResult<CartQuotePreview>>;
public sealed record ValidateMyCoupon(int CustomerId, string Code) : IRequest<CustomerReadResult<CouponValidation>>;
public enum CartChange { Add, Update, Remove, Clear }
public sealed record ChangeMyCart(int CustomerId, string Revision, CartChange Change, int? OfferId = null, int? ItemId = null, int? Quantity = null)
    : IRequest<CustomerReadResult<CartMutationReceipt>>;

public sealed class ShoppingCartHandler(IUserRepository users, ICartRepository carts, IProductOfferRepository offers,
    IShippingMethodRepository shipping, IDiscountCodeRepository coupons, IUnitOfWork unitOfWork) :
    IRequestHandler<GetMyCart, CustomerReadResult<CustomerCartView>>,
    IRequestHandler<ValidateMyCart, CustomerReadResult<CartValidation>>,
    IRequestHandler<PreviewMyCart, CustomerReadResult<CartQuotePreview>>,
    IRequestHandler<ValidateMyCoupon, CustomerReadResult<CouponValidation>>,
    IRequestHandler<ChangeMyCart, CustomerReadResult<CartMutationReceipt>>
{
    private const int MaxLines = 100;
    private const int MaxQuantity = 100;
    private Task<bool> IsCustomer(int id, CancellationToken ct) => users.Query(u => u.Id == id && u.IsActive && !u.IsDeleted && u.RoleId == 6).AsNoTracking().AnyAsync(ct);
    private static List<CartItem> Lines(Cart? cart) => cart?.Items.Where(i => !i.IsDeleted).OrderBy(i => i.Id).ToList() ?? [];
    private static bool Editable(Cart? cart) => cart == null || (cart.IsActive && !cart.IsDeleted && cart.Status == CartStatus.Active);
    private static CustomerReadResult<T> Fail<T>(string error) where T : class => CustomerReadResult<T>.Fail(error);
    private static CustomerReadResult<T> Ok<T>(T data) where T : class => CustomerReadResult<T>.Success(data);

    public static bool ValidRevision(string? revision) => revision is { Length: 64 } && Regex.IsMatch(revision, "^[a-f0-9]{64}$", RegexOptions.CultureInvariant);
    internal static string Revision(int actorId, Cart? cart)
    {
        // Hash current persisted aggregate and item audit stamps. Not a credential
        // or a durable idempotency ledger. The owner is part of the revision.
        var state = new
        {
            owner = actorId, cart = cart?.Id, active = cart?.IsActive, status = cart?.Status,
            updated = cart?.UpdatedAt?.Ticks, created = cart?.CreatedAt.Ticks,
            items = Lines(cart).Select(i => new { i.Id, i.ProductId, i.ProductOfferId, i.Quantity,
                i.UnitPrice, i.IsActive, updated = i.UpdatedAt?.Ticks, created = i.CreatedAt.Ticks })
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(state))).ToLowerInvariant();
    }

    private static bool Visible(ProductOffers? o) => o != null && !o.IsDeleted && o.IsActive &&
        o.Product is { IsDeleted: false, IsActive: true } p &&
        p.Category is { IsDeleted: false, IsActive: true } &&
        (!p.BrandId.HasValue || p.Brand is { IsDeleted: false, IsActive: true }) &&
        o.Supplier is { IsDeleted: false, IsActive: true } && o.BasePrice > 0;
    private static CartLine Line(CartItem i)
    {
        var offer = i.ProductOffer;
        var visible = Visible(offer) && offer!.ProductId == i.ProductId;
        return new(i.Id, i.ProductId, i.ProductOfferId, visible ? offer!.Product.Name : null,
            visible ? offer!.VariantName : null, visible ? offer!.VariantValue : null,
            i.Quantity, i.IsActive, visible && i.Quantity > 0 && offer!.Inventory >= i.Quantity,
            visible ? offer!.BasePrice : null, i.UnitPrice);
    }

    public async Task<CustomerReadResult<CustomerCartView>> Handle(GetMyCart q, CancellationToken ct)
    {
        if (!await IsCustomer(q.CustomerId, ct)) return Fail<CustomerCartView>("denied");
        var cart = await carts.GetShoppingCartAsync(q.CustomerId, false, ct);
        var rows = Lines(cart);
        if (rows.Count > MaxLines) return Fail<CustomerCartView>("cart_too_large");
        return Ok(new CustomerCartView(Revision(q.CustomerId, cart), Editable(cart), rows.Select(Line).ToList()));
    }

    public async Task<CustomerReadResult<CartValidation>> Handle(ValidateMyCart q, CancellationToken ct)
    {
        if (!await IsCustomer(q.CustomerId, ct)) return Fail<CartValidation>("denied");
        var cart = await carts.GetShoppingCartAsync(q.CustomerId, false, ct);
        var rows = Lines(cart);
        if (rows.Count > MaxLines) return Fail<CartValidation>("cart_too_large");
        var reason = !Editable(cart) ? "cart_inactive" : !rows.Any(i => i.IsActive) ? "cart_empty" :
            CheckoutPricing.CalculatePreview(rows, 0, null, q.CustomerId, DateTime.UtcNow) == null ? "cart_invalid" : null;
        return Ok(new CartValidation(Revision(q.CustomerId, cart), reason == null, reason));
    }

    private async Task<DiscountCode?> FindCoupon(string code, int actor, DateTime now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 50 || code.Any(char.IsControl)) return null;
        var normalized = code.Trim().ToUpperInvariant();
        var rows = await coupons.Query(c => c.Code == normalized && !c.IsDeleted)
            .AsNoTracking().Take(2).ToListAsync(ct);
        if (rows.Count != 1) return null;
        var coupon = rows[0];
        return coupon.IsActive && coupon.StartDate <= now && coupon.EndDate >= now &&
            (!coupon.UserId.HasValue || coupon.UserId == actor) &&
            (!coupon.UsageLimit.HasValue || coupon.UsedCount < coupon.UsageLimit.Value) ? coupon : null;
    }

    public async Task<CustomerReadResult<CartQuotePreview>> Handle(PreviewMyCart q, CancellationToken ct)
    {
        if (!await IsCustomer(q.CustomerId, ct)) return Fail<CartQuotePreview>("denied");
        if (q.ShippingMethodId is <= 0 || q.DiscountCode is { Length: > 50 }) return Fail<CartQuotePreview>("invalid_arguments");
        var cart = await carts.GetShoppingCartAsync(q.CustomerId, false, ct);
        var rows = Lines(cart);
        if (rows.Count > MaxLines) return Fail<CartQuotePreview>("cart_too_large");
        if (!Editable(cart)) return Fail<CartQuotePreview>("cart_inactive");
        decimal shippingCost = 0;
        if (q.ShippingMethodId.HasValue)
        {
            var method = await shipping.Query(s => s.Id == q.ShippingMethodId.Value && s.IsActive && !s.IsDeleted)
                .AsNoTracking().Select(s => (decimal?)s.Price).SingleOrDefaultAsync(ct);
            if (!method.HasValue) return Fail<CartQuotePreview>("shipping_unavailable");
            shippingCost = method.Value;
        }
        var now = DateTime.UtcNow;
        var baseline = CheckoutPricing.CalculatePreview(rows, shippingCost, null, q.CustomerId, now);
        if (baseline == null) return Fail<CartQuotePreview>("cart_invalid");
        var total = baseline;
        if (!string.IsNullOrWhiteSpace(q.DiscountCode))
        {
            var coupon = await FindCoupon(q.DiscountCode, q.CustomerId, now, ct);
            if (coupon == null) return Fail<CartQuotePreview>("coupon_invalid");
            total = CheckoutPricing.CalculatePreview(rows, shippingCost, coupon, q.CustomerId, now);
            if (total == null) return Fail<CartQuotePreview>("coupon_invalid");
        }
        return Ok(new CartQuotePreview(Revision(q.CustomerId, cart), total.Items, baseline.Discount,
            total.Discount - baseline.Discount, total.Shipping, q.ShippingMethodId.HasValue, total.Final, now));
    }

    public async Task<CustomerReadResult<CouponValidation>> Handle(ValidateMyCoupon q, CancellationToken ct)
    {
        if (!await IsCustomer(q.CustomerId, ct)) return Fail<CouponValidation>("denied");
        if (string.IsNullOrWhiteSpace(q.Code) || q.Code.Length > 50) return Fail<CouponValidation>("invalid_arguments");
        var cart = await carts.GetShoppingCartAsync(q.CustomerId, false, ct);
        var rows = Lines(cart);
        if (rows.Count > MaxLines) return Fail<CouponValidation>("cart_too_large");
        if (!Editable(cart)) return Fail<CouponValidation>("cart_inactive");
        var now = DateTime.UtcNow;
        var baseline = CheckoutPricing.CalculatePreview(rows, 0, null, q.CustomerId, now);
        if (baseline == null) return Fail<CouponValidation>("cart_invalid");
        var coupon = await FindCoupon(q.Code, q.CustomerId, now, ct);
        var total = coupon == null ? null : CheckoutPricing.CalculatePreview(rows, 0, coupon, q.CustomerId, now);
        // Missing, expired, exhausted and another customer's code are identical.
        return Ok(new CouponValidation(Revision(q.CustomerId, cart), total != null, total == null ? 0 : total.Discount - baseline.Discount));
    }

    public async Task<CustomerReadResult<CartMutationReceipt>> Handle(ChangeMyCart q, CancellationToken ct)
    {
        if (!ValidRevision(q.Revision) || !Enum.IsDefined(q.Change) ||
            (q.Change == CartChange.Add && (q.OfferId is not > 0 || q.ItemId.HasValue || q.Quantity is not (>= 1 and <= MaxQuantity))) ||
            (q.Change == CartChange.Update && (q.ItemId is not > 0 || q.OfferId.HasValue || q.Quantity is not (>= 1 and <= MaxQuantity))) ||
            (q.Change == CartChange.Remove && (q.ItemId is not > 0 || q.OfferId.HasValue || q.Quantity.HasValue)) ||
            (q.Change == CartChange.Clear && (q.ItemId.HasValue || q.OfferId.HasValue || q.Quantity.HasValue)))
            return Fail<CartMutationReceipt>("invalid_arguments");
        if (!await IsCustomer(q.CustomerId, ct)) return Fail<CartMutationReceipt>("denied");
        await using var tx = await unitOfWork.BeginTransactionAsync(ct);
        await carts.LockOwnerAsync(q.CustomerId, ct);
        if (!await IsCustomer(q.CustomerId, ct)) return Fail<CartMutationReceipt>("denied");
        // Compare with persisted state, not the EF change tracker or an agent price.
        var persisted = await carts.GetShoppingCartAsync(q.CustomerId, false, ct);
        if (Lines(persisted).Count > MaxLines) return Fail<CartMutationReceipt>("cart_too_large");
        if (!Editable(persisted)) return Fail<CartMutationReceipt>("cart_inactive");
        if (!string.Equals(Revision(q.CustomerId, persisted), q.Revision, StringComparison.Ordinal))
            return Fail<CartMutationReceipt>("cart_conflict");

        var cart = await carts.GetShoppingCartAsync(q.CustomerId, true, ct);
        var rows = Lines(cart);
        if (Revision(q.CustomerId, cart) != q.Revision) return Fail<CartMutationReceipt>("cart_conflict");
        var target = q.ItemId.HasValue ? rows.SingleOrDefault(i => i.Id == q.ItemId.Value) : null;
        if ((q.Change is CartChange.Update or CartChange.Remove) && target == null)
            return Fail<CartMutationReceipt>("not_found");
        if (q.Change == CartChange.Clear && rows.Count == 0) return Ok(new CartMutationReceipt(q.Revision, false));
        if (q.Change == CartChange.Add && rows.Count >= MaxLines) return Fail<CartMutationReceipt>("cart_too_large");
        if (q.Change == CartChange.Add && rows.Any(i => i.ProductOfferId == q.OfferId))
            return Fail<CartMutationReceipt>("item_exists_use_update");

        if (q.Change is CartChange.Add or CartChange.Update)
        {
            var offerId = q.OfferId ?? target!.ProductOfferId;
            var offer = await offers.Query(o => o.Id == offerId && !o.IsDeleted && o.IsActive)
                .Include(o => o.Product).ThenInclude(p => p.Category)
                .Include(o => o.Product).ThenInclude(p => p.Brand)
                .Include(o => o.Supplier).AsNoTracking().SingleOrDefaultAsync(ct);
            // Stock is checked at observation time, never reserved by cart writes.
            var combined = rows.Where(i => i.Id != target?.Id && i.ProductOfferId == offerId && i.IsActive)
                .Sum(i => (long)i.Quantity) + q.Quantity!.Value;
            if (!Visible(offer) || (target != null && target.ProductId != offer!.ProductId) ||
                combined > offer!.Inventory || offer.BasePrice > 9_999_999_999_999_999.99m ||
                offer.BasePrice != Math.Round(offer.BasePrice, 2, MidpointRounding.AwayFromZero))
                return Fail<CartMutationReceipt>("offer_unavailable");
            if (q.Change == CartChange.Update && target!.Quantity == q.Quantity.Value)
                return Ok(new CartMutationReceipt(q.Revision, false));
            if (q.Change == CartChange.Add)
            {
                if (cart == null)
                {
                    cart = Cart.Create(q.CustomerId, [], q.CustomerId);
                    await carts.AddAsync(cart);
                }
                cart.AddItem(offer.ProductId, offer.Id, q.Quantity.Value, offer.BasePrice, q.CustomerId);
            }
            else target!.UpdateQuantity(q.Quantity.Value, q.CustomerId);
        }
        else if (q.Change == CartChange.Remove) target!.Delete(q.CustomerId);
        else foreach (var row in rows) row.Delete(q.CustomerId);

        cart!.Touch(q.CustomerId);
        await carts.SaveChangesAsync(ct);
        var after = await carts.GetShoppingCartAsync(q.CustomerId, false, ct);
        var receipt = new CartMutationReceipt(Revision(q.CustomerId, after), true);
        await tx.CommitAsync(ct);
        return Ok(receipt);
    }
}
