using OnlineShop.Domain.Entities;

namespace OnlineShop.Domain.Interfaces
{
    public interface IPaymentRepository : IRepository<Payment>
    {
        Task<List<Payment>> GetByOrderIdAsync(int orderId);
        Task<Payment?> GetByTransactionIdAsync(string transactionId);
        Task<Payment?> FindGatewayAttemptAsync(string authority);
        Task<List<Payment>> GetPaymentAttemptsAsync(int orderId);
        Task<Payment?> FindBoundByExternalOrderAsync(string provider, string merchant, string environment, string externalOrderId, CancellationToken ct);
        Task<Payment?> FindBoundByProviderIdAsync(string provider, string merchant, string environment, string providerPaymentId, CancellationToken ct);
        Task<bool> IsGatewayReferenceUsedAsync(string reference, int exceptPaymentId);
    }
}
