using Api.Security;
using global::Application.Capabilities.Customer;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenIddict.Validation.AspNetCore;
using System.ComponentModel;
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

[McpServerToolType]
public sealed class CustomerMcpTools
{
    private const string ProfileScope = "customer.profile.read";
    private const string AddressesScope = "customer.addresses.read";
    private const string OrdersScope = "customer.orders.read";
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
        (nameof(GetOrderStatus), OrdersScope)
    ];

    public static async Task AddAuthorizedTools(HttpContext http, McpServerPrimitiveCollection<McpServerTool> tools)
    {
        var grant = await Authorized(http, null);
        if (grant == null) return;
        foreach (var item in Allowed)
        {
            if (item.Scope != null && !grant.Scopes.Contains(item.Scope, StringComparer.Ordinal)) continue;
            tools.Add(McpServerTool.Create(typeof(CustomerMcpTools).GetMethod(item.Method)!,
                target: null, options: new() { Services = http.RequestServices, SerializerOptions = Json }));
        }
    }

    private static async Task<CustomerOAuth.Delegation?> Authorized(HttpContext? http, string? scope)
    {
        if (http == null || http.Request.Path.Value != CustomerOAuth.McpPath) return null;
        var auth = await http.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        if (!auth.Succeeded || auth.Principal == null) return null;
        var grant = await CustomerOAuth.Resolve(http, auth.Principal);
        return grant != null && (scope == null || grant.Scopes.Contains(scope, StringComparer.Ordinal)) ? grant : null;
    }

    private static CallToolResult Result<T>(CustomerReadResult<T> result) where T : class
    {
        var payload = JsonSerializer.SerializeToElement(result, Json);
        return new CallToolResult { IsError = !result.Ok, StructuredContent = payload,
            Content = [new TextContentBlock { Text = payload.GetRawText() }] };
    }

    private static async Task<CallToolResult> Read<T>(IServiceProvider services, string scope,
        Func<int, IRequest<CustomerReadResult<T>>?> request, CancellationToken ct) where T : class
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
            current.ClientId != grant.ClientId) return Result(CustomerReadResult<T>.Fail("denied"));
        return Result(result);
    }

    public sealed record CustomerHealth(bool Ok, string Profile, string[] Scopes, string? Error);
    [McpServerTool(Name = "customer_health", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerHealth))]
    [Description("Check the current delegated customer grant. No personal data, commerce writes or payment capabilities.")]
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
}
