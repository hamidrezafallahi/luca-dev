using Application.Common.IndexNow;
using Hangfire;
using Infrastructure.Services;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Jobs;

public sealed class IndexNowNotificationJob(
    IndexNowService indexNow,
    ILogger<IndexNowNotificationJob> logger)
{
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [30, 120, 300])]
    public async Task SubmitAsync(string[] urls)
    {
        try
        {
            await indexNow.SubmitAsync(urls ?? []);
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
