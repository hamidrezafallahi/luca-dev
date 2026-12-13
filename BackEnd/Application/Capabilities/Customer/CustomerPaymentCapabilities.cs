using System.Security.Cryptography;
using System.Text.Json;
using Application.Common;
using Application.Common.Interfaces;
using Domain.Enums.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;
using OnlineShop.Domain.Enums;

namespace Application.Capabilities.Customer;

public sealed record AvailablePaymentMethod(int Id, string Title, string Code, bool IsDefault);
public sealed record PaymentMethodsView(IReadOnlyList<AvailablePaymentMethod> Methods);
public sealed record CustomerPaymentState(int OrderId, string OrderStatus, string State, string? Provider,
    decimal OriginalAmount, decimal? PayableAmount, decimal? Fee, string? FeePayer, decimal? UniqueAdjustment,
    DateTimeOffset? ExpiresAt, bool CanResume, bool Verified);
public sealed record CustomerPaymentReceipt(int OrderId, string Provider, string Reference, decimal OriginalAmount,
    decimal PaidAmount, DateTime PaymentDate);
public sealed record CheckoutSelection(string Revision, int AddressId, int ShippingMethodId, int PaymentMethodId, string? DiscountCode);
public sealed record CheckoutReviewLine(string Name, string? VariantName, string? VariantValue, int Quantity, decimal UnitPrice, decimal NetAmount);
public sealed record CheckoutReview(string Fingerprint, string Revision, string AddressName, string Address,
    string ShippingMethod, string PaymentMethod, string ProviderCode, CheckoutQuote Quote, IReadOnlyList<CheckoutReviewLine> Items);
public sealed record ListMyPaymentMethods(int CustomerId) : IRequest<CustomerReadResult<PaymentMethodsView>>;
public sealed record ReadMyPaymentState(int CustomerId, int OrderId) : IRequest<CustomerReadResult<CustomerPaymentState>>;
public sealed record ReadMyPaymentReceipt(int CustomerId, int OrderId) : IRequest<CustomerReadResult<CustomerPaymentReceipt>>;
public sealed record ReviewMyCheckout(int CustomerId, CheckoutSelection Selection) : IRequest<CustomerReadResult<CheckoutReview>>;

// Same calculation and exact cart identity used by the locked checkout command.
// A review is an observation, not an order, permission token or inventory reservation.
public static class CheckoutReviewEvidence
{
    public static string Fingerprint(int owner, Cart cart, UserAddress address, ShippingMethod shipping,
        PaymentMethod method, string? code, CheckoutQuote quote, DateTime now)
    {
        var lines = cart.Items.Where(i => i.IsActive && !i.IsDeleted).OrderBy(i => i.Id).Select(i => new
        {
            i.Id, i.ProductOfferId, i.Quantity, i.ProductOffer.BasePrice,
            Net = CheckoutPricing.CalculatePreview(new[] { i }, 0, null, owner, now)?.Final
        });
        var snapshot = new
        {
            Owner = owner, Revision = ShoppingCartHandler.Revision(owner, cart),
            Address = new { address.Id, address.Name, address.FullAddress, address.City, address.State, address.PhoneNumber, address.PostalCode },
            Shipping = new { shipping.Id, shipping.Title, shipping.Price },
            Method = new { method.Id, method.Code, method.Title }, Code = code, Quote = quote, Lines = lines
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot))).ToLowerInvariant();
    }
}

public sealed class CustomerPaymentHandler(IUserRepository users, IOrderRepository orders, IPaymentRepository payments,
    IPaymentMethodRepository methods, PaymentProviderResolver providers, ICartRepository carts,
    IUserAddressRepository addresses, IShippingMethodRepository shipping, IDiscountCodeRepository coupons) :
    IRequestHandler<ListMyPaymentMethods, CustomerReadResult<PaymentMethodsView>>,
    IRequestHandler<ReadMyPaymentState, CustomerReadResult<CustomerPaymentState>>,
    IRequestHandler<ReadMyPaymentReceipt, CustomerReadResult<CustomerPaymentReceipt>>,
    IRequestHandler<ReviewMyCheckout, CustomerReadResult<CheckoutReview>>
{
    private Task<bool> IsCustomer(int id, CancellationToken ct) => users.Query(u => u.Id == id && u.IsActive && !u.IsDeleted && u.RoleId == 6).AsNoTracking().AnyAsync(ct);
    private static CustomerReadResult<T> Fail<T>(string error) where T : class => CustomerReadResult<T>.Fail(error);
    private static CustomerReadResult<T> Ok<T>(T value) where T : class => CustomerReadResult<T>.Success(value);

    public async Task<CustomerReadResult<PaymentMethodsView>> Handle(ListMyPaymentMethods request, CancellationToken ct)
    {
        if (!await IsCustomer(request.CustomerId, ct)) return Fail<PaymentMethodsView>("denied");
        var codes = providers.AvailableMethodCodes();
        var rows = await methods.Query(m => m.IsActive && !m.IsDeleted && m.IsOnline && codes.Contains(m.Code))
            .AsNoTracking().OrderBy(m => m.DisplayOrder).ThenBy(m => m.Id).Take(100).ToListAsync(ct);
        return Ok(new PaymentMethodsView(rows.Where(m => ((BaseEntity)m).IsActive).Select((m, index) =>
            new AvailablePaymentMethod(m.Id, m.Title, m.Code, index == 0)).ToList()));
    }

    private Task<Order?> OwnedOrder(int customer, int order, CancellationToken ct) =>
        orders.Query(o => o.Id == order && o.UserId == customer && !o.IsDeleted &&
            o.User.IsActive && !o.User.IsDeleted && o.User.RoleId == 6).AsNoTracking().SingleOrDefaultAsync(ct);

    private static bool ValidAttempt(Order o, Payment p) => !p.IsDeleted && p.IsActive &&
        p.OrderId == o.Id && p.PaymentMethodId == o.PaymentMethodId && p.Amount == o.FinalPrice && p.Amount > 0;
    private static bool Verified(Order o, Payment p) =>
        o.Status is (OrderStatus.Paid or OrderStatus.Shipped or OrderStatus.Delivered) &&
        ValidAttempt(o, p) && p.Status == PaymentStatus.Success &&
        (p.ProviderCode == null ? PaymentGatewayIdentity.IsReference(p.GatewayReference) :
            p.ProviderEnvironment == "live" && p.ReconciliationState == Payment.Settled &&
            p.ProviderVerifiedAt != null && p.ProviderPaidAt != null && p.ProviderExpiresAt != null &&
            p.ProviderPaidAt <= p.ProviderExpiresAt && p.ConfirmationSource == "auto" &&
            p.ActualPayableAmount > 0 && !string.IsNullOrWhiteSpace(p.ProviderPaymentId));

    public async Task<CustomerReadResult<CustomerPaymentState>> Handle(ReadMyPaymentState request, CancellationToken ct)
    {
        if (request.OrderId <= 0) return Fail<CustomerPaymentState>("invalid_arguments");
        if (!await IsCustomer(request.CustomerId, ct)) return Fail<CustomerPaymentState>("denied");
        var order = await OwnedOrder(request.CustomerId, request.OrderId, ct);
        if (order == null) return Fail<CustomerPaymentState>("not_found");
        var attempts = await payments.GetPaymentAttemptsAsync(order.Id);
        var p = attempts.Count == 1 && ValidAttempt(order, attempts[0]) ? attempts[0] : null;
        var verified = p != null && Verified(order, p);
        var pendingOrder = order.IsActive && order.Status == OrderStatus.Pending;
        // Ambiguous/deleted attempts and test evidence never become a receipt or a new handoff.
        var state = verified ? "success" : attempts.Count == 0 ? (pendingOrder ? "not_started" : "unavailable") :
            p == null || p.ProviderEnvironment == "test" ? "review" :
            p.ReconciliationState == Payment.LatePaymentReview ? "late_review" :
            p.ReconciliationState == Payment.ReservationReleased ? "cancelled" :
            p.ReconciliationState == Payment.AwaitingVerification && p.ProviderExpiresAt > DateTimeOffset.UtcNow ? "pending" : "review";
        bool resume = false;
        if (pendingOrder && attempts.Count == 0)
        {
            var method = await methods.GetByIdAsync(order.PaymentMethodId);
            resume = method is { IsActive: true, IsDeleted: false, IsOnline: true } &&
                ((BaseEntity)method).IsActive && providers.ResolveForNewPayment(method.Code)?.SupportsAmount(order.FinalPrice) == true;
        }
        else if (pendingOrder && p != null && p.ProviderEnvironment != "test")
            resume = state == "pending" || p.ProviderCode == null && p.Status == PaymentStatus.Pending;
        return Ok(new CustomerPaymentState(order.Id, order.Status.ToString(), state, p?.ProviderCode ??
            (p != null ? PaymentProviderResolver.LegacyProviderCode : null), order.FinalPrice,
            p?.ActualPayableAmount, p?.ProviderFee, p?.RequestedFeePayer, p?.UniqueAmountAdjustment,
            p?.ProviderExpiresAt, resume, verified));
    }

    public async Task<CustomerReadResult<CustomerPaymentReceipt>> Handle(ReadMyPaymentReceipt request, CancellationToken ct)
    {
        if (request.OrderId <= 0) return Fail<CustomerPaymentReceipt>("invalid_arguments");
        if (!await IsCustomer(request.CustomerId, ct)) return Fail<CustomerPaymentReceipt>("denied");
        var order = await OwnedOrder(request.CustomerId, request.OrderId, ct);
        if (order == null) return Fail<CustomerPaymentReceipt>("not_found");
        var attempts = await payments.GetPaymentAttemptsAsync(order.Id);
        if (attempts.Count != 1 || !Verified(order, attempts[0])) return Fail<CustomerPaymentReceipt>("not_verified");
        var p = attempts[0];
        return Ok(new CustomerPaymentReceipt(order.Id, p.ProviderCode ?? PaymentProviderResolver.LegacyProviderCode,
            p.ProviderCode == null ? p.GatewayReference! : p.ProviderPaymentId!, p.Amount,
            p.ActualPayableAmount ?? p.Amount, p.PaymentDate));
    }

    public async Task<CustomerReadResult<CheckoutReview>> Handle(ReviewMyCheckout request, CancellationToken ct)
    {
        var s = request.Selection;
        if (!ShoppingCartHandler.ValidRevision(s.Revision) || s.AddressId <= 0 || s.ShippingMethodId <= 0 ||
            s.PaymentMethodId <= 0 || s.DiscountCode is { Length: > 50 } || s.DiscountCode?.Any(char.IsControl) == true)
            return Fail<CheckoutReview>("invalid_arguments");
        if (!await IsCustomer(request.CustomerId, ct)) return Fail<CheckoutReview>("denied");
        var address = await addresses.Query(a => a.Id == s.AddressId && a.UserId == request.CustomerId && a.IsActive && !a.IsDeleted)
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (address == null) return Fail<CheckoutReview>("not_found");
        var shippingMethod = await shipping.Query(m => m.Id == s.ShippingMethodId && m.IsActive && !m.IsDeleted).AsNoTracking().SingleOrDefaultAsync(ct);
        var method = await methods.Query(m => m.Id == s.PaymentMethodId && m.IsActive && !m.IsDeleted && m.IsOnline).AsNoTracking().SingleOrDefaultAsync(ct);
        if (shippingMethod == null || method == null || !((BaseEntity)method).IsActive ||
            providers.ResolveForNewPayment(method.Code) is not { } gateway) return Fail<CheckoutReview>("method_unavailable");
        var cart = await carts.GetShoppingCartAsync(request.CustomerId, false, ct);
        if (cart == null || !cart.IsActive || cart.IsDeleted || cart.Status != CartStatus.Active ||
            cart.Items.Count > 100 || ShoppingCartHandler.Revision(request.CustomerId, cart) != s.Revision)
            return Fail<CheckoutReview>("cart_conflict");
        var code = string.IsNullOrWhiteSpace(s.DiscountCode) ? null : s.DiscountCode.Trim().ToUpperInvariant();
        DiscountCode? coupon = null;
        if (code != null)
        {
            var rows = await coupons.Query(c => c.Code == code).AsNoTracking().Take(2).ToListAsync(ct);
            if (rows.Count != 1) return Fail<CheckoutReview>("coupon_invalid");
            coupon = rows[0];
        }
        var now = DateTime.UtcNow;
        var quote = CheckoutPricing.Calculate(cart.Items, shippingMethod.Price, coupon, request.CustomerId, now);
        if (quote == null || !gateway.SupportsAmount(quote.Final)) return Fail<CheckoutReview>("cart_invalid");
        var items = cart.Items.Where(i => i.IsActive && !i.IsDeleted).OrderBy(i => i.Id)
            .Select(i => new CheckoutReviewLine(i.ProductOffer.Product.Name, i.ProductOffer.VariantName, i.ProductOffer.VariantValue,
                i.Quantity, i.ProductOffer.BasePrice, CheckoutPricing.CalculatePreview(new[] { i }, 0, null, request.CustomerId, now)!.Final)).ToList();
        return Ok(new CheckoutReview(CheckoutReviewEvidence.Fingerprint(request.CustomerId, cart, address, shippingMethod, method, code, quote, now),
            s.Revision, address.Name, string.Join("، ", address.State, address.City, address.FullAddress, address.PostalCode, address.PhoneNumber),
            shippingMethod.Title, method.Title, method.Code, quote, items));
    }
}
