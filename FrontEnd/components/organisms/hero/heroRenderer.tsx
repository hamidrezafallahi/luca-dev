import type { HeroViewModel } from '@lib/heroContract';

import './hero.css';

import CarouselHero from './carouselHero';
import FullscreenHero from './fullscreenHero';
import LegacyHero from './legacyHero';
import MarqueeHero from './marqueeHero';
import ParallaxHero from './parallaxHero';
import SplitScreenHero from './splitScreenHero';
import VideoBackgroundHero from './videoBackgroundHero';
import type { HeroLabels, HeroPreview } from './heroTypes';

type Props = {
  view: HeroViewModel;
  locale: string;
  labels: HeroLabels;
  preview?: HeroPreview;
};

export default function HeroRenderer({ view, locale, labels, preview }: Props) {
  const props = { view, locale, labels, preview };
  switch (view.renderType) {
    case 'fullscreen':
      return <FullscreenHero {...props} />;
    case 'video':
      return <VideoBackgroundHero {...props} />;
    case 'parallax':
      return <ParallaxHero {...props} />;
    case 'marquee':
      return <MarqueeHero {...props} />;
    case 'carousel':
      return <CarouselHero {...props} />;
    case 'split':
      return <SplitScreenHero {...props} />;
    default:
      return <LegacyHero {...props} />;
  }
}
