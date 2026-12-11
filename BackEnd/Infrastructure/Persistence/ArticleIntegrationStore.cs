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
    public IQueryable<ArticleIntegrationLink> Links => db.ArticleIntegrationLinks;
    public void Add(Blog blog) => db.Blogs.Add(blog);
    public void Add(ArticleIntegrationLink link) => db.ArticleIntegrationLinks.Add(link);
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
        catch (Exception ex) when (ex is ConflictException ||
            ex is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.DeadlockDetected })
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return ArticleOutcome.Error(409, "concurrent_conflict_reconcile");
        }
    }
}
