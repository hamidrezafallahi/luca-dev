import type { HeroResolvedSlide } from '@lib/heroContract';
import { toHeroHref } from '@lib/heroContract';
import { toMediaUrl } from '@utils/toMediaUrl';

import type { HeroPreview } from './heroTypes';

export function heroViewportClass(preview?: HeroPreview) {
  if (preview?.viewport === 'mobile') return 'min-h-[420px]';
  if (preview) return 'min-h-[320px]';
  return 'min-h-[calc(100svh-var(--store-announce-h,0px)-4rem)] md:min-h-[calc(100svh-var(--store-announce-h,0px)-7.75rem)] xl:min-h-[calc(100svh-var(--store-announce-h,0px)-8.75rem)]';
}

export const DEFAULT_HERO_IMAGE = '/images/landingPage/11.jpg';

export type HeroCopyBundle = {
  overlayHref: string | null;
  overlayLabel: string;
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

export function copyOf(
  slide: HeroResolvedSlide,
  locale: string,
  labels: { fallbackTitle: string; heroLinkAria: string; heroImageAlt: string; play: string; pause: string },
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
    secondHref,
    secondText,
    fallbackTitle: labels.fallbackTitle,
    alt: slide.bannerTitle || labels.heroImageAlt,
    playLabel: labels.play,
    pauseLabel: labels.pause,
  };
}
