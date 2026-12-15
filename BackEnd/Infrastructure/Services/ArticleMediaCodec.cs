using Application.Capabilities.Content;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;

namespace OnlineShop.Infrastructure.Services;

/// <summary>Bounded raster decoding with an explicit decoder allowlist; never accepts a path or remote URL.</summary>
public sealed class ArticleMediaCodec : IArticleMediaCodec
{
    private static readonly DecoderOptions Options = new()
    {
        Configuration = new Configuration(new JpegConfigurationModule(), new PngConfigurationModule()),
        SkipMetadata = true,
        MaxFrames = 1
    };

    private static bool ValidSize(int width, int height) => width > 0 && height > 0 &&
        width <= ArticleAssetLimits.MaxDimension && height <= ArticleAssetLimits.MaxDimension &&
        (long)width * height <= ArticleAssetLimits.MaxPixels;

    public async Task<PreparedArticleThumbnail?> PrepareAsync(byte[] source, CancellationToken ct)
    {
        if (source.Length is 0 or > ArticleAssetLimits.MaxImageBytes) return null;
        try
        {
            using var input = new MemoryStream(source, writable: false);
            var info = await Image.IdentifyAsync(Options, input, ct);
            if (info is null || !ValidSize(info.Width, info.Height)) return null;
            input.Position = 0;
            using var image = await Image.LoadAsync<Rgba32>(Options, input, ct);
            if (!ValidSize(image.Width, image.Height) || image.Frames.Count != 1) return null;
            // Do not decode TIFF/GIF/WebP inputs or preserve source metadata.
            using var output = new MemoryStream();
            await image.SaveAsync(output, new WebpEncoder
            {
                Quality = 75, FileFormat = WebpFileFormatType.Lossy, SkipMetadata = true
            }, ct);
            return output.Length is > 0 and <= ArticleAssetLimits.MaxImageBytes
                ? new PreparedArticleThumbnail(output.ToArray(), image.Width, image.Height) : null;
        }
        catch (Exception ex) when (ex is ImageFormatException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }
}
