using System.Text.Json.Serialization;
using MediatR;
using OnlineShop.Domain.Entities;

namespace Application.StudioContent;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StudioLocalized(
    string? Title, string? Intro, string? Body, string? Conclusion,
    string? Excerpt,
    [property: JsonPropertyName("meta_description")] string? MetaDescription,
    [property: JsonPropertyName("meta_keywords")] string? MetaKeywords);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StudioTranslations(StudioLocalized? Fa, StudioLocalized? En);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StudioDraftInput(
    string? Protocol, string? Status, string? Slug,
    [property: JsonPropertyName("content_id")] string? ContentId, int Revision,
    [property: JsonPropertyName("studio_intent_id")] string? IntentId,
    [property: JsonPropertyName("content_hash")] string? ContentHash,
    StudioTranslations? Translations);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StudioRevisionInput(
    int Revision,
    [property: JsonPropertyName("content_hash")] string? ContentHash,
    [property: JsonPropertyName("snapshot_hash")] string? SnapshotHash,
    [property: JsonPropertyName("studio_intent_id")] string? IntentId,
    [property: JsonPropertyName("client_id")] string? ClientId);

public sealed record StudioOutcome(int StatusCode, object Payload)
{
    public static StudioOutcome Error(int status, string code) => new(status, new { error = code });
    public static StudioOutcome Ok(object data) => new(200, data);
}

public sealed record CreateStudioDraft(string ClientId, string Key, StudioDraftInput Input) : IRequest<StudioOutcome>;
public sealed record PublishStudioDraft(string ClientId, string Key, int BlogId, StudioRevisionInput Input) : IRequest<StudioOutcome>;
public sealed record ApproveStudioDraft(int AdminId, int BlogId, StudioRevisionInput Input) : IRequest<StudioOutcome>;
public sealed record GetStudioHealth(string ClientId, string[] Scopes) : IRequest<StudioOutcome>;
public sealed record PreviewStudioDraft(int AdminId, int BlogId) : IRequest<StudioOutcome>;
public sealed record GetStudioOperation(string ClientId, string Key) : IRequest<StudioOutcome>;

public interface IStudioArticleStore
{
    IQueryable<Blog> Blogs { get; }
    IQueryable<User> Users { get; }
    IQueryable<BlogTag> BlogTags { get; }
    IQueryable<StudioArticleLink> Links { get; }
    void Add(Blog blog);
    void Add(StudioArticleLink link);
    Task SaveAsync(CancellationToken ct);
    Task<StudioOutcome> WriteAsync(Func<Task<StudioOutcome>> operation, CancellationToken ct);
}
