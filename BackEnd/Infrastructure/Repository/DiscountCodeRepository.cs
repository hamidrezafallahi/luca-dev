using Microsoft.EntityFrameworkCore;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.Infrastructure.Repositories
{
    public class DiscountCodeRepository : Repository<DiscountCode>, IDiscountCodeRepository
    {
        private readonly AppDbContext _context;

        public DiscountCodeRepository(AppDbContext context) : base(context)
        {
            _context = context;
        }

        public async Task<DiscountCode?> GetByCodeAsync(string code)
        {

            if (string.IsNullOrWhiteSpace(code) || code.Length > 50) return null;
            var normalized = code.Trim().ToUpperInvariant();
            var now = DateTime.UtcNow;
            var matches = await _context.DiscountCode
                .Where(d => !d.IsDeleted && d.IsActive && d.Code == normalized &&
                            d.StartDate <= now && d.EndDate >= now).Take(2).ToListAsync();
            return matches.Count == 1 ? matches[0] : null;
        }

        public async Task<IEnumerable<DiscountCode>> GetActiveDiscountsAsync()
        {
            var now = DateTime.UtcNow;
            return await _context.DiscountCode
                .Where(d => !d.IsDeleted &&
                            d.StartDate <= now &&
                            d.EndDate >= now)
                .ToListAsync();
        }
    }
}
