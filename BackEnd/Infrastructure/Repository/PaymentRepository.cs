using Microsoft.EntityFrameworkCore;
using Domain.Enums.Domain.Enums;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.Infrastructure.Repositories
{
    public class PaymentRepository : Repository<Payment>, IPaymentRepository
    {
        public PaymentRepository(AppDbContext context) : base(context)
        {
        }

        public async Task<List<Payment>> GetByOrderIdAsync(int orderId)
        {
            return await _context.Set<Payment>()
                                 .Where(p => p.OrderId == orderId && !p.IsDeleted)
                                 .ToListAsync();
        }

        public async Task<Payment?> GetByTransactionIdAsync(string transactionId)
        {
            return await _context.Set<Payment>()
                                 .FirstOrDefaultAsync(p => p.TransactionId == transactionId && !p.IsDeleted);
        }

        // Initial lookup deliberately untracked: reread the entire attempt set
        // after acquiring the order lock. Never resolve a callback by order ID alone.
        public async Task<Payment?> FindGatewayAttemptAsync(string authority)
        {
            var matches = await _context.Set<Payment>().AsNoTracking()
                .Where(p => p.ProviderCode == null && (p.GatewayAuthority == authority ||
                    (p.GatewayAuthority == null && p.Status == PaymentStatus.Pending &&
                        p.TransactionId == authority))).Take(2).ToListAsync();
            return matches.Count == 1 && !matches[0].IsDeleted ? matches[0] : null;
        }

        // Include deleted historical attempts: absence of evidence is not evidence
        // that it is safe to create a replacement payment.
        public async Task<List<Payment>> GetPaymentAttemptsAsync(int orderId)
        {
            // A bound attempt may have been reconciled by another context while the
            // first provider request was in flight. Refresh unchanged tracked evidence.
            foreach (var entry in _context.ChangeTracker.Entries<Payment>()
                .Where(e => e.Entity.OrderId == orderId && e.Entity.ProviderCode != null &&
                    e.State == EntityState.Unchanged).ToArray())
                await entry.ReloadAsync();
            return await _context.Set<Payment>().Where(p => p.OrderId == orderId).OrderBy(p => p.Id).ToListAsync();
        }

        // Scoped, untracked candidates only: callers must re-read after locking the order.
        // Deleted rows remain evidence; caller must not treat deletion as permission to redispatch.
        public Task<Payment?> FindBoundByExternalOrderAsync(string provider, string merchant, string environment,
            string externalOrderId, CancellationToken ct) =>
            _context.Set<Payment>().AsNoTracking().SingleOrDefaultAsync(p => p.ProviderCode == provider &&
                p.MerchantIdentity == merchant && p.ProviderEnvironment == environment &&
                p.ExternalOrderId == externalOrderId, ct);

        public Task<Payment?> FindBoundByProviderIdAsync(string provider, string merchant, string environment,
            string providerPaymentId, CancellationToken ct) =>
            _context.Set<Payment>().AsNoTracking().SingleOrDefaultAsync(p => p.ProviderCode == provider &&
                p.MerchantIdentity == merchant && p.ProviderEnvironment == environment &&
                p.ProviderPaymentId == providerPaymentId, ct);

        public Task<bool> IsGatewayReferenceUsedAsync(string reference, int exceptPaymentId) =>
            _context.Set<Payment>().AnyAsync(p => p.Id != exceptPaymentId &&
                (p.GatewayReference == reference || (p.Status == PaymentStatus.Success && p.TransactionId == reference)));
    }
}
