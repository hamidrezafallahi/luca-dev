using System.Security.Claims;
using Application.StudioContent;
using Api.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Api.Integrations;

public static class StudioContentEndpoints
{
    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api/studio/v2");
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });
        group.MapGet("/health", async (HttpContext http, ISender sender, CancellationToken ct) =>
            Result(await sender.Send(new GetStudioHealth(Client(http), http.User.GetScopes().ToArray()), ct)))
            .RequireAuthorization(ServiceIdentityPolicies.ReadPolicy);
        group.MapPost("/articles", async (HttpContext http, ISender sender, StudioDraftInput input, CancellationToken ct) =>
            Result(await sender.Send(new CreateStudioDraft(Client(http), Key(http), input), ct)))
            .RequireAuthorization(ServiceIdentityPolicies.DraftPolicy).WithMetadata(new RequestSizeLimitAttribute(1048576));
        group.MapPost("/articles/{id:int}/publish", async (int id, HttpContext http, ISender sender, StudioRevisionInput input, CancellationToken ct) =>
            Result(await sender.Send(new PublishStudioDraft(Client(http), Key(http), id, input), ct)))
            .RequireAuthorization(ServiceIdentityPolicies.PublishPolicy).WithMetadata(new RequestSizeLimitAttribute(16384));
        group.MapGet("/operations/{key}", async (string key, HttpContext http, ISender sender, CancellationToken ct) =>
            Result(await sender.Send(new GetStudioOperation(Client(http), key), ct)))
            .RequireAuthorization(ServiceIdentityPolicies.ReadPolicy);
        group.MapGet("/admin/articles/{id:int}", async (int id, HttpContext http, ISender sender, CancellationToken ct) =>
        {
            if (!int.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var adminId) || adminId <= 0)
                return Results.Unauthorized();
            return Result(await sender.Send(new PreviewStudioDraft(adminId, id), ct));
        }).RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = "Bearer", Roles = "SuperAdmin,Admin" });
        group.MapPost("/admin/articles/{id:int}/approve", async (int id, HttpContext http, ISender sender, StudioRevisionInput input, CancellationToken ct) =>
        {
            if (!int.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var adminId) || adminId <= 0)
                return Results.Unauthorized();
            return Result(await sender.Send(new ApproveStudioDraft(adminId, id, input), ct));
        }).RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = "Bearer", Roles = "SuperAdmin,Admin" })
            .WithMetadata(new RequestSizeLimitAttribute(16384));
    }

    private static string Client(HttpContext http) => http.User.GetClaim(Claims.Subject) ?? "";
    private static string Key(HttpContext http) =>
        http.Request.Headers.TryGetValue("Idempotency-Key", out var value) && value.Count == 1 ? value.ToString() : "";
    private static IResult Result(StudioOutcome outcome) => Results.Json(outcome.Payload, statusCode: outcome.StatusCode);
}
