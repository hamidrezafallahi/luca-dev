namespace OnlineShop.Domain.Entities;

public sealed class AnalyticsSession
{
    private AnalyticsSession() { }

    public AnalyticsSession(Guid visitorId, DateTime now, AnalyticsVisit visit, AnalyticsSession? previous)
    {
        Id = Guid.NewGuid();
        VisitorId = visitorId;
        StartedAtUtc = LastActivityAtUtc = now;
        FirstSource = visit.Source;
        FirstMedium = visit.Medium;
        FirstCampaign = visit.Campaign;
        FirstChannel = visit.Channel;
        LastSource = previous?.LastSource;
        LastMedium = previous?.LastMedium;
        LastCampaign = previous?.LastCampaign;
        LastChannel = previous?.LastChannel;
    }

    public Guid Id { get; private set; }
    public Guid VisitorId { get; private set; }
    public DateTime StartedAtUtc { get; private set; }
    public DateTime LastActivityAtUtc { get; private set; }
    public string? FirstSource { get; private set; }
    public string? FirstMedium { get; private set; }
    public string? FirstCampaign { get; private set; }
    public string FirstChannel { get; private set; } = "direct";
    public string? LastSource { get; private set; }
    public string? LastMedium { get; private set; }
    public string? LastCampaign { get; private set; }
    public string? LastChannel { get; private set; }
    public int VisitCount { get; private set; }
    public IReadOnlyCollection<AnalyticsVisit> Visits { get; } = new List<AnalyticsVisit>();

    public void Observe(AnalyticsVisit visit, DateTime now)
    {
        visit.AssignSession(this, ++VisitCount);
        Touch(now);
        if (visit.Channel == "direct")
            return;

        LastSource = visit.Source;
        LastMedium = visit.Medium;
        LastCampaign = visit.Campaign;
        LastChannel = visit.Channel;
    }

    public void Touch(DateTime now)
    {
        if (now > LastActivityAtUtc)
            LastActivityAtUtc = now;
    }
}
