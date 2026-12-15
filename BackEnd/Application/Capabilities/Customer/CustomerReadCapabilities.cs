using MediatR;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;
using OnlineShop.Domain.Interfaces;

namespace Application.Capabilities.Customer;

// The actor is supplied by the trusted transport adapter, never deserialized
// from MCP arguments. These queries are owner-only even for an administrative ID.
public sealed record CustomerReadResult<T>(bool Ok, string? Error, T? Data) where T : class
{
    public static CustomerReadResult<T> Success(T data) => new(true, null, data);
    public static CustomerReadResult<T> Fail(string error) => new(false, error, null);
}
public sealed record CustomerPage<T>(IReadOnlyList<T> Items, int? NextAfterId);
public sealed record CustomerProfile(string FullName, string Email, string PhoneNumber);
public sealed record AddressSummary(int Id, string Name, string City, string State, bool IsDefault);
public sealed record AddressDetails(int Id, string Name, string City, string State, string PostalCode, string PhoneNumber, string FullAddress, bool IsDefault);
public sealed record CustomerOrderSummary(int Id, DateTime OrderDate, string Status, decimal ItemsTotal, decimal ShippingCost, decimal DiscountAmount, decimal FinalPrice);
public sealed record CustomerOrderStatus(int Id, string Status, string? TrackingCode);
public sealed record CustomerOrderItem(int Id, int ProductOfferId, string ProductName, string? VariantName, string? VariantValue, int Quantity, decimal UnitPrice, decimal LineTotal);
public sealed record CustomerOrderDetails(CustomerOrderSummary Order, string? ShippingMethod, CustomerPage<CustomerOrderItem> Items);
public sealed record ReadMyProfile(int CustomerId) : IRequest<CustomerReadResult<CustomerProfile>>;
public sealed record ListMyAddresses(int CustomerId, int AfterId = 0, int Limit = 10) : IRequest<CustomerReadResult<CustomerPage<AddressSummary>>>;
public sealed record ReadMyAddress(int CustomerId, int AddressId) : IRequest<CustomerReadResult<AddressDetails>>;
public sealed record ListMyOrders(int CustomerId, int AfterId = 0, int Limit = 10) : IRequest<CustomerReadResult<CustomerPage<CustomerOrderSummary>>>;
public sealed record ReadMyOrder(int CustomerId, int OrderId, int AfterItemId = 0, int Limit = 10) : IRequest<CustomerReadResult<CustomerOrderDetails>>;
public sealed record ReadMyOrderStatus(int CustomerId, int OrderId) : IRequest<CustomerReadResult<CustomerOrderStatus>>;

public sealed class CustomerReadHandler(IUserRepository users, IUserAddressRepository addresses, IOrderRepository orders, IOrderItemRepository items) :
    IRequestHandler<ReadMyProfile, CustomerReadResult<CustomerProfile>>,
    IRequestHandler<ListMyAddresses, CustomerReadResult<CustomerPage<AddressSummary>>>,
    IRequestHandler<ReadMyAddress, CustomerReadResult<AddressDetails>>,
    IRequestHandler<ListMyOrders, CustomerReadResult<CustomerPage<CustomerOrderSummary>>>,
    IRequestHandler<ReadMyOrder, CustomerReadResult<CustomerOrderDetails>>,
    IRequestHandler<ReadMyOrderStatus, CustomerReadResult<CustomerOrderStatus>>
{
    private IQueryable<User> ActiveCustomer(int id) => users.Query(u =>
        u.Id == id && u.IsActive && !u.IsDeleted && u.RoleId == 6).AsNoTracking();

    // Keep ownership and current account eligibility in each SQL projection.
    private IQueryable<UserAddress> OwnedAddresses(int id) => addresses.Query(a =>
        a.UserId == id && a.IsActive && !a.IsDeleted &&
        a.User.IsActive && !a.User.IsDeleted && a.User.RoleId == 6).AsNoTracking();

    // Orders are historical records: cancelled/inactive but non-deleted orders
    // are still visible to their owner. Never traverse address/payment entities.
    private IQueryable<Order> OwnedOrders(int id) => orders.Query(o =>
        o.UserId == id && !o.IsDeleted &&
        o.User.IsActive && !o.User.IsDeleted && o.User.RoleId == 6).AsNoTracking();

    public static bool ValidPage(int afterId, int limit) => afterId >= 0 && limit is >= 1 and <= 20;
    private static CustomerReadResult<T> Invalid<T>() where T : class => CustomerReadResult<T>.Fail("invalid_arguments");
    private static CustomerReadResult<T> Denied<T>() where T : class => CustomerReadResult<T>.Fail("denied");
    private static CustomerReadResult<T> Missing<T>() where T : class => CustomerReadResult<T>.Fail("not_found");
    private static CustomerPage<T> Page<T>(List<T> rows, int limit, Func<T, int> id)
    {
        var more = rows.Count > limit;
        if (more) rows.RemoveAt(rows.Count - 1);
        return new(rows, more ? id(rows[^1]) : null);
    }

    public async Task<CustomerReadResult<CustomerProfile>> Handle(ReadMyProfile request, CancellationToken ct)
    {
        if (request.CustomerId <= 0) return Denied<CustomerProfile>();
        var row = await ActiveCustomer(request.CustomerId)
            .Select(u => new CustomerProfile(u.FullName, u.Email, u.PhoneNumber)).SingleOrDefaultAsync(ct);
        return row == null ? Denied<CustomerProfile>() : CustomerReadResult<CustomerProfile>.Success(row);
    }

    public async Task<CustomerReadResult<CustomerPage<AddressSummary>>> Handle(ListMyAddresses request, CancellationToken ct)
    {
        if (!ValidPage(request.AfterId, request.Limit)) return Invalid<CustomerPage<AddressSummary>>();
        if (!await ActiveCustomer(request.CustomerId).AnyAsync(ct)) return Denied<CustomerPage<AddressSummary>>();
        var rows = await OwnedAddresses(request.CustomerId).Where(a => a.Id > request.AfterId)
            .OrderBy(a => a.Id).Take(request.Limit + 1)
            .Select(a => new AddressSummary(a.Id, a.Name, a.City, a.State, a.IsDefault)).ToListAsync(ct);
        return CustomerReadResult<CustomerPage<AddressSummary>>.Success(Page(rows, request.Limit, a => a.Id));
    }

    public async Task<CustomerReadResult<AddressDetails>> Handle(ReadMyAddress request, CancellationToken ct)
    {
        if (request.AddressId <= 0) return Invalid<AddressDetails>();
        if (!await ActiveCustomer(request.CustomerId).AnyAsync(ct)) return Denied<AddressDetails>();
        var row = await OwnedAddresses(request.CustomerId).Where(a => a.Id == request.AddressId)
            .Select(a => new AddressDetails(a.Id, a.Name, a.City, a.State, a.PostalCode, a.PhoneNumber, a.FullAddress, a.IsDefault))
            .SingleOrDefaultAsync(ct);
        return row == null ? Missing<AddressDetails>() : CustomerReadResult<AddressDetails>.Success(row);
    }

    private sealed record OrderRow(int Id, DateTime Date, OrderStatus Status, decimal Items, decimal Shipping, decimal Discount, decimal Final, string? ShippingMethod);
    private static IQueryable<OrderRow> Project(IQueryable<Order> query) => query.Select(o =>
        new OrderRow(o.Id, o.OrderDate, o.Status, o.TotalPrice, o.ShippingCost, o.DiscountAmount, o.FinalPrice,
            o.ShippingMethod == null || o.ShippingMethod.IsDeleted ? null : o.ShippingMethod.Title));
    private static CustomerOrderSummary Summary(OrderRow o) => new(o.Id, o.Date, o.Status.ToString(), o.Items, o.Shipping, o.Discount, o.Final);

    public async Task<CustomerReadResult<CustomerPage<CustomerOrderSummary>>> Handle(ListMyOrders request, CancellationToken ct)
    {
        if (!ValidPage(request.AfterId, request.Limit)) return Invalid<CustomerPage<CustomerOrderSummary>>();
        if (!await ActiveCustomer(request.CustomerId).AnyAsync(ct)) return Denied<CustomerPage<CustomerOrderSummary>>();
        var rows = await Project(OwnedOrders(request.CustomerId).Where(o => o.Id > request.AfterId)
            .OrderBy(o => o.Id).Take(request.Limit + 1)).ToListAsync(ct);
        return CustomerReadResult<CustomerPage<CustomerOrderSummary>>.Success(Page(rows.Select(Summary).ToList(), request.Limit, o => o.Id));
    }

    public async Task<CustomerReadResult<CustomerOrderDetails>> Handle(ReadMyOrder request, CancellationToken ct)
    {
        if (request.OrderId <= 0 || !ValidPage(request.AfterItemId, request.Limit)) return Invalid<CustomerOrderDetails>();
        if (!await ActiveCustomer(request.CustomerId).AnyAsync(ct)) return Denied<CustomerOrderDetails>();
        var order = await Project(OwnedOrders(request.CustomerId).Where(o => o.Id == request.OrderId)).SingleOrDefaultAsync(ct);
        if (order == null) return Missing<CustomerOrderDetails>();
        var rows = await items.Query(i => i.OrderId == request.OrderId && i.Id > request.AfterItemId && !i.IsDeleted &&
            i.Order.UserId == request.CustomerId && !i.Order.IsDeleted &&
            i.Order.User.IsActive && !i.Order.User.IsDeleted && i.Order.User.RoleId == 6)
            .AsNoTracking().OrderBy(i => i.Id).Take(request.Limit + 1)
            .Select(i => new CustomerOrderItem(i.Id, i.ProductOfferId, i.ProductOffer.Product.Name,
                i.ProductOffer.VariantName, i.ProductOffer.VariantValue, i.Quantity, i.UnitPrice, i.UnitPrice * i.Quantity))
            .ToListAsync(ct);
        return CustomerReadResult<CustomerOrderDetails>.Success(new(Summary(order), order.ShippingMethod, Page(rows, request.Limit, i => i.Id)));
    }

    public async Task<CustomerReadResult<CustomerOrderStatus>> Handle(ReadMyOrderStatus request, CancellationToken ct)
    {
        if (request.OrderId <= 0) return Invalid<CustomerOrderStatus>();
        if (!await ActiveCustomer(request.CustomerId).AnyAsync(ct)) return Denied<CustomerOrderStatus>();
        var row = await OwnedOrders(request.CustomerId).Where(o => o.Id == request.OrderId)
            .Select(o => new { o.Id, o.Status, o.TrackingCode }).SingleOrDefaultAsync(ct);
        return row == null ? Missing<CustomerOrderStatus>() :
            CustomerReadResult<CustomerOrderStatus>.Success(new(row.Id, row.Status.ToString(), row.TrackingCode));
    }
}
