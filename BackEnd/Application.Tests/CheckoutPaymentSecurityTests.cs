using Application.Commands;
using Application.Common;
using Application.Common.Interfaces;
using Application.Dtos;
using Infrastructure.Services.payment;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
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
        var request = new RequestPaymentCommandHandler(null!, null!, accessor, null!, null!, users, null!, null!);
        var verify = new VerifyPaymentCommandHandler(null!, null!, null!, accessor, null!, null!, null!, users);
        Assert.True((await request.Handle(new RequestPaymentCommand(), CancellationToken.None)).IsUnauthorized);
        Assert.True((await verify.Handle(new VerifyPaymentCommand(), CancellationToken.None)).IsUnauthorized);
    }
    private static ZarinpalPaymentGateway Gateway(HttpClient http, string? merchantId, string callback) =>
        new(http, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Zarinpal:MerchantId"] = merchantId,
            ["Zarinpal:CallbackUrl"] = callback
        }).Build(), NullLogger<ZarinpalPaymentGateway>.Instance);

    [Fact]
    public void Provider_resolution_rejects_unregistered_and_unbound_codes_without_fallback()
    {
        using var http = new HttpClient(new NoNetworkHandler());
        var bank = Gateway(http, "test-merchant", "https://shop.example.test/payment");
        var future = new UnboundGateway();
        var resolver = new PaymentProviderResolver([bank, future]);
        Assert.Same(bank, resolver.ResolveForNewPayment("Zarinpal"));
        Assert.Null(resolver.ResolveForNewPayment("PayPal"));
        Assert.Null(resolver.ResolveForNewPayment("Zarinpal_Sandbox"));
        Assert.Null(resolver.ResolveForNewPayment("zarinpal"));
        Assert.Same(future, resolver.FindRegistered("Kartik"));
        Assert.Null(resolver.ResolveForNewPayment("Kartik")); // PAY-03 binding gate
        Assert.Equal("Zarinpal", Assert.Single(resolver.AvailableMethodCodes()));
        Assert.Same(bank, resolver.ResolveLegacy());
        Assert.Throws<ArgumentException>(() => new PaymentProviderResolver([bank, bank]));
    }

    [Theory]
    [InlineData(null, "https://shop.example.test/payment")]
    [InlineData("", "https://shop.example.test/payment")]
    [InlineData("test-merchant", "http://shop.example.test/payment")]
    [InlineData("test-merchant", "https://shop.example.test/payment?orderId=9")]
    [InlineData("test-merchant", "https://shop.example.test/payment#bad")]
    [InlineData("test-merchant", "https://user@shop.example.test/payment")]
    public void Invalid_settings_disable_new_dispatch_but_keep_legacy_adapter(string? merchant, string callback)
    {
        using var http = new HttpClient(new NoNetworkHandler());
        var bank = Gateway(http, merchant, callback);
        var resolver = new PaymentProviderResolver([bank]);
        Assert.Null(resolver.ResolveForNewPayment("Zarinpal"));
        Assert.Empty(resolver.AvailableMethodCodes());
        Assert.Same(bank, resolver.ResolveLegacy());
    }

    [Fact]
    public void Legacy_adapter_constructs_only_its_trusted_redirect_and_callback()
    {
        using var http = new HttpClient(new NoNetworkHandler());
        var bank = Gateway(http, "test-merchant", "https://shop.example.test/payment?locale=fa");
        Assert.Equal("https://www.zarinpal.com/pg/StartPay/A_123", bank.GetPaymentUrl("A_123"));
        Assert.Null(bank.GetPaymentUrl("https://evil.example/"));
        Assert.Null(bank.GetPaymentUrl("../escape"));
        Assert.Null(bank.GetPaymentUrl("a?x=1"));
        Assert.Equal("https://shop.example.test/payment?locale=fa&orderId=12", bank.CreateCallbackUrl(12));
        Assert.False(bank.ShouldVerifyCallback("NOK"));
        Assert.True(bank.ShouldVerifyCallback("ok"));
        Assert.False(bank.SupportsAmount(12.5m));
    }

    private sealed class NoNetworkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new InvalidOperationException("No network calls in provider foundation tests.");
    }

    private sealed class UnboundGateway : IPaymentGateway
    {
        public string Code => "Kartik";
        public bool CanStart => true;
        public bool SupportsAmount(decimal amount) => true;
        public string? CreateCallbackUrl(int orderId) => throw new NotSupportedException();
        public string? GetPaymentUrl(string providerPaymentId) => throw new NotSupportedException();
        public bool ShouldVerifyCallback(string status) => throw new NotSupportedException();
        public Task<PaymentRequestResult> RequestPaymentAsync(decimal amount, string callbackUrl, string description) =>
            throw new NotSupportedException();
        public Task<PaymentVerifyResult> VerifyPaymentAsync(string authority, decimal amount) =>
            throw new NotSupportedException();
    }
}
