using Application.Common.Interfaces;
using Application.Dtos;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnlineShop.Infrastructure.Persistence;

namespace Infrastructure.Services;

public sealed class IndexNowHistory(IServiceScopeFactory scopeFactory) : IIndexNowHistory
{
    public async Task<Guid> BeginAsync(IReadOnlyList<string> urls, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var batchId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        db.IndexNowSubmissions.AddRange(urls.Select(url => new IndexNowSubmission
        {
            BatchId = batchId, Url = url, CreatedAtUtc = now
        }));
        await db.SaveChangesAsync(cancellationToken);
        return batchId;
    }

    public async Task CompleteAsync(Guid batchId, string status, int? httpStatusCode, string? errorMessage)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        await db.IndexNowSubmissions.Where(x => x.BatchId == batchId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.CompletedAtUtc, now)
                .SetProperty(x => x.Status, status)
                .SetProperty(x => x.HttpStatusCode, httpStatusCode)
                .SetProperty(x => x.ErrorMessage, errorMessage));
    }

    public async Task<IndexNowHistoryPageDto> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        pageSize = Math.Clamp(pageSize, 1, 100);
        page = Math.Clamp(page, 1, int.MaxValue / pageSize);
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var query = db.IndexNowSubmissions.AsNoTracking();
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new IndexNowHistoryItemDto(x.Id, x.BatchId, x.Url, DateTime.SpecifyKind(x.CreatedAtUtc, DateTimeKind.Utc),
                x.CompletedAtUtc.HasValue ? DateTime.SpecifyKind(x.CompletedAtUtc.Value, DateTimeKind.Utc) : null,
                x.Status, x.HttpStatusCode, x.ErrorMessage))
            .ToListAsync(cancellationToken);
        // This project uses PostgreSQL's legacy timestamp mapping. Restore the UTC kind
        // for history timestamps so JSON clients never interpret them as local time.
        var utcItems = items.Select(item => item with
        {
            CreatedAtUtc = DateTime.SpecifyKind(item.CreatedAtUtc, DateTimeKind.Utc),
            CompletedAtUtc = item.CompletedAtUtc.HasValue
                ? DateTime.SpecifyKind(item.CompletedAtUtc.Value, DateTimeKind.Utc)
                : null
        }).ToArray();
        return new IndexNowHistoryPageDto(utcItems, total, page, pageSize);
    }
}
