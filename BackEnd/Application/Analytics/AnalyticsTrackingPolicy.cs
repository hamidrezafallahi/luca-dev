using System.Globalization;
using System.Net;
using System.Net.Sockets;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;

namespace Application.Analytics;

public static class AnalyticsTrackingPolicy
{
    private static readonly HashSet<string> PublicPages = new(StringComparer.OrdinalIgnoreCase)
        { "story", "faq", "sitemap", "cooperation", "shoppingcart", "checkout" };
    private static readonly HashSet<string> CatalogPages = new(StringComparer.OrdinalIgnoreCase)
        { "products", "brands", "categories", "discounts", "blog", "suppliers", "tags" };
    private static readonly string[] AutomatedAgentMarkers =
        ["bot", "crawler", "spider", "slurp", "headless", "preview", "lighthouse", "curl/", "wget/"];
    private static readonly string[] SearchDomains =
        ["google.com", "google.co.uk", "bing.com", "yahoo.com", "duckduckgo.com", "yandex.com", "baidu.com"];
    private static readonly string[] SocialDomains =
        ["facebook.com", "instagram.com", "t.co", "x.com", "twitter.com", "linkedin.com", "t.me", "youtube.com",
         "pinterest.com", "reddit.com", "tiktok.com", "threads.net", "whatsapp.com"];

    public static bool IsAutomation(string userAgent) =>
        string.IsNullOrWhiteSpace(userAgent) ||
        AutomatedAgentMarkers.Any(marker => userAgent.Contains(marker, StringComparison.OrdinalIgnoreCase));

    public static bool IsInternalAddress(IPAddress? address, string[] configuredNetworks)
    {
        if (address is null)
            return false;

        return configuredNetworks.Any(value =>
            IPNetwork.TryParse(value, out var network) &&
            (network.Contains(address) ||
                (address.IsIPv4MappedToIPv6 && network.Contains(address.MapToIPv4())) ||
                (address.AddressFamily == AddressFamily.InterNetwork && network.BaseAddress.IsIPv4MappedToIPv6 &&
                    network.Contains(address.MapToIPv6()))));
    }

    public static bool TryNormalizeNetwork(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 64 || value.Contains('%') ||
            !IPNetwork.TryParse(value.Trim(), out var network))
            return false;

        normalized = network.ToString();
        return true;
    }

    public static bool TryNormalizeReferrerHost(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 253 || value.Any(char.IsControl))
            return false;

        try
        {
            var ascii = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(value.Trim().TrimEnd('.'));
            if (!ascii.Contains('.') || ascii.Length > 253 || Uri.CheckHostName(ascii) != UriHostNameType.Dns)
                return false;

            normalized = ascii.ToLowerInvariant();
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public static bool IsExcluded(string decodedPath, string locale, string[] exclusions)
    {
        var pathWithoutLocale = decodedPath.Length <= locale.Length + 1 ? "/" : decodedPath[(locale.Length + 1)..];
        var segments = pathWithoutLocale[1..].Split('/');
        var isStorefrontPage = pathWithoutLocale == "/" ||
            (segments.Length == 1 && PublicPages.Contains(segments[0])) ||
            (segments.Length <= 2 && CatalogPages.Contains(segments[0]));
        return !isStorefrontPage ||
            exclusions.Any(prefix => MatchesPath(decodedPath, prefix) || MatchesPath(pathWithoutLocale, prefix));
    }

    public static bool TryNormalizePath(string? input, out string normalized, out string decoded)
    {
        normalized = decoded = string.Empty;
        if (string.IsNullOrEmpty(input) || input.Length > 512 || input[0] != '/' ||
            input.StartsWith("//", StringComparison.Ordinal) || input.Contains('\\') ||
            input.Contains("%2f", StringComparison.OrdinalIgnoreCase))
            return false;

        decoded = Uri.UnescapeDataString(input);
        if (decoded.Contains('%') || decoded.Contains('?') || decoded.Contains('#') || decoded.Contains('\\') ||
            decoded.Contains("//", StringComparison.Ordinal) || decoded.Any(char.IsControl) ||
            decoded.Split('/').Any(segment => segment is "." or ".."))
            return false;

        decoded = decoded.TrimEnd('/');
        if (decoded.Length == 0)
            decoded = "/";

        // Canonicalize equivalent escaped and unescaped path segments.
        normalized = string.Join('/', decoded.Split('/').Select(Uri.EscapeDataString));
        return normalized.Length <= 512;
    }

    public static bool TryCreateSnapshot(AnalyticsVisitInput input, string requestHost,
        AnalyticsSettings settings, out AnalyticsVisitSnapshot? snapshot)
    {
        snapshot = null;
        if (input.VisitId == Guid.Empty || input.Locale is not ("fa" or "en") ||
            input.EngagementMs is < 0 or > AnalyticsVisit.MaxEngagementMs ||
            input.Kind is not ("page_view" or "engagement" or "exit") ||
            !TryNormalizePath(input.Path, out var normalizedPath, out var decodedPath) ||
            !MatchesPath(decodedPath, "/" + input.Locale) ||
            !ValidLabel(input.Title, 200) || !ValidLabel(input.Source, 80) || !ValidLabel(input.Medium, 80) ||
            !ValidLabel(input.Campaign, 120) || !ValidLabel(input.Term, 120) || !ValidLabel(input.Content, 120))
            return false;

        string? referrer = null;
        if (input.ReferrerHost is not null)
        {
            if (!TryNormalizeReferrerHost(input.ReferrerHost, out referrer))
                return false;

            if (settings.ExcludedReferrers.Any(domain => HasDomain(referrer, domain)))
                return true;
            if (string.Equals(referrer, requestHost, StringComparison.OrdinalIgnoreCase))
                referrer = null;
        }
        if (IsExcluded(decodedPath, input.Locale, settings.ExcludedPaths))
            return true;

        string? Utm(string key, string? value) => settings.AllowedUtmParameters.Contains(key) ? Clean(value) : null;
        var source = Utm("utm_source", input.Source);
        var medium = Utm("utm_medium", input.Medium)?.ToLowerInvariant();
        var campaign = Utm("utm_campaign", input.Campaign);
        var channel = Classify(referrer, source, medium, campaign);
        snapshot = new AnalyticsVisitSnapshot(
            input.VisitId, normalizedPath, input.Locale, Clean(input.Title), referrer,
            source ?? referrer, medium ?? (channel is "direct" or "other" ? null : channel), campaign,
            Utm("utm_term", input.Term), Utm("utm_content", input.Content), channel,
            settings.TrackEngagement ? input.EngagementMs : 0, input.Kind == "exit");
        return true;
    }

    private static bool ValidText(string? value, int maxLength) =>
        value is null || (value.Length <= maxLength && !value.Any(char.IsControl));

    private static bool ValidLabel(string? value, int maxLength) =>
        ValidText(value, maxLength) && (value is null || (!value.Contains('@') && !value.Contains("://", StringComparison.Ordinal)));

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool MatchesPath(string path, string prefix) =>
        prefix == "/" || path.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);

    private static bool HasDomain(string? host, string domain) =>
        host is not null && (host == domain || host.EndsWith("." + domain, StringComparison.Ordinal));

    private static string Classify(string? referrer, string? source, string? medium, string? campaign) =>
        medium switch
        {
            "cpc" or "ppc" or "cpm" or "paid" or "paid_search" or "paid_social" or "display" => "paid",
            "email" or "newsletter" => "email",
            "social" or "social_media" or "social-network" => "social",
            "organic" or "organic_search" => "organic",
            "referral" => "referral",
            null when SearchDomains.Any(domain => HasDomain(referrer, domain)) => "organic",
            null when SocialDomains.Any(domain => HasDomain(referrer, domain)) => "social",
            null when source is null && campaign is null => referrer is null ? "direct" : "referral",
            _ => "other"
        };
}
