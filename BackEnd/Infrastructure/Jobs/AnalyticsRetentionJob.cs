using Hangfire;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.Infrastructure.Jobs;

internal sealed class AnalyticsRetentionInitializer(IRecurringJobManager recurringJobs) : IDataInitializer
{
    public void InitializeData() =>
        recurringJobs.AddOrUpdate<AnalyticsRetentionJob>("analytics-retention",
            job => job.RunAsync(CancellationToken.None), Cron.Daily(3));
}

public sealed class AnalyticsRetentionJob(AppDbContext context)
{
    private const int BatchSize = 2_000;

    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var days = await context.AnalyticsSettings.AsNoTracking()
            .Where(settings => settings.Id == AnalyticsSettings.SingletonId)
            .Select(settings => settings.RetentionDays)
            .SingleAsync(cancellationToken);
        var cutoff = DateTimeOffset.UtcNow.AddDays(-days);

        await DeleteBatchesAsync(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM "AnalyticsConversions"
            WHERE ("ConfirmedAtUtc" < {cutoff} OR ("ConfirmedAtUtc" IS NULL AND "CreatedAtUtc" < {cutoff}))
              AND ("Kind", "BusinessId") IN (
                SELECT "Kind", "BusinessId" FROM "AnalyticsConversions"
                WHERE "ConfirmedAtUtc" < {cutoff} OR ("ConfirmedAtUtc" IS NULL AND "CreatedAtUtc" < {cutoff})
                ORDER BY COALESCE("ConfirmedAtUtc", "CreatedAtUtc"), "Kind", "BusinessId"
                LIMIT {BatchSize}
            )
            """, cancellationToken));

        // Delete expired visits even if their session has continued beyond the retention window.
        await DeleteBatchesAsync(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM "AnalyticsVisits"
            WHERE "Id" IN (
                SELECT "Id" FROM "AnalyticsVisits" WHERE "EnteredAtUtc" < {cutoff}
                ORDER BY "EnteredAtUtc", "Id" LIMIT {BatchSize}
            )
            """, cancellationToken));
        await DeleteBatchesAsync(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM "AnalyticsSessions"
            WHERE "LastActivityAtUtc" < {cutoff} AND "Id" IN (
                SELECT "Id" FROM "AnalyticsSessions" WHERE "LastActivityAtUtc" < {cutoff}
                ORDER BY "LastActivityAtUtc", "Id" LIMIT {BatchSize}
            )
            """, cancellationToken));
    }

    private static async Task DeleteBatchesAsync(Func<Task<int>> deleteBatch)
    {
        while (await deleteBatch() == BatchSize)
        {
        }
    }
}
