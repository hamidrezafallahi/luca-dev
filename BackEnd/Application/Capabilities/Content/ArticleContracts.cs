using System.Text.Json.Serialization;
using MediatR;
using OnlineShop.Domain.Entities;

namespace Application.Capabilities.Content;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ArticleLocalized(
    string? Title, string? Intro, string? Body, string? Conclusion,
    string? Excerpt,
    [property: JsonPropertyName("meta_description")] string? MetaDescription,
    [property: JsonPropertyName("meta_keywords")] string? MetaKeywords);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ArticleTranslations(ArticleLocalized? Fa, ArticleLocalized? En);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ArticleDraftInput(
    string? Protocol, string? Status, string? Slug,
    [property: JsonPropertyName("content_id")] string? ContentId, int Revision,
    [property: JsonPropertyName("intent_id")] string? IntentId,
    [property: JsonPropertyName("content_hash")] string? ContentHash,
    ArticleTranslations? Translations);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ArticleRevisionInput(
    int Revision,
    [property: JsonPropertyName("content_hash")] string? ContentHash,
    [property: JsonPropertyName("snapshot_hash")] string? SnapshotHash,
    [property: JsonPropertyName("intent_id")] string? IntentId,
    [property: JsonPropertyName("client_id")] string? ClientId,
    [property: JsonPropertyName("approval")] SignedArticleApproval? Approval = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SignedArticleApproval(
    [property: JsonPropertyName("key_id")] string? KeyId,
    [property: JsonPropertyName("approval_id")] string? ApprovalId,
    [property: JsonPropertyName("approver_id")] string? ApproverId,
    [property: JsonPropertyName("policy_revision")] int PolicyRevision,
    [property: JsonPropertyName("draft_version")] string? DraftVersion,
    [property: JsonPropertyName("issued_at")] long IssuedAt,
    [property: JsonPropertyName("expires_at")] long ExpiresAt,
    [property: JsonPropertyName("signature")] string? Signature);

public sealed record ArticleOutcome(int StatusCode, object Payload)
{
    public static ArticleOutcome Error(int status, string code) => new(status, new { error = code });
    public static ArticleOutcome Ok(object data) => new(200, data);
}

public sealed record CreateArticleDraft(string ClientId, string Key, ArticleDraftInput Input) : IRequest<ArticleOutcome>;
public sealed record PublishArticleDraft(string ClientId, string Key, int BlogId, ArticleRevisionInput Input) : IRequest<ArticleOutcome>;
public sealed record ApproveArticleDraft(int AdminId, int BlogId, ArticleRevisionInput Input) : IRequest<ArticleOutcome>;
public sealed record GetArticleIntegrationHealth(string ClientId, string[] Scopes) : IRequest<ArticleOutcome>;
public sealed record PreviewArticleDraft(int AdminId, int BlogId) : IRequest<ArticleOutcome>;
public sealed record GetArticleOperation(string ClientId, string Key) : IRequest<ArticleOutcome>;
public sealed record GetOwnedArticleStatus(string ClientId, int BlogId) : IRequest<ArticleOutcome>;
public sealed record DiscoverOwnedArticles(string ClientId, string? Query, string? Status, int? AfterArticleId, int? PageSize) : IRequest<ArticleOutcome>;
public sealed record GetOwnedArticleDetails(string ClientId, int BlogId, string? Locale) : IRequest<ArticleOutcome>;
public sealed record CreateOwnedArticleRevision(string ClientId, string Key, int BaseArticleId,
    int BaseRevision, string BaseSnapshotHash, ArticleDraftInput Input, ArticleRevisionAssets? Assets = null) : IRequest<ArticleOutcome>;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ArticleRevisionAssets([property: JsonPropertyName("tag_ids")] int[]? TagIds,
    [property: JsonPropertyName("thumbnail_base64")] string? ThumbnailBase64 = null);
public sealed record ListAllowedArticleTags(string ClientId) : IRequest<ArticleOutcome>;
public sealed record GetOwnedArticleAssets(string ClientId, int BlogId, bool IncludeThumbnail = false) : IRequest<ArticleOutcome>;
public sealed record GetPublicArticleThumbnail(int BlogId, string Hash) : IRequest<byte[]?>;
public sealed record ArticleTagSnapshot(int Id, string Name, string Slug, bool IsActive, bool IsDeleted, bool LinkActive);
public sealed record PreparedArticleThumbnail(byte[] Bytes, int Width, int Height);
public interface IArticleMediaCodec
{
    Task<PreparedArticleThumbnail?> PrepareAsync(byte[] source, CancellationToken ct);
}
public static class ArticleAssetLimits
{
    public const int MaxTags = 10;
    public const int MaxAllowedTags = 100;
    public const int MaxImageBytes = 256 * 1024;
    public const int MaxBase64Length = ((MaxImageBytes + 2) / 3) * 4;
    public const int MaxImagesPerClient = 200;
    public const int MaxDimension = 1600;
    public const int MaxPixels = 2000000;
    public static bool Valid(ArticleRevisionAssets? assets) =>
        assets?.TagIds is { Length: <= MaxTags } ids && ids.All(x => x > 0) &&
        ids.Distinct().Count() == ids.Length &&
        (assets.ThumbnailBase64 is null || assets.ThumbnailBase64.Length is > 0 and <= MaxBase64Length);
    public static string Path(int id, string hash) => $"/api/Blogs/media/{id}/{hash}.webp";
}

public sealed record PreviewOwnedArticlePublication(string ClientId, int BlogId) : IRequest<ArticleOutcome>;
public sealed record PublishOwnedArticleRevision(string ClientId, string Key, int BlogId,
    ArticleRevisionInput Input, int? ReplacedArticleId, string? LiveSnapshotHash, string? LiveVersion) : IRequest<ArticleOutcome>;

public static class OwnedArticleDiscovery
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 20;
    public const int MaxQueryLength = 128;
    public const int MaxBodyLength = 60000;
    public static bool ValidPage(string? status, int? afterArticleId, int? pageSize) =>
        (status is null or "all" or "draft" or "published" or "changed") &&
        (afterArticleId is null or >= 0) && (pageSize is null or (>= 1 and <= MaxPageSize));
    public static bool ValidQuery(string? query) =>
        !string.IsNullOrWhiteSpace(query) && query.Length <= MaxQueryLength && !query.Any(char.IsControl);
    public static bool ValidLocale(string? locale) => locale is null or "fa" or "en";
}

public interface IArticleIntegrationStore
{
    IQueryable<Blog> Blogs { get; }
    IQueryable<User> Users { get; }
    IQueryable<BlogTag> BlogTags { get; }
    IQueryable<Tag> Tags { get; }
    IQueryable<ArticleIntegrationMedia> Media { get; }
    Task<bool> IsAssetManagedAsync(int blogId, CancellationToken ct);
    IQueryable<ArticleIntegrationLink> Links { get; }
    void Add(Blog blog);
    void Add(ArticleIntegrationLink link);
    void Add(BlogTag tag);
    void Add(ArticleIntegrationMedia media);
    Task SaveAsync(CancellationToken ct);
    Task<ArticleOutcome> WriteAsync(Func<Task<ArticleOutcome>> operation, CancellationToken ct);
}
