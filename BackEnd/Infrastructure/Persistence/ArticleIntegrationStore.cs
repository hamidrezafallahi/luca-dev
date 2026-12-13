using System.Data;
using Application.Capabilities.Content;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineShop.Domain.Common;
using OnlineShop.Domain.Entities;

namespace OnlineShop.Infrastructure.Persistence;

public sealed class ArticleIntegrationStore(AppDbContext db) : IArticleIntegrationStore
{
    public IQueryable<Blog> Blogs => db.Blogs;
    public IQueryable<User> Users => db.Users;
    public IQueryable<BlogTag> BlogTags => db.BlogTags;
    public IQueryable<Tag> Tags => db.Tags;
    public IQueryable<ArticleIntegrationMedia> Media => db.Set<ArticleIntegrationMedia>();
    public Task<bool> IsAssetManagedAsync(int blogId, CancellationToken ct) =>
        db.ArticleIntegrationLinks.AnyAsync(x => x.BlogId == blogId && x.AssetTagHash != null, ct);
    public IQueryable<ArticleIntegrationLink> Links => db.ArticleIntegrationLinks;
    public void Add(Blog blog) => db.Blogs.Add(blog);
    public void Add(ArticleIntegrationLink link) => db.ArticleIntegrationLinks.Add(link);
    public void Add(BlogTag tag) => db.BlogTags.Add(tag);
    public void Add(ArticleIntegrationMedia media) => db.Set<ArticleIntegrationMedia>().Add(media);
    public async Task SaveAsync(CancellationToken ct) => await db.SaveChangesAsync(ct);

    public async Task<ArticleOutcome> WriteAsync(Func<Task<ArticleOutcome>> operation, CancellationToken ct)
    {
        // Blog and receipt share the same transaction. PostgreSQL serializable isolation detects
        // conflicting concurrent writes, including legacy human edits. Never blindly replay a write.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var result = await operation();
            if (result.StatusCode < 300) await tx.CommitAsync(ct);
            else await tx.RollbackAsync(ct);
            return result;
        }
        catch (Exception ex) when (IsWriteConflict(ex))
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return ArticleOutcome.Error(409, "concurrent_conflict_reconcile");
        }
    }
    private static bool IsWriteConflict(Exception exception)
    {
        // Npgsql execution strategy may wrap a DbUpdateException in InvalidOperationException.
        // Only known conflicts are translated. Other transient/connection failures remain ambiguous.
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is ConflictException ||
                current is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or
                    PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.DeadlockDetected })
                return true;
        }
        return false;
    }

}
