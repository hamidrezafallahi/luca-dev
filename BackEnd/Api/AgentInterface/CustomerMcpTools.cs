using Api.Security;
using global::Application.Capabilities.Customer;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenIddict.Validation.AspNetCore;
using System.ComponentModel;
using Microsoft.AspNetCore.DataProtection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Api.AgentInterface;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CustomerPageInput(
    [property: JsonPropertyName("after_id")] int AfterId = 0,
    [property: JsonPropertyName("limit")] int Limit = 10);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CustomerAddressInput([property: JsonPropertyName("address_id")] int AddressId);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CustomerOrderInput([property: JsonPropertyName("order_id")] int OrderId);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CustomerOrderDetailsInput(
    [property: JsonPropertyName("order_id")] int OrderId,
    [property: JsonPropertyName("after_item_id")] int AfterItemId = 0,
    [property: JsonPropertyName("limit")] int Limit = 10);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CartQuoteInput([property: JsonPropertyName("shipping_method_id")] int? ShippingMethodId = null,
    [property: JsonPropertyName("discount_code")] string? DiscountCode = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CartCouponInput([property: JsonPropertyName("code")] string? Code);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CartAddInput([property: JsonPropertyName("expected_revision")] string? Revision,
    [property: JsonPropertyName("offer_id")] int OfferId, [property: JsonPropertyName("quantity")] int Quantity);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CartUpdateInput([property: JsonPropertyName("expected_revision")] string? Revision,
    [property: JsonPropertyName("item_id")] int ItemId, [property: JsonPropertyName("quantity")] int Quantity);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CartRemoveInput([property: JsonPropertyName("expected_revision")] string? Revision,
    [property: JsonPropertyName("item_id")] int ItemId);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CartClearInput([property: JsonPropertyName("expected_revision")] string? Revision);
public sealed record CartClearConfirmation(string Revision, string ConfirmationUrl, int ItemCount, bool RequiresHumanConfirmation);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PrepareCheckoutInput(
    [property: JsonPropertyName("expected_revision")] string Revision,
    [property: JsonPropertyName("address_id")] int AddressId,
    [property: JsonPropertyName("shipping_method_id")] int ShippingMethodId,
    [property: JsonPropertyName("payment_method_id")] int PaymentMethodId,
    [property: JsonPropertyName("discount_code")] string? DiscountCode = null);
public sealed record CheckoutHandoff(string ConfirmationUrl, string Revision, decimal OriginalAmount, string PaymentMethod,
    DateTimeOffset ExpiresAt, bool RequiresHumanConfirmation);
public sealed record PaymentHandoff(int OrderId, string ConfirmationUrl, decimal OriginalAmount, decimal? PayableAmount, bool RequiresHumanConfirmation);

[McpServerToolType]
public sealed class CustomerMcpTools
{
    private const string ProfileScope = "customer.profile.read";
    private const string AddressesScope = "customer.addresses.read";
    private const string OrdersScope = "customer.orders.read";
    private const string CartReadScope = "customer.cart.read";
    private const string CartWriteScope = "customer.cart.write";
    private const string PaymentReadScope = "customer.payments.read";
    private const string CheckoutScope = "customer.checkout.prepare";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32
    };
    private static readonly (string Method, string? Scope)[] Allowed =
    [
        (nameof(Health), null),
        (nameof(GetMyProfile), ProfileScope),
        (nameof(ListAddresses), AddressesScope),
        (nameof(GetAddress), AddressesScope),
        (nameof(ListOrders), OrdersScope),
        (nameof(GetOrder), OrdersScope),
        (nameof(GetOrderStatus), OrdersScope),
        (nameof(GetCart), CartReadScope),
        (nameof(ValidateCart), CartReadScope),
        (nameof(PreviewCart), CartReadScope),
        (nameof(ValidateCoupon), CartReadScope),
        (nameof(AddCartItem), CartWriteScope),
        (nameof(UpdateCartItem), CartWriteScope),
        (nameof(RemoveCartItem), CartWriteScope),
        (nameof(PrepareClearCart), CartWriteScope),
        (nameof(ListPaymentMethods), PaymentReadScope),
        (nameof(GetPaymentStatus), PaymentReadScope),
        (nameof(GetPaymentReceipt), PaymentReadScope),
        (nameof(PrepareCheckout), CheckoutScope),
        (nameof(PreparePayment), CheckoutScope)
    ];

    public static async Task AddAuthorizedTools(HttpContext http, McpServerPrimitiveCollection<McpServerTool> tools)
    {
        var grant = await Authorized(http, null);
        if (grant == null) return;
        foreach (var item in Allowed)
        {
            if (!Allows(grant, item.Scope)) continue;
            tools.Add(McpServerTool.Create(typeof(CustomerMcpTools).GetMethod(item.Method)!,
                target: null, options: new() { Services = http.RequestServices, SerializerOptions = Json }));
        }
    }

    private static bool Allows(CustomerOAuth.Delegation grant, string? scope) =>
        scope == null || (grant.Scopes.Contains(scope, StringComparer.Ordinal) &&
            (scope != CartWriteScope || grant.Scopes.Contains(CartReadScope, StringComparer.Ordinal)) &&
            (scope != PaymentReadScope || grant.Scopes.Contains(OrdersScope, StringComparer.Ordinal)) &&
            (scope != CheckoutScope || new[] { CartReadScope, AddressesScope, OrdersScope, PaymentReadScope }
                .All(s => grant.Scopes.Contains(s, StringComparer.Ordinal))));

    private static async Task<CustomerOAuth.Delegation?> Authorized(HttpContext? http, string? scope)
    {
        if (http == null || http.Request.Path.Value != CustomerOAuth.McpPath) return null;
        var auth = await http.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        if (!auth.Succeeded || auth.Principal == null) return null;
        var grant = await CustomerOAuth.Resolve(http, auth.Principal);
        return grant != null && Allows(grant, scope) ? grant : null;
    }

    private static CallToolResult Result<T>(CustomerReadResult<T> result) where T : class
    {
        var payload = JsonSerializer.SerializeToElement(result, Json);
        return new CallToolResult { IsError = !result.Ok, StructuredContent = payload,
            Content = [new TextContentBlock { Text = payload.GetRawText() }] };
    }

    private static async Task<CallToolResult> Read<T>(IServiceProvider services, string scope,
        Func<int, IRequest<CustomerReadResult<T>>?> request, CancellationToken ct, bool mutation = false) where T : class
    {
        var http = services.GetRequiredService<IHttpContextAccessor>().HttpContext;
        var grant = await Authorized(http, scope);
        if (grant == null) return Result(CustomerReadResult<T>.Fail("denied"));
        var query = request(grant.CustomerId);
        if (query == null) return Result(CustomerReadResult<T>.Fail("invalid_arguments"));
        var result = await services.GetRequiredService<ISender>().Send(query, ct);
        // Best-effort second check before returning private data. No guarantee
        // of atomicity across the identity DB and the shop DB.
        var current = await Authorized(http, scope);
        if (current == null || current.CustomerId != grant.CustomerId || current.GrantId != grant.GrantId ||
            current.ClientId != grant.ClientId) return Result(CustomerReadResult<T>.Fail(mutation ? "outcome_unknown" : "denied"));
        return Result(result);
    }

    public sealed record CustomerHealth(bool Ok, string Profile, string[] Scopes, string? Error);
    [McpServerTool(Name = "customer_health", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerHealth))]
    [Description("Check the current delegated customer grant. No personal data or commerce writes.")]
    public static async Task<CustomerHealth> Health(IHttpContextAccessor accessor, CancellationToken cancellationToken = default)
    {
        var grant = await Authorized(accessor.HttpContext, null);
        return grant == null ? new(false, "customer-mcp-v1", [], "denied") :
            new(true, "customer-mcp-v1", grant.Scopes, null);
    }

    [McpServerTool(Name = "get_my_profile", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CustomerProfile>))]
    [Description("Read the authorized customer's own name, email and phone. Requires customer.profile.read. Personal data; never share with another party.")]
    public static Task<CallToolResult> GetMyProfile(IServiceProvider services, CancellationToken cancellationToken = default)
        => Read<CustomerProfile>(services, ProfileScope, id => new ReadMyProfile(id), cancellationToken);

    [McpServerTool(Name = "list_my_addresses", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CustomerPage<AddressSummary>>))]
    [Description("List own active addresses with label, city, state and default marker. Requires customer.addresses.read. after_id is exclusive; limit 1-20.")]
    public static Task<CallToolResult> ListAddresses(IServiceProvider services, CustomerPageInput? request = null, CancellationToken cancellationToken = default)
        => Read<CustomerPage<AddressSummary>>(services, AddressesScope, id => new ListMyAddresses(id, request?.AfterId ?? 0, request?.Limit ?? 10), cancellationToken);

    [McpServerTool(Name = "get_my_address", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<AddressDetails>))]
    [Description("Read one owned active address by address_id, including delivery contact and full address. Requires customer.addresses.read.")]
    public static Task<CallToolResult> GetAddress(IServiceProvider services, CustomerAddressInput? request, CancellationToken cancellationToken = default)
        => Read<AddressDetails>(services, AddressesScope, id => request == null ? null : new ReadMyAddress(id, request.AddressId), cancellationToken);

    [McpServerTool(Name = "list_my_orders", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CustomerPage<CustomerOrderSummary>>))]
    [Description("Read own non-deleted order history including cancelled orders and stored amounts, not payment evidence. Requires customer.orders.read. after_id exclusive; limit 1-20.")]
    public static Task<CallToolResult> ListOrders(IServiceProvider services, CustomerPageInput? request = null, CancellationToken cancellationToken = default)
        => Read<CustomerPage<CustomerOrderSummary>>(services, OrdersScope, id => new ListMyOrders(id, request?.AfterId ?? 0, request?.Limit ?? 10), cancellationToken);

    [McpServerTool(Name = "get_my_order", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CustomerOrderDetails>))]
    [Description("Read one own order and paged items. Requires customer.orders.read. Stored order amounts and current catalog names, no shipping address or provider evidence. after_item_id exclusive; limit 1-20.")]
    public static Task<CallToolResult> GetOrder(IServiceProvider services, CustomerOrderDetailsInput? request, CancellationToken cancellationToken = default)
        => Read<CustomerOrderDetails>(services, OrdersScope, id => request == null ? null : new ReadMyOrder(id, request.OrderId, request.AfterItemId, request.Limit), cancellationToken);

    [McpServerTool(Name = "get_my_order_status", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CustomerOrderStatus>))]
    [Description("Read own stored order status and shipment tracking code. Requires customer.orders.read. No gateway verification or payment action.")]
    public static Task<CallToolResult> GetOrderStatus(IServiceProvider services, CustomerOrderInput? request, CancellationToken cancellationToken = default)
        => Read<CustomerOrderStatus>(services, OrdersScope, id => request == null ? null : new ReadMyOrderStatus(id, request.OrderId), cancellationToken);

    [McpServerTool(Name = "get_my_cart", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CustomerCartView>))]
    [Description("Read own cart, including its revision and observed item availability. Requires customer.cart.read. No stock reservation. Maximum 100 non-deleted lines.")]
    public static Task<CallToolResult> GetCart(IServiceProvider services, CancellationToken cancellationToken = default)
        => Read<CustomerCartView>(services, CartReadScope, id => new GetMyCart(id), cancellationToken);

    [McpServerTool(Name = "validate_cart", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CartValidation>))]
    [Description("Validate the active cart against currently observed stock and pricing. No reservation or checkout.")]
    public static Task<CallToolResult> ValidateCart(IServiceProvider services, CancellationToken cancellationToken = default)
        => Read<CartValidation>(services, CartReadScope, id => new ValidateMyCart(id), cancellationToken);

    [McpServerTool(Name = "preview_cart_total", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CartQuotePreview>))]
    [Description("Compute an indicative current cart total in stored shop units; optional active shipping method ID and coupon. No reservation, order, coupon consumption, payment or currency conversion.")]
    public static Task<CallToolResult> PreviewCart(IServiceProvider services, CartQuoteInput? request = null, CancellationToken cancellationToken = default)
        => Read<CartQuotePreview>(services, CartReadScope, id => new PreviewMyCart(id, request?.ShippingMethodId, request?.DiscountCode), cancellationToken);

    [McpServerTool(Name = "validate_discount_code", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CouponValidation>))]
    [Description("Check one provided coupon for the current cart without consuming it. No listing or revealing private coupons.")]
    public static Task<CallToolResult> ValidateCoupon(IServiceProvider services, CartCouponInput? request, CancellationToken cancellationToken = default)
        => Read<CouponValidation>(services, CartReadScope, id => request?.Code == null ? null : new ValidateMyCoupon(id, request.Code), cancellationToken);

    [McpServerTool(Name = "add_cart_item", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CartMutationReceipt>))]
    [Description("Add an absent offer with an absolute quantity 1-100 and the exact expected_revision from get_my_cart. Requires cart read AND write consent. If already present use update; on conflict read again, never blindly retry. No order/payment.")]
    public static Task<CallToolResult> AddCartItem(IServiceProvider services, CartAddInput? request, CancellationToken cancellationToken = default)
        => Read<CartMutationReceipt>(services, CartWriteScope, id => request?.Revision == null ? null :
            new ChangeMyCart(id, request.Revision, CartChange.Add, OfferId: request.OfferId, Quantity: request.Quantity), cancellationToken, mutation: true);

    [McpServerTool(Name = "update_cart_item", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CartMutationReceipt>))]
    [Description("Set an owned cart item's absolute quantity 1-100 with expected_revision. Requires cart read AND write consent. No increment/decrement or price override. On conflict read again.")]
    public static Task<CallToolResult> UpdateCartItem(IServiceProvider services, CartUpdateInput? request, CancellationToken cancellationToken = default)
        => Read<CartMutationReceipt>(services, CartWriteScope, id => request?.Revision == null ? null :
            new ChangeMyCart(id, request.Revision, CartChange.Update, ItemId: request.ItemId, Quantity: request.Quantity), cancellationToken, mutation: true);

    [McpServerTool(Name = "remove_cart_item", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CartMutationReceipt>))]
    [Description("Remove exactly one owned item using expected_revision. Requires cart read AND write consent. On conflict read again; do not silently repeat.")]
    public static Task<CallToolResult> RemoveCartItem(IServiceProvider services, CartRemoveInput? request, CancellationToken cancellationToken = default)
        => Read<CartMutationReceipt>(services, CartWriteScope, id => request?.Revision == null ? null :
            new ChangeMyCart(id, request.Revision, CartChange.Remove, ItemId: request.ItemId), cancellationToken, mutation: true);

    [McpServerTool(Name = "clear_my_cart", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CartClearConfirmation>))]
    [Description("Prepare a human-only confirmation link for clearing the exact current cart revision. This tool NEVER clears the cart. Requires cart read AND write consent. The customer must open the link, review the items and confirm on the storefront.")]
    public static async Task<CallToolResult> PrepareClearCart(IServiceProvider services, CartClearInput? request, CancellationToken cancellationToken = default)
    {
        var http = services.GetRequiredService<IHttpContextAccessor>().HttpContext;
        var grant = await Authorized(http, CartWriteScope);
        if (grant == null) return Result(CustomerReadResult<CartClearConfirmation>.Fail("denied"));
        if (!ShoppingCartHandler.ValidRevision(request?.Revision)) return Result(CustomerReadResult<CartClearConfirmation>.Fail("invalid_arguments"));
        var result = await services.GetRequiredService<ISender>().Send(new GetMyCart(grant.CustomerId), cancellationToken);
        if (!result.Ok || result.Data == null) return Result(CustomerReadResult<CartClearConfirmation>.Fail(result.Error ?? "cart_invalid"));
        if (!result.Data.Editable || result.Data.Revision != request!.Revision)
            return Result(CustomerReadResult<CartClearConfirmation>.Fail("cart_conflict"));
        if (result.Data.Items.Count == 0) return Result(CustomerReadResult<CartClearConfirmation>.Fail("cart_empty"));
        var current = await Authorized(http, CartWriteScope);
        if (current == null || current.GrantId != grant.GrantId || current.CustomerId != grant.CustomerId || current.ClientId != grant.ClientId)
            return Result(CustomerReadResult<CartClearConfirmation>.Fail("denied"));
        var origin = CustomerOAuth.ConsentOrigin(services.GetRequiredService<IConfiguration>());
        var url = new Uri(origin, "/auth/agent-consent?cart_clear=" + Uri.EscapeDataString(result.Data.Revision)).AbsoluteUri;
        return Result(CustomerReadResult<CartClearConfirmation>.Success(new(result.Data.Revision, url, result.Data.Items.Count, true)));
    }


    [McpServerTool(Name = "list_payment_methods", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<PaymentMethodsView>))]
    [Description("List only eligible active storefront payment methods, ordered by priority. Requires customer.payments.read and customer.orders.read. No credentials or payment action.")]
    public static Task<CallToolResult> ListPaymentMethods(IServiceProvider services, CancellationToken cancellationToken = default)
        => Read<PaymentMethodsView>(services, PaymentReadScope, id => new ListMyPaymentMethods(id), cancellationToken);

    [McpServerTool(Name = "get_my_payment_status", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CustomerPaymentState>))]
    [Description("Read stored evidence for an owned order only. No provider inquiry or payment action. Unknown and late transfers require review; browser status is not proof.")]
    public static Task<CallToolResult> GetPaymentStatus(IServiceProvider services, CustomerOrderInput? request, CancellationToken cancellationToken = default)
        => Read<CustomerPaymentState>(services, PaymentReadScope, id => request == null ? null : new ReadMyPaymentState(id, request.OrderId), cancellationToken);

    [McpServerTool(Name = "get_my_payment_receipt", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CustomerPaymentReceipt>))]
    [Description("Read a verified settled receipt for an owned order. Test, uncertain or manually confirmed bound payments never yield a successful receipt.")]
    public static Task<CallToolResult> GetPaymentReceipt(IServiceProvider services, CustomerOrderInput? request, CancellationToken cancellationToken = default)
        => Read<CustomerPaymentReceipt>(services, PaymentReadScope, id => request == null ? null : new ReadMyPaymentReceipt(id, request.OrderId), cancellationToken);

    [McpServerTool(Name = "prepare_checkout", ReadOnly = true, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<CheckoutHandoff>))]
    [Description("Prepare a short-lived human checkout confirmation for the exact current cart revision, owned address and selected available shipping/payment methods. Optional coupon. No order, reservation, payment or provider dispatch occurs here. The customer must open the trusted Luca link, review and explicitly confirm; never open/submit on their behalf.")]
    public static async Task<CallToolResult> PrepareCheckout(IServiceProvider services, PrepareCheckoutInput? request, CancellationToken cancellationToken = default)
    {
        var http = services.GetRequiredService<IHttpContextAccessor>().HttpContext;
        var grant = await Authorized(http, CheckoutScope);
        if (grant == null) return Result(CustomerReadResult<CheckoutHandoff>.Fail("denied"));
        if (request == null) return Result(CustomerReadResult<CheckoutHandoff>.Fail("invalid_arguments"));
        var selection = new CheckoutSelection(request.Revision, request.AddressId, request.ShippingMethodId, request.PaymentMethodId, request.DiscountCode);
        var review = await services.GetRequiredService<ISender>().Send(new ReviewMyCheckout(grant.CustomerId, selection), cancellationToken);
        if (!review.Ok || review.Data == null) return Result(CustomerReadResult<CheckoutHandoff>.Fail(review.Error ?? "checkout_invalid"));
        var current = await Authorized(http, CheckoutScope);
        if (current == null || current.GrantId != grant.GrantId || current.ClientId != grant.ClientId || current.CustomerId != grant.CustomerId)
            return Result(CustomerReadResult<CheckoutHandoff>.Fail("denied"));
        var expires = DateTimeOffset.UtcNow.AddMinutes(5);
        var ticket = CustomerCheckoutHandoff.Protect(services.GetRequiredService<IDataProtectionProvider>(),
            new(grant.CustomerId, selection, review.Data.Fingerprint, expires));
        var origin = CustomerOAuth.ConsentOrigin(services.GetRequiredService<IConfiguration>());
        var url = new Uri(origin, "/auth/agent-consent?checkout=" + Uri.EscapeDataString(ticket)).AbsoluteUri;
        return Result(CustomerReadResult<CheckoutHandoff>.Success(new(url, review.Data.Revision, review.Data.Quote.Final,
            review.Data.PaymentMethod, expires, true)));
    }

    [McpServerTool(Name = "prepare_payment", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerReadResult<PaymentHandoff>))]
    [Description("Prepare a Luca order-detail link for a payable owned pending order. Only the human can start or resume payment there, review exact payable amount and continue to the provider. No gateway URL, credentials, direct transfer or settlement.")]
    public static async Task<CallToolResult> PreparePayment(IServiceProvider services, CustomerOrderInput? request, CancellationToken cancellationToken = default)
    {
        var http = services.GetRequiredService<IHttpContextAccessor>().HttpContext;
        var grant = await Authorized(http, CheckoutScope);
        if (grant == null) return Result(CustomerReadResult<PaymentHandoff>.Fail("denied"));
        if (request == null) return Result(CustomerReadResult<PaymentHandoff>.Fail("invalid_arguments"));
        var state = await services.GetRequiredService<ISender>().Send(new ReadMyPaymentState(grant.CustomerId, request.OrderId), cancellationToken);
        if (!state.Ok || state.Data == null || !state.Data.CanResume)
            return Result(CustomerReadResult<PaymentHandoff>.Fail(state.Error ?? "payment_not_payable"));
        var current = await Authorized(http, CheckoutScope);
        if (current == null || current.GrantId != grant.GrantId || current.ClientId != grant.ClientId || current.CustomerId != grant.CustomerId)
            return Result(CustomerReadResult<PaymentHandoff>.Fail("denied"));
        var origin = CustomerOAuth.ConsentOrigin(services.GetRequiredService<IConfiguration>());
        var url = new Uri(origin, "/fa/order?orderId=" + state.Data.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)).AbsoluteUri;
        return Result(CustomerReadResult<PaymentHandoff>.Success(new(state.Data.OrderId, url, state.Data.OriginalAmount, state.Data.PayableAmount, true)));
    }
}
