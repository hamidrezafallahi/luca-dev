namespace OnlineShop.Domain.Entities;

public sealed class AnalyticsVisit
{
    public const long MaxEngagementMs = 24 * 60 * 60 * 1000;
    private const long DeliveryToleranceMs = 30_000;

    private AnalyticsVisit() { }

    public AnalyticsVisit(Guid id, string path, string locale, string? title, string? referrerHost,
        string? source, string? medium, string? campaign, string? term, string? content, string channel, DateTime now)
    {
        Id = id;
        Path = path;
        Locale = locale;
        Title = title;
        ReferrerHost = referrerHost;
        Source = source;
        Medium = medium;
        Campaign = campaign;
        Term = term;
        Content = content;
        Channel = channel;
        EnteredAtUtc = LastSeenAtUtc = now;
    }

    public Guid Id { get; private set; }
    public Guid SessionId { get; private set; }
    public AnalyticsSession Session { get; private set; } = null!;
    public int SessionPosition { get; private set; }
    public string Path { get; private set; } = null!;
    public string Locale { get; private set; } = null!;
    public string? Title { get; private set; }
    public string? ReferrerHost { get; private set; }
    public string? Source { get; private set; }
    public string? Medium { get; private set; }
    public string? Campaign { get; private set; }
    public string? Term { get; private set; }
    public string? Content { get; private set; }
    public string Channel { get; private set; } = "direct";
    public DateTime EnteredAtUtc { get; private set; }
    public DateTime LastSeenAtUtc { get; private set; }
    public DateTime? ExitedAtUtc { get; private set; }
    public long EngagementMs { get; private set; }
    public long ReportedEngagementMs { get; private set; }

    internal void AssignSession(AnalyticsSession session, int position)
    {
        Session = session;
        SessionId = session.Id;
        SessionPosition = position;
    }

    public bool ApplySnapshot(long engagementMs, bool exit, DateTime now)
    {
        var addedEngagement = engagementMs > ReportedEngagementMs;
        var firstExit = exit && ExitedAtUtc is null;
        if (!addedEngagement && !firstExit)
            return false;

        if (addedEngagement)
        {
            var reportedDelta = engagementMs - ReportedEngagementMs;
            var observedDurationMs = Math.Max(0L, (long)(now - EnteredAtUtc).TotalMilliseconds);
            var remainingAllowance = Math.Max(0, observedDurationMs + DeliveryToleranceMs - EngagementMs);
            EngagementMs += Math.Min(reportedDelta, remainingAllowance);
            ReportedEngagementMs = engagementMs;
        }
        if (firstExit)
            ExitedAtUtc = now;
        LastSeenAtUtc = now;
        return true;
    }
}
