import type { HeroMediaItem, HeroResolvedSlide } from '@lib/heroContract';
import { toHeroHref } from '@lib/heroContract';
import { toMediaUrl } from '@utils/toMediaUrl';

export const DEFAULT_HERO_IMAGE = '/images/landingPage/luca-onex-loupe.png';

export type HeroCopyBundle = {
  overlayHref: string | null;
  overlayLabel: string;
  actionLabel: string;
  secondHref: string | null;
  secondText?: string;
  fallbackTitle: string;
  alt: string;
  playLabel: string;
  pauseLabel: string;
};

export function mediaOf(slide: HeroResolvedSlide) {
  return {
    desktop: {
      image: toMediaUrl(slide.bannerUrl) || DEFAULT_HERO_IMAGE,
      video: slide.videoUrl ? toMediaUrl(slide.videoUrl) : undefined,
    },
    mobile: {
      image: slide.mobileBannerUrl ? toMediaUrl(slide.mobileBannerUrl) : undefined,
      video: slide.mobileVideoUrl ? toMediaUrl(slide.mobileVideoUrl) : undefined,
    },
  };
}

export function localizedMedia(item: HeroMediaItem | undefined, locale: string) {
  const fa = locale === 'fa';
  return {
    alt: fa ? item?.altFa || item?.altEn : item?.altEn || item?.altFa,
    caption: fa ? item?.captionFa || item?.captionEn : item?.captionEn || item?.captionFa,
  };
}

export function imageOf(slide: HeroResolvedSlide, locale: string, fallbackAlt: string) {
  const media = mediaOf(slide);
  return {
    desktopSrc: media.desktop.image,
    mobileSrc: media.mobile.image,
    alt: localizedMedia(slide.artwork, locale).alt || fallbackAlt,
    focalX: slide.artwork?.focalX,
    focalY: slide.artwork?.focalY,
  };
}

export function copyOf(
  slide: HeroResolvedSlide,
  locale: string,
  labels: { fallbackTitle: string; heroLinkAria: string; shop: string; heroImageAlt: string; play: string; pause: string },
): HeroCopyBundle {
  const overlayHref = toHeroHref(locale, slide.firstUrl);
  const secondHref = toHeroHref(locale, slide.secondUrl);
  const secondText = (
    locale === 'en'
      ? slide.secondUrlTextEn || slide.secondUrlTextFa
      : slide.secondUrlTextFa || slide.secondUrlTextEn
  )?.trim();
  return {
    overlayHref,
    overlayLabel: slide.bannerTitle || labels.heroLinkAria,
    actionLabel: overlayHref === `/${locale}/products` ? labels.shop : labels.heroLinkAria,
    secondHref,
    secondText,
    fallbackTitle: labels.fallbackTitle,
    alt: localizedMedia(slide.artwork, locale).alt || slide.bannerTitle || labels.heroImageAlt,
    playLabel: labels.play,
    pauseLabel: labels.pause,
  };
}
