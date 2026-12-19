using Application.Commands;
using Application.Capabilities.Customer;
using System.Text.Json;
using Application.Analytics;
using Application.Common.Interfaces;
using Application.Handler.CommandHandler;
using Domain.Enums.Domain.Enums;
using Application.Dtos;
using Application.Queries;
using Application.Handler.QueryHandler;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Infrastructure.Services;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.Infrastructure.Persistence.Repositories;
using OnlineShop.Infrastructure.Repositories;
using System.Security.Claims;
using Xunit;

namespace Application.Tests;

public sealed class CommerceOwnershipTests
{
    [ArticleIntegrationPostgresFact]
    public async Task Owner_bound_cart_and_order_operations_do_not_trust_ids_or_role_claims()
    {
        var connection = Environment.GetEnvironmentVariable("T05_CONTENT_TEST_CONNECTION")!;
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        Assert.Contains(parsed.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("studio_content_ci", parsed.Database);
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        var ct = CancellationToken.None;
        var suffix = Guid.NewGuid().ToString("N");
        var customer = await db.Roles.SingleAsync(r => r.RoleName == "Customer", ct);
        var manager = await db.Roles.SingleAsync(r => r.RoleName == "StoreManager", ct);
        var editor = await db.Roles.SingleAsync(r => r.RoleName == "ContentEditor", ct);
        User Make(string label, Role role)
        {
            var u = User.Create(label, label + "-" + suffix + "@example.test", "09000000008", "");
            u.SetSlug(label + "-" + suffix, 0);
            u.SetRole(role, 0);
            u.ChangePassword("fixture-only-password-hash", 0);
            return u;
        }
        var owner = Make("cart-owner", customer);
        var other = Make("cart-other", customer);
        var staff = Make("cart-manager", manager);
        var disabled = Make("cart-disabled", customer);
        var contentEditor = Make("cart-editor", editor);
        disabled.SetActive(false, 0);
        db.Users.AddRange(owner, other, staff, disabled, contentEditor);
        var category = Category.Create("commerce-" + suffix, "", "commerce-" + suffix, "", false, true, null, 0, "commerce-" + suffix);
        var brand = Brand.Create("commerce-" + suffix, "", 0, "commerce-" + suffix);
        db.Categories.Add(category);
        db.Brands.Add(brand);
        await db.SaveChangesAsync(ct);
        var product = Product.Create("commerce-" + suffix, "", category.Id, brand.Id, 0, "commerce-" + suffix);
        db.Products.Add(product);
        await db.SaveChangesAsync(ct);
        var offer = ProductOffers.Create(product.Id, staff.Id, 100m, 20, staff.Id);
        var ownAddress = UserAddress.Create(owner.Id, "Owner", "09000000008", "City", "State", "1234567890", "Owner address", owner.Id);
        var otherAddress = UserAddress.Create(other.Id, "Other", "09000000008", "City", "State", "1234567890", "Other private address", other.Id);
        var shipping = ShippingMethod.Create("shipping-" + suffix, "", 1, 10m, false, staff.Id);
        var payment = PaymentMethod.Create("payment-" + suffix, PaymentProviderResolver.LegacyProviderCode, true, null, 0, staff.Id);
        db.ProductOffers.Add(offer);
        db.Addresses.AddRange(ownAddress, otherAddress);
        db.ShippingMethods.Add(shipping);
        db.PaymentMethod.Add(payment);
        await db.SaveChangesAsync(ct);

        var ownCart = Cart.Create(owner.Id, [], owner.Id);
        var otherCart = Cart.Create(other.Id, [], other.Id);
        ownCart.AddItem(product.Id, offer.Id, 2, offer.BasePrice, owner.Id);
        otherCart.AddItem(product.Id, offer.Id, 3, offer.BasePrice, other.Id);
        db.Carts.AddRange(ownCart, otherCart);
        var ownOrder = Order.Create(owner.Id, ownAddress.Id, shipping.Id, payment.Id, 10m, 0, null);
        var otherOrder = Order.Create(other.Id, otherAddress.Id, shipping.Id, payment.Id, 10m, 0, null);
        var legacyOrder = Order.Create(owner.Id, otherAddress.Id, shipping.Id, payment.Id, 10m, 0, null);
        ownOrder.AddItem(offer, 2, owner.Id);
        otherOrder.AddItem(offer, 3, other.Id);
        legacyOrder.AddItem(offer, 1, owner.Id);
        offer.DecreaseInventory(6, staff.Id);
        db.Orders.AddRange(ownOrder, otherOrder, legacyOrder);
        await db.SaveChangesAsync(ct);
        var ownItemId = Assert.Single(ownCart.Items).Id;
        var otherItemId = Assert.Single(otherCart.Items).Id;
        var otherOrderItem = Assert.Single(otherOrder.Items);
        var ownOrderItem = Assert.Single(ownOrder.Items);

        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        void SignIn(User? user, string claimedRole = "Customer") =>
            accessor.HttpContext!.User = user == null ? new ClaimsPrincipal(new ClaimsIdentity()) :
                new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Role, claimedRole)], "test"));

        var users = new UserRepository(db);
        var carts = new CartRepository(db);
        var items = new CartItemRepository(db);
        var orders = new OrderRepository(db);
        var orderItems = new OrderItemRepository(db);
        var offers = new ProductOfferRepository(db);
        var cartQueries = new CartQueryHandler(carts, accessor, null!, users);
        var itemQueries = new CartItemQueryHandler(items, null!, carts, accessor, users);
        var cartCommands = new CartCommandHandler(carts, items, offers, accessor, users, new EfUnitOfWork(db));
        var orderQueries = new OrderQueryHandler(orders, orderItems, null!, accessor, users);
        var orderItemQueries = new OrderItemsQueryHandler(orderItems, null!, accessor, users, orders);
        var orderCommands = new OrderCommandHandler(orders, orderItems, new CheckoutJobFixture(), accessor, new DiscountCodeRepository(db), carts, new EfUnitOfWork(db), users, new Infrastructure.Repository.ShippingMethodRepository(db), new PaymentMethodRepository(db), new PaymentProviderResolver([new PaymentGatewayFixture("checkout-unused", "checkout-unused")]));

        // LUC-MCP-08: real PostgreSQL projections under two persisted identities.
        var secondAddress = UserAddress.Create(owner.Id, "Second", "09000000008", "City", "State", "1234567890", "Second address", owner.Id);
        var inactiveAddress = UserAddress.Create(owner.Id, "Inactive", "09000000008", "City", "State", "1234567890", "Inactive address", owner.Id);
        inactiveAddress.SetActive(false, owner.Id);
        var deletedAddress = UserAddress.Create(owner.Id, "Deleted", "09000000008", "City", "State", "1234567890", "Deleted address", owner.Id);
        deletedAddress.Delete(owner.Id);
        db.Addresses.AddRange(secondAddress, inactiveAddress, deletedAddress);
        await db.SaveChangesAsync(ct);
        var reads = new CustomerReadHandler(users, new UserAddressRepository(db), orders, orderItems);
        var profile = await reads.Handle(new ReadMyProfile(owner.Id), ct);
        Assert.True(profile.Ok);
        Assert.Equal(owner.Email, profile.Data!.Email);
        Assert.Equal(owner.FullName, profile.Data.FullName);
        var profileJson = JsonSerializer.Serialize(profile);
        Assert.DoesNotContain("fixture-only-password-hash", profileJson);
        Assert.DoesNotContain("RoleId", profileJson);
        Assert.DoesNotContain("RefreshToken", profileJson);
        Assert.DoesNotContain(other.Email, profileJson);
        Assert.Equal(other.Email, (await reads.Handle(new ReadMyProfile(other.Id), ct)).Data!.Email);
        foreach (var actor in new[] { 0, disabled.Id, staff.Id, contentEditor.Id, int.MaxValue })
        {
            Assert.Equal("denied", (await reads.Handle(new ReadMyProfile(actor), ct)).Error);
            Assert.Equal("denied", (await reads.Handle(new ListMyAddresses(actor), ct)).Error);
            Assert.Equal("denied", (await reads.Handle(new ReadMyAddress(actor, ownAddress.Id), ct)).Error);
            Assert.Equal("denied", (await reads.Handle(new ListMyOrders(actor), ct)).Error);
            Assert.Equal("denied", (await reads.Handle(new ReadMyOrder(actor, ownOrder.Id), ct)).Error);
            Assert.Equal("denied", (await reads.Handle(new ReadMyOrderStatus(actor, ownOrder.Id), ct)).Error);
        }
        var firstAddress = (await reads.Handle(new ListMyAddresses(owner.Id, 0, 1), ct)).Data!;
        Assert.Equal(ownAddress.Id, Assert.Single(firstAddress.Items).Id);
        Assert.Equal(ownAddress.Id, firstAddress.NextAfterId);
        var nextAddress = (await reads.Handle(new ListMyAddresses(owner.Id, firstAddress.NextAfterId!.Value, 1), ct)).Data!;
        Assert.Equal(secondAddress.Id, Assert.Single(nextAddress.Items).Id);
        Assert.Null(nextAddress.NextAfterId);
        Assert.DoesNotContain("FullAddress", JsonSerializer.Serialize(firstAddress));
        Assert.DoesNotContain("PostalCode", JsonSerializer.Serialize(firstAddress));
        Assert.Equal(ownAddress.FullAddress, (await reads.Handle(new ReadMyAddress(owner.Id, ownAddress.Id), ct)).Data!.FullAddress);
        foreach (var id in new[] { otherAddress.Id, inactiveAddress.Id, deletedAddress.Id, int.MaxValue })
            Assert.Equal("not_found", (await reads.Handle(new ReadMyAddress(owner.Id, id), ct)).Error);
        Assert.Equal("not_found", (await reads.Handle(new ReadMyAddress(other.Id, ownAddress.Id), ct)).Error);

        var firstOrder = (await reads.Handle(new ListMyOrders(owner.Id, 0, 1), ct)).Data!;
        var ownedOrderIds = new[] { ownOrder.Id, legacyOrder.Id }.Order().ToArray();
        Assert.Equal(ownedOrderIds[0], Assert.Single(firstOrder.Items).Id);
        Assert.Equal(ownedOrderIds[0], firstOrder.NextAfterId);
        var nextOrder = (await reads.Handle(new ListMyOrders(owner.Id, firstOrder.NextAfterId!.Value, 1), ct)).Data!;
        Assert.Equal(ownedOrderIds[1], Assert.Single(nextOrder.Items).Id);
        Assert.Null(nextOrder.NextAfterId);
        var detail = (await reads.Handle(new ReadMyOrder(owner.Id, ownOrder.Id), ct)).Data!;
        Assert.Equal(ownOrder.Id, detail.Order.Id);
        Assert.Equal(ownOrder.FinalPrice, detail.Order.FinalPrice);
        Assert.Equal("Pending", detail.Order.Status);
        Assert.Equal(ownOrderItem.Id, Assert.Single(detail.Items.Items).Id);
        Assert.Equal(200m, detail.Items.Items[0].LineTotal);
        Assert.Empty((await reads.Handle(new ReadMyOrder(owner.Id, ownOrder.Id, ownOrderItem.Id), ct)).Data!.Items.Items);
        Assert.Equal("Pending", (await reads.Handle(new ReadMyOrderStatus(owner.Id, ownOrder.Id), ct)).Data!.Status);
        foreach (var id in new[] { otherOrder.Id, int.MaxValue })
        {
            Assert.Equal("not_found", (await reads.Handle(new ReadMyOrder(owner.Id, id), ct)).Error);
            Assert.Equal("not_found", (await reads.Handle(new ReadMyOrderStatus(owner.Id, id), ct)).Error);
        }
        Assert.Equal("not_found", (await reads.Handle(new ReadMyOrder(other.Id, ownOrder.Id), ct)).Error);
        var legacyJson = JsonSerializer.Serialize(await reads.Handle(new ReadMyOrder(owner.Id, legacyOrder.Id), ct));
        Assert.DoesNotContain(otherAddress.FullAddress, legacyJson);
        Assert.DoesNotContain("ShippingAddress", legacyJson);
        Assert.DoesNotContain("TransactionId", legacyJson);
        Assert.DoesNotContain("GatewayAuthority", legacyJson);
        Assert.DoesNotContain("PaymentMethod", legacyJson);
        Assert.DoesNotContain("SupplierId", legacyJson);
        Assert.Equal("invalid_arguments", (await reads.Handle(new ListMyAddresses(owner.Id, -1), ct)).Error);
        Assert.Equal("invalid_arguments", (await reads.Handle(new ListMyOrders(owner.Id, 0, 21), ct)).Error);
        Assert.Equal("invalid_arguments", (await reads.Handle(new ReadMyOrder(owner.Id, ownOrder.Id, 0, 0), ct)).Error);
        Assert.Equal("invalid_arguments", (await reads.Handle(new ReadMyAddress(owner.Id, 0), ct)).Error);

        SignIn(null);
        Assert.True((await cartQueries.Handle(new GetAllCartsQuery(), ct)).IsUnauthorized);
        Assert.True((await itemQueries.Handle(new GetCartItemByIdQuery { Id = otherItemId }, ct)).IsUnauthorized);
        Assert.True((await cartCommands.Handle(new DeleteCartItemCommand { Id = otherItemId }, ct)).IsUnauthorized);
        Assert.True((await orderQueries.Handle(new GetOpenOrdersQuery(), ct)).IsUnauthorized);
        Assert.True((await orderItemQueries.Handle(new GetOrderItemByIdQuery { Id = otherOrderItem.Id }, ct)).IsUnauthorized);
        Assert.True((await orderCommands.Handle(new ApplyDiscountCodeCommand { OrderId = otherOrder.Id, CurrentUserId = staff.Id }, ct)).IsUnauthorized);

        SignIn(owner, "Admin"); // a signed-in customer with a stale staff claim still has no staff privileges.
        Assert.True((await cartQueries.Handle(new GetAllCartsQuery(), ct)).IsForbidden);
        Assert.True((await itemQueries.Handle(new GetAllCartItemsQuery(), ct)).IsForbidden);
        Assert.True((await orderQueries.Handle(new GetOpenOrdersQuery(), ct)).IsForbidden);
        Assert.True((await orderItemQueries.Handle(new GetOrderItemsQuery(), ct)).IsForbidden);
        Assert.True((await cartQueries.Handle(new GetCartByIdQuery { Id = otherCart.Id }, ct)).IsForbidden);
        Assert.True((await cartQueries.Handle(new GetDetailCartByIdQuery { Id = otherCart.Id }, ct)).IsForbidden);
        Assert.True((await itemQueries.Handle(new GetCartItemByIdQuery { Id = otherItemId }, ct)).IsForbidden);
        Assert.True((await itemQueries.Handle(new GetCartItemsByCartIdQuery { Id = otherCart.Id }, ct)).IsForbidden);
        Assert.True((await cartCommands.Handle(new CreateCartCommand { UserId = other.Id }, ct)).IsForbidden);
        Assert.True((await cartCommands.Handle(new UpdateCartCommand { Id = otherCart.Id, UserId = owner.Id }, ct)).IsForbidden);
        Assert.True((await cartCommands.Handle(new UpdateCartCommand { Id = ownCart.Id, UserId = other.Id }, ct)).IsForbidden);
        Assert.True((await cartCommands.Handle(new UpdateCartItemCommand { Id = otherItemId, ProductId = product.Id, ProductOfferId = offer.Id, Quantity = 9 }, ct)).IsForbidden);
        Assert.True((await cartCommands.Handle(new DeleteCartItemCommand { Id = otherItemId }, ct)).IsForbidden);
        Assert.True((await cartCommands.Handle(new ActiveCartItemCommand { Id = otherItemId, IsActive = false }, ct)).IsForbidden);
        Assert.True((await cartCommands.Handle(new ActiveCartCommand { Id = otherCart.Id, IsActive = false }, ct)).IsForbidden);
        Assert.True((await orderQueries.Handle(new GetOrderWithItemsQuery(otherOrder.Id), ct)).IsForbidden);
        Assert.True((await orderItemQueries.Handle(new GetItemsByOrderIdQuery { OrderId = otherOrder.Id }, ct)).IsForbidden);
        Assert.True((await orderItemQueries.Handle(new GetOrderItemByIdQuery { Id = otherOrderItem.Id }, ct)).IsForbidden);
        Assert.True((await orderItemQueries.Handle(new CalculateTotalPriceQuery { OrderId = otherOrder.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new CheckoutCartCommand { ShippingAddressId = otherAddress.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new CancelOrderCommand { OrderId = otherOrder.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new DeleteOrderCommand { Id = otherOrder.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new ActiveOrderCommand { Id = otherOrder.Id, IsActive = false }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new ShipOrderCommand { OrderId = otherOrder.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new DeliverOrderCommand { OrderId = otherOrder.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new PayOrderCommand { OrderId = ownOrder.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new ConfirmOrderCommand { OrderId = ownOrder.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new AddOrderItemCommand { OrderId = otherOrder.Id, ProductOfferId = offer.Id, Quantity = 1 }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new UpdateOrderItemCommand { Id = otherOrderItem.Id, OrderId = otherOrder.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new DeleteOrderItemCommand { Id = otherOrderItem.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new ActiveOrderItemCommand { Id = otherOrderItem.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new RemoveOrderItemCommand { OrderId = otherOrder.Id, ProductId = offer.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new ApplyDiscountCodeCommand { OrderId = otherOrder.Id, CurrentUserId = staff.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new RemoveDiscountCodeCommand { OrderId = otherOrder.Id, CurrentUserId = staff.Id }, ct)).IsForbidden);
        Assert.Equal(0, await orders.CreateOrderFromCartAsync(owner.Id, otherAddress.Id, shipping.Id, payment.Id, 10m, 0m, null));
        Assert.Equal(3, Assert.Single(otherCart.Items).Quantity);
        Assert.True(Assert.Single(otherCart.Items).IsActive);
        Assert.False(Assert.Single(otherCart.Items).IsDeleted);
        Assert.Equal(OrderStatus.Pending, otherOrder.Status);
        Assert.Equal(14, offer.Inventory);

        // Positive owner workflows, with actual repository and aggregate state.
        Assert.Equal(owner.Id, (await cartQueries.Handle(new GetCartByIdQuery { Id = ownCart.Id }, ct)).Data!.UserId);
        Assert.Equal(owner.Id, (await cartQueries.Handle(new GetDetailCartByIdQuery { Id = ownCart.Id }, ct)).Data!.UserId);
        Assert.True((await cartQueries.Handle(new GetCartsByUserIdQuery(), ct)).IsSuccess);
        Assert.Equal(ownItemId, (await itemQueries.Handle(new GetCartItemByIdQuery { Id = ownItemId }, ct)).Data!.Id);
        Assert.Single((await itemQueries.Handle(new GetCartItemsByCartIdQuery { Id = ownCart.Id }, ct)).Data);
        Assert.True((await cartCommands.Handle(new AddOrUpdateCartItemCommand { ProductId = product.Id, ProductOfferId = offer.Id, Quantity = 1 }, ct)).IsSuccess);
        Assert.True((await cartCommands.Handle(new DecreaseCartItemCommand { ProductId = product.Id, ProductOfferId = offer.Id }, ct)).IsSuccess);
        Assert.True((await cartCommands.Handle(new UpdateCartItemCommand { Id = ownItemId, ProductId = product.Id, ProductOfferId = offer.Id, Quantity = 4 }, ct)).IsSuccess);
        Assert.True((await cartCommands.Handle(new ActiveCartItemCommand { Id = ownItemId, IsActive = false }, ct)).IsSuccess);
        Assert.True((await cartCommands.Handle(new ActiveCartItemCommand { Id = ownItemId, IsActive = true }, ct)).IsSuccess);
        Assert.True((await cartCommands.Handle(new SyncCartCommand { ClientItems = [new CartItemSyncDto { ProductId = product.Id, ProductOfferId = offer.Id, Quantity = 2 }] }, ct)).IsSuccess);
        Assert.True((await cartCommands.Handle(new DeleteCartItemCommand { Id = ownItemId }, ct)).IsSuccess);
        Assert.True((await cartCommands.Handle(new ClearCartCommand(), ct)).IsSuccess);
        Assert.Equal(2, (await orderQueries.Handle(new GetOrdersByUserIdQuery(), ct)).Data.Count());
        Assert.Equal(owner.Id, (await orderQueries.Handle(new GetOrderWithItemsQuery(ownOrder.Id), ct)).Data!.UserId);
        Assert.NotEqual(otherAddress.FullAddress, (await orderQueries.Handle(new GetOrderWithItemsQuery(legacyOrder.Id), ct)).Data!.ShippingAddress.FullAddress);
        Assert.Equal(ownOrderItem.Id, (await orderItemQueries.Handle(new GetOrderItemByIdQuery { Id = ownOrderItem.Id }, ct)).Data!.Id);
        Assert.Single((await orderItemQueries.Handle(new GetItemsByOrderIdQuery { OrderId = ownOrder.Id }, ct)).Data);
        Assert.Equal(200m, (await orderItemQueries.Handle(new CalculateTotalPriceQuery { OrderId = ownOrder.Id }, ct)).Data.TotalPrice);

        Assert.True((await orderCommands.Handle(new CancelOrderCommand { OrderId = ownOrder.Id }, ct)).IsSuccess);
        Assert.Equal(OrderStatus.Cancelled, ownOrder.Status);
        Assert.Equal("Cancelled", (await reads.Handle(new ReadMyOrderStatus(owner.Id, ownOrder.Id), ct)).Data!.Status);
        Assert.Equal(16, offer.Inventory);
        Assert.True((await orderCommands.Handle(new CancelOrderCommand { OrderId = ownOrder.Id }, ct)).IsForbidden);
        Assert.Equal(16, offer.Inventory);
        // Existing payment attempt: cancellation must not release stock.
        var attempted = Payment.Create(legacyOrder.Id, 110m, payment.Id, owner.Id);
        db.Set<Payment>().Add(attempted);
        await db.SaveChangesAsync(ct);
        Assert.True((await orderCommands.Handle(new CancelOrderCommand { OrderId = legacyOrder.Id }, ct)).IsForbidden);
        Assert.Equal(16, offer.Inventory);

        SignIn(disabled, "Admin");
        Assert.True((await cartQueries.Handle(new GetCartsByUserIdQuery(), ct)).IsUnauthorized);
        Assert.True((await cartCommands.Handle(new SyncCartCommand(), ct)).IsUnauthorized);
        Assert.True((await orderQueries.Handle(new GetOrderWithItemsQuery(otherOrder.Id), ct)).IsUnauthorized);
        Assert.True((await orderCommands.Handle(new CancelOrderCommand { OrderId = otherOrder.Id }, ct)).IsUnauthorized);

        SignIn(contentEditor, "Admin");
        Assert.True((await cartQueries.Handle(new GetAllCartsQuery(), ct)).IsForbidden);
        Assert.True((await orderQueries.Handle(new GetOpenOrdersQuery(), ct)).IsForbidden);

        SignIn(staff, "StoreManager");
        Assert.True((await cartQueries.Handle(new GetAllCartsQuery(), ct)).IsSuccess);
        Assert.Equal(other.Id, (await cartQueries.Handle(new GetCartByIdQuery { Id = otherCart.Id }, ct)).Data!.UserId);
        Assert.True((await itemQueries.Handle(new GetCartItemByIdQuery { Id = otherItemId }, ct)).IsSuccess);
        Assert.True((await cartCommands.Handle(new DeleteCartItemCommand { Id = otherItemId }, ct)).IsForbidden);
        Assert.True((await orderQueries.Handle(new GetOpenOrdersQuery(), ct)).IsSuccess);
        Assert.Equal(other.Id, (await orderQueries.Handle(new GetOrderWithItemsQuery(otherOrder.Id), ct)).Data!.UserId);
        Assert.True((await orderItemQueries.Handle(new GetItemsByOrderIdQuery { OrderId = otherOrder.Id }, ct)).IsSuccess);
        Assert.True((await orderCommands.Handle(new PayOrderCommand { OrderId = otherOrder.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new DeleteOrderCommand { Id = legacyOrder.Id }, ct)).IsForbidden);
        Assert.True((await orderCommands.Handle(new ActiveOrderCommand { Id = otherOrder.Id, IsActive = false }, ct)).IsSuccess);
        Assert.True((await orderCommands.Handle(new ActiveOrderCommand { Id = otherOrder.Id, IsActive = true }, ct)).IsSuccess);
        Assert.True((await cartCommands.Handle(new ActiveCartCommand { Id = otherCart.Id, IsActive = false }, ct)).IsSuccess);
        Assert.True((await cartCommands.Handle(new ActiveCartCommand { Id = otherCart.Id, IsActive = true }, ct)).IsSuccess);

        // Paid fixture models the result of the separately tested gateway verification path.
        otherOrder.Confirm(staff.Id);
        otherOrder.Pay(staff.Id);
        await db.SaveChangesAsync(ct);
        SignIn(owner);
        Assert.True((await orderCommands.Handle(new ShipOrderCommand { OrderId = otherOrder.Id }, ct)).IsForbidden);
        SignIn(staff, "StoreManager");
        Assert.True((await orderCommands.Handle(new ShipOrderCommand { OrderId = otherOrder.Id }, ct)).IsSuccess);
        Assert.True((await orderCommands.Handle(new DeliverOrderCommand { OrderId = otherOrder.Id }, ct)).IsSuccess);
        db.ChangeTracker.Clear();
        var persisted = await db.CartItems.AsNoTracking().SingleAsync(i => i.Id == otherItemId, ct);
        Assert.Equal(3, persisted.Quantity);
        Assert.False(persisted.IsDeleted);
        Assert.Equal(OrderStatus.Delivered, (await db.Orders.AsNoTracking().SingleAsync(o => o.Id == otherOrder.Id, ct)).Status);
        Assert.Equal(OrderStatus.Cancelled, (await db.Orders.AsNoTracking().SingleAsync(o => o.Id == ownOrder.Id, ct)).Status);
        Assert.Equal(16, (await db.ProductOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id, ct)).Inventory);

        // 05C.1: actual checkout uses the server quote, not manipulated browser totals.
        SignIn(owner);
        var now = DateTime.UtcNow;
        var coupon = DiscountCode.Create("OWN-" + suffix, 10m, true, now.AddMinutes(-5), now.AddMinutes(30), owner.Id, 1, staff.Id);
        var foreignCoupon = DiscountCode.Create("OTHER-" + suffix, 99m, true, now.AddMinutes(-5), now.AddMinutes(30), other.Id, 1, staff.Id);
        var validDiscount = Discount.Create("valid-" + suffix, 20m, false, now.AddMinutes(-5), now.AddMinutes(30), 1, staff.Id);
        var expiredDiscount = Discount.Create("expired-" + suffix, 99m, false, now.AddDays(-2), now.AddDays(-1), 100, staff.Id);
        var disabledDiscount = Discount.Create("disabled-" + suffix, 95m, false, now.AddMinutes(-5), now.AddMinutes(30), 200, staff.Id);
        disabledDiscount.SetActive(false, staff.Id);
        db.DiscountCode.AddRange(coupon, foreignCoupon);
        db.Discounts.AddRange(validDiscount, expiredDiscount, disabledDiscount);
        await db.SaveChangesAsync(ct);
        db.Set<global::Domain.Entities.ProductOfferDiscount>().AddRange(
            global::Domain.Entities.ProductOfferDiscount.Create(offer.Id, validDiscount.Id, staff.Id),
            global::Domain.Entities.ProductOfferDiscount.Create(offer.Id, expiredDiscount.Id, staff.Id),
            global::Domain.Entities.ProductOfferDiscount.Create(offer.Id, disabledDiscount.Id, staff.Id));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        Assert.True((await cartCommands.Handle(new AddOrUpdateCartItemCommand { ProductId = product.Id, ProductOfferId = offer.Id, Quantity = 2 }, ct)).IsSuccess);
        db.ChangeTracker.Clear();
        // LUC-MCP-09: exercise the actual shopping handlers in independent
        // PostgreSQL contexts. Restore the original checkout fixture afterward.
        ShoppingCartHandler Shopping(AppDbContext context) => new(new UserRepository(context),
            new CartRepository(context), new ProductOfferRepository(context),
            new Infrastructure.Repository.ShippingMethodRepository(context),
            new DiscountCodeRepository(context), new EfUnitOfWork(context));
        await using (var shopDb = NewContext())
        {
            var shop = Shopping(shopDb);
            foreach (var actorId in new[] { 0, disabled.Id, staff.Id, contentEditor.Id, int.MaxValue })
            {
                Assert.Equal("denied", (await shop.Handle(new GetMyCart(actorId), ct)).Error);
                Assert.Equal("denied", (await shop.Handle(new ChangeMyCart(actorId, new string('a', 64), CartChange.Clear), ct)).Error);
            }
            var initial = (await shop.Handle(new GetMyCart(owner.Id), ct)).Data!;
            Assert.True(initial.Editable);
            var line = Assert.Single(initial.Items);
            Assert.Equal(2, line.Quantity);
            Assert.True(line.Available);
            Assert.Equal(offer.Id, line.OfferId);
            var otherView = (await shop.Handle(new GetMyCart(other.Id), ct)).Data!;
            Assert.Equal(otherItemId, Assert.Single(otherView.Items).Id);
            Assert.NotEqual(initial.Revision, otherView.Revision);
            Assert.Equal("not_found", (await shop.Handle(new ChangeMyCart(owner.Id, initial.Revision, CartChange.Remove, ItemId: otherItemId), ct)).Error);
            Assert.Equal("cart_conflict", (await shop.Handle(new ChangeMyCart(other.Id, initial.Revision, CartChange.Clear), ct)).Error);
            Assert.Equal("invalid_arguments", (await shop.Handle(new ChangeMyCart(owner.Id, initial.Revision, CartChange.Update, ItemId: line.Id, Quantity: 0), ct)).Error);
            Assert.Equal("offer_unavailable", (await shop.Handle(new ChangeMyCart(owner.Id, initial.Revision, CartChange.Update, ItemId: line.Id, Quantity: 100), ct)).Error);
            Assert.Equal("item_exists_use_update", (await shop.Handle(new ChangeMyCart(owner.Id, initial.Revision, CartChange.Add, OfferId: offer.Id, Quantity: 1), ct)).Error);
            Assert.True((await shop.Handle(new ValidateMyCart(owner.Id), ct)).Data!.Valid);
            var quote = (await shop.Handle(new PreviewMyCart(owner.Id, shipping.Id, coupon.Code.ToLowerInvariant()), ct)).Data!;
            Assert.Equal(200m, quote.ItemsTotal);
            Assert.Equal(40m, quote.ProductDiscount);
            Assert.Equal(16m, quote.CouponDiscount);
            Assert.Equal(10m, quote.ShippingCost);
            Assert.Equal(154m, quote.EstimatedTotal);
            Assert.True(quote.ShippingIncluded);
            Assert.Equal("coupon_invalid", (await shop.Handle(new PreviewMyCart(owner.Id, shipping.Id, foreignCoupon.Code), ct)).Error);
            Assert.False((await shop.Handle(new ValidateMyCoupon(owner.Id, foreignCoupon.Code), ct)).Data!.Valid);
            Assert.False((await shop.Handle(new ValidateMyCoupon(owner.Id, "MISSING-" + suffix), ct)).Data!.Valid);
            Assert.Equal(16m, (await shop.Handle(new ValidateMyCoupon(owner.Id, coupon.Code), ct)).Data!.DiscountAmount);
            Assert.Equal("shipping_unavailable", (await shop.Handle(new PreviewMyCart(owner.Id, int.MaxValue, null), ct)).Error);

            await using var racingDb1 = NewContext();
            await using var racingDb2 = NewContext();
            var competing = await Task.WhenAll(
                Shopping(racingDb1).Handle(new ChangeMyCart(owner.Id, initial.Revision, CartChange.Update, ItemId: line.Id, Quantity: 3), ct),
                Shopping(racingDb2).Handle(new ChangeMyCart(owner.Id, initial.Revision, CartChange.Update, ItemId: line.Id, Quantity: 4), ct));
            Assert.Single(competing.Where(x => x.Ok));
            Assert.Equal("cart_conflict", Assert.Single(competing.Where(x => !x.Ok)).Error);
            shopDb.ChangeTracker.Clear();
            var changed = (await shop.Handle(new GetMyCart(owner.Id), ct)).Data!;
            Assert.NotEqual(initial.Revision, changed.Revision);
            Assert.Equal("cart_conflict", (await shop.Handle(new ChangeMyCart(owner.Id, initial.Revision, CartChange.Clear), ct)).Error);

            // A normal storefront write also invalidates a delegated revision.
            Assert.True((await cartCommands.Handle(new UpdateCartItemCommand { Id = line.Id, ProductId = product.Id, ProductOfferId = offer.Id, Quantity = 5 }, ct)).IsSuccess);
            db.ChangeTracker.Clear();
            Assert.Equal("cart_conflict", (await shop.Handle(new ChangeMyCart(owner.Id, changed.Revision, CartChange.Clear), ct)).Error);
            shopDb.ChangeTracker.Clear();
            var current = (await shop.Handle(new GetMyCart(owner.Id), ct)).Data!;
            Assert.Equal(5, Assert.Single(current.Items).Quantity);
            var removed = await shop.Handle(new ChangeMyCart(owner.Id, current.Revision, CartChange.Remove, ItemId: line.Id), ct);
            Assert.True(removed.Ok);
            shopDb.ChangeTracker.Clear();
            var empty = (await shop.Handle(new GetMyCart(owner.Id), ct)).Data!;
            Assert.Empty(empty.Items);
            Assert.False((await shop.Handle(new ValidateMyCart(owner.Id), ct)).Data!.Valid);
            var added = await shop.Handle(new ChangeMyCart(owner.Id, empty.Revision, CartChange.Add, OfferId: offer.Id, Quantity: 2), ct);
            Assert.True(added.Ok);
            shopDb.ChangeTracker.Clear();
            var restored = (await shop.Handle(new GetMyCart(owner.Id), ct)).Data!;
            Assert.Equal(2, Assert.Single(restored.Items).Quantity);
            var cleared = await shop.Handle(new ChangeMyCart(owner.Id, restored.Revision, CartChange.Clear), ct);
            Assert.True(cleared.Ok);
            shopDb.ChangeTracker.Clear();
            var clearedView = (await shop.Handle(new GetMyCart(owner.Id), ct)).Data!;
            Assert.Empty(clearedView.Items);
            Assert.False((await shop.Handle(new ChangeMyCart(owner.Id, clearedView.Revision, CartChange.Clear), ct)).Data!.Changed);
            shopDb.ChangeTracker.Clear();
            Assert.True((await shop.Handle(new ChangeMyCart(owner.Id, clearedView.Revision, CartChange.Add, OfferId: offer.Id, Quantity: 2), ct)).Ok);
            Assert.Equal(3, Assert.Single((await shop.Handle(new GetMyCart(other.Id), ct)).Data!.Items).Quantity);
            Assert.Equal(16, await shopDb.ProductOffers.AsNoTracking().Where(o => o.Id == offer.Id).Select(o => o.Inventory).SingleAsync(ct));
            Assert.Equal(0, await shopDb.DiscountCode.AsNoTracking().Where(c => c.Id == coupon.Id).Select(c => c.UsedCount).SingleAsync(ct));
            Assert.Equal(0, await shopDb.DiscountCode.AsNoTracking().Where(c => c.Id == foreignCoupon.Id).Select(c => c.UsedCount).SingleAsync(ct));
            Assert.Equal(2, await shopDb.Orders.AsNoTracking().CountAsync(o => o.UserId == owner.Id, ct));
        }
        db.ChangeTracker.Clear();
        CheckoutCartCommand Checkout(string? promo, int? shippingId = null, int? methodId = null) => new()
        {
            ShippingAddressId = ownAddress.Id, ShippingMethodId = shippingId ?? shipping.Id,
            PaymentMethodId = methodId ?? payment.Id, DiscountCode = promo,
            ShippingCost = -500_000m, DiscountAmount = 999_999m
        };
        Assert.True((await orderCommands.Handle(Checkout(foreignCoupon.Code), ct)).IsForbidden);
        Assert.False((await orderCommands.Handle(Checkout(null, int.MaxValue), ct)).IsSuccess);
        Assert.False((await orderCommands.Handle(Checkout(null, methodId: int.MaxValue), ct)).IsSuccess);
        // An active, online row is not a registered provider. Reject before reserving inventory/coupon.
        var unsupportedMethod = PaymentMethod.Create("unsupported-" + suffix, "unsupported-" + suffix,
            true, null, 0, staff.Id);
        db.PaymentMethod.Add(unsupportedMethod);
        await db.SaveChangesAsync(ct);
        var orderCountBeforeUnsupported = await db.Orders.CountAsync(o => o.UserId == owner.Id, ct);
        Assert.False((await orderCommands.Handle(Checkout(coupon.Code, methodId: unsupportedMethod.Id), ct)).IsSuccess);
        Assert.Equal(orderCountBeforeUnsupported, await db.Orders.CountAsync(o => o.UserId == owner.Id, ct));
        Assert.Equal(16, await db.ProductOffers.AsNoTracking().Where(o => o.Id == offer.Id).Select(o => o.Inventory).SingleAsync(ct));
        Assert.Equal(0, await db.DiscountCode.AsNoTracking().Where(c => c.Id == coupon.Id).Select(c => c.UsedCount).SingleAsync(ct));
        db.ChangeTracker.Clear();
        // PAY-05: proposal is observational; locked checkout enforces the same evidence.
        CustomerPaymentHandler CustomerPayments(AppDbContext context, PaymentProviderResolver resolver) => new(
            new UserRepository(context), new OrderRepository(context), new PaymentRepository(context),
            new PaymentMethodRepository(context), resolver, new CartRepository(context), new UserAddressRepository(context),
            new Infrastructure.Repository.ShippingMethodRepository(context), new DiscountCodeRepository(context));
        var checkoutProviders = new PaymentProviderResolver([new PaymentGatewayFixture("checkout-unused", "checkout-unused")]);
        await using var proposalDb = NewContext();
        var proposalHandler = CustomerPayments(proposalDb, checkoutProviders);
        var proposalCart = (await Shopping(proposalDb).Handle(new GetMyCart(owner.Id), ct)).Data!;
        var selection = new CheckoutSelection(proposalCart.Revision, ownAddress.Id, shipping.Id, payment.Id, coupon.Code.ToLowerInvariant());
        Assert.Equal("not_found", (await proposalHandler.Handle(new ReviewMyCheckout(owner.Id, selection with { AddressId = otherAddress.Id }), ct)).Error);
        Assert.Equal("cart_conflict", (await proposalHandler.Handle(new ReviewMyCheckout(owner.Id, selection with { Revision = new string('a', 64) }), ct)).Error);
        Assert.Equal("denied", (await proposalHandler.Handle(new ReviewMyCheckout(staff.Id, selection), ct)).Error);
        var proposal = await proposalHandler.Handle(new ReviewMyCheckout(owner.Id, selection), ct);
        Assert.True(proposal.Ok, proposal.Error);
        Assert.Equal(154m, proposal.Data!.Quote.Final);
        Assert.Equal(2, Assert.Single(proposal.Data.Items).Quantity);
        Assert.Equal(0, await proposalDb.DiscountCode.AsNoTracking().Where(c => c.Id == coupon.Id).Select(c => c.UsedCount).SingleAsync(ct));
        Assert.Equal(16, await proposalDb.ProductOffers.AsNoTracking().Where(o => o.Id == offer.Id).Select(o => o.Inventory).SingleAsync(ct));
        Assert.Equal(orderCountBeforeUnsupported, await proposalDb.Orders.AsNoTracking().CountAsync(o => o.UserId == owner.Id, ct));
        Assert.Contains((await proposalHandler.Handle(new ListMyPaymentMethods(owner.Id), ct)).Data!.Methods, m => m.Id == payment.Id);
        Assert.DoesNotContain((await proposalHandler.Handle(new ListMyPaymentMethods(owner.Id), ct)).Data!.Methods, m => m.Id == unsupportedMethod.Id);
        var staleApproval = Checkout(coupon.Code);
        staleApproval.ApprovedCustomerId = owner.Id;
        staleApproval.ApprovedFingerprint = new string('b', 64);
        Assert.False((await orderCommands.Handle(staleApproval, ct)).IsSuccess);
        db.ChangeTracker.Clear();
        var approvedCheckout = Checkout(coupon.Code.ToLowerInvariant());
        approvedCheckout.ApprovedCustomerId = owner.Id;
        approvedCheckout.ApprovedFingerprint = proposal.Data.Fingerprint;
        var result = await orderCommands.Handle(approvedCheckout, ct);
        Assert.True(result.IsSuccess);
        Assert.Equal(200m, result.Data.ItemsTotal);
        Assert.Equal(10m, result.Data.ShippingCost);
        Assert.Equal(56m, result.Data.DiscountAmount); // 40 product + 16 coupon
        Assert.Equal(154m, result.Data.FinalAmount);
        db.ChangeTracker.Clear();
        var placed = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == result.Data.OrderId, ct);
        Assert.Equal(154m, placed.FinalPrice);
        Assert.Equal(owner.Id, placed.UserId);
        Assert.Equal(1, (await db.DiscountCode.AsNoTracking().SingleAsync(c => c.Id == coupon.Id, ct)).UsedCount);
        Assert.Equal(0, (await db.DiscountCode.AsNoTracking().SingleAsync(c => c.Id == foreignCoupon.Id, ct)).UsedCount);
        Assert.Equal(14, (await db.ProductOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id, ct)).Inventory);
        Assert.False((await orderCommands.Handle(approvedCheckout, ct)).IsSuccess);
        Assert.Equal(14, (await db.ProductOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id, ct)).Inventory);

        // A never-dispatched order can expire, restoring its stock and exactly
        // the coupon reservation established in the current transaction.
        db.ChangeTracker.Clear();
        Assert.True(await orders.DeleteOrderByUserIdAsJobAsync(placed.Id, owner.Id));
        db.ChangeTracker.Clear();
        Assert.False(await orders.DeleteOrderByUserIdAsJobAsync(placed.Id, owner.Id));
        Assert.Equal("not_found", (await reads.Handle(new ReadMyOrder(owner.Id, placed.Id), ct)).Error);
        Assert.Equal("not_found", (await reads.Handle(new ReadMyOrderStatus(owner.Id, placed.Id), ct)).Error);
        Assert.Equal(16, (await db.ProductOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id, ct)).Inventory);
        Assert.Equal(0, (await db.DiscountCode.AsNoTracking().SingleAsync(c => c.Id == coupon.Id, ct)).UsedCount);
        Assert.False((await db.Orders.AsNoTracking().SingleAsync(o => o.Id == placed.Id, ct)).CouponReservationHeld);
        Assert.False(await orders.DeleteOrderByUserIdAsJobAsync(legacyOrder.Id, owner.Id)); // old pending attempt

        db.ChangeTracker.Clear();
        Assert.True((await cartCommands.Handle(new AddOrUpdateCartItemCommand { ProductId = product.Id, ProductOfferId = offer.Id, Quantity = 2 }, ct)).IsSuccess);
        db.ChangeTracker.Clear();
        var payable = await orderCommands.Handle(Checkout(coupon.Code), ct);
        Assert.True(payable.IsSuccess);
        var payableId = payable.Data.OrderId;
        var gateway = new PaymentGatewayFixture("authority-" + suffix, "ref-" + suffix);
        var analytics = new PaymentObserver();
        var providers = new PaymentProviderResolver([gateway]);

        AppDbContext NewContext() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        RequestPaymentCommandHandler Start(AppDbContext context) => new(
            new OrderRepository(context), new PaymentRepository(context),
            PaymentTestActor.Context(owner.Id, "Customer"), providers, analytics, new UserRepository(context),
            new EfUnitOfWork(context), new PaymentMethodRepository(context));
        VerifyPaymentCommandHandler Verify(AppDbContext context, int actorId) => new(
            new OrderRepository(context), new PaymentRepository(context), new CartRepository(context),
            PaymentTestActor.Context(actorId, "Customer"), providers, new EfUnitOfWork(context), analytics, new UserRepository(context));

        // First request reaches the fake provider only after the Unknown row commits.
        // Another independent context sees that row and refuses a second dispatch.
        await using var firstDb = NewContext();
        await using var secondDb = NewContext();
        var firstStart = Start(firstDb).Handle(new RequestPaymentCommand { OrderId = payableId }, ct);
        await gateway.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        try
        {
            var concurrent = await Start(secondDb).Handle(new RequestPaymentCommand { OrderId = payableId }, ct);
            Assert.False(concurrent.IsSuccess);
            Assert.Equal(1, gateway.Requests);
            var held = await secondDb.Set<Payment>().AsNoTracking().SingleAsync(p => p.OrderId == payableId, ct);
            Assert.Equal(PaymentStatus.Unknown, held.Status);
            Assert.Null(held.GatewayAuthority);
            Assert.False(await new OrderRepository(secondDb).DeleteOrderByUserIdAsJobAsync(payableId, owner.Id));
        }
        finally { gateway.Release.TrySetResult(true); }
        var started = await firstStart;
        Assert.True(started.IsSuccess);
        Assert.Equal("https://www.zarinpal.com/pg/StartPay/" + gateway.Authority, started.Data.PaymentUrl);
        secondDb.ChangeTracker.Clear();
        var replayStart = await Start(secondDb).Handle(new RequestPaymentCommand { OrderId = payableId }, ct);
        Assert.True(replayStart.IsSuccess);
        Assert.Equal(started.Data.PaymentUrl, replayStart.Data.PaymentUrl);
        Assert.Equal(1, gateway.Requests);
        Assert.Equal(1, await secondDb.Set<Payment>().CountAsync(p => p.OrderId == payableId, ct));

        db.ChangeTracker.Clear();
        Assert.True((await orderCommands.Handle(new CancelOrderCommand { OrderId = payableId }, ct)).IsForbidden);
        Assert.Equal(14, (await db.ProductOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id, ct)).Inventory);
        Assert.Equal(1, (await db.DiscountCode.AsNoTracking().SingleAsync(c => c.Id == coupon.Id, ct)).UsedCount);
        VerifyPaymentCommand Callback(string authority, string status = "OK", int? orderId = null) =>
            new() { Authority = authority, Status = status, OrderId = orderId ?? payableId };
        secondDb.ChangeTracker.Clear();
        Assert.True((await Verify(secondDb, other.Id).Handle(Callback(gateway.Authority), ct)).IsForbidden);
        Assert.True((await Verify(secondDb, owner.Id).Handle(Callback("wrong-" + suffix), ct)).IsForbidden);
        Assert.True((await Verify(secondDb, owner.Id).Handle(Callback(gateway.Authority, orderId: legacyOrder.Id), ct)).IsForbidden);
        Assert.Equal(0, gateway.Verifications);
        var nok = await Verify(secondDb, owner.Id).Handle(Callback(gateway.Authority, "NOK"), ct);
        Assert.True(nok.Data.RequiresReconciliation);
        Assert.Equal(0, gateway.Verifications);
        secondDb.ChangeTracker.Clear();
        gateway.VerifySucceeds = false;
        var lost = await Verify(secondDb, owner.Id).Handle(Callback(gateway.Authority), ct);
        Assert.True(lost.Data.RequiresReconciliation);
        Assert.False(await new OrderRepository(secondDb).DeleteOrderByUserIdAsJobAsync(payableId, owner.Id));
        Assert.False((await Start(secondDb).Handle(new RequestPaymentCommand { OrderId = payableId }, ct)).IsSuccess);
        Assert.Equal(1, gateway.Requests);

        // New basket items must survive verification of the already-reserved order.
        db.ChangeTracker.Clear();
        Assert.True((await cartCommands.Handle(new AddOrUpdateCartItemCommand { ProductId = product.Id, ProductOfferId = offer.Id, Quantity = 1 }, ct)).IsSuccess);
        secondDb.ChangeTracker.Clear();
        gateway.VerifySucceeds = true;
        var paid = await Verify(secondDb, owner.Id).Handle(Callback(gateway.Authority), ct);
        Assert.True(paid.Data.IsSuccess);
        Assert.Equal(gateway.Reference, paid.Data.TransactionId);
        Assert.Equal(154m, paid.Data.Amount);
        secondDb.ChangeTracker.Clear();
        var replay = await Verify(secondDb, owner.Id).Handle(Callback(gateway.Authority), ct);
        Assert.True(replay.Data.IsSuccess);
        Assert.Equal(gateway.Reference, replay.Data.TransactionId);
        Assert.Equal(2, gateway.Verifications);
        Assert.Equal(1, analytics.Confirmed);
        var evidence = await secondDb.Set<Payment>().AsNoTracking().SingleAsync(p => p.OrderId == payableId, ct);
        Assert.Equal(gateway.Authority, evidence.GatewayAuthority);
        Assert.Equal(gateway.Reference, evidence.GatewayReference);
        Assert.Equal(PaymentStatus.Success, evidence.Status);
        Assert.Equal(OrderStatus.Paid, (await secondDb.Orders.AsNoTracking().SingleAsync(o => o.Id == payableId, ct)).Status);
        Assert.Equal(1, await secondDb.CartItems.CountAsync(i => i.Cart.UserId == owner.Id && !i.IsDeleted, ct));
        Assert.False(await new OrderRepository(secondDb).DeleteOrderByUserIdAsJobAsync(payableId, owner.Id));

        // PAY-03A: round-trip bound evidence without enabling actual payment dispatch.
        Assert.Null(evidence.ProviderCode);
        Assert.Null(evidence.ActualPayableAmount);
        var boundOrder = Order.Create(owner.Id, ownAddress.Id, shipping.Id, payment.Id, 250000m, 0m, null);
        secondDb.Orders.Add(boundOrder);
        await secondDb.SaveChangesAsync(ct);
        var merchantId = "merchant-" + suffix;
        var externalOrder = "luca-" + suffix + "-" + boundOrder.Id;
        var providerId = "provider-" + suffix;
        var bound = Payment.CreateBound(boundOrder.Id, boundOrder.FinalPrice, payment.Id, owner.Id,
            "Kartik", merchantId, "test", externalOrder, "merchant");
        secondDb.Set<Payment>().Add(bound);
        await secondDb.SaveChangesAsync(ct);
        secondDb.ChangeTracker.Clear();
        var paymentRepo = new PaymentRepository(secondDb);
        var reserved = await paymentRepo.FindBoundByExternalOrderAsync("Kartik", merchantId, "test", externalOrder, ct);
        Assert.NotNull(reserved);
        Assert.Null(reserved.ProviderPaymentId);
        Assert.Equal(PaymentStatus.Unknown, reserved.Status);
        Assert.Null(await paymentRepo.FindBoundByExternalOrderAsync("Kartik", merchantId, "live", externalOrder, ct));
        Assert.False(await new OrderRepository(secondDb).DeleteOrderByUserIdAsJobAsync(boundOrder.Id, owner.Id));

        var boundRow = await secondDb.Set<Payment>().SingleAsync(p => p.Id == bound.Id, ct);
        var created = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
        boundRow.RecordBoundEvidence("Kartik", merchantId, "test", externalOrder, providerId,
            250000m, 250437m, 0m, "merchant", 437m, "https://panel.kartik.club/p/fixture",
            created, created.AddHours(48), owner.Id);
        await secondDb.SaveChangesAsync(ct);
        secondDb.ChangeTracker.Clear();
        var observed = await paymentRepo.FindBoundByProviderIdAsync("Kartik", merchantId, "test", providerId, ct);
        Assert.NotNull(observed);
        Assert.Equal(bound.Id, observed.Id);
        Assert.Equal(250000m, observed.Amount);
        Assert.Equal(250437m, observed.ActualPayableAmount);
        Assert.Equal(created.AddHours(48), observed.ProviderExpiresAt);
        Assert.Equal(PaymentStatus.Unknown, observed.Status);
        Assert.Null(await paymentRepo.FindBoundByProviderIdAsync("Kartik", "other-store", "test", providerId, ct));
        Assert.Null(await paymentRepo.FindGatewayAttemptAsync(providerId));

        // PostgreSQL enforces provider/account/environment scoped uniqueness even across orders.
        await using var duplicateDb = NewContext();
        duplicateDb.Set<Payment>().Add(Payment.CreateBound(boundOrder.Id, 250000m, payment.Id, owner.Id,
            "Kartik", merchantId, "test", externalOrder, "merchant"));
        var duplicate = await Assert.ThrowsAnyAsync<OnlineShop.Domain.Common.DomainException>(
            () => duplicateDb.SaveChangesAsync(ct));
        Assert.Contains("IX_Payment_ProviderExternalOrder", duplicate.TechnicalDetail ?? "");
        duplicateDb.ChangeTracker.Clear();
        var duplicateProvider = Payment.CreateBound(boundOrder.Id, 250000m, payment.Id, owner.Id,
            "Kartik", merchantId, "test", externalOrder + "-other", "merchant");
        duplicateProvider.RecordBoundEvidence("Kartik", merchantId, "test", externalOrder + "-other", providerId,
            250000m, 250437m, 0m, "merchant", 437m, "https://panel.kartik.club/p/fixture",
            created, created.AddHours(48), owner.Id);
        duplicateDb.Set<Payment>().Add(duplicateProvider);
        var duplicateId = await Assert.ThrowsAnyAsync<OnlineShop.Domain.Common.DomainException>(
            () => duplicateDb.SaveChangesAsync(ct));
        Assert.Contains("IX_Payment_ProviderPaymentId", duplicateId.TechnicalDetail ?? "");

        // PAY-04: provider settings use the existing method rows and persisted admin
        // identity, without calling a real provider or enabling production.
        await using var settingsDb = NewContext();
        var adminRole = await settingsDb.Roles.SingleAsync(r => r.Id == 2, ct);
        var settingsAdmin = Make("payment-admin", adminRole);
        settingsDb.Users.Add(settingsAdmin);
        await settingsDb.SaveChangesAsync(ct);
        var settingsRepo = new PaymentMethodRepository(settingsDb);
        var settingsUsers = new UserRepository(settingsDb);
        // HttpContextAccessor uses a static AsyncLocal. Keep this simulated admin
        // request isolated from the later customer payment handlers in this test.
        var settingsAccessor = new IsolatedPaymentSettingsContext();
        settingsAccessor.SignIn(owner.Id, "Admin"); // stale role claim
        var methodCommands = new PaymentMethodCommandHandler(settingsRepo, settingsAccessor, settingsUsers);
        Assert.True((await methodCommands.Handle(new CreatePaymentMethodCommand
        {
            Code = "Kartik", Title = "Kartik", IsOnline = true, DisplayOrder = 1
        }, ct)).IsForbidden);
        settingsAccessor.SignIn(settingsAdmin.Id, "Admin");
        Assert.False((await methodCommands.Handle(new CreatePaymentMethodCommand
        {
            Code = "Kartik", Title = "Kartik", IsOnline = true, ConfigJson = "{\"apiKey\":\"fixture-only\"}"
        }, ct)).IsSuccess);
        Assert.False(await settingsDb.PaymentMethod.AsNoTracking().AnyAsync(m => m.Code == "Kartik", ct));
        var newMethod = await methodCommands.Handle(new CreatePaymentMethodCommand
        {
            Code = "Kartik", Title = "Kartik", IsOnline = true, DisplayOrder = 1
        }, ct);
        Assert.True(newMethod.IsSuccess);
        Assert.NotNull(newMethod.Data);
        var methodId = Assert.IsType<int>(newMethod.Data.Id);
        Assert.True(methodId > 0);
        var methodRow = await settingsRepo.GetByIdAsync(methodId);
        Assert.NotNull(methodRow);
        Assert.False(methodRow.IsActive);
        Assert.False(((BaseEntity)methodRow).IsActive);
        Assert.Null(methodRow.ConfigJson);
        Assert.False((await methodCommands.Handle(new CreatePaymentMethodCommand
        {
            Code = "Kartik", Title = "Duplicate", IsOnline = true
        }, ct)).IsSuccess);
        Assert.True((await methodCommands.Handle(new UpdatePaymentMethodCommand
        {
            Id = methodId, Title = "Smart card transfer", DisplayOrder = 2, IsActive = true
        }, ct)).IsSuccess);
        settingsDb.ChangeTracker.Clear();
        var kartikMethod = await settingsRepo.GetByIdAsync(methodId);
        Assert.NotNull(kartikMethod);
        Assert.True(kartikMethod.IsActive);
        Assert.Equal("Kartik", kartikMethod.Code);

        // PAY-03B: a synthetic live provider, with no external HTTP or real funds.
        // Public new dispatch stays gated; directly exercise the trusted claim path on
        // a committed fixture and use the existing request/verify handlers for recovery.
        // Use the one real method created by the admin command above; a second
        // Kartik method would correctly be rejected by the duplicate-code guard.
        await using var boundDb = NewContext();
        var recoveryOrder = Order.Create(owner.Id, ownAddress.Id, shipping.Id, kartikMethod.Id, 250000m, 0m, null);
        var persistedOffer = await boundDb.ProductOffers.SingleAsync(o => o.Id == offer.Id, ct);
        recoveryOrder.AddItem(persistedOffer, 1, owner.Id);
        boundDb.Orders.Add(recoveryOrder);
        await boundDb.SaveChangesAsync(ct);
        var synthetic = new BoundGatewayFixture("store-" + suffix, recoveryOrder.Id, recoveryOrder.FinalPrice);
        var boundProviders = new PaymentProviderResolver([synthetic]);
        var conversion = new BoundPaymentObserver();
        RequestPaymentCommandHandler BoundStart(AppDbContext context, int actorId) => new(
            new OrderRepository(context), new PaymentRepository(context), PaymentTestActor.Context(actorId, "Customer"),
            boundProviders, conversion, new UserRepository(context), new EfUnitOfWork(context), new PaymentMethodRepository(context));
        VerifyPaymentCommandHandler BoundVerify(AppDbContext context, int actorId) => new(
            new OrderRepository(context), new PaymentRepository(context), new CartRepository(context),
            PaymentTestActor.Context(actorId, "Customer"), boundProviders, new EfUnitOfWork(context), conversion, new UserRepository(context));
        Assert.False((await BoundStart(boundDb, owner.Id).Handle(new RequestPaymentCommand { OrderId = recoveryOrder.Id }, ct)).IsSuccess);
        Assert.Equal(0, synthetic.Creates);
        Assert.False(await boundDb.Set<Payment>().AnyAsync(p => p.OrderId == recoveryOrder.Id, ct));

        var binding = synthetic.PrepareBinding(recoveryOrder.Id);
        var reservedLive = Payment.CreateBound(recoveryOrder.Id, recoveryOrder.FinalPrice, kartikMethod.Id,
            owner.Id, synthetic.Code, binding.StoreId, binding.Environment, binding.ExternalOrderId, synthetic.ConfiguredFeePayer);
        boundDb.Set<Payment>().Add(reservedLive);
        await boundDb.SaveChangesAsync(ct);
        var lifecycle = new BoundPaymentLifecycle(new OrderRepository(boundDb), new PaymentRepository(boundDb),
            new EfUnitOfWork(boundDb), conversion);
        Assert.False((await lifecycle.DispatchReservedAsync(reservedLive, synthetic, owner.Id, null, ct)).IsSuccess);
        Assert.Equal(1, synthetic.Creates);
        Assert.False((await lifecycle.DispatchReservedAsync(reservedLive, synthetic, owner.Id, null, ct)).IsSuccess);
        Assert.Equal(1, synthetic.Creates);
        boundDb.ChangeTracker.Clear();
        var unresolved = await boundDb.Set<Payment>().AsNoTracking().SingleAsync(p => p.OrderId == recoveryOrder.Id, ct);
        Assert.Equal(Payment.NeedsReview, unresolved.ReconciliationState);
        Assert.Null(unresolved.ProviderPaymentId);

        await using var recoverDb = NewContext();
        var recovered = await BoundStart(recoverDb, owner.Id).Handle(new RequestPaymentCommand { OrderId = recoveryOrder.Id }, ct);
        Assert.True(recovered.IsSuccess);
        Assert.Equal(synthetic.Url, recovered.Data.PaymentUrl);
        Assert.Equal(1, synthetic.Creates);
        Assert.Equal(1, synthetic.Lookups);
        recoverDb.ChangeTracker.Clear();
        Assert.True((await BoundStart(recoverDb, owner.Id).Handle(new RequestPaymentCommand { OrderId = recoveryOrder.Id }, ct)).IsSuccess);
        Assert.Equal(1, synthetic.Creates);
        Assert.Equal(1, conversion.Captured.Count);
        Assert.False(await new OrderRepository(recoverDb).DeleteOrderByUserIdAsJobAsync(recoveryOrder.Id, owner.Id));

        VerifyPaymentCommand BoundCallback(string authority, string status = "NOK") =>
            new() { OrderId = recoveryOrder.Id, Authority = authority, ProviderCode = "Kartik", Status = status };
        recoverDb.ChangeTracker.Clear();
        Assert.True((await BoundVerify(recoverDb, other.Id).Handle(BoundCallback(synthetic.Id), ct)).IsForbidden);
        Assert.True((await BoundVerify(recoverDb, owner.Id).Handle(BoundCallback("wrong-id"), ct)).IsForbidden);
        Assert.Equal(0, synthetic.Verifications);
        var pendingBound = await BoundVerify(recoverDb, owner.Id).Handle(BoundCallback(synthetic.Id, "paid"), ct);
        Assert.False(pendingBound.Data.IsSuccess); // forged browser status is not evidence
        Assert.Equal(0, synthetic.Verifications);
        await using var statusDb = NewContext();
        var paymentReads = CustomerPayments(statusDb, boundProviders);
        var observedPending = await paymentReads.Handle(new ReadMyPaymentState(owner.Id, recoveryOrder.Id), ct);
        Assert.True(observedPending.Ok, observedPending.Error);
        Assert.Equal("pending", observedPending.Data!.State);
        Assert.False(observedPending.Data.Verified);
        Assert.Equal("not_found", (await paymentReads.Handle(new ReadMyPaymentState(other.Id, recoveryOrder.Id), ct)).Error);
        Assert.Equal("not_verified", (await paymentReads.Handle(new ReadMyPaymentReceipt(owner.Id, recoveryOrder.Id), ct)).Error);
        Assert.Equal(0, synthetic.Verifications);

        synthetic.Paid = true;
        await using var settleDb = NewContext();
        await using var replayDb = NewContext();
        var concurrentVerified = await Task.WhenAll(
            BoundVerify(settleDb, owner.Id).Handle(BoundCallback(synthetic.Id), ct),
            BoundVerify(replayDb, owner.Id).Handle(BoundCallback(synthetic.Id), ct));
        Assert.All(concurrentVerified, x => Assert.True(x.Data.IsSuccess));
        Assert.All(concurrentVerified, x => Assert.Equal(synthetic.Id, x.Data.TransactionId));
        Assert.Equal(1, synthetic.Verifications); // provider reports alreadyVerified on that one call
        Assert.Equal(1, conversion.Confirmed.Count); // idempotent conversion keyed by payment ID
        var settled = await replayDb.Set<Payment>().AsNoTracking().SingleAsync(p => p.OrderId == recoveryOrder.Id, ct);
        Assert.Equal(PaymentStatus.Success, settled.Status);
        Assert.Equal(Payment.Settled, settled.ReconciliationState);
        Assert.Equal(synthetic.Id, settled.TransactionId);
        Assert.Equal("auto", settled.ConfirmationSource);
        Assert.NotNull(settled.ProviderVerifiedAt);
        Assert.Equal(recoveryOrder.FinalPrice, settled.Amount);
        Assert.Equal(recoveryOrder.FinalPrice + 437m, settled.ActualPayableAmount);
        Assert.Equal(OrderStatus.Paid, (await replayDb.Orders.AsNoTracking().SingleAsync(o => o.Id == recoveryOrder.Id, ct)).Status);
        Assert.Equal(1, await replayDb.Set<Payment>().CountAsync(p => p.OrderId == recoveryOrder.Id, ct));

        // PAY-03C: durable scoped inbox with concurrent duplicate delivery.
        var eventId = "evt_" + suffix;
        var paidNotice = new ProviderPaymentNotice(eventId, synthetic.Id, "payment.paid", false,
            binding.StoreId, binding.ExternalOrderId);
        await using var inboxDb1 = NewContext();
        await using var inboxDb2 = NewContext();
        var inbox1 = new Infrastructure.Services.payment.PaymentWebhookInbox(inboxDb1);
        var inbox2 = new Infrastructure.Services.payment.PaymentWebhookInbox(inboxDb2);
        Assert.All(await Task.WhenAll(inbox1.AcceptAsync("Kartik", paidNotice, ct),
            inbox2.AcceptAsync("Kartik", paidNotice, ct)), result => Assert.True(result));
        Assert.False(await inbox2.AcceptAsync("Kartik", paidNotice with { ProviderPaymentId = "different-id" }, ct));
        Assert.True(await inbox1.AcceptAsync("Kartik", paidNotice with { IsTest = true }, ct));
        var inboxRows = await inboxDb1.Set<PaymentWebhookEvent>().AsNoTracking()
            .Where(e => e.EventId == eventId && e.MerchantIdentity == binding.StoreId).ToListAsync(ct);
        Assert.Equal(2, inboxRows.Count);
        Assert.Null(Assert.Single(inboxRows.Where(e => e.Environment == "live")).ProcessedAt);
        Assert.NotNull(Assert.Single(inboxRows.Where(e => e.Environment == "test")).ProcessedAt);
        // A stale event cannot undo the already settled order.
        var staleLifecycle = new BoundPaymentLifecycle(new OrderRepository(replayDb), new PaymentRepository(replayDb),
            new EfUnitOfWork(replayDb), conversion);
        Assert.True(await staleLifecycle.ReconcileTrustedAsync(settled, synthetic, synthetic.Id, ct));
        Assert.Equal(1, synthetic.Verifications);

        // Reserve actual stock and coupon; terminal expiry releases both atomically once.
        await using var expiryDb = NewContext();
        var expiryOffer = await expiryDb.ProductOffers.SingleAsync(o => o.Id == offer.Id, ct);
        var expiryCoupon = DiscountCode.Create("EXPIRY-" + suffix, 10m, true,
            DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddHours(1), owner.Id, 1, staff.Id);
        expiryDb.DiscountCode.Add(expiryCoupon);
        await expiryDb.SaveChangesAsync(ct);
        var stockBefore = expiryOffer.Inventory;
        var usesBefore = expiryCoupon.UsedCount;
        var originalCouponUses = await expiryDb.DiscountCode.AsNoTracking().Where(d => d.Id == coupon.Id)
            .Select(d => d.UsedCount).SingleAsync(ct);
        var expiryOrder = Order.Create(owner.Id, ownAddress.Id, shipping.Id, kartikMethod.Id,
            250000m, 0m, expiryCoupon.Id);
        expiryOrder.AddItem(expiryOffer, 1, owner.Id);
        expiryOffer.DecreaseInventory(1, owner.Id);
        expiryCoupon.Use(owner.Id);
        expiryOrder.RecordCouponReservation(owner.Id);
        expiryDb.Orders.Add(expiryOrder);
        await expiryDb.SaveChangesAsync(ct);
        Assert.Equal(usesBefore + 1, await expiryDb.DiscountCode.AsNoTracking().Where(d => d.Id == expiryCoupon.Id)
            .Select(d => d.UsedCount).SingleAsync(ct));
        var expiredGateway = new BoundGatewayFixture("store-" + suffix, expiryOrder.Id, expiryOrder.FinalPrice, true);
        var expiryBinding = expiredGateway.PrepareBinding(expiryOrder.Id);
        var expiryPayment = Payment.CreateBound(expiryOrder.Id, expiryOrder.FinalPrice, kartikMethod.Id, owner.Id,
            expiredGateway.Code, expiryBinding.StoreId, expiryBinding.Environment, expiryBinding.ExternalOrderId,
            expiredGateway.ConfiguredFeePayer);
        expiryPayment.ClaimBoundDispatch(owner.Id);
        expiryDb.Set<Payment>().Add(expiryPayment);
        await expiryDb.SaveChangesAsync(ct);
        expiryDb.ChangeTracker.Clear();
        var expiryLifecycle = new BoundPaymentLifecycle(new OrderRepository(expiryDb), new PaymentRepository(expiryDb),
            new EfUnitOfWork(expiryDb), conversion);
        // Pending despite elapsed clock: never release on time alone.
        Assert.False(await expiryLifecycle.ReconcileTrustedAsync(expiryPayment, expiredGateway, expiredGateway.Id, ct));
        Assert.Equal(stockBefore - 1, await expiryDb.ProductOffers.AsNoTracking().Where(o => o.Id == offer.Id).Select(o => o.Inventory).SingleAsync(ct));
        expiredGateway.Expired = true;
        Assert.False(await expiryLifecycle.ReconcileTrustedAsync(expiryPayment, expiredGateway, expiredGateway.Id, ct, paidNotice: true));
        Assert.Equal(stockBefore - 1, await expiryDb.ProductOffers.AsNoTracking().Where(o => o.Id == offer.Id).Select(o => o.Inventory).SingleAsync(ct));
        await using var releaseDb1 = NewContext();
        await using var releaseDb2 = NewContext();
        BoundPaymentLifecycle Release(AppDbContext context) => new(new OrderRepository(context),
            new PaymentRepository(context), new EfUnitOfWork(context), conversion);
        Assert.All(await Task.WhenAll(
            Release(releaseDb1).ReconcileTrustedAsync(expiryPayment, expiredGateway, expiredGateway.Id, ct),
            Release(releaseDb2).ReconcileTrustedAsync(expiryPayment, expiredGateway, expiredGateway.Id, ct)),
            result => Assert.True(result));
        Assert.Equal(stockBefore, await expiryDb.ProductOffers.AsNoTracking().Where(o => o.Id == offer.Id).Select(o => o.Inventory).SingleAsync(ct));
        Assert.Equal(usesBefore, await expiryDb.DiscountCode.AsNoTracking().Where(d => d.Id == expiryCoupon.Id).Select(d => d.UsedCount).SingleAsync(ct));
        Assert.Equal(originalCouponUses, await expiryDb.DiscountCode.AsNoTracking().Where(d => d.Id == coupon.Id)
            .Select(d => d.UsedCount).SingleAsync(ct));
        var released = await expiryDb.Set<Payment>().AsNoTracking().SingleAsync(p => p.Id == expiryPayment.Id, ct);
        Assert.Equal(Payment.ReservationReleased, released.ReconciliationState);
        var cancelled = await expiryDb.Orders.AsNoTracking().SingleAsync(o => o.Id == expiryOrder.Id, ct);
        Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
        Assert.False(cancelled.CouponReservationHeld);

        expiredGateway.Paid = true;
        await using var lateDb = NewContext();
        Assert.True(await Release(lateDb).ReconcileTrustedAsync(released, expiredGateway, expiredGateway.Id, ct));
        var late = await lateDb.Set<Payment>().AsNoTracking().SingleAsync(p => p.Id == expiryPayment.Id, ct);
        Assert.Equal(Payment.LatePaymentReview, late.ReconciliationState);
        Assert.Equal(PaymentStatus.Cancelled, late.Status);
        Assert.NotNull(late.ProviderPaidAt);
        Assert.Equal(0, expiredGateway.Verifications);
        Assert.Equal(OrderStatus.Cancelled, (await lateDb.Orders.AsNoTracking().SingleAsync(o => o.Id == expiryOrder.Id, ct)).Status);
        Assert.Equal(stockBefore, await lateDb.ProductOffers.AsNoTracking().Where(o => o.Id == offer.Id).Select(o => o.Inventory).SingleAsync(ct));
        Assert.Equal(1, conversion.Confirmed.Count);

        // PAY-05: verified receipts survive provider disablement; late transfers do not.
        await using var receiptDb = NewContext();
        var receiptReads = CustomerPayments(receiptDb, new PaymentProviderResolver([]));
        var verifiedReceipt = await receiptReads.Handle(new ReadMyPaymentReceipt(owner.Id, recoveryOrder.Id), ct);
        Assert.True(verifiedReceipt.Ok, verifiedReceipt.Error);
        Assert.Equal(synthetic.Id, verifiedReceipt.Data!.Reference);
        Assert.Equal(recoveryOrder.FinalPrice + 437m, verifiedReceipt.Data.PaidAmount);
        Assert.Equal("not_found", (await receiptReads.Handle(new ReadMyPaymentReceipt(other.Id, recoveryOrder.Id), ct)).Error);
        Assert.Equal("not_verified", (await receiptReads.Handle(new ReadMyPaymentReceipt(owner.Id, expiryOrder.Id), ct)).Error);
        var lateState = await receiptReads.Handle(new ReadMyPaymentState(owner.Id, expiryOrder.Id), ct);
        Assert.Equal("late_review", lateState.Data!.State);
        Assert.False(lateState.Data.CanResume);
        Assert.Equal(1, synthetic.Verifications);

        // PAY-04: inspect and disable the same method used by the payment lifecycle.
        // Customer callback fixtures must not replace the admin's request identity.
        Assert.Equal(settingsAdmin.Id.ToString(),
            settingsAccessor.HttpContext!.User.FindFirst(ClaimTypes.NameIdentifier)?.Value);
        var methodQueries = new global::PaymentMethodQueryHandler(settingsRepo, null!, settingsAccessor, settingsUsers, boundProviders);
        var inventory = await methodQueries.Handle(new GetPaymentMethodByIdQuery { Id = methodId }, ct);
        Assert.True(inventory.IsSuccess);
        Assert.Equal("Smart card transfer", inventory.Data.Title);
        Assert.Null(inventory.Data.ConfigJson);
        var storefront = await methodQueries.Handle(new GetAllPaymentMethodsQuery { Storefront = true, pageSize = 100 }, ct);
        Assert.True(storefront.IsSuccess);
        Assert.DoesNotContain(storefront.Data.Records, row => row.Id == methodId);
        Assert.False((await methodCommands.Handle(new DeletePaymentMethodCommand { Id = methodId }, ct)).IsSuccess);
        Assert.True((await methodCommands.Handle(new ActivePaymentMethodCommand { Id = methodId, IsActive = false }, ct)).IsSuccess);
        Assert.True((await BoundVerify(replayDb, owner.Id).Handle(new VerifyPaymentCommand
        {
            OrderId = recoveryOrder.Id, Authority = synthetic.Id, ProviderCode = "Kartik",
            ExternalOrderId = "luca-other-live-" + recoveryOrder.Id, Status = "paid"
        }, ct)).IsForbidden);

        // PAY-06: exercise the previously gated public checkout -> request ->
        // verification path with a fully isolated customer and synthetic provider.
        // No real provider credentials, HTTP or money are involved.
        await using var releaseShop = NewContext();
        var releaseRole = await releaseShop.Roles.SingleAsync(r => r.Id == customer.Id, ct);
        var releaseCustomer = Make("release-customer", releaseRole);
        var releaseProduct = Product.Create("release-" + suffix, "", category.Id, brand.Id, 0, "release-" + suffix);
        releaseShop.Users.Add(releaseCustomer);
        releaseShop.Products.Add(releaseProduct);
        await releaseShop.SaveChangesAsync(ct);
        var releaseAddress = UserAddress.Create(releaseCustomer.Id, "Release", "09000000008", "City", "State", "1234567890", "Fixture address", releaseCustomer.Id);
        var releaseOffer = ProductOffers.Create(releaseProduct.Id, staff.Id, 250000m, 5, staff.Id);
        releaseShop.Addresses.Add(releaseAddress);
        releaseShop.ProductOffers.Add(releaseOffer);
        await releaseShop.SaveChangesAsync(ct);
        var releaseCart = Cart.Create(releaseCustomer.Id, [], releaseCustomer.Id);
        releaseCart.AddItem(releaseProduct.Id, releaseOffer.Id, 1, releaseOffer.BasePrice, releaseCustomer.Id);
        releaseShop.Carts.Add(releaseCart);
        await releaseShop.SaveChangesAsync(ct);

        var releaseGateway = new BoundGatewayFixture("release-" + suffix, 0, 250000m + shipping.Price)
        { ReleaseApproved = true, CreateSucceeds = true };
        var releaseProviders = new PaymentProviderResolver([releaseGateway]);
        var releaseActor = new IsolatedPaymentSettingsContext();
        releaseActor.SignIn(releaseCustomer.Id, "Customer");
        var checkout = new OrderCommandHandler(new OrderRepository(releaseShop), new OrderItemRepository(releaseShop),
            new CheckoutJobFixture(), releaseActor, new DiscountCodeRepository(releaseShop), new CartRepository(releaseShop),
            new EfUnitOfWork(releaseShop), new UserRepository(releaseShop),
            new Infrastructure.Repository.ShippingMethodRepository(releaseShop), new PaymentMethodRepository(releaseShop), releaseProviders);
        var checkoutRequest = new CheckoutCartCommand { ShippingAddressId = releaseAddress.Id,
            ShippingMethodId = shipping.Id, PaymentMethodId = methodId };
        releaseShop.ChangeTracker.Clear();
        Assert.False((await checkout.Handle(checkoutRequest, ct)).IsSuccess); // method disabled
        Assert.True((await methodCommands.Handle(new ActivePaymentMethodCommand { Id = methodId, IsActive = true }, ct)).IsSuccess);
        releaseShop.ChangeTracker.Clear();
        releaseGateway.ReleaseApproved = false;
        Assert.False((await checkout.Handle(checkoutRequest, ct)).IsSuccess); // release gate closed
        releaseShop.ChangeTracker.Clear();
        releaseGateway.ReleaseApproved = true;
        var readyCheckout = await checkout.Handle(checkoutRequest, ct);
        Assert.True(readyCheckout.IsSuccess);
        var readyOrderId = Assert.IsType<int>(readyCheckout.Data.OrderId);
        releaseGateway.ExpectedOrderId = readyOrderId;
        Assert.Equal(250000m + shipping.Price, readyCheckout.Data.FinalAmount);
        var releaseAnalytics = new BoundPaymentObserver();
        RequestPaymentCommandHandler StartReady(AppDbContext context) => new(new OrderRepository(context),
            new PaymentRepository(context), releaseActor, releaseProviders, releaseAnalytics, new UserRepository(context),
            new EfUnitOfWork(context), new PaymentMethodRepository(context));
        await using var startShop = NewContext();
        var releaseStarted = await StartReady(startShop).Handle(new RequestPaymentCommand { OrderId = readyOrderId }, ct);
        Assert.True(releaseStarted.IsSuccess);
        Assert.Equal("Kartik", releaseStarted.Data.ProviderCode);
        Assert.Equal(250000m + shipping.Price + 437m, releaseStarted.Data.ActualPayableAmount);
        Assert.Equal(1, releaseGateway.Creates);
        releaseGateway.ReleaseApproved = false;
        Assert.True((await methodCommands.Handle(new ActivePaymentMethodCommand { Id = methodId, IsActive = false }, ct)).IsSuccess);
        await using var resumeShop = NewContext();
        Assert.True((await StartReady(resumeShop).Handle(new RequestPaymentCommand { OrderId = readyOrderId }, ct)).IsSuccess);
        Assert.Equal(1, releaseGateway.Creates);
        releaseGateway.Paid = true;
        await using var verifyShop = NewContext();
        var verified = await new VerifyPaymentCommandHandler(new OrderRepository(verifyShop), new PaymentRepository(verifyShop),
            new CartRepository(verifyShop), releaseActor, releaseProviders, new EfUnitOfWork(verifyShop), releaseAnalytics,
            new UserRepository(verifyShop)).Handle(new VerifyPaymentCommand { OrderId = readyOrderId,
            ProviderCode = "Kartik", Authority = releaseGateway.Id, ExternalOrderId = releaseGateway.PrepareBinding(readyOrderId).ExternalOrderId,
            Status = "paid" }, ct);
        Assert.True(verified.Data.IsSuccess);
        Assert.Equal(1, releaseGateway.Verifications);
        Assert.Single(releaseAnalytics.Confirmed);
        await using var finalShop = NewContext();
        Assert.Single(await finalShop.Set<Payment>().AsNoTracking().Where(p => p.OrderId == readyOrderId).ToListAsync(ct));
        Assert.Equal(OrderStatus.Paid, (await finalShop.Orders.AsNoTracking().SingleAsync(o => o.Id == readyOrderId, ct)).Status);
        Assert.Equal(4, await finalShop.ProductOffers.AsNoTracking().Where(o => o.Id == releaseOffer.Id).Select(o => o.Inventory).SingleAsync(ct));
        Assert.True((await CustomerPayments(finalShop, releaseProviders).Handle(new ReadMyPaymentReceipt(releaseCustomer.Id, readyOrderId), ct)).Ok);
    }

    private sealed class IsolatedPaymentSettingsContext : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }

        public void SignIn(int id, string role) => HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Role, role)], "test"))
        };
    }

    private sealed class BoundGatewayFixture(string merchant, int orderId, decimal amount, bool oldPayment = false) : IPaymentGateway, IBoundPaymentGateway, IPaymentStorefrontRelease
    {
        public string Code => "Kartik";
        public bool CanStart => true;
        public bool SupportsAmount(decimal value) => value > 0;
        public string? CreateCallbackUrl(int id) => "https://shop.example.test/payment";
        public string? GetPaymentUrl(string providerPaymentId) => null;
        public bool ShouldVerifyCallback(string status) => false;
        public string ConfiguredFeePayer => "merchant";
        public bool ReleaseApproved { get; set; }
        public string Environment => "live";
        public bool CreateSucceeds { get; init; }
        public int ExpectedOrderId { get; set; } = orderId;
        public string Id { get; } = "bound-" + Guid.NewGuid().ToString("N");
        public string Url => "https://panel.kartik.club/p/" + Id;
        private readonly DateTimeOffset _created = new DateTimeOffset(DateTimeOffset.UtcNow.Ticks / 10 * 10, TimeSpan.Zero).AddMinutes(oldPayment ? -3000 : -1);
        public int Creates, Lookups, Verifications;
        public bool Paid, Expired;
        public PaymentProviderBinding PrepareBinding(int id) => new(merchant, "live", "luca-" + merchant + "-" + id);
        private BoundPaymentObservation Observation(bool verified = false) => new(
            new(PrepareBinding(ExpectedOrderId), Id, amount, amount + 437m, 2500m, "merchant", 437m),
            Paid ? ProviderPaymentState.Confirmed : Expired ? ProviderPaymentState.Expired : ProviderPaymentState.Pending, Url,
            _created, _created.AddHours(48), Paid ? _created.AddSeconds(oldPayment ? 48 * 3600 + 1 : 1) : null,
            verified ? _created.AddSeconds(oldPayment ? 48 * 3600 + 2 : 2) : null, Paid ? (oldPayment ? "merchant" : "auto") : null);
        public Task<BoundPaymentObservation> CreatePaymentAsync(BoundPaymentRequest request, CancellationToken ct)
        {
            Interlocked.Increment(ref Creates);
            Assert.Equal(PrepareBinding(ExpectedOrderId), request.Binding);
            Assert.Equal(amount, request.OriginalAmount);
            if (CreateSucceeds) return Task.FromResult(Observation());
            throw new PaymentProviderException("PROVIDER_TIMEOUT");
        }
        public Task<BoundPaymentObservation> GetBoundPaymentAsync(string id, CancellationToken ct)
        {
            Assert.Equal(Id, id);
            return Task.FromResult(Observation());
        }
        public Task<IReadOnlyList<BoundPaymentObservation>> FindBoundByOrderAsync(string externalOrderId, CancellationToken ct)
        {
            Assert.Equal(PrepareBinding(ExpectedOrderId).ExternalOrderId, externalOrderId);
            Interlocked.Increment(ref Lookups);
            return Task.FromResult<IReadOnlyList<BoundPaymentObservation>>([Observation()]);
        }
        public Task<BoundPaymentVerification> VerifyBoundPaymentAsync(BoundPaymentEvidence expected, CancellationToken ct)
        {
            Interlocked.Increment(ref Verifications);
            Assert.True(Paid);
            Assert.Equal(Observation().Evidence, expected);
            return Task.FromResult(new BoundPaymentVerification(Observation(true), true, true, false));
        }
        public Task<PaymentRequestResult> RequestPaymentAsync(decimal value, string callbackUrl, string description) =>
            throw new InvalidOperationException("Legacy create must not be used.");
        public Task<PaymentVerifyResult> VerifyPaymentAsync(string authority, decimal value) =>
            throw new InvalidOperationException("Legacy verify must not be used.");
    }

    private sealed class BoundPaymentObserver : IAnalyticsConversions
    {
        public System.Collections.Concurrent.ConcurrentDictionary<int, byte> Captured { get; } = new();
        public System.Collections.Concurrent.ConcurrentDictionary<int, byte> Confirmed { get; } = new();
        public Task CapturePaymentAsync(int id, string? visit, CancellationToken ct)
        { Captured.TryAdd(id, 0); return Task.CompletedTask; }
        public Task ConfirmPaymentAsync(int id, CancellationToken ct)
        { Confirmed.TryAdd(id, 0); return Task.CompletedTask; }
        public Task RecordLeadAsync(int id, string? visit, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class PaymentGatewayFixture(string authority, string reference) : IPaymentGateway
    {
        public string Code => PaymentProviderResolver.LegacyProviderCode;
        public bool CanStart => true;
        public bool SupportsAmount(decimal amount) => Application.Common.CheckoutPricing.IsGatewayAmountValid(amount);
        public string? CreateCallbackUrl(int orderId) => "https://example.test/fa/payment?orderId=" + orderId;
        public string? GetPaymentUrl(string providerPaymentId) => "https://www.zarinpal.com/pg/StartPay/" + providerPaymentId;
        public bool ShouldVerifyCallback(string status) => string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase);
        public string Authority { get; } = authority;
        public string Reference { get; } = reference;
        public TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Requests;
        public int Verifications;
        public bool VerifySucceeds;
        public async Task<PaymentRequestResult> RequestPaymentAsync(decimal amount, string callbackUrl, string description)
        {
            Interlocked.Increment(ref Requests);
            Entered.TrySetResult(true);
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(20));
            return new PaymentRequestResult { IsSuccess = true, Authority = Authority };
        }
        public Task<PaymentVerifyResult> VerifyPaymentAsync(string authority, decimal amount)
        {
            Interlocked.Increment(ref Verifications);
            Assert.Equal(Authority, authority);
            Assert.Equal(154m, amount);
            return Task.FromResult(new PaymentVerifyResult { IsSuccess = VerifySucceeds, RefId = Reference });
        }
    }

    private sealed class PaymentObserver : IAnalyticsConversions
    {
        public int Confirmed;
        public Task ConfirmPaymentAsync(int paymentId, CancellationToken ct)
        { Interlocked.Increment(ref Confirmed); return Task.CompletedTask; }
        public Task CapturePaymentAsync(int paymentId, string? visitToken, CancellationToken ct) => Task.CompletedTask;
        public Task RecordLeadAsync(int requestId, string? visitToken, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class CheckoutJobFixture : global::Application.Interfaces.IBackgroundJobService
    {
        public string Schedule<T>(System.Linq.Expressions.Expression<Func<T, Task>> methodCall, TimeSpan delay) => "fixture-job";
        public string Enqueue<T>(System.Linq.Expressions.Expression<Func<T, Task>> methodCall) => "fixture-job";
    }

    [Fact]
    public async Task Private_commerce_http_routes_require_authentication_and_staff_lists_reject_customers()
    {
        const string key = "commerce-authorization-test-signing-key-long-enough-for-hmac-sha-512!!";
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(WebApi.Controllers.OrdersController).Assembly);
        builder.Services.AddAuthentication("Bearer").AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true,
                ValidateIssuerSigningKey = true, ClockSkew = TimeSpan.Zero,
                ValidIssuer = "commerce-test", ValidAudience = "commerce-test",
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key))
            };
        });
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var http = app.GetTestClient();
        var routes = new (HttpMethod Method, string Path, bool Staff)[]
        {
            (HttpMethod.Get, "/api/carts", true),
            (HttpMethod.Get, "/api/carts/1", false),
            (HttpMethod.Get, "/api/carts/detailcart/1?id=2", false),
            (HttpMethod.Get, "/api/carts/byUserId", false),
            (HttpMethod.Post, "/api/carts", false),
            (HttpMethod.Post, "/api/carts/sync", false),
            (HttpMethod.Post, "/api/carts/clearcart", false),
            (HttpMethod.Put, "/api/carts", false),
            (HttpMethod.Put, "/api/carts/active", true),
            (HttpMethod.Delete, "/api/carts/1", true),
            (HttpMethod.Get, "/api/cartitems", true),
            (HttpMethod.Get, "/api/cartitems/cart/1?id=2", false),
            (HttpMethod.Get, "/api/cartitems/1", false),
            (HttpMethod.Post, "/api/cartitems", false),
            (HttpMethod.Post, "/api/cartitems/decrease", false),
            (HttpMethod.Put, "/api/cartitems", false),
            (HttpMethod.Put, "/api/cartitems/active", false),
            (HttpMethod.Delete, "/api/cartitems/1", false),
            (HttpMethod.Delete, "/api/cartitems/removeproductfromcart/1", false),
            (HttpMethod.Get, "/api/orders/user", false),
            (HttpMethod.Get, "/api/orders/1", false),
            (HttpMethod.Get, "/api/orders/open", true),
            (HttpMethod.Post, "/api/orders/checkoutcart", false),
            (HttpMethod.Post, "/api/orders/confirm", false),
            (HttpMethod.Post, "/api/orders/pay", false),
            (HttpMethod.Post, "/api/orders/cancel", false),
            (HttpMethod.Post, "/api/orders/ship", true),
            (HttpMethod.Post, "/api/orders/deliver", true),
            (HttpMethod.Post, "/api/orders/apply-discount", false),
            (HttpMethod.Post, "/api/orders/remove-discount", false),
            (HttpMethod.Put, "/api/orders/items", false),
            (HttpMethod.Put, "/api/orders/active", true),
            (HttpMethod.Delete, "/api/orders/deleteByjob?orderId=1", true),
            (HttpMethod.Delete, "/api/orders/1/items/1", false),
            (HttpMethod.Delete, "/api/orders/1", true),
            (HttpMethod.Get, "/api/orderitems", true),
            (HttpMethod.Get, "/api/orderitems/order/1", false),
            (HttpMethod.Get, "/api/orderitems/1", false),
            (HttpMethod.Get, "/api/orderitems/totalprice/1", false),
            (HttpMethod.Post, "/api/orderitems/items", false),
            (HttpMethod.Put, "/api/orderitems/items", false),
            (HttpMethod.Put, "/api/orderitems/active", false),
            (HttpMethod.Delete, "/api/orderitems/1", false)
        };
        // No mediator is registered: the denied request must stop before controller dispatch.
        foreach (var route in routes)
        {
            using var request = new HttpRequestMessage(route.Method, route.Path);
            using var response = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = key, ["Jwt:Issuer"] = "commerce-test", ["Jwt:Audience"] = "commerce-test"
        }).Build();
        var token = new JwtService(config).GenerateToken(
        [
            new Claim(ClaimTypes.NameIdentifier, "7"),
            new Claim(ClaimTypes.Name, "Fixture"),
            new Claim(ClaimTypes.Email, "fixture@example.test"),
            new Claim(ClaimTypes.Role, "Customer")
        ]);
        foreach (var route in routes.Where(r => r.Staff))
        {
            using var request = new HttpRequestMessage(route.Method, route.Path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

}
