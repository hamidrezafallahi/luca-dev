using Microsoft.AspNetCore.Http;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;
using System.Security.Claims;

namespace Application.Common;

/// <summary>Private human account operations resolve the persisted active actor, not a request ID or stale role claim.</summary>
public static class CustomerAccess
{
    public static async Task<User?> ActiveActorAsync(HttpContext? context, IUserRepository users)
    {
        if (context?.User.Identity?.IsAuthenticated != true ||
            !int.TryParse(context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) || id <= 0)
            return null;
        var actor = await users.GetByIdAsync(id);
        return actor is { IsActive: true, IsDeleted: false } ? actor : null;
    }

    // IDs from RoleConfiguration, not the zero-based UserRole enum.
    public static bool IsAccountAdmin(User actor) => actor.RoleId is 1 or 2;
    public static bool IsUserStaff(User actor) => IsAccountAdmin(actor) || actor.RoleId == 5;
    public static bool CanManageUser(User actor, User target) => IsUserStaff(actor) && actor.Outranks(target);
    public static bool CanAccessAddress(User actor, int ownerId) => actor.Id == ownerId || IsAccountAdmin(actor);

    // StoreManager (seed ID 3) is a commerce operator, not a user-account administrator.
    public static bool IsCommerceStaff(User actor) => IsAccountAdmin(actor) || actor.RoleId == 3;
    public static bool CanReadCommerce(User actor, int ownerId) => actor.Id == ownerId || IsCommerceStaff(actor);
    public static global::Common.ServiceResult<T> CommerceDenied<T>() where T : class =>
        global::Common.ServiceResult<T>.Failed("دسترسی به این منبع مجاز نیست.", global::Common.ErrorCodes.Forbidden);

    public static IQueryable<ProductOffers> PublicSupplierOffers(IQueryable<ProductOffers> offers) =>
        offers.Where(o => o.IsActive && !o.IsDeleted && o.Supplier.IsActive && !o.Supplier.IsDeleted &&
            o.Product.IsActive && !o.Product.IsDeleted && o.Product.Category.IsActive && !o.Product.Category.IsDeleted &&
            (o.Product.Brand == null || (o.Product.Brand.IsActive && !o.Product.Brand.IsDeleted)));
}
