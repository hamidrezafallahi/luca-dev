using Application.Common.Interfaces;
using Application.Dtos;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnlineShop.Infrastructure.Persistence;

namespace Infrastructure.Services;

public sealed class IndexNowHistory(IServiceScopeFactory scopeFactory) : IIndexNowHistory
{
    public async Task<Guid> BeginAsync(IReadOnlyList<string> urls, CancellationToken cancellationToken,
        string? jobId = null, int? attemptNumber = null, string? endpoint = null)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var batchId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        db.IndexNowSubmissions.AddRange(urls.Select(url => new IndexNowSubmission
        {
            BatchId = batchId, Url = url, CreatedAtUtc = now,
            JobId = jobId, AttemptNumber = attemptNumber, Endpoint = endpoint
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
        var batches = query.GroupBy(x => x.BatchId).Select(group => new
        {
            BatchId = group.Key,
            CreatedAtUtc = group.Max(x => x.CreatedAtUtc),
            LastId = group.Max(x => x.Id)
        });
        var total = await batches.CountAsync(cancellationToken);
        var selected = await batches.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.LastId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var batchIds = selected.Select(x => x.BatchId).ToArray();
        var rows = await query.Where(x => batchIds.Contains(x.BatchId)).OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var groups = rows.ToLookup(x => x.BatchId);
        // Each batch is inserted and completed atomically; all rows share the HTTP result.
        var items = selected.Select(batch =>
        {
            var group = groups[batch.BatchId];
            var first = group.First();
            return new IndexNowHistoryItemDto(batch.BatchId,
                group.Select(row => new IndexNowHistoryUrlDto(row.Id, row.Url)).ToArray(),
                DateTime.SpecifyKind(first.CreatedAtUtc, DateTimeKind.Utc),
                first.CompletedAtUtc.HasValue ? DateTime.SpecifyKind(first.CompletedAtUtc.Value, DateTimeKind.Utc) : null,
                first.Status, first.HttpStatusCode, first.ErrorMessage, first.JobId, first.AttemptNumber, first.Endpoint);
        }).ToArray();
        return new IndexNowHistoryPageDto(items, total, page, pageSize);
    }
}
