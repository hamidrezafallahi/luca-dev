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
    public async Task NotifyAsync(IEnumerable<string> relativePaths, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!indexNow.IsConfigured)
                return;

            var urls = IndexNowUrlPolicy.ExpandPublicUrls(indexNow.SiteUrl, relativePaths);
            if (urls.Count == 0)
                return;

            var payload = urls.ToArray();
            try
            {
                jobs.Enqueue<IndexNowNotificationJob>(job => job.SubmitTrackedAsync(payload, null!));
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "IndexNow Hangfire enqueue failed; submitting {Count} URL(s) directly after publish.", payload.Length);
                await SubmitFallbackAsync(payload);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "IndexNow notification dispatch failed after a successful content change.");
        }

    }

    private async Task SubmitFallbackAsync(string[] urls)
    {
        try
        {
            await indexNow.SubmitAsync(urls, attemptNumber: 1);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "IndexNow fallback submission failed for {Count} URL(s).", urls.Length);
        }
    }
}
