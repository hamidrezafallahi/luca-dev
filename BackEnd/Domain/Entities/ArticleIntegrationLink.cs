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
    public string? PublishKey { get; private set; }
    public DateTime? PublishedAt { get; private set; }

    public static ArticleIntegrationLink Create(string clientId, string externalId, int revision,
        string intentId, string contentHash, string snapshotHash, string requestHash,
        string draftKey, int blogId, DateTime now) => new()
    {
        ClientId = clientId, ExternalId = externalId, Revision = revision, IntentId = intentId,
        ContentHash = contentHash, SnapshotHash = snapshotHash, RequestHash = requestHash,
        DraftKey = draftKey, BlogId = blogId, CreatedAt = now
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

    public void Publish(string key, DateTime now)
    {
        if (!CanPublish(now)) throw new InvalidOperationException("Approval missing or expired.");
        PublishKey = key;
        PublishedAt = now;
    }
}
