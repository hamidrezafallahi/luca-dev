import { getLocale, getTranslations } from 'next-intl/server';

import type { LandingSlide } from '@lib/landing';
import { resolveHeroView } from '@lib/heroContract';

import HeroRenderer from './hero/heroRenderer';
import LegacyHero from './hero/legacyHero';
import { DEFAULT_HERO_IMAGE } from './hero/heroShared';

type Props = {
  slide?: LandingSlide | null;
  slides?: LandingSlide[];
};

export default async function LandingHero({ slide, slides = [] }: Props) {
  const locale = await getLocale();
  const t = await getTranslations('homePage');
  const labels = {
    fallbackTitle: t('title'),
    heroLinkAria: t('heroLinkAria'),
    heroImageAlt: t('heroImageAlt'),
    play: t('videoPlay'),
    pause: t('videoPause'),
    previous: t('heroPrevious'),
    next: t('heroNext'),
  };

  const view = resolveHeroView(slide, slides);
  if (!view) {
    const fallback = resolveHeroView(
      {
        bannerUrl: DEFAULT_HERO_IMAGE,
        firstUrl: 'products',
        heroDisplayType: 'legacy',
      },
      [],
    );
    return fallback ? (
      <LegacyHero view={fallback} locale={locale} labels={labels} />
    ) : null;
  }

  return <HeroRenderer view={view} locale={locale} labels={labels} />;
}
