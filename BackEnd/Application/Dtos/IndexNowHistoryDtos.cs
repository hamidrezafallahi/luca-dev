namespace Application.Dtos;

public sealed record IndexNowHistoryUrlDto(long Id, string Url);

public sealed record IndexNowHistoryItemDto(Guid BatchId, IReadOnlyList<IndexNowHistoryUrlDto> Urls,
    DateTime CreatedAtUtc, DateTime? CompletedAtUtc, string Status, int? HttpStatusCode,
    string? ErrorMessage, string? JobId, int? AttemptNumber, string? Endpoint)
{
    public long Id => Urls[0].Id;
    public string Url => Urls[0].Url;
    public long? DurationMilliseconds => CompletedAtUtc.HasValue
        ? (long)(CompletedAtUtc.Value - CreatedAtUtc).TotalMilliseconds : null;
}

public sealed record IndexNowHistoryPageDto(IReadOnlyList<IndexNowHistoryItemDto> Items, int TotalCount,
    int Page, int PageSize);
