using Domain.Enums;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;
using OnlineShop.Domain.Interfaces;

public interface IOrderRepository : IRepository<Order>
{
    Task<IEnumerable<OrderReadModel>> GetOrdersByUserIdAsync(int userId);
    Task<OrderReadModel?> GetOrderWithItemsReadModelAsync(int orderId);
    Task<Order?> GetOrderWithItemsAsync(int orderId);
    Task LockForUpdateAsync(int orderId, CancellationToken cancellationToken = default);
    Task<UserAddress?> GetUserAddressByIdAsync(int addressId);
    Task LockCheckoutAsync(int userId, int addressId, int shippingMethodId, int paymentMethodId, string? code, CancellationToken ct);

    Task<OrderReadModel?> AddItemToOrderAsync(int orderId, int productOfferId, int quantity, int currentUserId);
     Task<bool> DeleteOrderByUserIdAsJobAsync(int orderId, int userId, int? actorId = null);
    Task<bool> CancelPendingOrderAsync(int orderId, int ownerId, int actorId, CancellationToken ct);
    Task<bool> HasPaymentAttemptAsync(int orderId, CancellationToken ct);
    // ===================== Create Order =====================
    Task<int> CreateOrderFromCartAsync(
        int currentUserId,
        int shippingAddressId,
        int shippingMethodId,
        int paymentMethodId,
        decimal shippingCost,
        decimal discountAmount,
        int? discountCodeId
    );

    // ===================== Update Order =====================
    Task<bool> UpdateOrderDetailsAsync(
        int orderId,
        int? shippingAddressId,
        int? shippingMethodId,
        int? paymentMethodId,
        decimal? shippingCost,
        decimal? discountAmount,
        string? trackingCode,
        int currentUserId
    );
    Task<bool> ApplyDiscountCodeAsync(int orderId, int discountCodeId, int currentUserId);
    Task<bool> RemoveDiscountCodeAsync(int orderId, int currentUserId);
    Task<bool> UpdateOrderStatusAsync(int orderId, OrderStatus status, int currentUserId);
    Task<bool> MarkOrderAsPaidAsync(int orderId, int currentUserId);
    Task<bool> SetTrackingCodeAsync(int orderId, string trackingCode, int currentUserId);
}

// Implemented by the existing order repository. Requires the caller's order-row
// lock and transaction; never expose this as a customer/admin mutation.
namespace OnlineShop.Domain.Interfaces
{
    public interface IBoundReservationRelease
    {
        Task ReleaseBoundReservationAsync(OnlineShop.Domain.Entities.Order order,
            OnlineShop.Domain.Entities.Payment payment, int actorId, CancellationToken ct);
    }
}
