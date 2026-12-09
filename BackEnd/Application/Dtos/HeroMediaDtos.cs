using OnlineShop.Domain.Entities;
using Application.Common;

namespace Application.Dtos;

/// <summary>A Hero preset image, video, card, slide, or parallax layer.</summary>
public sealed record HeroMediaItemDto(
    int Id,
    string Preset,
    string Role,
    int DisplayOrder,
    string? DesktopImageUrl,
    string? MobileImageUrl,
    string? DesktopVideoUrl,
    string? MobileVideoUrl,
    string? LinkUrl,
    string? AltFa,
    string? AltEn,
    string? CaptionFa,
    string? CaptionEn,
    int FocalX,
    int FocalY,
    int? ScrollStrength,
    int? ExtendSections,
    int CopyX,
    int CopyY)
{
    internal static HeroMediaItemDto FromEntity(HeroPresetMedia media) => new(
        media.Id,
        HeroDisplayTypeCodec.ToApi(media.Preset),
        media.Role.ToString().ToLowerInvariant(),
        media.DisplayOrder,
        media.DesktopImageUrl,
        media.MobileImageUrl,
        media.DesktopVideoUrl,
        media.MobileVideoUrl,
        media.LinkUrl,
        media.AltFa,
        media.AltEn,
        media.CaptionFa,
        media.CaptionEn,
        media.FocalX,
        media.FocalY,
        media.ScrollStrength,
        media.ExtendSections,
        media.CopyX,
        media.CopyY);
}