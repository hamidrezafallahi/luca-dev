using Application.Common.IndexNow;
using Application.Common.Interfaces;
using Application.Interfaces;
using Infrastructure.Jobs;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Services;

public sealed class IndexNowNotifier(
    IndexNowService indexNow,
    IBackgroundJobService jobs,
    ILogger<IndexNowNotifier> logger) : IIndexNowNotifier
{
    public Task NotifyAsync(IEnumerable<string> relativePaths, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!indexNow.IsConfigured)
                return Task.CompletedTask;

            var urls = IndexNowUrlPolicy.ExpandPublicUrls(indexNow.SiteUrl, relativePaths);
            if (urls.Count == 0)
                return Task.CompletedTask;

            var payload = urls.ToArray();
            try
            {
                jobs.Enqueue<IndexNowNotificationJob>(job => job.SubmitAsync(payload));
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "IndexNow Hangfire enqueue failed; submitting {Count} URL(s) without blocking publish.", payload.Length);
                _ = SubmitFallbackAsync(payload);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "IndexNow notification dispatch failed after a successful content change.");
        }

        return Task.CompletedTask;
    }

    private async Task SubmitFallbackAsync(string[] urls)
    {
        try
        {
            await indexNow.SubmitAsync(urls);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "IndexNow fallback submission failed for {Count} URL(s).", urls.Length);
        }
    }
}
