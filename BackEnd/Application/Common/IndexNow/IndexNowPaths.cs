using Application.Common.Interfaces;

namespace Application.Common.IndexNow;

public static class IndexNowPaths
{
    public const string Home = "";
    public const string Faq = "faq";
    public const string Story = "story";

    public static string Product(string? slug) => Join("products", slug);
    public static string Blog(string? slug) => Join("blog", slug);
    public static string Category(string? slug) => Join("categories", slug);
    public static string Brand(string? slug) => Join("brands", slug);
    public static string Tag(string? slug) => Join("tags", slug);
    public static string Discount(int id) => id > 0 ? $"discounts/{id}" : string.Empty;

    public static async Task NotifyAsync(
        IIndexNowNotifier? notifier,
        CancellationToken cancellationToken,
        params string?[] paths)
    {
        if (notifier is null)
            return;

        var unique = paths
            .Where(path => path is not null)
            .Select(path => path!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (unique.Length == 0)
            return;

        try
        {
            await notifier.NotifyAsync(unique, cancellationToken);
        }
        catch
        {
            // Publishing must succeed even if notification dispatch fails.
        }
    }

    private static string Join(string prefix, string? slug)
    {
        var value = slug?.Trim().Trim('/');
        return string.IsNullOrWhiteSpace(value) ? string.Empty : $"{prefix}/{value}";
    }
}
