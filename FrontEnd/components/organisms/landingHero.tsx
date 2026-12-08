import { getLocale, getTranslations } from 'next-intl/server';

import { resolveHeroView, type HeroViewModel } from '@lib/heroContract';

import HeroRenderer from './hero/heroRenderer';
import { DEFAULT_HERO_IMAGE } from './hero/heroShared';
import { ParallaxBackground } from './hero/parallaxHero';

type Props = {
  view?: HeroViewModel | null;
  extendedSections?: React.ReactNode;
};

export default async function LandingHero({ view, extendedSections }: Props) {
  const locale = await getLocale();
  const t = await getTranslations('homePage');
  const labels = {
    fallbackTitle: t('title'),
    heroLinkAria: t('heroLinkAria'),
    shop: t('ctaProducts'),
    heroImageAlt: t('heroImageAlt'),
    play: t('videoPlay'),
    pause: t('videoPause'),
    previous: t('heroPrevious'),
    next: t('heroNext'),
  };

  const resolved = view ?? resolveHeroView({
    bannerUrl: DEFAULT_HERO_IMAGE,
    firstUrl: 'products',
    heroDisplayType: 'legacy',
  });
  if (!resolved) return null;
  const props = { view: resolved, locale, labels };
  if (resolved.renderType !== 'parallax') return <HeroRenderer {...props} />;

  return (
    <div className="hero-depth-region relative isolate overflow-clip" data-hero-depth-region>
      <ParallaxBackground {...props} />
      <div className="hero-depth-content relative">
        <HeroRenderer {...props} />
        {extendedSections}
      </div>
    </div>
  );
}
