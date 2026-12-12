namespace OnlineShop.Domain.Entities;

/// <summary>Permanent client ownership, immutable imported revision, approval and operation receipt.
/// Legacy Blog audit actor 0 means system; the real service actor is ClientId here.</summary>
public sealed class ArticleIntegrationLink
{
    private ArticleIntegrationLink() { }
    public int Id { get; private set; }
    public string ClientId { get; private set; } = null!;
    public string ExternalId { get; private set; } = null!;
    public int Revision { get; private set; }
    public string IntentId { get; private set; } = null!;
    public string ContentHash { get; private set; } = null!;
    public string SnapshotHash { get; private set; } = null!;
    public string RequestHash { get; private set; } = null!;
    public string DraftKey { get; private set; } = null!;
    public int BlogId { get; private set; }
    public Blog Blog { get; private set; } = null!;
    public DateTime CreatedAt { get; private set; }
    public int? ApprovedBy { get; private set; }
    public DateTime? ApprovedAt { get; private set; }
    public DateTime? ApprovedBlogUpdatedAt { get; private set; }
    public DateTime? ApprovalExpiresAt { get; private set; }
    public long? ImportedBlogVersion { get; private set; }
    public string? ExternalApprovalId { get; private set; }
    public string? ExternalApproverId { get; private set; }
    public string? ApprovalKeyId { get; private set; }
    public int? ExternalPolicyRevision { get; private set; }
    public string? ApprovalSignatureHash { get; private set; }
    public string? PublishKey { get; private set; }
    public DateTime? PublishedAt { get; private set; }
    // Preserve the imported snapshot hash while atomically moving the public slug.
    public string? LifecycleImportedSlug { get; private set; }
    public string? LifecycleExpectedSlug { get; private set; }
    public int? SupersededByArticleId { get; private set; }
    public int? ReplacedArticleId { get; private set; }
    public string? LifecycleRequestHash { get; private set; }
    public string? AssetTagHash { get; private set; }
    public string? AssetMediaHash { get; private set; }

    public void RecordAssets(string tagHash, string? mediaHash)
    {
        if (PublishedAt.HasValue || AssetTagHash is not null) throw new InvalidOperationException("Assets already recorded.");
        AssetTagHash = tagHash;
        AssetMediaHash = mediaHash;
    }

    public void RecordReplacement(int? replacedArticleId, string requestHash, string? publicSlug)
    {
        if (PublishedAt.HasValue || LifecycleRequestHash is not null)
            throw new InvalidOperationException("Already published.");
        ReplacedArticleId = replacedArticleId;
        LifecycleRequestHash = requestHash;
        if (publicSlug is not null)
        {
            LifecycleImportedSlug = Blog.Slug;
            LifecycleExpectedSlug = publicSlug;
        }
    }

    public void RecordSupersession(int successorId, string archiveSlug)
    {
        if (!PublishedAt.HasValue || SupersededByArticleId.HasValue || successorId <= 0 || successorId == BlogId)
            throw new InvalidOperationException("Invalid supersession.");
        LifecycleImportedSlug ??= Blog.Slug;
        LifecycleExpectedSlug = archiveSlug;
        SupersededByArticleId = successorId;
    }

    public static ArticleIntegrationLink Create(string clientId, string externalId, int revision,
        string intentId, string contentHash, string snapshotHash, string requestHash,
        string draftKey, int blogId, DateTime now, long? importedBlogVersion = null) => new()
    {
        ClientId = clientId, ExternalId = externalId, Revision = revision, IntentId = intentId,
        ContentHash = contentHash, SnapshotHash = snapshotHash, RequestHash = requestHash,
        DraftKey = draftKey, BlogId = blogId, CreatedAt = now, ImportedBlogVersion = importedBlogVersion
    };

    public void Approve(int userId, DateTime now, DateTime? blogUpdatedAt)
    {
        if (PublishedAt.HasValue || userId <= 0) throw new InvalidOperationException("Invalid approval.");
        ApprovedBy = userId;
        ApprovedAt = now;
        ApprovedBlogUpdatedAt = blogUpdatedAt;
        ApprovalExpiresAt = now.AddMinutes(30);
    }

    public bool CanPublish(DateTime now) =>
        !PublishedAt.HasValue && ApprovedBy.HasValue && ApprovalExpiresAt.HasValue &&
        ApprovalExpiresAt.Value > now;

    public void PublishDelegated(string key, DateTime now, DateTime expiresAt,
        string approvalId, string approverId, string keyId, int policyRevision, string signatureHash)
    {
        if (PublishedAt.HasValue || expiresAt <= now || policyRevision <= 0)
            throw new InvalidOperationException("Invalid delegated approval.");
        ApprovedBy = null;
        ApprovedAt = now;
        ApprovalExpiresAt = expiresAt;
        ApprovedBlogUpdatedAt = Blog.UpdatedAt;
        ExternalApprovalId = approvalId;
        ExternalApproverId = approverId;
        ApprovalKeyId = keyId;
        ExternalPolicyRevision = policyRevision;
        ApprovalSignatureHash = signatureHash;
        PublishKey = key;
        PublishedAt = now;
    }

    public void Publish(string key, DateTime now)
    {
        if (!CanPublish(now)) throw new InvalidOperationException("Approval missing or expired.");
        PublishKey = key;
        PublishedAt = now;
    }
}
