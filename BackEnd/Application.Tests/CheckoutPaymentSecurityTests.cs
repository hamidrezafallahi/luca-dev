using Application.Commands;
using Application.Common;
using Application.Handler.CommandHandler;
using Application.Queries;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Application.Tests;

public sealed class CheckoutPaymentSecurityTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.25)]
    [InlineData(2147483648d)]
    public void Gateway_amount_never_silently_truncates_or_overflows(double amount) =>
        Assert.False(CheckoutPricing.IsGatewayAmountValid((decimal)amount));

    [Fact]
    public void Gateway_amount_accepts_exact_positive_integer_units()
    {
        Assert.True(CheckoutPricing.IsGatewayAmountValid(1m));
        Assert.True(CheckoutPricing.IsGatewayAmountValid(int.MaxValue));
        Assert.Null(CheckoutPricing.Calculate([], 10m, null, 1, DateTime.UtcNow));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(6, true)]
    [InlineData(2, false)]
    public async Task Legacy_payment_mutations_fail_closed_for_every_persisted_role(int roleId, bool active)
    {
        var handler = new PaymentCommandHandlers(PaymentTestActor.Context(42), PaymentTestActor.Repository(42, roleId, active));
        var ct = CancellationToken.None;
        var results = await Task.WhenAll(
            handler.Handle(new CreatePaymentCommand(), ct),
            handler.Handle(new MarkPaymentAsPaidCommand(), ct),
            handler.Handle(new MarkPaymentAsFailedCommand(), ct),
            handler.Handle(new CancelPaymentCommand(), ct),
            handler.Handle(new ActivePaymentCommand(), ct),
            handler.Handle(new DeletePaymentCommand(), ct));
        Assert.All(results, r =>
        {
            Assert.False(r.IsSuccess);
            if (active) Assert.True(r.IsForbidden);
            else Assert.True(r.IsUnauthorized);
        });
    }

    [Fact]
    public async Task Anonymous_payment_mutation_is_denied_before_repository_access()
    {
        var handler = new PaymentCommandHandlers(new HttpContextAccessor(), null!);
        Assert.True((await handler.Handle(new MarkPaymentAsPaidCommand(), CancellationToken.None)).IsUnauthorized);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task Payment_lists_and_details_reject_stale_admin_claims(int roleId)
    {
        var handler = new PaymentQueryHandlers(null!, null!, PaymentTestActor.Context(42), PaymentTestActor.Repository(42, roleId));
        var ct = CancellationToken.None;
        Assert.True((await handler.Handle(new GetAllPaymentsQuery(), ct)).IsForbidden);
        Assert.True((await handler.Handle(new GetPaymentByIdQuery(), ct)).IsForbidden);
        Assert.True((await handler.Handle(new GetPaymentsByOrderIdQuery(), ct)).IsForbidden);
    }

    [Fact]
    public async Task Disabled_customer_cannot_request_or_verify_payment()
    {
        var accessor = PaymentTestActor.Context(42);
        var users = PaymentTestActor.Repository(42, 6, active: false);
        var request = new RequestPaymentCommandHandler(null!, null!, accessor, null!, null!, null!, users, null!, null!);
        var verify = new VerifyPaymentCommandHandler(null!, null!, null!, accessor, null!, null!, null!, users);
        Assert.True((await request.Handle(new RequestPaymentCommand(), CancellationToken.None)).IsUnauthorized);
        Assert.True((await verify.Handle(new VerifyPaymentCommand(), CancellationToken.None)).IsUnauthorized);
    }
}
