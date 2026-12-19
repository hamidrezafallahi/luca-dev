namespace Application.Common.Interfaces;

/// <summary>
/// Queues IndexNow notifications for public storefront paths after a successful commit.
/// Failures must never roll back or fail the originating content change.
/// </summary>
public interface IIndexNowNotifier
{
    Task NotifyAsync(IEnumerable<string> relativePaths, CancellationToken cancellationToken = default);
}
