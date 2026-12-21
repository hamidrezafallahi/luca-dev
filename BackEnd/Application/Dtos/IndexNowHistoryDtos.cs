namespace Application.Dtos;

public sealed record IndexNowHistoryItemDto(long Id, Guid BatchId, string Url, DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc, string Status, int? HttpStatusCode, string? ErrorMessage);

public sealed record IndexNowHistoryPageDto(IReadOnlyList<IndexNowHistoryItemDto> Items, int TotalCount,
    int Page, int PageSize);
