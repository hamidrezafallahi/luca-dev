using System.Text.RegularExpressions;

namespace Application.Common.IndexNow;

/// <summary>
/// Canonical public URL rules for IndexNow. Only localized, indexable storefront
/// URLs on the configured host are accepted.
/// </summary>
public static class IndexNowUrlPolicy
{
    public static readonly string[] Locales = ["fa", "en"];

    private static readonly Regex KeyPattern = new("^[A-Za-z0-9-]{8,128}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] PrivatePrefixes =
    [
        "/api",
        "/auth",
        "/hangfire",
        "/mcp",
        "/health",
        "/fa/admin",
        "/en/admin",
        "/fa/checkout",
        "/en/checkout",
        "/fa/shoppingCart",
        "/en/shoppingCart",
        "/fa/payment",
        "/en/payment",
        "/fa/order",
        "/en/order",
        "/fa/auth",
        "/en/auth"
    ];

    public static bool IsValidKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && KeyPattern.IsMatch(key.Trim());

    public static bool TryCreateSiteUri(string? siteUrl, out Uri site)
    {
        site = null!;
        if (!Uri.TryCreate(siteUrl?.Trim(), UriKind.Absolute, out var uri))
            return false;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            return false;
        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            return false;
        site = uri;
        return true;
    }

    public static IReadOnlyList<string> ExpandPublicUrls(string siteUrl, IEnumerable<string> relativePaths)
    {
        if (!TryCreateSiteUri(siteUrl, out var site))
            return [];

        var urls = new List<string>();
        foreach (var raw in relativePaths)
        {
            foreach (var candidate in ExpandOne(site, raw))
            {
                if (TryNormalizePublicUrl(siteUrl, candidate, out var normalized) &&
                    !urls.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                {
                    urls.Add(normalized);
                }
            }
        }

        return urls;
    }

    public static bool TryNormalizePublicUrl(string siteUrl, string? url, out string normalized)
    {
        normalized = string.Empty;
        if (!TryCreateSiteUri(siteUrl, out var site) || string.IsNullOrWhiteSpace(url))
            return false;

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            var relative = url.Trim();
            if (!relative.StartsWith('/'))
                relative = "/" + relative;
            if (!Uri.TryCreate(site, relative, out uri))
                return false;
        }

        if (!string.Equals(uri.Host, site.Host, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo))
            return false;
        if (uri.Scheme != site.Scheme && !(site.Scheme == Uri.UriSchemeHttps && uri.Scheme == Uri.UriSchemeHttps))
            return false;

        var path = uri.AbsolutePath.TrimEnd('/');
        if (string.IsNullOrEmpty(path))
            path = "/";

        if (IsPrivatePath(path) || !IsLocalizedPublicPath(path))
            return false;

        var builder = new UriBuilder(site.Scheme, site.Host, site.IsDefaultPort ? -1 : site.Port, path);
        normalized = builder.Uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        if (path is "/fa" or "/en")
            normalized = $"{site.Scheme}://{site.Authority}/{path.TrimStart('/')}";
        return true;
    }

    public static bool IsRetryableStatus(int statusCode) =>
        statusCode == 408 || statusCode == 429 || statusCode >= 500;

    public static bool IsAcceptedStatus(int statusCode) =>
        statusCode is 200 or 202;

    private static IEnumerable<string> ExpandOne(Uri site, string? raw)
    {
        var value = (raw ?? string.Empty).Trim();
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            yield return value;
            yield break;
        }

        var path = value.Trim('/');
        if (path.StartsWith("fa/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("en/", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("fa", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("en", StringComparison.OrdinalIgnoreCase))
        {
            yield return new Uri(site, path).AbsoluteUri;
            yield break;
        }

        foreach (var locale in Locales)
        {
            var localized = string.IsNullOrEmpty(path) ? locale : $"{locale}/{path}";
            yield return new Uri(EnsureTrailingSlash(site), localized).AbsoluteUri;
        }
    }

    private static Uri EnsureTrailingSlash(Uri site)
    {
        var text = site.GetLeftPart(UriPartial.Authority).TrimEnd('/') + "/";
        return new Uri(text);
    }

    private static bool IsLocalizedPublicPath(string path)
    {
        if (path is "/fa" or "/en")
            return true;
        return path.StartsWith("/fa/", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/en/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPrivatePath(string path)
    {
        foreach (var prefix in PrivatePrefixes)
        {
            if (path.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return path.Contains("/admin/", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith("/admin", StringComparison.OrdinalIgnoreCase);
    }
}
