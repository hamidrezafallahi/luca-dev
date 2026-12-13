using Application.Common.Interfaces;
using Infrastructure.Services.payment;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using Xunit;

namespace Application.Tests;

public sealed class KartikPaymentGatewayTests
{
    private const string Store = "0192f39f-1a2b-7c3d-8e4f-5a6b7c8d9e0f";
    private const string Id = "0192f3a1-6b7c-7d8e-9f01-23456789abcd";
    private const string Secret = "whsec_fixture_only";
    private const string Url = "https://panel.kartik.club/p/Ab3dE5fG7hJ9";
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-24T08:19:03.210Z");
    private static string Order(bool test = true) => "luca-fixture-" + (test ? "test" : "live") + "-42";
    private static PaymentProviderBinding Binding(bool test = true) => new(Store, test ? "test" : "live", Order(test));
    private static BoundPaymentEvidence Evidence(bool test = true, string payer = "merchant") =>
        new(Binding(test), Id, 250000m, 250437m + (!test && payer == "customer" ? 2500m : 0m),
            test ? 0m : 2500m, payer, 437m);

    private static object Payment(bool test = true, string status = "pending", string? source = null,
        bool verified = false, string? order = null, long original = 250000, string url = Url, string payer = "merchant")
    {
        var payable = original + 437 + (!test && payer == "customer" ? 2500 : 0);
        return new
        {
            id = Id, orderId = order ?? Order(test), status, priceToman = original,
            amountToman = payable, amountRial = payable * 10, feeToman = test ? 0 : 2500,
            feePayer = payer, payUrl = url, createdAt = "2026-10-24T08:15:30.120Z",
            expiresAt = "2026-10-26T08:15:30.120Z",
            paidAt = status == "paid" ? "2026-10-24T08:19:02.450Z" : null,
            verifiedAt = verified ? "2026-10-24T08:19:09.870Z" : null,
            confirmedBy = source, test
        };
    }

    private static HttpResponseMessage Json(object body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Me(bool test = true, string store = Store, bool ready = true) =>
        Json(new { store = new { id = store }, key = new { mode = test ? "test" : "live" }, canCreatePayments = ready });

    private static KartikPaymentGateway Gateway(HttpClient http, bool test = true, string? key = null,
        string payer = "merchant", bool releaseApproved = false) =>
        new(http, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Kartik:ApiKey"] = key ?? (test ? "kartik_test_fixture" : "kartik_live_fixture"),
            ["Kartik:Environment"] = test ? "test" : "live", ["Kartik:StoreId"] = Store,
            ["Kartik:OrderNamespace"] = "fixture", ["Kartik:CallbackUrl"] = "https://shop.example.test/payment",
            ["Kartik:WebhookSecret"] = Secret, ["Kartik:FeePayer"] = payer,
            ["Kartik:ReleaseApproved"] = releaseApproved ? "true" : "false"
        }).Build());

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public void Storefront_release_requires_live_mode_and_explicit_deployment_approval(bool test, bool approved, bool available)
    {
        using var script = new Script();
        using var http = new HttpClient(script);
        var gateway = Gateway(http, test, releaseApproved: approved);
        var resolver = new PaymentProviderResolver([gateway]);
        Assert.Equal(available, resolver.ResolveForNewPayment("Kartik") != null);
        Assert.Same(gateway, resolver.FindRegistered("Kartik"));
        script.Complete();
    }

    [Theory]
    [InlineData("ApiKey", "")]
    [InlineData("ApiKey", "kartik_test_fixture")]
    [InlineData("WebhookSecret", "")]
    [InlineData("WebhookSecret", "invalid")]
    [InlineData("StoreId", "00000000-0000-0000-0000-000000000000")]
    [InlineData("StoreId", "0192F39F-1A2B-7C3D-8E4F-5A6B7C8D9E0F")]
    [InlineData("OrderNamespace", "")]
    [InlineData("OrderNamespace", "invalid/namespace")]
    [InlineData("CallbackUrl", "http://shop.example.test/payment")]
    [InlineData("CallbackUrl", "https://shop.example.test/payment?paymentId=forged")]
    [InlineData("FeePayer", "invalid")]
    [InlineData("Environment", "staging")]
    public void Approved_release_still_requires_complete_valid_configuration(string field, string value)
    {
        using var script = new Script();
        using var http = new HttpClient(script);
        var values = new Dictionary<string, string?>
        {
            ["Kartik:ApiKey"] = "kartik_live_fixture", ["Kartik:Environment"] = "live",
            ["Kartik:StoreId"] = Store, ["Kartik:OrderNamespace"] = "fixture",
            ["Kartik:CallbackUrl"] = "https://shop.example.test/fa/payment",
            ["Kartik:WebhookSecret"] = Secret, ["Kartik:FeePayer"] = "merchant",
            ["Kartik:ReleaseApproved"] = "true"
        };
        values["Kartik:" + field] = value;
        var gateway = new KartikPaymentGateway(http, new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        Assert.False(gateway.CanStart);
        Assert.Null(new PaymentProviderResolver([gateway]).ResolveForNewPayment("Kartik"));
        script.Complete();
    }

    private sealed class Script(params Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] steps)
        : HttpMessageHandler
    {
        private int _index;
        public List<string> Calls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https", request.RequestUri!.Scheme);
            Assert.Equal("panel.kartik.club", request.RequestUri.Host);
            Assert.StartsWith("/api/web/v1/", request.RequestUri.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.StartsWith("kartik_", request.Headers.Authorization?.Parameter);
            Calls.Add(request.Method.Method + " " + request.RequestUri.PathAndQuery);
            Assert.True(_index < steps.Length, "Unexpected request");
            return steps[_index++](request, ct);
        }
        public void Complete() => Assert.Equal(steps.Length, _index);
    }

    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Reply(
        string method, string path, Func<HttpResponseMessage> reply) =>
        (req, _) =>
        {
            Assert.Equal(method, req.Method.Method);
            Assert.Equal("/api/web/v1/" + path, req.RequestUri!.PathAndQuery);
            return Task.FromResult(reply());
        };

    [Fact]
    public async Task Create_sends_original_amount_and_stable_order_id_and_keeps_fees_separate()
    {
        using var script = new Script(Reply("GET", "me", () => Me(false)),
            async (req, ct) =>
            {
                Assert.Equal(HttpMethod.Post, req.Method);
                Assert.EndsWith("/payments", req.RequestUri!.AbsolutePath);
                using var body = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
                Assert.Equal(250000, body.RootElement.GetProperty("amountToman").GetInt64());
                Assert.Equal(Order(false), body.RootElement.GetProperty("orderId").GetString());
                Assert.Equal("customer", body.RootElement.GetProperty("feePayer").GetString());
                Assert.False(body.RootElement.TryGetProperty("customer", out _));
                return Json(new { payment = Payment(false, payer: "customer") }, HttpStatusCode.Created);
            });
        using var http = new HttpClient(script);
        var gateway = Gateway(http, false, payer: "customer");
        Assert.Equal(Order(false), gateway.ExternalOrderId(42));
        var result = await gateway.CreatePaymentAsync(new(Binding(false), 250000, "Order 42"), default);
        Assert.Equal(Evidence(false, "customer"), result.Evidence);
        Assert.Equal(ProviderPaymentState.Pending, result.State);
        Assert.Equal(Url, result.PaymentUrl);
        Assert.Equal(TimeSpan.FromHours(48), result.ExpiresAt - result.CreatedAt);
        script.Complete();
    }

    [Fact]
    public async Task Lost_create_response_recovers_by_order_without_another_post()
    {
        using var script = new Script(Reply("GET", "me", () => Me()),
            (_, _) => throw new HttpRequestException("synthetic transport loss"),
            Reply("GET", "me", () => Me()),
            Reply("GET", "payments?orderId=" + Order(), () => Json(new { payments = new[] { Payment() }, nextBefore = (string?)null })));
        using var http = new HttpClient(script);
        var result = await Gateway(http).CreatePaymentAsync(new(Binding(), 250000, null), default);
        Assert.Equal(Evidence(), result.Evidence);
        Assert.Single(script.Calls.Where(c => c.StartsWith("POST ")));
        script.Complete();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Ambiguous_create_does_not_dispatch_again(bool multiple)
    {
        var rows = multiple ? new[] { Payment(), Payment() } : Array.Empty<object>();
        using var script = new Script(Reply("GET", "me", () => Me()),
            (_, _) => throw new HttpRequestException(),
            Reply("GET", "me", () => Me()),
            Reply("GET", "payments?orderId=" + Order(), () => Json(new { payments = rows, nextBefore = (string?)null })));
        using var http = new HttpClient(script);
        await Assert.ThrowsAsync<PaymentProviderException>(() => Gateway(http).CreatePaymentAsync(new(Binding(), 250000, null), default));
        Assert.Single(script.Calls.Where(c => c.StartsWith("POST ")));
        script.Complete();
    }

    [Theory]
    [InlineData("auto", false, false)]
    [InlineData("auto", true, false)]
    [InlineData("merchant", true, true)]
    [InlineData(null, false, true)]
    public async Task Verify_checks_original_price_and_preserves_already_verified_and_confirmation_source(
        string? source, bool already, bool review)
    {
        using var script = new Script(Reply("GET", "me", () => Me(false)),
            async (req, ct) =>
            {
                Assert.Equal(HttpMethod.Post, req.Method);
                Assert.EndsWith("/payments/" + Id + "/verify", req.RequestUri!.AbsolutePath);
                using var body = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
                Assert.Equal(250000, body.RootElement.GetProperty("amountToman").GetInt64());
                Assert.Equal(Order(false), body.RootElement.GetProperty("orderId").GetString());
                return Json(new { verified = true, alreadyVerified = already, payment = Payment(false, "paid", source, true) });
            });
        using var http = new HttpClient(script);
        var result = await Gateway(http, false).VerifyBoundPaymentAsync(Evidence(false), default);
        Assert.True(result.Verified);
        Assert.Equal(already, result.AlreadyVerified);
        Assert.Equal(review, result.RequiresReconciliation);
        script.Complete();
    }

    [Theory]
    [InlineData("amount")]
    [InlineData("order")]
    [InlineData("mode")]
    [InlineData("redirect")]
    public async Task Verify_rejects_mismatched_evidence(string mismatch)
    {
        var payment = mismatch switch
        {
            "amount" => Payment(false, "paid", "auto", true, original: 260000),
            "order" => Payment(false, "paid", "auto", true, order: "luca-fixture-live-43"),
            "mode" => Payment(true, "paid", "test", true),
            _ => Payment(false, "paid", "auto", true, url: "https://panel.kartik.club.evil.test/p/abc")
        };
        using var script = new Script(Reply("GET", "me", () => Me(false)),
            Reply("POST", "payments/" + Id + "/verify", () => Json(new { verified = true, alreadyVerified = false, payment })));
        using var http = new HttpClient(script);
        await Assert.ThrowsAsync<PaymentProviderException>(() => Gateway(http, false).VerifyBoundPaymentAsync(Evidence(false), default));
        script.Complete();
    }

    [Fact]
    public async Task Status_cancel_and_sandbox_are_separate_capabilities()
    {
        using var script = new Script(Reply("GET", "me", () => Me()),
            Reply("GET", "payments/" + Id, () => Json(new { payment = Payment() })),
            Reply("GET", "me", () => Me()),
            Reply("GET", "payments/" + Id, () => Json(new { payment = Payment() })),
            Reply("POST", "payments/" + Id + "/cancel", () => Json(new { payment = Payment(status: "canceled") })),
            Reply("GET", "me", () => Me()),
            Reply("GET", "payments/" + Id, () => Json(new { payment = Payment() })),
            Reply("POST", "payments/" + Id + "/simulate", () => Json(new { payment = Payment(status: "paid", source: "test") })));
        using var http = new HttpClient(script);
        var gateway = Gateway(http);
        Assert.Equal(ProviderPaymentState.Pending, (await gateway.GetPaymentStatusAsync(Id, default)).State);
        Assert.Equal(ProviderPaymentState.Cancelled, (await gateway.CancelPaymentAsync(Id, default)).State);
        Assert.Equal("test", (await gateway.SimulateAsync(Id, "paid", default)).ConfirmationSource);
        script.Complete();
    }

    [Fact]
    public async Task Live_simulation_unbound_dispatch_and_wrong_environment_never_send_http()
    {
        using var script = new Script();
        using var http = new HttpClient(script);
        var live = Gateway(http, false);
        var wrong = Gateway(http, true, "kartik_live_fixture");
        Assert.False(wrong.CanStart);
        Assert.Null(new PaymentProviderResolver([live]).ResolveForNewPayment("Kartik"));
        Assert.False((await live.RequestPaymentAsync(250000, "", "")).IsSuccess);
        Assert.False((await live.VerifyPaymentAsync(Id, 250000)).IsSuccess);
        await Assert.ThrowsAsync<PaymentProviderException>(() => live.SimulateAsync(Id, "paid", default));
        await Assert.ThrowsAsync<PaymentProviderException>(() => wrong.CheckConnectionAsync(default));
        script.Complete();
    }

    [Fact]
    public async Task Health_rejects_wrong_store_before_create()
    {
        using var script = new Script(Reply("GET", "me", () => Me(store: Id)));
        using var http = new HttpClient(script);
        await Assert.ThrowsAsync<PaymentProviderException>(() => Gateway(http).CreatePaymentAsync(new(Binding(), 250000, null), default));
        script.Complete();
    }

    [Theory]
    [InlineData("http://panel.kartik.club/p/token")]
    [InlineData("https://panel.kartik.club.evil.test/p/token")]
    [InlineData("https://panel.kartik.club:444/p/token")]
    [InlineData("https://user@panel.kartik.club/p/token")]
    [InlineData("https://panel.kartik.club/p/token?next=evil")]
    [InlineData("https://panel.kartik.club/p/../token")]
    [InlineData("https://panel.kartik.club/p/%41")]
    public void Hosted_payment_url_rejects_untrusted_origins_and_paths(string value) =>
        Assert.False(KartikPaymentGateway.IsTrustedPaymentUrl(value));

    private static Dictionary<string, string> Sign(byte[] body, long stamp)
    {
        var payload = Encoding.ASCII.GetBytes(stamp.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".").Concat(body).ToArray();
        var digest = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), payload));
        return new() { ["Kartik-Signature"] = "t=" + stamp + ",v1=" + digest };
    }

    [Fact]
    public void Webhook_checks_raw_body_signature_timestamp_and_mode_without_settling()
    {
        using var script = new Script();
        using var http = new HttpClient(script);
        var gateway = Gateway(http);
        var body = JsonSerializer.SerializeToUtf8Bytes(new { id = "evt_fixture", type = "payment.paid",
            createdAt = "2026-10-24T08:19:03.210Z", test = true,
            data = new { payment = Payment(status: "paid", source: "test") } });
        var header = Sign(body, Now.ToUnixTimeSeconds());
        var result = gateway.AuthenticateWebhook(body, header, Now);
        Assert.Equal(Id, result?.ProviderPaymentId);
        Assert.Equal("evt_fixture", result?.EventId);
        Assert.Equal(Store, result?.MerchantIdentity);
        Assert.Equal(Order(), result?.ExternalOrderId);
        Assert.True(result!.IsTest);
        Assert.Null(gateway.AuthenticateWebhook(body.Concat(new byte[] { 32 }).ToArray(), header, Now));
        Assert.Null(gateway.AuthenticateWebhook(body, header, Now.AddSeconds(301)));
        Assert.Null(Gateway(http, false).AuthenticateWebhook(body, header, Now));
        script.Complete();
    }

    [Fact]
    public async Task Webhook_endpoint_rejects_unsigned_and_oversized_requests_without_inbox()
    {
        using var script = new Script();
        using var http = new HttpClient(script);
        var controller = new WebApi.Controllers.PaymentWebhooksController(
            new PaymentProviderResolver([Gateway(http)]), null!)
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext()
            }
        };
        Assert.IsType<Microsoft.AspNetCore.Mvc.UnauthorizedResult>(await controller.Kartik(default));
        controller.Request.ContentLength = 1024 * 1024 + 1;
        var oversized = Assert.IsType<Microsoft.AspNetCore.Mvc.StatusCodeResult>(await controller.Kartik(default));
        Assert.Equal(413, oversized.StatusCode);
        script.Complete();
    }

    [Fact]
    public void Official_signature_example_authenticates_ping()
    {
        using var script = new Script();
        using var http = new HttpClient(script);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Kartik:ApiKey"] = "kartik_test_fixture", ["Kartik:Environment"] = "test",
            ["Kartik:StoreId"] = Store, ["Kartik:OrderNamespace"] = "fixture",
            ["Kartik:WebhookSecret"] = "whsec_docs_example_secret"
        }).Build();
        var body = Encoding.UTF8.GetBytes("{\"id\":\"evt_docs_example\",\"type\":\"ping\",\"createdAt\":\"2026-10-24T08:19:03.000Z\",\"test\":true,\"data\":{}}");
        var headers = new Dictionary<string, string> { ["Kartik-Signature"] =
            "t=1792829943,v1=a3316322275be345d04e41d14f6ba9a8d39b76b4a345fee75501ec5a6ceb001b" };
        var notice = new KartikPaymentGateway(http, config).AuthenticateWebhook(body, headers,
            DateTimeOffset.FromUnixTimeSeconds(1792829943));
        Assert.Equal("ping", notice?.EventType);
        Assert.Null(notice!.ProviderPaymentId);
    }
}
