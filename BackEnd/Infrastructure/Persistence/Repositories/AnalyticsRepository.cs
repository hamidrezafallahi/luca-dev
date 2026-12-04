using System.Buffers.Binary;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;

namespace OnlineShop.Infrastructure.Persistence.Repositories;

public sealed class AnalyticsRepository(AppDbContext context) : IAnalyticsRepository
{
    private const int VisitLockNamespace = 728137;

    public Task<AnalyticsSettings> GetSettingsAsync(CancellationToken cancellationToken) =>
        context.AnalyticsSettings.AsNoTracking()
            .SingleAsync(settings => settings.Id == AnalyticsSettings.SingletonId, cancellationToken);

    public async Task<AnalyticsSettings> UpdateSettingsAsync(Action<AnalyticsSettings> configure,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var lockedRows = await context.AnalyticsSettings
            .FromSql($"SELECT * FROM \"AnalyticsSettings\" WHERE \"Id\" = {AnalyticsSettings.SingletonId} FOR UPDATE")
            .ToListAsync(cancellationToken);
        var settings = lockedRows.Single();
        configure(settings);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return settings;
    }

    public async Task StoreAsync(Guid visitorId, IReadOnlyList<AnalyticsVisitSnapshot> snapshots,
        int sessionTimeoutMinutes, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var lockKey = BinaryPrimitives.ReadInt64LittleEndian(visitorId.ToByteArray());
        await context.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey})", cancellationToken);

        var visitIds = snapshots.Select(snapshot => snapshot.VisitId).Distinct().ToArray();
        // A visit ID is globally unique, so concurrent batches for different visitors must also
        // serialize on their overlapping visit IDs. The two-int PostgreSQL key space is separate.
        var visitLockKeys = visitIds.Select(id => BinaryPrimitives.ReadInt32LittleEndian(id.ToByteArray())).ToArray();
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT pg_advisory_xact_lock({VisitLockNamespace}, key)
            FROM (SELECT DISTINCT unnest({visitLockKeys}) AS key ORDER BY key) AS locks
            """, cancellationToken);
        var knownVisits = await context.AnalyticsVisits.Include(visit => visit.Session)
            .Where(visit => visitIds.Contains(visit.Id)).ToDictionaryAsync(visit => visit.Id, cancellationToken);
        var session = await context.AnalyticsSessions.Where(candidate => candidate.VisitorId == visitorId)
            .OrderByDescending(candidate => candidate.LastActivityAtUtc)
            .ThenByDescending(candidate => candidate.StartedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var activeSince = now.AddMinutes(-sessionTimeoutMinutes);
        foreach (var snapshot in snapshots)
        {
            if (knownVisits.TryGetValue(snapshot.VisitId, out var visit))
            {
                if (visit.Session.VisitorId != visitorId || visit.Path != snapshot.Path)
                    continue;

                if (visit.ApplySnapshot(snapshot.EngagementMs, snapshot.IsExit, now) &&
                    session is not null && visit.SessionId == session.Id && session.LastActivityAtUtc >= activeSince)
                    session.Touch(now);

                continue;
            }

            visit = new AnalyticsVisit(snapshot.VisitId, snapshot.Path, snapshot.Locale, snapshot.Title,
                snapshot.ReferrerHost, snapshot.Source, snapshot.Medium, snapshot.Campaign, snapshot.Term,
                snapshot.Content, snapshot.Channel, now);
            if (session is null || session.LastActivityAtUtc < activeSince)
            {
                session = new AnalyticsSession(visitorId, now, visit, session);
                context.AnalyticsSessions.Add(session);
            }

            session.Observe(visit, now);
            visit.ApplySnapshot(snapshot.EngagementMs, snapshot.IsExit, now);
            context.AnalyticsVisits.Add(visit);
            knownVisits.Add(visit.Id, visit);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
