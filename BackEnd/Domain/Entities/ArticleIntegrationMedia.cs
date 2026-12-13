namespace OnlineShop.Domain.Entities;

/// <summary>Immutable sanitized thumbnail, private until the linked revision is live.</summary>
public sealed class ArticleIntegrationMedia
{
    private ArticleIntegrationMedia() { }
    public int BlogId { get; private set; }
    public Blog Blog { get; private set; } = null!;
    public string Sha256 { get; private set; } = null!;
    public byte[] Bytes { get; private set; } = null!;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public static ArticleIntegrationMedia Create(int blogId, string hash, byte[] bytes, int width, int height) =>
        new() { BlogId = blogId, Sha256 = hash, Bytes = bytes.ToArray(), Width = width, Height = height };
}
