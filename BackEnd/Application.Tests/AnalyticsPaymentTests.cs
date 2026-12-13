using System.Linq.Expressions;
using System.Reflection;
using System.Security.Claims;
using Application.Analytics;
using Application.Commands;
using Application.Common.Interfaces;
using Application.Dtos;
using Application.Handler.CommandHandler;
using Domain.Enums.Domain.Enums;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Query;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;
using OnlineShop.Domain.Interfaces;
using Xunit;

namespace Application.Tests;

public sealed class AnalyticsPaymentTests
{
    [Fact]
    public async Task Verified_and_committed_payment_records_conversion_once_even_after_callback_replay()
    {
        var fixture = new PaymentFixture(gatewaySuccess: true);

        var first = await fixture.VerifyAsync();
        var replay = await fixture.VerifyAsync();

        Assert.True(first.Data?.IsSuccess);
        Assert.True(replay.Data?.IsSuccess);
        Assert.Equal("gateway-reference", replay.Data?.TransactionId);
        Assert.Equal(OrderStatus.Paid, fixture.Order.Status);
        Assert.Equal(PaymentStatus.Success, fixture.Payment.Status);
        Assert.Equal(["verify", "save", "commit", "conversion"], fixture.Operations);
        Assert.Equal(fixture.Payment.Id, Assert.Single(fixture.ConvertedPayments));
    }

    [Theory]
    [InlineData(false, "OK")]
    [InlineData(true, "NOK")]
    public async Task Rejected_or_cancelled_payment_does_not_record_conversion(bool gatewaySuccess, string status)
    {
        var fixture = new PaymentFixture(gatewaySuccess);

        var result = await fixture.VerifyAsync(status);

        Assert.False(result.Data?.IsSuccess);
        Assert.Equal(OrderStatus.Pending, fixture.Order.Status);
        Assert.Equal(PaymentStatus.Unknown, fixture.Payment.Status);
        Assert.True(result.Data?.RequiresReconciliation);
        Assert.Empty(fixture.ConvertedPayments);
        Assert.Equal(status == "OK" ? ["verify", "save", "commit"] : new[] { "save", "commit" },
            fixture.Operations);
    }

    [Fact]
    public async Task Successful_gateway_response_with_failed_commit_does_not_record_conversion()
    {
        var fixture = new PaymentFixture(gatewaySuccess: true, commitFails: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.VerifyAsync());

        Assert.Empty(fixture.ConvertedPayments);
        Assert.Equal(["verify", "save", "commit"], fixture.Operations);
    }

    [Fact]
    public async Task Paid_receipt_requires_exact_original_authority_and_order()
    {
        var fixture = new PaymentFixture(gatewaySuccess: true);
        Assert.True((await fixture.VerifyAsync()).Data?.IsSuccess);
        Assert.True((await fixture.VerifyAsync(authority: "other-authority")).IsForbidden);
        Assert.True((await fixture.VerifyAsync(orderId: 99)).IsForbidden);
        Assert.True((await fixture.VerifyAsync()).Data?.IsSuccess);
        Assert.Equal("gateway-authority", fixture.Payment.GatewayAuthority);
        Assert.Equal("gateway-reference", fixture.Payment.GatewayReference);
        Assert.Single(fixture.ConvertedPayments);
    }

    private sealed class PaymentFixture
    {
        private const string Authority = "gateway-authority";
        private const int UserId = 1;
        private const int OrderId = 17;
        private const int PaymentId = 28;
        private readonly VerifyPaymentCommandHandler _handler;

        public Order Order { get; } = Order.Create(UserId, 1, 1, 1, 0, 0, null);
        public Payment Payment { get; } = Payment.Create(OrderId, 300_000m, 1, UserId);
        public List<string> Operations { get; } = [];
        public List<int> ConvertedPayments { get; } = [];

        public PaymentFixture(bool gatewaySuccess, bool commitFails = false)
        {
            typeof(BaseEntity).GetProperty(nameof(BaseEntity.Id))!.SetValue(Order, OrderId);
            typeof(BaseEntity).GetProperty(nameof(BaseEntity.Id))!.SetValue(Payment, PaymentId);
            var offer = ProductOffers.Create(1, 1, Payment.Amount, 1, UserId);
            typeof(BaseEntity).GetProperty(nameof(BaseEntity.Id))!.SetValue(offer, 1);
            Order.AddItem(offer, 1, UserId);
            Payment.BindGatewayAuthority(Authority, UserId);
            var orders = Proxy<IOrderRepository>((method, args) => method.Name switch
            {
                nameof(IOrderRepository.LockForUpdateAsync) when (int)args[0]! == OrderId => Task.CompletedTask,
                nameof(IOrderRepository.GetOrderWithItemsAsync) when (int)args[0]! == OrderId => Task.FromResult<Order?>(Order),
                _ => throw Unexpected(method)
            });
            var payments = Proxy<IPaymentRepository>((method, args) => method.Name switch
            {
                nameof(IPaymentRepository.FindGatewayAttemptAsync) =>
                    Task.FromResult(Payment.GatewayAuthority == (string)args[0]! ? Payment : null),
                nameof(IPaymentRepository.GetPaymentAttemptsAsync) when (int)args[0]! == OrderId =>
                    Task.FromResult(new List<Payment> { Payment }),
                nameof(IPaymentRepository.IsGatewayReferenceUsedAsync) => Task.FromResult(false),
                nameof(IPaymentRepository.Query) => new PaymentQuery(
                    new[] { Payment }.AsQueryable().Where((Expression<Func<Payment, bool>>)args[0]!)),
                nameof(IPaymentRepository.SaveChangesAsync) => SaveAsync(),
                _ => throw Unexpected(method)
            });
            var carts = Proxy<ICartRepository>((method, args) =>
                method.Name == nameof(ICartRepository.ClearCartAsync) && (int)args[0]! == UserId
                    ? Task.FromResult(1) : throw Unexpected(method));
            var accessor = new HttpContextAccessor
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserId.ToString())], "test"))
                }
            };
            var observer = new ConversionObserver(Operations, ConvertedPayments);
            _handler = new VerifyPaymentCommandHandler(orders, payments, carts, accessor,
                new PaymentProviderResolver([new Gateway(Operations, gatewaySuccess)]), new UnitOfWork(Operations, commitFails), observer, PaymentTestActor.Repository(UserId, 6));
        }

        public Task<global::Common.ServiceResult<PaymentVerifyResponseDto>> VerifyAsync(string status = "OK", string authority = Authority, int orderId = OrderId) =>
            _handler.Handle(new VerifyPaymentCommand { Authority = authority, OrderId = orderId, Status = status },
                CancellationToken.None);

        private Task<int> SaveAsync()
        {
            Operations.Add("save");
            return Task.FromResult(1);
        }
    }

    private sealed class Gateway(List<string> operations, bool success) : IPaymentGateway
    {
        public string Code => PaymentProviderResolver.LegacyProviderCode;
        public bool CanStart => true;
        public bool SupportsAmount(decimal amount) => Application.Common.CheckoutPricing.IsGatewayAmountValid(amount);
        public string? CreateCallbackUrl(int orderId) => "https://example.test/fa/payment?orderId=" + orderId;
        public string? GetPaymentUrl(string providerPaymentId) => "https://www.zarinpal.com/pg/StartPay/" + providerPaymentId;
        public bool ShouldVerifyCallback(string status) => string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase);
        public Task<PaymentRequestResult> RequestPaymentAsync(decimal amount, string callbackUrl, string description) =>
            throw new NotSupportedException();

        public Task<PaymentVerifyResult> VerifyPaymentAsync(string authority, decimal amount)
        {
            operations.Add("verify");
            return Task.FromResult(new PaymentVerifyResult { IsSuccess = success, RefId = "gateway-reference" });
        }
    }

    private sealed class UnitOfWork(List<string> operations, bool commitFails) : IUnitOfWork, IAppTransaction
    {
        public Task<IAppTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IAppTransaction>(this);

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            operations.Add("commit");
            return commitFails ? Task.FromException(new InvalidOperationException("Commit failed")) : Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ConversionObserver(List<string> operations, List<int> paymentIds) : IAnalyticsConversions
    {
        public Task ConfirmPaymentAsync(int paymentId, CancellationToken cancellationToken)
        {
            operations.Add("conversion");
            paymentIds.Add(paymentId);
            return Task.CompletedTask;
        }

        public Task CapturePaymentAsync(int paymentId, string? visitToken, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task RecordLeadAsync(int requestId, string? visitToken, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private static T Proxy<T>(Func<MethodInfo, object?[], object> handle) where T : class
    {
        var repository = DispatchProxy.Create<T, RepositoryProxy>();
        ((RepositoryProxy)(object)repository).Handle = handle;
        return repository;
    }

    private static NotSupportedException Unexpected(MethodInfo method) => new(method.Name);

    public class RepositoryProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[], object> Handle { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            Handle(targetMethod!, args ?? []);
    }

    private sealed class PaymentQuery(IQueryable<Payment> source) : EnumerableQuery<Payment>(source),
        IQueryable<Payment>, IAsyncQueryProvider
    {
        IQueryProvider IQueryable.Provider => this;

        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
        {
            var payment = source.Provider.Execute<Payment?>(expression);
            return (TResult)(object)Task.FromResult(payment);
        }
    }
}
