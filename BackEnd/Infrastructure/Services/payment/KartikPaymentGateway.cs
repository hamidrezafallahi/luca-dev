using Application.Common.Interfaces;
using Application.Dtos;
using Microsoft.Extensions.Configuration;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Infrastructure.Services.payment;

public sealed class KartikPaymentGateway : IPaymentGateway, IBoundPaymentGateway,
    IPaymentStatusGateway, IPaymentCancellationGateway, IPaymentWebhookGateway,
    IPaymentProviderHealthGateway, IPaymentSandboxGateway, IPaymentStorefrontRelease
{
    public const string ProviderCode = "Kartik";
    private const string ApiRoot = "https://panel.kartik.club/api/web/v1/";
    private readonly HttpClient _http;
    private readonly string _key, _secret, _mode, _store, _namespace, _callback, _feePayer;

    public KartikPaymentGateway(HttpClient http, IConfiguration config)
    {
        _http = http;
        _key = config["Kartik:ApiKey"] ?? "";
        _secret = config["Kartik:WebhookSecret"] ?? "";
        _mode = config["Kartik:Environment"] ?? "";
        _store = config["Kartik:StoreId"] ?? "";
        _namespace = config["Kartik:OrderNamespace"] ?? "";
        _callback = config["Kartik:CallbackUrl"] ?? "";
        _feePayer = config["Kartik:FeePayer"] ?? "merchant";
        ReleaseApproved = string.Equals(config["Kartik:ReleaseApproved"], "true", StringComparison.OrdinalIgnoreCase);
    }

    public string Code => ProviderCode;
    public bool ReleaseApproved { get; }
    public string Environment => _mode is "live" or "test" ? _mode : "unconfigured";
    private bool IsTest => _mode == "test";
    private bool CredentialsValid => (_mode is "test" or "live") &&
        _key.StartsWith("kartik_" + _mode + "_", StringComparison.Ordinal) &&
        _key.Length > ("kartik_" + _mode + "_").Length && _key.Length <= 512 &&
        _key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') &&
        Guid.TryParseExact(_store, "D", out var storeId) && storeId != Guid.Empty &&
        _store == storeId.ToString("D") &&
        _namespace.Length is >= 1 and <= 48 &&
        _namespace.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    public bool CanStart => CredentialsValid && CallbackValid() && (_feePayer is "merchant" or "customer") &&
        _secret.StartsWith("whsec_", StringComparison.Ordinal) && _secret.Length > 6 && _secret.Length <= 512;
    public bool SupportsAmount(decimal amount) => amount >= 1000m && amount <= 100000000m && amount == decimal.Truncate(amount);
    public string? CreateCallbackUrl(int orderId) => orderId > 0 && CallbackValid() ? _callback : null;
    // Kartik's URL contains an opaque token, not the UUID. Never reconstruct it from the ID.
    public string? GetPaymentUrl(string providerPaymentId) => null;
    public bool ShouldVerifyCallback(string status) => status is "paid" or "expired" or "canceled";

    // Deliberately fail closed for the old unbound Application contract.
    public Task<PaymentRequestResult> RequestPaymentAsync(decimal amount, string callbackUrl, string description) =>
        Task.FromResult(new PaymentRequestResult { IsSuccess = false, ErrorMessage = "Provider binding required." });
    public Task<PaymentVerifyResult> VerifyPaymentAsync(string authority, decimal amount) =>
        Task.FromResult(new PaymentVerifyResult { IsSuccess = false, ErrorMessage = "Provider binding required." });

    public string ConfiguredFeePayer => _feePayer;
    public PaymentProviderBinding PrepareBinding(int orderId) => new(_store, _mode, ExternalOrderId(orderId));

    public string ExternalOrderId(int orderId)
    {
        if (!CredentialsValid || orderId <= 0) throw Error("INVALID_ORDER_ID");
        return "luca-" + _namespace + "-" + _mode + "-" + orderId.ToString(CultureInfo.InvariantCulture);
    }

    private bool ValidOrder(string? order)
    {
        if (order == null || order.Length > 100) return false;
        var prefix = "luca-" + _namespace + "-" + _mode + "-";
        return order.StartsWith(prefix, StringComparison.Ordinal) &&
            int.TryParse(order.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id) &&
            id > 0 && order == ExternalOrderId(id);
    }

    private bool CallbackValid()
    {
        if (_callback.Length > 500 || !Uri.TryCreate(_callback, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0) return false;
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
        return !query.Keys.Any(k => k.Equals("paymentId", StringComparison.OrdinalIgnoreCase) ||
            k.Equals("orderId", StringComparison.OrdinalIgnoreCase) || k.Equals("status", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsTrustedPaymentUrl(string? value)
    {
        if (value == null || value.Length > 500 || !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || !uri.IdnHost.Equals("panel.kartik.club", StringComparison.OrdinalIgnoreCase) ||
            uri.Port != 443 || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !uri.AbsolutePath.StartsWith("/p/", StringComparison.Ordinal)) return false;
        // Reject normalization, escapes, nested paths and non-token characters.
        var token = uri.AbsolutePath[3..];
        return token.Length is >= 1 and <= 200 && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
            value == "https://panel.kartik.club/p/" + token;
    }

    private static PaymentProviderException Error(string code) => new(code);
    private void CheckBinding(PaymentProviderBinding binding)
    {
        if (!CredentialsValid || binding.StoreId != _store || binding.Environment != _mode ||
            !ValidOrder(binding.ExternalOrderId)) throw Error("BINDING_MISMATCH");
    }
    private static string Id(string value) => Guid.TryParseExact(value, "D", out var id)
        && id != Guid.Empty && value == id.ToString("D") ? value : throw Error("INVALID_PAYMENT_ID");

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        if (!CredentialsValid) throw Error("INVALID_CONFIGURATION");
        using var request = new HttpRequestMessage(method, ApiRoot + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body != null) request.Content = JsonContent.Create(body);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                // HTTP status alone is not evidence that a create did not happen.
                throw Error(response.StatusCode == HttpStatusCode.Conflict ? "PROVIDER_CONFLICT" :
                    response.StatusCode == HttpStatusCode.NotFound ? "PROVIDER_NOT_FOUND" : "PROVIDER_HTTP_ERROR");
            }
            if (response.Content.Headers.ContentLength > 1024 * 1024) throw Error("INVALID_RESPONSE");
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk.AsMemory(), timeout.Token)) > 0)
            {
                if (buffer.Length + read > 1024 * 1024) throw Error("INVALID_RESPONSE");
                buffer.Write(chunk, 0, read);
            }
            using var doc = JsonDocument.Parse(buffer.ToArray());
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw Error("INVALID_RESPONSE");
            return doc.RootElement.Clone();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Error("PROVIDER_TIMEOUT"); }
        catch (HttpRequestException) { throw Error("PROVIDER_UNREACHABLE"); }
        catch (IOException) { throw Error("PROVIDER_UNREACHABLE"); }
        catch (JsonException) { throw Error("INVALID_RESPONSE"); }
    }

    private static JsonElement Field(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var value)) throw Error("INVALID_RESPONSE");
        return value;
    }
    private static string Text(JsonElement obj, string name) =>
        Field(obj, name) is var value && value.ValueKind == JsonValueKind.String
            ? value.GetString()! : throw Error("INVALID_RESPONSE");
    private static string? NullableText(JsonElement obj, string name)
    {
        var value = Field(obj, name);
        return value.ValueKind == JsonValueKind.Null ? null :
            value.ValueKind == JsonValueKind.String ? value.GetString() : throw Error("INVALID_RESPONSE");
    }
    private static long Number(JsonElement obj, string name) =>
        Field(obj, name) is var value && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number : throw Error("INVALID_RESPONSE");
    private static bool Flag(JsonElement obj, string name) =>
        Field(obj, name).ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw Error("INVALID_RESPONSE") };
    private static DateTimeOffset? Date(JsonElement obj, string name, bool nullable = false)
    {
        var value = Field(obj, name);
        if (nullable && value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.String && value.TryGetDateTimeOffset(out var date) && date.Offset == TimeSpan.Zero && date.Ticks % 10 == 0
            ? date : throw Error("INVALID_RESPONSE");
    }

    private BoundPaymentObservation Parse(JsonElement payment)
    {
        var id = Id(Text(payment, "id"));
        var order = Text(payment, "orderId");
        var test = Flag(payment, "test");
        if (!ValidOrder(order) || test != IsTest) throw Error("BINDING_MISMATCH");
        var state = Text(payment, "status") switch
        {
            "pending" => ProviderPaymentState.Pending, "paid" => ProviderPaymentState.Confirmed,
            "expired" => ProviderPaymentState.Expired, "canceled" => ProviderPaymentState.Cancelled,
            _ => throw Error("INVALID_RESPONSE")
        };
        var original = Number(payment, "priceToman");
        var payable = Number(payment, "amountToman");
        var rial = Number(payment, "amountRial");
        var fee = Number(payment, "feeToman");
        var payer = Text(payment, "feePayer");
        if (!SupportsAmount(original) || payable <= 0 || payable > int.MaxValue ||
            rial != payable * 10L || fee < 0 || fee > int.MaxValue ||
            (payer is not ("merchant" or "customer")) || (test && fee != 0)) throw Error("AMOUNT_MISMATCH");
        var adjustment = payable - original - (payer == "customer" ? fee : 0L);
        if (adjustment <= 0) throw Error("AMOUNT_MISMATCH");
        var url = Text(payment, "payUrl");
        if (!IsTrustedPaymentUrl(url)) throw Error("UNTRUSTED_PAYMENT_URL");
        var created = Date(payment, "createdAt")!.Value;
        var expiry = Date(payment, "expiresAt")!.Value;
        var paid = Date(payment, "paidAt", true);
        var verified = Date(payment, "verifiedAt", true);
        var source = NullableText(payment, "confirmedBy");
        if (expiry <= created || (state == ProviderPaymentState.Confirmed && paid == null) ||
            (state != ProviderPaymentState.Confirmed && (paid != null || verified != null || source != null)) ||
            (paid != null && paid < created) || (verified != null && (paid == null || verified < paid)))
            throw Error("INVALID_RESPONSE");
        return new BoundPaymentObservation(
            new BoundPaymentEvidence(new PaymentProviderBinding(_store, _mode, order), id,
                original, payable, fee, payer, adjustment),
            state, url, created, expiry, paid, verified, source);
    }

    public async Task<PaymentProviderHealth> CheckConnectionAsync(CancellationToken ct)
    {
        var root = await SendAsync(HttpMethod.Get, "me", null, ct);
        if (Text(Field(root, "store"), "id") != _store || Text(Field(root, "key"), "mode") != _mode)
            throw Error("BINDING_MISMATCH");
        return new(_store, _mode, Flag(root, "canCreatePayments"));
    }

    private async Task EnsureAccountAsync(CancellationToken ct, bool creating = false)
    {
        var health = await CheckConnectionAsync(ct);
        if (creating && !health.CanCreatePayments) throw Error("PROVIDER_NOT_READY");
    }

    private BoundPaymentObservation MatchCreate(BoundPaymentObservation payment, BoundPaymentRequest request)
    {
        if (payment.Evidence.Binding != request.Binding || payment.Evidence.OriginalAmount != request.OriginalAmount ||
            payment.Evidence.FeePayer != _feePayer) throw Error("BINDING_MISMATCH");
        return payment;
    }

    public async Task<BoundPaymentObservation> CreatePaymentAsync(BoundPaymentRequest request, CancellationToken ct)
    {
        CheckBinding(request.Binding);
        if (!CanStart || !SupportsAmount(request.OriginalAmount) || request.Description?.Length > 200)
            throw Error("INVALID_REQUEST");
        await EnsureAccountAsync(ct, creating: true);
        try
        {
            var root = await SendAsync(HttpMethod.Post, "payments", new
            {
                amountToman = (long)request.OriginalAmount, orderId = request.Binding.ExternalOrderId,
                callbackUrl = _callback, description = request.Description ?? "Luca order", feePayer = _feePayer
            }, ct);
            return MatchCreate(Parse(Field(root, "payment")), request);
        }
        catch (PaymentProviderException ex) when (ex.Code is "PROVIDER_TIMEOUT" or "PROVIDER_UNREACHABLE" or
            "PROVIDER_CONFLICT" or "PROVIDER_HTTP_ERROR" or "INVALID_RESPONSE")
        {
            // Recover from ambiguous dispatch by inquiry only. Never blindly issue a second POST.
            var matches = await FindBoundByOrderAsync(request.Binding.ExternalOrderId, ct);
            if (matches.Count == 1 && matches[0].State is ProviderPaymentState.Pending or ProviderPaymentState.Confirmed)
                return MatchCreate(matches[0], request);
            throw Error("RECONCILIATION_REQUIRED");
        }
    }

    public async Task<BoundPaymentObservation> GetBoundPaymentAsync(string providerPaymentId, CancellationToken ct)
    {
        var id = Id(providerPaymentId);
        await EnsureAccountAsync(ct);
        var root = await SendAsync(HttpMethod.Get, "payments/" + id, null, ct);
        var result = Parse(Field(root, "payment"));
        return result.Evidence.ProviderPaymentId == id ? result : throw Error("BINDING_MISMATCH");
    }

    public async Task<IReadOnlyList<BoundPaymentObservation>> FindBoundByOrderAsync(string externalOrderId, CancellationToken ct)
    {
        if (!CredentialsValid || !ValidOrder(externalOrderId)) throw Error("INVALID_ORDER_ID");
        await EnsureAccountAsync(ct);
        var root = await SendAsync(HttpMethod.Get, "payments?orderId=" + Uri.EscapeDataString(externalOrderId), null, ct);
        var list = Field(root, "payments");
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > 100 ||
            Field(root, "nextBefore").ValueKind != JsonValueKind.Null) throw Error("RECONCILIATION_REQUIRED");
        var result = list.EnumerateArray().Select(Parse).ToArray();
        if (result.Any(p => p.Evidence.Binding.ExternalOrderId != externalOrderId) ||
            result.Select(p => p.Evidence.ProviderPaymentId).Distinct(StringComparer.Ordinal).Count() != result.Length)
            throw Error("BINDING_MISMATCH");
        return result;
    }

    public async Task<BoundPaymentVerification> VerifyBoundPaymentAsync(BoundPaymentEvidence expected, CancellationToken ct)
    {
        CheckBinding(expected.Binding);
        var id = Id(expected.ProviderPaymentId);
        if (!SupportsAmount(expected.OriginalAmount)) throw Error("INVALID_REQUEST");
        await EnsureAccountAsync(ct);
        var root = await SendAsync(HttpMethod.Post, "payments/" + id + "/verify", new
        {
            orderId = expected.Binding.ExternalOrderId, amountToman = (long)expected.OriginalAmount
        }, ct);
        var payment = Parse(Field(root, "payment"));
        if (payment.Evidence != expected) throw Error("BINDING_MISMATCH");
        var verified = Flag(root, "verified");
        var already = Flag(root, "alreadyVerified");
        if ((already && !verified) || (verified && (payment.State != ProviderPaymentState.Confirmed || payment.VerifiedAt == null)))
            throw Error("INVALID_RESPONSE");
        // Even a true response is not a local settlement; manual/ambiguous confirmation requires review.
        var review = payment.State == ProviderPaymentState.Confirmed &&
            (!verified || payment.ConfirmationSource != (IsTest ? "test" : "auto"));
        return new(payment, verified, already, review);
    }

    private static ProviderPaymentObservation Observe(BoundPaymentObservation p) =>
        new(p.Evidence.ProviderPaymentId, p.Evidence.Binding.ExternalOrderId, p.State,
            p.Evidence.OriginalAmount, p.Evidence.PayableAmount, "IRT");

    public async Task<ProviderPaymentObservation> GetPaymentStatusAsync(string providerPaymentId, CancellationToken ct) =>
        Observe(await GetBoundPaymentAsync(providerPaymentId, ct));

    public async Task<IReadOnlyList<ProviderPaymentObservation>> FindByOrderAsync(string externalOrderId, CancellationToken ct) =>
        (await FindBoundByOrderAsync(externalOrderId, ct)).Select(Observe).ToArray();

    public async Task<ProviderPaymentObservation> CancelPaymentAsync(string providerPaymentId, CancellationToken ct)
    {
        var id = Id(providerPaymentId);
        var before = await GetBoundPaymentAsync(id, ct);
        if (before.State != ProviderPaymentState.Pending) throw Error("NOT_PENDING");
        var root = await SendAsync(HttpMethod.Post, "payments/" + id + "/cancel", null, ct);
        var result = Parse(Field(root, "payment"));
        if (result.Evidence != before.Evidence || result.State != ProviderPaymentState.Cancelled)
            throw Error("RECONCILIATION_REQUIRED");
        return Observe(result);
    }

    public async Task<BoundPaymentObservation> SimulateAsync(string providerPaymentId, string result, CancellationToken ct)
    {
        if (!CredentialsValid || !IsTest || result is not ("paid" or "expired")) throw Error("SANDBOX_ONLY");
        var id = Id(providerPaymentId);
        var before = await GetBoundPaymentAsync(id, ct);
        if (before.State != ProviderPaymentState.Pending) throw Error("NOT_PENDING");
        var root = await SendAsync(HttpMethod.Post, "payments/" + id + "/simulate", new { result }, ct);
        var payment = Parse(Field(root, "payment"));
        if (payment.Evidence != before.Evidence ||
            payment.State != (result == "paid" ? ProviderPaymentState.Confirmed : ProviderPaymentState.Expired) ||
            (result == "paid" && payment.ConfirmationSource != "test")) throw Error("INVALID_RESPONSE");
        return payment;
    }

    public ProviderPaymentNotice? AuthenticateWebhook(ReadOnlyMemory<byte> body,
        IReadOnlyDictionary<string, string> headers, DateTimeOffset now)
    {
        if (!CredentialsValid || !_secret.StartsWith("whsec_", StringComparison.Ordinal) ||
            _secret.Length <= 6 || _secret.Length > 512 || body.Length is 0 or > 1024 * 1024) return null;
        var signatures = headers.Where(h => h.Key.Equals("Kartik-Signature", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (signatures.Length != 1 || signatures[0].Value.Length > 4096) return null;
        string? stamp = null;
        var hashes = new List<string>();
        foreach (var part in signatures[0].Value.Split(','))
        {
            var pair = part.Trim().Split('=', 2);
            if (pair.Length != 2) return null;
            if (pair[0] == "t") { if (stamp != null) return null; stamp = pair[1]; }
            else if (pair[0] == "v1") hashes.Add(pair[1]);
        }
        if (stamp == null || stamp.Length > 16 || !long.TryParse(stamp, NumberStyles.None, CultureInfo.InvariantCulture, out var t) ||
            t < now.ToUnixTimeSeconds() - 300 || t > now.ToUnixTimeSeconds() + 300) return null;
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(_secret));
        hmac.AppendData(Encoding.ASCII.GetBytes(stamp + "."));
        hmac.AppendData(body.Span);
        var expected = hmac.GetHashAndReset();
        bool valid = false;
        foreach (var hash in hashes)
        {
            if (hash.Length != 64) continue;
            try { valid |= CryptographicOperations.FixedTimeEquals(expected, Convert.FromHexString(hash)); }
            catch (FormatException) { }
        }
        if (!valid) return null;
        try
        {
            using var json = JsonDocument.Parse(body);
            var evt = json.RootElement;
            var eventId = Text(evt, "id");
            if (!eventId.StartsWith("evt_", StringComparison.Ordinal) || eventId.Length is < 5 or > 200 ||
                !eventId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || Flag(evt, "test") != IsTest) return null;
            var type = Text(evt, "type");
            _ = Date(evt, "createdAt");
            var data = Field(evt, "data");
            if (type == "ping") return data.ValueKind == JsonValueKind.Object ? new(eventId, null, type, IsTest, _store) : null;
            var payment = Parse(Field(data, "payment"));
            var expectedState = type switch
            {
                "payment.paid" => ProviderPaymentState.Confirmed, "payment.expired" => ProviderPaymentState.Expired,
                "payment.canceled" => ProviderPaymentState.Cancelled, _ => ProviderPaymentState.Unknown
            };
            return expectedState != ProviderPaymentState.Unknown && payment.State == expectedState
                ? new(eventId, payment.Evidence.ProviderPaymentId, type, IsTest, _store, payment.Evidence.Binding.ExternalOrderId) : null;
        }
        catch (JsonException) { return null; }
        catch (PaymentProviderException) { return null; }
    }
}
