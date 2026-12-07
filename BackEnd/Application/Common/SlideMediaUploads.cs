using Application.Common.Interfaces;
using Microsoft.AspNetCore.Http;
using OnlineShop.Domain.Common;
using Services.Services.Uploader.DTO;

namespace Application.Common;

/// <summary>Tracks newly written files so failed database edits can remove them.</summary>
internal sealed class SlideMediaUploads(IUploaderService uploader, int slideId)
{
    private readonly string _folder = UploadPaths.LandingSlides(slideId);
    private readonly List<string> _staged = [];

    public async Task<string?> Image(IFormFile? file)
    {
        if (file is not { Length: > 0 }) return null;
        return Track(await uploader.UploadAsWebp(new UploadDTO { File = file, Path = _folder }),
            "آپلود تصویر بنر ناموفق بود.");
    }

    public async Task<string?> Video(IFormFile? file, CancellationToken cancellationToken, bool validateSignature = false)
    {
        if (file is not { Length: > 0 }) return null;
        if (validateSignature && !await HasVideoSignature(file, cancellationToken))
            throw new DomainException("محتوای فایل ویدیو معتبر نیست. فایل MP4 یا WebM سالم انتخاب کنید.");

        return Track(await uploader.UploadVideo(new UploadDTO { File = file, Path = _folder }),
            "آپلود ویدیو ناموفق بود (فقط mp4/webm تا ۳۰ مگابایت).");
    }

    public async Task Discard()
    {
        foreach (var path in _staged)
            await uploader.DeleteStoredFile(path, _folder);
    }

    public async Task RemoveReplaced(IEnumerable<string?> before, IEnumerable<string?> after)
    {
        foreach (var path in before.Except(after))
        {
            if (!string.IsNullOrWhiteSpace(path))
                await uploader.DeleteStoredFile(path, _folder);
        }
    }

    private string Track(string? path, string error)
    {
        if (!UploadPaths.IsStoredPath(path))
            throw new DomainException(error);

        _staged.Add(path!);
        return path!;
    }

    private static async Task<bool> HasVideoSignature(IFormFile file, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        var header = new byte[256];
        var bytesRead = await stream.ReadAtLeastAsync(header, header.Length, false, cancellationToken);
        var extension = Path.GetExtension(file.FileName);
        if (extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            return bytesRead >= 12 && header.AsSpan(4, 4).SequenceEqual("ftyp"u8);

        return extension.Equals(".webm", StringComparison.OrdinalIgnoreCase) && bytesRead >= 8 &&
            header[0] == 0x1A && header[1] == 0x45 && header[2] == 0xDF && header[3] == 0xA3 &&
            header.AsSpan(4, bytesRead - 4).IndexOf("webm"u8) >= 0;
    }
}