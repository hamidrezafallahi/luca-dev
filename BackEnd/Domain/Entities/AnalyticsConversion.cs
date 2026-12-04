namespace OnlineShop.Domain.Entities;

public sealed class AnalyticsConversion
{
    private AnalyticsConversion() { }

    public AnalyticsConversion(string kind, int businessId, AnalyticsVisit? visit, DateTime now)
    {
        Kind = kind;
        BusinessId = businessId;
        CreatedAtUtc = now;
        SessionId = visit?.SessionId;
        Path = visit?.Path;
        Locale = visit?.Locale;
        Source = visit?.Session.FirstSource;
        Medium = visit?.Session.FirstMedium;
        Campaign = visit?.Session.FirstCampaign;
        Channel = visit?.Session.FirstChannel;
        if (kind == "lead_submit")
            Confirm(now);
    }

    public string Kind { get; private set; } = null!;
    public int BusinessId { get; private set; }
    public Guid? SessionId { get; private set; }
    public string? Path { get; private set; }
    public string? Locale { get; private set; }
    public string? Source { get; private set; }
    public string? Medium { get; private set; }
    public string? Campaign { get; private set; }
    public string? Channel { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ConfirmedAtUtc { get; private set; }

    public void Confirm(DateTime now) => ConfirmedAtUtc ??= now;
}
