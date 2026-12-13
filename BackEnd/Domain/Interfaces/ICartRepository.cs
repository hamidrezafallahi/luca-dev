using OnlineShop.Domain.Entities;

namespace OnlineShop.Domain.Interfaces;

public interface ICartRepository : IRepository<Cart>
{
    Task<Cart?> GetUserCartAsync(int userId);
    Task LockOwnerAsync(int userId, CancellationToken ct);
    Task<Cart?> GetShoppingCartAsync(int userId, bool tracked, CancellationToken ct);
    Task<DetailCartReadModel?> GetDetailCartAsync(int userId, int cartId);
    Task<Cart?> GetByIdWithItemsAsync(int id);
    Task<Cart?> GetByUserIdWithItemsAsync(int userId);
    Task<int> ClearCartAsync(int currentUserId);
}
