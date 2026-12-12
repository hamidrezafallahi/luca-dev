using Api.Security;
using global::Application.Capabilities.Content;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Api.AgentInterface;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpDraftRequest([property: JsonPropertyName("idempotency_key")] string? IdempotencyKey, ArticleDraftInput? Input);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpPublishRequest([property: JsonPropertyName("idempotency_key")] string? IdempotencyKey,
    [property: JsonPropertyName("article_id")] int ArticleId, ArticleRevisionInput? Input);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpOperationRequest([property: JsonPropertyName("operation_key")] string? OperationKey);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpOwnedArticleRequest([property: JsonPropertyName("article_id")] int ArticleId);
public sealed record McpArticleResult(string Profile, [property: JsonPropertyName("status_code")] int StatusCode, JsonElement Payload,
    [property: JsonPropertyName("client_id")] string? ClientId, string? Resource);

/// <summary>Explicit workload tools. No user identity, arbitrary command dispatch or direct DB writes.</summary>
public static class WorkloadContentTools
{
    public const string Profile = "content-article-mcp-v1";
    public const string MetadataPath = "/.well-known/oauth-protected-resource/mcp/service";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32
    };
    private static readonly (string Method, string Policy, string Scope)[] Allowed =
    [
        (nameof(Health), ServiceIdentityPolicies.McpReadPolicy, ServiceIdentityPolicies.ReadScope),
        (nameof(Draft), ServiceIdentityPolicies.McpDraftPolicy, ServiceIdentityPolicies.DraftScope),
        (nameof(Publish), ServiceIdentityPolicies.McpPublishPolicy, ServiceIdentityPolicies.PublishScope),
        (nameof(Operation), ServiceIdentityPolicies.McpReadPolicy, ServiceIdentityPolicies.ReadScope)
    ];

    public static async Task AddAuthorizedTools(HttpContext http, McpServerPrimitiveCollection<McpServerTool> tools)
    {
        foreach (var item in Allowed)
        {
            if (await Authorized(http, item.Policy) is null) continue;
            tools.Add(McpServerTool.Create(typeof(WorkloadContentTools).GetMethod(item.Method)!,
                target: null, options: new() { Services = http.RequestServices, SerializerOptions = Json }));
        }
        // The frozen Studio v1 connector rejects unfamiliar discovery entries.
        // Extensions are explicitly opted in per workload, never enabled globally.
        if (await ExtendedRead(http) is not null)
            tools.Add(McpServerTool.Create(typeof(WorkloadContentTools).GetMethod(nameof(OwnedArticleStatus))!,
                target: null, options: new() { Services = http.RequestServices, SerializerOptions = Json }));
    }

    private static async Task<ClaimsPrincipal?> ExtendedRead(HttpContext? http)
    {
        var user = await Authorized(http, ServiceIdentityPolicies.McpReadPolicy);
        if (user is null || http is null || user.GetClaim(Claims.Subject) is not { } client) return null;
        return http.RequestServices.GetRequiredService<IConfiguration>()
            .GetValue<bool>($"ContentIntegration:ExtendedMcpReadClients:{client}") ? user : null;
    }

    private static async Task<ClaimsPrincipal?> Authorized(HttpContext? http, string policy)
    {
        if (http is null || http.Request.Path.Value != ArticleApprovalAuthority.McpPath ||
            !http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("AgentInterface:ServiceEnabled"))
            return null;
        var auth = await http.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        if (!auth.Succeeded || auth.Principal is not { } principal) return null;
        var authorization = http.RequestServices.GetRequiredService<IAuthorizationService>();
        return (await authorization.AuthorizeAsync(principal, null, policy)).Succeeded ? principal : null;
    }
    private static HttpContext? Http(IServiceProvider services) =>
        services.GetRequiredService<IHttpContextAccessor>().HttpContext;
    private static CallToolResult Result(ArticleOutcome outcome, ClaimsPrincipal? user = null, HttpContext? http = null)
    {
        var payload = JsonSerializer.SerializeToElement(outcome.Payload, Json);
        var envelope = JsonSerializer.SerializeToElement(new McpArticleResult(Profile, outcome.StatusCode, payload,
            user?.GetClaim(Claims.Subject), http is null ? null : ArticleApprovalAuthority.McpResource(
                http.RequestServices.GetRequiredService<IConfiguration>())), Json);
        return new CallToolResult { IsError = outcome.StatusCode >= 400, StructuredContent = envelope,
            Content = [new TextContentBlock { Text = envelope.GetRawText() }] };
    }
    private static CallToolResult Denied() => Result(ArticleOutcome.Error(403, "scope_denied"));
    private static CallToolResult Invalid() => Result(ArticleOutcome.Error(422, "invalid_mcp_input"));

    [McpServerTool(Name = "content_health", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("Inspect authorized content capability and approval readiness. Not proof of publication.")]
    public static async Task<CallToolResult> Health(IServiceProvider services, CancellationToken cancellationToken)
    {
        var http = Http(services);
        var user = await Authorized(http, ServiceIdentityPolicies.McpReadPolicy);
        if (user is null) return Denied();
        var scopes = new List<string>();
        foreach (var item in Allowed.DistinctBy(x => x.Scope))
            if (await Authorized(http, item.Policy) is not null) scopes.Add(item.Scope);
        return Result(await services.GetRequiredService<ISender>().Send(
            new GetArticleIntegrationHealth(user.GetClaim(Claims.Subject)!, scopes.ToArray()), cancellationToken), user, http);
    }

    [McpServerTool(Name = "create_article_draft", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("Create an inactive validated article draft with a stable draft idempotency key.")]
    public static async Task<CallToolResult> Draft(IServiceProvider services, McpDraftRequest request, CancellationToken cancellationToken)
    {
        var user = await Authorized(Http(services), ServiceIdentityPolicies.McpDraftPolicy);
        if (user is null) return Denied();
        if (request?.Input is null || !ArticleValidation.Key(request.IdempotencyKey, "draft-")) return Invalid();
        return Result(await services.GetRequiredService<ISender>().Send(
            new CreateArticleDraft(user.GetClaim(Claims.Subject)!, request.IdempotencyKey!, request.Input), cancellationToken), user, Http(services));
    }

    [McpServerTool(Name = "publish_article", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("Publish the owned unchanged draft using an independent signed approval bound to this MCP resource.")]
    public static async Task<CallToolResult> Publish(IServiceProvider services, McpPublishRequest request, CancellationToken cancellationToken)
    {
        var user = await Authorized(Http(services), ServiceIdentityPolicies.McpPublishPolicy);
        if (user is null) return Denied();
        var client = user.GetClaim(Claims.Subject)!;
        if (request?.Input is null || request.ArticleId <= 0 ||
            !ArticleValidation.Key(request.IdempotencyKey, "publish-") ||
            (request.Input.ClientId is not null && request.Input.ClientId != client)) return Invalid();
        if (request.Input.Approval is null) return Result(ArticleOutcome.Error(403, "signed_approval_required"));
        return Result(await services.GetRequiredService<ISender>().Send(new PublishArticleDraft(
            client, request.IdempotencyKey!, request.ArticleId, request.Input with { ClientId = client }), cancellationToken), user, Http(services));
    }

    [McpServerTool(Name = "get_owned_article_status", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("Inspect an article receipt by owned article ID, including current draft/published/changed status. Requires explicitly enabled extended workload read access. No content mutation or publication.")]
    public static async Task<CallToolResult> OwnedArticleStatus(IServiceProvider services, McpOwnedArticleRequest? request, CancellationToken cancellationToken)
    {
        var http = Http(services);
        var user = await ExtendedRead(http);
        if (user is null) return Denied();
        if (request is null || request.ArticleId <= 0) return Invalid();
        var client = user.GetClaim(Claims.Subject)!;
        var outcome = await services.GetRequiredService<ISender>().Send(
            new GetOwnedArticleStatus(client, request.ArticleId), cancellationToken);
        var current = await ExtendedRead(http);
        if (current is null || current.GetClaim(Claims.Subject) != client) return Denied();
        return Result(outcome, user, http);
    }

    [McpServerTool(Name = "get_operation_status", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("Retrieve only the caller's operation receipt. Missing receipt is not evidence that a write did not happen.")]
    public static async Task<CallToolResult> Operation(IServiceProvider services, McpOperationRequest request, CancellationToken cancellationToken)
    {
        var user = await Authorized(Http(services), ServiceIdentityPolicies.McpReadPolicy);
        if (user is null) return Denied();
        if (request is null || !(ArticleValidation.Key(request.OperationKey, "draft-") || ArticleValidation.Key(request.OperationKey, "publish-"))) return Invalid();
        return Result(await services.GetRequiredService<ISender>().Send(
            new GetArticleOperation(user.GetClaim(Claims.Subject)!, request.OperationKey!), cancellationToken), user, Http(services));
    }
}
