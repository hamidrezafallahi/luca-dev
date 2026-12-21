using Application.Common.IndexNow;
using Hangfire;
using Hangfire.Server;
using Infrastructure.Services;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Jobs;

public sealed class IndexNowNotificationJob(
    IndexNowService indexNow,
    ILogger<IndexNowNotificationJob> logger)
{
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [30, 120, 300])]
    public Task SubmitAsync(string[] urls) => SubmitCoreAsync(urls, null, null);

    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [30, 120, 300])]
    public Task SubmitTrackedAsync(string[] urls, PerformContext context) => SubmitCoreAsync(urls,
        context?.BackgroundJob.Id, context == null ? null : context.GetJobParameter<int>("RetryCount") + 1);

    private async Task SubmitCoreAsync(string[] urls, string? jobId, int? attemptNumber)
    {
        try
        {
            await indexNow.SubmitAsync(urls ?? [], jobId: jobId, attemptNumber: attemptNumber);
        }
        catch (IndexNowRetryableException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "IndexNow job failed with a non-retryable error.");
        }
    }
}
