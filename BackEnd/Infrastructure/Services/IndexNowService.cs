using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Application.Common.IndexNow;
using Application.Common.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Services;

public sealed class IndexNowService(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IMemoryCache cache,
    ILogger<IndexNowService> logger,
    IIndexNowHistory history)
{
    public const string HttpClientName = "IndexNow";
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(2);

    public bool IsConfigured
    {
        get
        {
            if (!configuration.GetValue("IndexNow:Enabled", false))
                return false;
            if (!IndexNowUrlPolicy.IsValidKey(configuration["IndexNow:Key"]))
                return false;
            return IndexNowUrlPolicy.TryCreateSiteUri(SiteUrl, out _);
        }
    }

    public string SiteUrl =>
        configuration["IndexNow:SiteUrl"]
        ?? configuration["SeoOps:SitePublicUrl"]
        ?? configuration["NEXT_PUBLIC_SITE_URL"]
        ?? string.Empty;

    public string Endpoint =>
        string.IsNullOrWhiteSpace(configuration["IndexNow:Endpoint"])
            ? "https://api.indexnow.org/indexnow"
            : configuration["IndexNow:Endpoint"]!.Trim();

    public async Task SubmitAsync(IReadOnlyList<string> urls, CancellationToken cancellationToken = default,
        string? jobId = null, int? attemptNumber = null)
    {
        if (!IsConfigured)
        {
            logger.LogDebug("IndexNow is disabled or not configured; skipping notification.");
            return;
        }

        var accepted = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var url in urls)
        {
            if (!IndexNowUrlPolicy.TryNormalizePublicUrl(SiteUrl, url, out var normalized))
            {
                logger.LogInformation("IndexNow skipped a non-canonical or private URL.");
                continue;
            }

            if (!seen.Add(normalized))
                continue;

            var cacheKey = "indexnow:" + normalized;
            if (cache.TryGetValue(cacheKey, out _))
                continue;

            accepted.Add(normalized);
        }

        if (accepted.Count == 0)
            return;

        if (!IndexNowUrlPolicy.TryCreateSiteUri(SiteUrl, out var site))
            return;

        var key = configuration["IndexNow:Key"]!.Trim();
        var payload = new IndexNowPayload
        {
            Host = site.Host,
            Key = key,
            KeyLocation = $"{site.GetLeftPart(UriPartial.Authority).TrimEnd('/')}/{key}.txt",
            UrlList = accepted
        };

        Guid batchId;
        try
        {
            // Store only the endpoint authority and path, without credentials or query values.
            var endpoint = Uri.TryCreate(Endpoint, UriKind.Absolute, out var address)
                ? new UriBuilder(address) { UserName = "", Password = "", Query = "", Fragment = "" }.Uri.GetLeftPart(UriPartial.Path)
                : null;
            batchId = await history.BeginAsync(accepted, cancellationToken, jobId, attemptNumber, endpoint);
        }
        catch (Exception ex)
        {
            throw new IndexNowRetryableException("Unable to persist the IndexNow request before submission.", ex);
        }

        HttpResponseMessage response;
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            response = await client.PostAsJsonAsync(Endpoint, payload, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException)
        {
            await CompleteHistoryAsync(batchId, "RetryableFailure", null, "IndexNow endpoint was unreachable.");
            logger.LogWarning(ex, "IndexNow request failed for {Count} URL(s); the notification will be retried.", accepted.Count);
            throw new IndexNowRetryableException("IndexNow endpoint was unreachable.", ex);
        }
        catch (Exception)
        {
            await CompleteHistoryAsync(batchId, "SubmissionFailed", null, "The IndexNow request could not be sent.");
            throw;
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (IndexNowUrlPolicy.IsAcceptedStatus(status))
            {
                await CompleteHistoryAsync(batchId, "Accepted", status, null);
                foreach (var url in accepted)
                    cache.Set("indexnow:" + url, true, DuplicateWindow);

                logger.LogInformation(
                    "IndexNow accepted {Count} URL(s) with HTTP {StatusCode}. Acceptance is a receipt, not proof of indexing.",
                    accepted.Count,
                    status);
                return;
            }

            if (IndexNowUrlPolicy.IsRetryableStatus(status))
            {
                await CompleteHistoryAsync(batchId, "RetryableFailure", status, $"IndexNow returned HTTP {status}.");
                logger.LogWarning(
                    "IndexNow returned retryable HTTP {StatusCode} for {Count} URL(s).",
                    status,
                    accepted.Count);
                throw new IndexNowRetryableException($"IndexNow returned HTTP {status}.");
            }

            await CompleteHistoryAsync(batchId, "Rejected", status, $"IndexNow returned HTTP {status}.");
            logger.LogError(
                "IndexNow rejected {Count} URL(s) with HTTP {StatusCode}. The notification will not be retried.",
                accepted.Count,
                status);
        }
    }

    private async Task CompleteHistoryAsync(Guid batchId, string status, int? httpStatusCode, string? errorMessage)
    {
        try
        {
            await history.CompleteAsync(batchId, status, httpStatusCode, errorMessage);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "IndexNow batch {BatchId} result could not be persisted (status {Status}, HTTP {HttpStatusCode}).",
                batchId, status, httpStatusCode);
            throw new IndexNowRetryableException("Unable to persist the IndexNow request result.", ex);
        }
    }

    private sealed class IndexNowPayload
    {
        [JsonPropertyName("host")]
        public string Host { get; set; } = string.Empty;

        [JsonPropertyName("key")]
        public string Key { get; set; } = string.Empty;

        [JsonPropertyName("keyLocation")]
        public string KeyLocation { get; set; } = string.Empty;

        [JsonPropertyName("urlList")]
        public List<string> UrlList { get; set; } = [];
    }
}
