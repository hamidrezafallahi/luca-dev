using Application.Dtos;

namespace Application.Common.Interfaces;

public interface IIndexNowHistory
{
    Task<Guid> BeginAsync(IReadOnlyList<string> urls, CancellationToken cancellationToken);
    Task CompleteAsync(Guid batchId, string status, int? httpStatusCode, string? errorMessage);
    Task<IndexNowHistoryPageDto> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken);
}
