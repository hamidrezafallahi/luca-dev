using OnlineShop.Domain.Common;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;
using OnlineShop.Domain.Interfaces;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.Infrastructure.Repositories
{
    public class OrderRepository : Repository<Order>, IOrderRepository, IBoundReservationRelease
    {
        public OrderRepository(AppDbContext context) : base(context) { }

        public async Task<IEnumerable<OrderReadModel>> GetOrdersByUserIdAsync(int userId)
        {
            var orders = await _context.Orders
                .Include(o => o.Items)
                    .ThenInclude(i => i.ProductOffer)
                        .ThenInclude(po => po.Product)
                .Include(o => o.ShippingAddress)
                .Where(o => o.UserId == userId && !o.IsDeleted)
                .ToListAsync();

            return orders.Select(o => new OrderReadModel
            {
                Id = o.Id,
                UserId = o.UserId,
                OrderDate = o.OrderDate,
                Status = o.Status,
                TotalPrice = o.TotalPrice,
                ShippingAddress = o.ShippingAddress.UserId != o.UserId ? new UserAddressReadModel() : new UserAddressReadModel
                {
                    Id = o.ShippingAddress.Id,
                    City = o.ShippingAddress.City,
                    State = o.ShippingAddress.State,
                    PostalCode = o.ShippingAddress.PostalCode,
                    FullAddress = o.ShippingAddress.FullAddress
                },
                Items = o.Items.Where(i => !i.IsDeleted).Select(i => new OrderItemReadModel
                {
                    ProductOfferId = i.ProductOfferId,
                    Quantity = i.Quantity,
                    UnitPrice = i.UnitPrice,
                    Product = new ProductReadModel
                    {
                        Name = ProductOffers.BuildDisplayName(i.ProductOffer.Product.Name, i.ProductOffer.VariantName, i.ProductOffer.VariantValue),
                        Description = i.ProductOffer.Product.Description
                    }
                }).ToList()
            });
        }

        public async Task<UserAddress?> GetUserAddressByIdAsync(int addressId)
        {
            return await _context.Addresses.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == addressId && !a.IsDeleted);
        }

        public async Task<OrderReadModel?> GetOrderWithItemsReadModelAsync(int orderId)
        {
            var order = await _context.Orders
                .Include(o => o.Items)
                    .ThenInclude(i => i.ProductOffer)
                        .ThenInclude(po => po.Product)
                            .ThenInclude(p => p.Images)
                .Include(o => o.ShippingAddress)
                .Include(o => o.PaymentMethod)
                .Include(o => o.ShippingMethod)
                .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted);

            if (order == null) return null;

            return new OrderReadModel
            {
                Id = order.Id,
                UserId = order.UserId,
                OrderDate = order.OrderDate,
                Status = order.Status,
                TotalPrice = order.TotalPrice,
                DiscountCode = order.DiscountCode?.Code,
                DiscountPrice = order.DiscountAmount,
                PaymentMethod = new PaymentMethodReadModel { Title = order.PaymentMethod.Title },
                ShippingMethod = new ShippingMethodReadModel
                {
                    Title = order.ShippingMethod.Title,
                    Cost = order.ShippingMethod.Price
                },
                ShippingAddress = order.ShippingAddress.UserId != order.UserId ? new UserAddressReadModel() : new UserAddressReadModel
                {
                    Id = order.ShippingAddress.Id,
                    Name = order.ShippingAddress.Name,
                    City = order.ShippingAddress.City,
                    State = order.ShippingAddress.State,
                    PostalCode = order.ShippingAddress.PostalCode,
                    FullAddress = order.ShippingAddress.FullAddress
                },
                Items = order.Items.Where(i => !i.IsDeleted).Select(i => new OrderItemReadModel
                {
                    ProductOfferId = i.ProductOfferId,
                    Quantity = i.Quantity,
                    UnitPrice = i.UnitPrice,
                    Product = new ProductReadModel
                    {
                        Name = ProductOffers.BuildDisplayName(i.ProductOffer.Product.Name, i.ProductOffer.VariantName, i.ProductOffer.VariantValue),
                        Image = i.ProductOffer.Product.Images.FirstOrDefault(img => img.IsMain)?.ImageUrl,
                        Description = i.ProductOffer.Product.Description
                    }
                }).ToList()
            };
        }

        public async Task<Order?> GetOrderWithItemsAsync(int orderId)
        {
            return await _context.Orders
                .Include(o => o.Items)
                    .ThenInclude(i => i.ProductOffer)
                .Include(o => o.ShippingAddress)
                .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted);
        }

        public async Task LockForUpdateAsync(int orderId, CancellationToken cancellationToken = default)
        {
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Orders\" WHERE \"Id\" = {orderId} FOR UPDATE", cancellationToken);
            // The context may span reservation and post-dispatch transactions. Do not
            // let tracked snapshots hide a concurrent settlement under this row lock.
            var tracked = _context.ChangeTracker.Entries<Order>()
                .SingleOrDefault(e => e.Entity.Id == orderId && e.State == EntityState.Unchanged);
            if (tracked != null) await tracked.ReloadAsync(cancellationToken);
        }



        // Called only inside the application transaction. Lock the cart before reading
        // its items and lock offers in deterministic order across competing checkouts.
        public async Task LockCheckoutAsync(int userId, int addressId, int shippingMethodId,
            int paymentMethodId, string? code, CancellationToken ct)
        {
            if (_context.Database.CurrentTransaction == null)
                throw new InvalidOperationException("Checkout requires a transaction.");
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Carts\" WHERE \"UserId\" = {userId} AND NOT \"IsDeleted\" FOR UPDATE", ct);
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT i.\"Id\" FROM \"CartItems\" i JOIN \"Carts\" c ON c.\"Id\" = i.\"CartId\" WHERE c.\"UserId\" = {userId} AND NOT c.\"IsDeleted\" ORDER BY i.\"Id\" FOR UPDATE OF i", ct);
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT o.\"Id\" FROM \"ProductOffers\" o WHERE o.\"Id\" IN (SELECT i.\"ProductOfferId\" FROM \"CartItems\" i JOIN \"Carts\" c ON c.\"Id\" = i.\"CartId\" WHERE c.\"UserId\" = {userId} AND NOT c.\"IsDeleted\" AND NOT i.\"IsDeleted\" AND i.\"IsActive\") ORDER BY o.\"Id\" FOR UPDATE", ct);
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Addresses\" WHERE \"Id\" = {addressId} AND \"UserId\" = {userId} FOR UPDATE", ct);
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"ShippingMethods\" WHERE \"Id\" = {shippingMethodId} FOR SHARE", ct);
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"PaymentMethod\" WHERE \"Id\" = {paymentMethodId} FOR SHARE", ct);
            if (code != null)
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"DiscountCode\" WHERE \"Code\" = {code} AND NOT \"IsDeleted\" ORDER BY \"Id\" FOR UPDATE", ct);
        }

        public async Task<OrderReadModel?> AddItemToOrderAsync(
            int orderId,
            int productOfferId,
            int quantity,
            int currentUserId)
        {
            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted);

            if (order == null) return null;

            var offer = await _context.ProductOffers
                .Include(po => po.Product)
                .FirstOrDefaultAsync(po => po.Id == productOfferId && po.IsActive);

            if (offer == null) return null;

            order.AddItem(offer, quantity, currentUserId);
            await _context.SaveChangesAsync();

            return await GetOrderWithItemsReadModelAsync(order.Id);
        }




        public async Task<bool> DeleteOrderByUserIdAsJobAsync(int orderId, int userId, int? actorId = null)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await LockForUpdateAsync(orderId);
            var order = await _context.Orders
                .FirstOrDefaultAsync(o =>
                    o.Id == orderId &&
                    o.UserId == userId &&
                    !o.IsDeleted &&
                    (o.Status == OrderStatus.Pending || o.Status == OrderStatus.Confirmed));

            if (order == null) return false;
            // Any historical payment attempt, including deleted rows, is a hold.
            // Expiry and manual cancellation use exactly the same order lock.
            if (order.Status != OrderStatus.Pending || await HasPaymentAttemptAsync(orderId, CancellationToken.None))
                return false;
            await LockReservationRowsAsync(orderId, order.DiscountCodeId, CancellationToken.None);
            await ReleaseCouponAsync(order, actorId ?? userId, CancellationToken.None);
            var orderItems = await _context.OrderItems
                .Where(oi => oi.OrderId == orderId && !oi.IsDeleted)
                .ToListAsync();
            foreach (var item in orderItems.Where(i => !i.IsDeleted))
            {
                var offer = await _context.ProductOffers.FirstOrDefaultAsync(o => o.Id == item.ProductOfferId);
                if (offer == null) throw new DomainException("پیشنهاد محصول یافت نشد.");
                offer.increaseInventory(item.Quantity, actorId ?? userId);
                item.Delete(actorId ?? userId);
            }
            order.DeleteOrder(actorId ?? userId);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        public async Task<int> CreateOrderFromCartAsync(
            int currentUserId,
            int shippingAddressId,
            int shippingMethodId,
            int paymentMethodId,
            decimal shippingCost,
            decimal discountAmount,
            int? discountCodeId)
        {
            if (!await _context.Addresses.AnyAsync(a => a.Id == shippingAddressId && a.UserId == currentUserId && a.IsActive && !a.IsDeleted))
                return 0;
            var cart = await _context.Carts
                .Include(c => c.Items)
                    .ThenInclude(i => i.ProductOffer)
                .FirstOrDefaultAsync(c => c.UserId == currentUserId && !c.IsDeleted && c.IsActive && c.Status == CartStatus.Active);

            if (cart == null || !cart.Items.Any(i => !i.IsDeleted && i.IsActive)) return 0;
            if (_context.Database.CurrentTransaction == null) throw new InvalidOperationException("Checkout requires a transaction.");

            var order = Order.Create(
                currentUserId,
                shippingAddressId,
                shippingMethodId,
                paymentMethodId,
                shippingCost,
                discountAmount,
                discountCodeId);
            if (discountCodeId.HasValue) order.RecordCouponReservation(currentUserId);

            foreach (var item in cart.Items.Where(i => !i.IsDeleted && i.IsActive))
            {
                item.ProductOffer.DecreaseInventory(item.Quantity, currentUserId);
                order.AddItem(item.ProductOffer, item.Quantity, currentUserId);
                item.Delete(currentUserId);
            }

            cart.Touch(currentUserId);
            await _context.Orders.AddAsync(order);
            await _context.SaveChangesAsync();
            return order.Id;
        }
        public async Task<bool> UpdateOrderDetailsAsync(
            int orderId,
            int? shippingAddressId,
            int? shippingMethodId,
            int? paymentMethodId,
            decimal? shippingCost,
            decimal? discountAmount,
            string? trackingCode,
            int currentUserId)
        {
            var order = await GetOrderWithItemsAsync(orderId);
            if (order == null) return false;

            order.Update(
                shippingAddressId,
                shippingMethodId,
                paymentMethodId,
                shippingCost,
                discountAmount,
                trackingCode,
                currentUserId);

            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<bool> UpdateOrderStatusAsync(int orderId, OrderStatus status, int currentUserId)
        {
            var order = await _context.Orders
                .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted);

            if (order == null) return false;

            switch (status)
            {
                case OrderStatus.Confirmed: order.Confirm(currentUserId); break;
                case OrderStatus.Paid: order.Pay(currentUserId); break;
                case OrderStatus.Shipped: order.Ship(currentUserId); break;
                case OrderStatus.Delivered: order.Deliver(currentUserId); break;
                case OrderStatus.Cancelled: order.Cancel(currentUserId); break;
            }

            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<bool> MarkOrderAsPaidAsync(int orderId, int currentUserId)
        {
            return await UpdateOrderStatusAsync(orderId, OrderStatus.Paid, currentUserId);
        }

        public async Task<bool> SetTrackingCodeAsync(int orderId, string trackingCode, int currentUserId)
        {
            var order = await _context.Orders
                .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted);

            if (order == null) return false;

            order.SetTrackingCode(trackingCode, currentUserId);
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<bool> ApplyDiscountCodeAsync(int orderId, int discountCodeId, int currentUserId)
        {
            var order = await GetOrderWithItemsAsync(orderId);
            if (order == null) return false;

            var code = await _context.DiscountCode
                .FirstOrDefaultAsync(c => c.Id == discountCodeId && c.IsValid && !c.IsDeleted);

            if (code == null) throw new DomainException("کد تخفیف پیدا نشد یا معتبر نیست.");

            order.ApplyDiscountCode(code, currentUserId);
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<bool> RemoveDiscountCodeAsync(int orderId, int currentUserId)
        {
            var order = await GetOrderWithItemsAsync(orderId);
            if (order == null) return false;

            order.RemoveDiscountCode(currentUserId);
            await _context.SaveChangesAsync();
            return true;
        }

        // The application owns the transaction and order row lock. Pending orders
        // with any payment attempt must go through payment reconciliation instead.
        public async Task<bool> CancelPendingOrderAsync(int orderId, int ownerId, int actorId, CancellationToken ct)
        {
            var order = await _context.Orders.Include(o => o.Items)
                .ThenInclude(i => i.ProductOffer)
                .FirstOrDefaultAsync(o => o.Id == orderId && o.UserId == ownerId && !o.IsDeleted && o.Status == OrderStatus.Pending, ct);
            if (order == null || await HasPaymentAttemptAsync(orderId, ct))
                return false;
            await LockReservationRowsAsync(orderId, order.DiscountCodeId, ct);
            await ReleaseCouponAsync(order, actorId, ct);
            order.Cancel(actorId);
            foreach (var item in order.Items.Where(i => !i.IsDeleted))
            {
                if (item.ProductOffer == null) throw new DomainException("پیشنهاد محصول یافت نشد.");
                item.ProductOffer.increaseInventory(item.Quantity, actorId);
            }
            await _context.SaveChangesAsync(ct);
            return true;
        }

        public Task<bool> HasPaymentAttemptAsync(int orderId, CancellationToken ct) =>
            _context.Set<Payment>().AnyAsync(p => p.OrderId == orderId, ct);

        public async Task ReleaseBoundReservationAsync(Order order, Payment payment, int actorId, CancellationToken ct)
        {
            if (_context.Database.CurrentTransaction == null || order.Status != OrderStatus.Pending ||
                order.IsDeleted || payment.OrderId != order.Id ||
                payment.Status != global::Domain.Enums.Domain.Enums.PaymentStatus.Cancelled ||
                payment.ReconciliationState != Payment.ReservationReleased ||
                (order.DiscountCodeId != null && order.CouponReservationHeld != true))
                throw new DomainException("Payment reservation is not releasable.");
            await LockReservationRowsAsync(order.Id, order.DiscountCodeId, ct);
            var items = await _context.OrderItems.Where(i => i.OrderId == order.Id && !i.IsDeleted).ToListAsync(ct);
            if (items.Count == 0) throw new DomainException("Reservation has no order items.");
            await ReleaseCouponAsync(order, actorId, ct);
            foreach (var item in items)
            {
                var offer = await _context.ProductOffers.SingleOrDefaultAsync(o => o.Id == item.ProductOfferId, ct);
                if (offer == null) throw new DomainException("Reserved offer not found.");
                offer.increaseInventory(item.Quantity, actorId);
                // Keep order and item history; Cancelled + released payment prevents repeat release.
            }
            order.Cancel(actorId);
        }

        private async Task LockReservationRowsAsync(int orderId, int? couponId, CancellationToken ct)
        {
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT o.\"Id\" FROM \"ProductOffers\" o WHERE o.\"Id\" IN (SELECT i.\"ProductOfferId\" FROM \"OrderItems\" i WHERE i.\"OrderId\" = {orderId} AND NOT i.\"IsDeleted\") ORDER BY o.\"Id\" FOR UPDATE", ct);
            if (couponId.HasValue)
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"DiscountCode\" WHERE \"Id\" = {couponId.Value} FOR UPDATE", ct);
            // A previously loaded offer must not overwrite stock committed by a
            // checkout while this transaction was waiting for its lock.
            var ids = await _context.OrderItems.Where(i => i.OrderId == orderId && !i.IsDeleted)
                .Select(i => i.ProductOfferId).Distinct().ToListAsync(ct);
            foreach (var entry in _context.ChangeTracker.Entries<ProductOffers>().Where(e => ids.Contains(e.Entity.Id)).ToList())
                await entry.ReloadAsync(ct);
        }

        private async Task ReleaseCouponAsync(Order order, int actorId, CancellationToken ct)
        {
            if (order.CouponReservationHeld != true) return;
            var coupon = await _context.DiscountCode.SingleOrDefaultAsync(c => c.Id == order.DiscountCodeId, ct);
            if (coupon == null) throw new DomainException("رزرو تخفیف پیدا نشد.");
            await _context.Entry(coupon).ReloadAsync(ct);
            coupon.ReleaseReservedUse(actorId);
            order.RecordCouponRelease(actorId);
        }
    }
}
