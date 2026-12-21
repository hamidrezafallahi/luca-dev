using Application.Dtos;

namespace Application.Common.Interfaces;

public interface IIndexNowHistory
{
    Task<Guid> BeginAsync(IReadOnlyList<string> urls, CancellationToken cancellationToken,
        string? jobId = null, int? attemptNumber = null, string? endpoint = null);
    Task CompleteAsync(Guid batchId, string status, int? httpStatusCode, string? errorMessage);
    Task<IndexNowHistoryPageDto> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken);
}
