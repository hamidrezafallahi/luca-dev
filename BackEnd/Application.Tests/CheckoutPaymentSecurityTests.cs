using Application.Commands;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Common;
using Domain.Enums.Domain.Enums;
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


    private static readonly DateTimeOffset BoundCreated = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    private static Payment Bound(string environment = "live", string feePayer = "customer") =>
        Payment.CreateBound(12, 250000m, 4, 42, "Kartik", "store-1", environment, "luca-store-" + environment + "-12", feePayer);

    private static void RecordEvidence(Payment payment, string providerId = "provider-1", decimal payable = 252937m,
        decimal fee = 2500m, decimal adjustment = 437m, string merchant = "store-1", string environment = "live",
        string? externalOrder = null, decimal original = 250000m, string payer = "customer") =>
        payment.RecordBoundEvidence("Kartik", merchant, environment, externalOrder ?? "luca-store-" + environment + "-12",
            providerId, original, payable, fee, payer, adjustment, "https://panel.kartik.club/p/fixture",
            BoundCreated, BoundCreated.AddHours(48), 42);

    [Fact]
    public void Bound_attempt_has_immutable_identity_and_original_price_before_dispatch()
    {
        var payment = Bound();
        Assert.Equal(PaymentStatus.Unknown, payment.Status);
        Assert.Equal(Payment.AwaitingDispatch, payment.ReconciliationState);
        Assert.Equal("Kartik", payment.ProviderCode);
        Assert.Equal("store-1", payment.MerchantIdentity);
        Assert.Equal("live", payment.ProviderEnvironment);
        Assert.Equal("luca-store-live-12", payment.ExternalOrderId);
        Assert.Equal(250000m, payment.Amount);
        Assert.Null(payment.ProviderPaymentId);
        Assert.Null(payment.ActualPayableAmount);
        Assert.Throws<DomainException>(() => payment.BindGatewayAuthority("legacy", 42));
        Assert.Throws<DomainException>(() => payment.MarkAsPaid("fake", 42));
        Assert.Throws<DomainException>(() => payment.MarkAsFailed("fake", 42));
        Assert.Throws<DomainException>(() => payment.Cancel(42));
        Assert.Throws<DomainException>(() => payment.SetTransactionId("fake", 42));
        Assert.Throws<DomainException>(() => payment.SettleGatewayPayment("fake", "fake", 42));
    }

    [Fact]
    public void Provider_evidence_is_separate_from_settlement_and_identical_replay_is_safe()
    {
        var payment = Bound();
        RecordEvidence(payment);
        Assert.Equal(250000m, payment.Amount);
        Assert.Equal(252937m, payment.ActualPayableAmount);
        Assert.Equal(2500m, payment.ProviderFee);
        Assert.Equal(437m, payment.UniqueAmountAdjustment);
        Assert.Equal(BoundCreated.AddHours(48), payment.ProviderExpiresAt);
        Assert.Equal(PaymentStatus.Unknown, payment.Status);
        Assert.Equal(Payment.AwaitingVerification, payment.ReconciliationState);
        Assert.Null(payment.GatewayAuthority);
        Assert.Null(payment.ProviderVerifiedAt);
        var updated = payment.UpdatedAt;
        RecordEvidence(payment);
        Assert.Equal(updated, payment.UpdatedAt);
        Assert.Throws<DomainException>(() => RecordEvidence(payment, providerId: "provider-2"));
        Assert.Throws<DomainException>(() => RecordEvidence(payment, payable: 252938m, adjustment: 438m));
        payment.RequireBoundReview(42);
        RecordEvidence(payment);
        Assert.Equal(Payment.NeedsReview, payment.ReconciliationState);
        Assert.Equal(PaymentStatus.Unknown, payment.Status);
    }

    [Fact]
    public void Binding_and_amount_mismatches_never_record_evidence()
    {
        var payment = Bound();
        Assert.Throws<DomainException>(() => RecordEvidence(payment, merchant: "other-store"));
        Assert.Throws<DomainException>(() => RecordEvidence(payment, environment: "test"));
        Assert.Throws<DomainException>(() => RecordEvidence(payment, externalOrder: "other-order"));
        Assert.Throws<DomainException>(() => RecordEvidence(payment, original: 250001m));
        Assert.Throws<DomainException>(() => RecordEvidence(payment, payable: 252938m));
        Assert.Throws<DomainException>(() => RecordEvidence(payment, fee: -1m));
        Assert.Throws<DomainException>(() => RecordEvidence(payment, payer: "merchant"));
        Assert.Null(payment.ProviderPaymentId);
        Assert.Equal(Payment.AwaitingDispatch, payment.ReconciliationState);

        var sandbox = Bound("test");
        Assert.Throws<DomainException>(() => RecordEvidence(sandbox, environment: "test"));
        RecordEvidence(sandbox, payable: 250437m, fee: 0m, environment: "test");
        Assert.Equal(0m, sandbox.ProviderFee);
        var merchant = Bound(feePayer: "merchant");
        RecordEvidence(merchant, payable: 250437m, payer: "merchant");
        Assert.Equal(250437m, merchant.ActualPayableAmount);
    }

    [Fact]
    public void Historical_payment_remains_unbound_and_legacy_behavior_is_preserved()
    {
        var payment = Payment.Create(12, 250000m, 4, 42);
        Assert.Null(payment.ProviderCode);
        Assert.Null(payment.ReconciliationState);
        payment.MarkDispatchUnknown(42);
        payment.BindGatewayAuthority("old-authority", 42);
        payment.SettleGatewayPayment("old-authority", "old-reference", 42);
        Assert.Equal(PaymentStatus.Success, payment.Status);
        Assert.Equal("old-reference", payment.GatewayReference);
        Assert.Null(payment.ProviderPaymentId);
        Assert.Null(payment.ActualPayableAmount);
    }

    [Fact]
    public void Bound_dispatch_claim_is_one_way_and_sandbox_cannot_claim_live_dispatch()
    {
        var p = Bound();
        p.ClaimBoundDispatch(42);
        Assert.Equal(Payment.DispatchClaimed, p.ReconciliationState);
        Assert.Throws<DomainException>(() => p.ClaimBoundDispatch(42));
        RecordEvidence(p);
        Assert.Equal(Payment.AwaitingVerification, p.ReconciliationState);
        Assert.Throws<DomainException>(() => p.ClaimBoundDispatch(42));
        Assert.Throws<DomainException>(() => Bound("test").ClaimBoundDispatch(42));
    }

    [Theory]
    [InlineData("live", "auto", false, true, true)]
    [InlineData("live", "merchant", false, true, false)]
    [InlineData("live", "unknown", false, true, false)]
    [InlineData("live", "auto", true, true, false)]
    [InlineData("live", "auto", false, false, false)]
    [InlineData("test", "test", false, true, false)]
    public void Settlement_requires_verified_automatic_live_evidence_within_expiry(
        string mode, string source, bool late, bool verified, bool succeeds)
    {
        var p = Bound(mode);
        RecordEvidence(p, environment: mode, payable: mode == "test" ? 250437m : 252937m,
            fee: mode == "test" ? 0m : 2500m);
        var paidAt = BoundCreated.AddHours(late ? 49 : 1);
        p.RecordBoundConfirmation("provider-1", paidAt, verified ? paidAt.AddMinutes(1) : null, source, 42);
        if (!succeeds)
        {
            Assert.Throws<DomainException>(() => p.SettleBoundPayment("provider-1", 42));
            Assert.Equal(PaymentStatus.Unknown, p.Status);
            return;
        }
        Assert.Throws<DomainException>(() => p.SettleBoundPayment("wrong-id", 42));
        p.SettleBoundPayment("provider-1", 42);
        Assert.Equal(PaymentStatus.Success, p.Status);
        Assert.Equal(Payment.Settled, p.ReconciliationState);
        Assert.Equal("provider-1", p.TransactionId);
        Assert.Throws<DomainException>(() => p.SettleBoundPayment("provider-1", 42));
    }

    [Fact]
    public void Conflicting_confirmation_cannot_overwrite_manual_evidence()
    {
        var p = Bound();
        RecordEvidence(p);
        var paid = BoundCreated.AddMinutes(5);
        p.RecordBoundConfirmation("provider-1", paid, null, "merchant", 42);
        Assert.Throws<DomainException>(() => p.RecordBoundConfirmation("provider-1", paid, paid.AddSeconds(1), "auto", 42));
        Assert.Equal("merchant", p.ConfirmationSource);
        Assert.Null(p.ProviderVerifiedAt);
    }

    [Fact]
    public void Reservation_release_requires_expiry_and_never_reopens_after_late_deposit()
    {
        var p = Bound();
        RecordEvidence(p);
        Assert.Throws<DomainException>(() => p.ReleaseBoundReservation("provider-1", BoundCreated.AddHours(47), 0));
        Assert.Throws<DomainException>(() => p.ReleaseBoundReservation("other-id", BoundCreated.AddHours(49), 0));
        p.ReleaseBoundReservation("provider-1", BoundCreated.AddHours(49), 0);
        Assert.Equal(PaymentStatus.Cancelled, p.Status);
        Assert.Equal(Payment.ReservationReleased, p.ReconciliationState);
        Assert.Throws<DomainException>(() => p.ReleaseBoundReservation("provider-1", BoundCreated.AddHours(49), 0));
        p.RecordLateBoundConfirmation("provider-1", BoundCreated.AddHours(50), null, "merchant", 0);
        Assert.Equal(Payment.LatePaymentReview, p.ReconciliationState);
        Assert.Equal(PaymentStatus.Cancelled, p.Status);
        Assert.Throws<DomainException>(() => p.SettleBoundPayment("provider-1", 0));
    }

    [Fact]
    public void Reservation_with_confirmation_evidence_or_sandbox_is_not_released()
    {
        var p = Bound();
        RecordEvidence(p);
        p.RecordBoundConfirmation("provider-1", BoundCreated.AddHours(1), null, "merchant", 0);
        Assert.Throws<DomainException>(() => p.ReleaseBoundReservation("provider-1", BoundCreated.AddHours(49), 0));
        var sandbox = Bound("test");
        RecordEvidence(sandbox, environment: "test", payable: 250437m, fee: 0m);
        Assert.Throws<DomainException>(() => sandbox.ReleaseBoundReservation("provider-1", BoundCreated.AddHours(49), 0));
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
