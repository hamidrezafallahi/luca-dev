using Common;
using MediatR;

namespace Application.Analytics;

/// <summary>Filters a store analytics report in local reporting dates, with an exclusive end.</summary>
public sealed record AnalyticsReportFilter
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public string GroupBy { get; init; } = "page";
    public string? Path { get; init; }
    public string? Locale { get; init; }
    public string? Source { get; init; }
    public string? Campaign { get; init; }
    public string? PageType { get; init; }
    public string Sort { get; init; } = "views";
    public int Page { get; init; } = 1;
    public int Size { get; init; } = 25;
}

/// <summary>Traffic, engagement, and conversion measurements for a report interval or segment.</summary>
public sealed record AnalyticsReportMetrics(
    long Views,
    long Sessions,
    long UniqueVisitors,
    long UniqueViews,
    decimal AverageEngagementMs,
    decimal AverageSessionEngagementMs,
    long EngagedSessions,
    long Conversions,
    decimal ConversionRate,
    long LandingViews,
    long ExitViews);

/// <summary>Measurements for a local calendar date.</summary>
public sealed record AnalyticsReportDay(DateOnly Date, AnalyticsReportMetrics Metrics);

/// <summary>Measurements and labels for one segment in the selected breakdown.</summary>
public sealed record AnalyticsReportRow(string Key, AnalyticsReportMetrics Metrics)
{
    public string? Title { get; init; }
    public string? Source { get; init; }
    public string? Medium { get; init; }
    public string? Path { get; init; }
    public string? Locale { get; init; }
    public string? PageType { get; init; }
    public string? LandingPath { get; init; }
    public string? Campaign { get; init; }
}

/// <summary>Current and previous period totals, a daily series, and one page of breakdown rows.</summary>
public sealed record AnalyticsReportResponse(
    DateOnly From,
    DateOnly ToExclusive,
    string TimeZone,
    AnalyticsReportMetrics Totals,
    AnalyticsReportMetrics PreviousTotals,
    IReadOnlyList<AnalyticsReportDay> Daily,
    IReadOnlyList<AnalyticsReportRow> Rows,
    long TotalRows);

public interface IAnalyticsReportRepository
{
    Task<AnalyticsReportResponse> GetReportAsync(
        AnalyticsReportFilter filter, CancellationToken cancellationToken);
}

public sealed record GetAnalyticsReportQuery(AnalyticsReportFilter Filter)
    : IRequest<ServiceResult<AnalyticsReportResponse>>;

public sealed class GetAnalyticsReportQueryHandler(IAnalyticsReportRepository repository)
    : IRequestHandler<GetAnalyticsReportQuery, ServiceResult<AnalyticsReportResponse>>
{
    public async Task<ServiceResult<AnalyticsReportResponse>> Handle(
        GetAnalyticsReportQuery request, CancellationToken cancellationToken)
    {
        var filter = request.Filter;
        if (filter.GroupBy is not ("page" or "source" or "campaign" or "conversion") ||
            filter.Sort is not ("views" or "sessions" or "visitors" or "engagement" or "conversions") ||
            filter.Page is < 1 or > 10_000 ||
            filter.Size is < 1 or > 100 ||
            filter.Path is { Length: > 512 } ||
            filter.Path is { } path && (!path.StartsWith('/') || path.StartsWith("//") || path.Contains('?') || path.Contains('#')) ||
            filter.Locale is not (null or "en" or "fa") ||
            filter.Source is { Length: > 128 } ||
            filter.Campaign is { Length: > 128 } ||
            filter.PageType is { Length: > 80 })
        {
            return ServiceResult<AnalyticsReportResponse>.Failed("فیلتر گزارش تحلیل بازدید معتبر نیست.");
        }

        var earliestDate = new DateOnly(1900, 1, 1);
        var latestDate = new DateOnly(9998, 12, 31);
        if (filter.From < earliestDate || filter.To < earliestDate ||
            filter.From > latestDate || filter.To > latestDate ||
            filter is { From: { } from, To: { } to } && (to.DayNumber - from.DayNumber is < 1 or > 366))
        {
            return ServiceResult<AnalyticsReportResponse>.Failed("بازهٔ گزارش تحلیل بازدید باید بین ۱ و ۳۶۶ روز باشد.");
        }

        return ServiceResult<AnalyticsReportResponse>.Ok(
            await repository.GetReportAsync(filter, cancellationToken));
    }
}
