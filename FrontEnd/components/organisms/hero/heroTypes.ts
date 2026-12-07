import type { HeroViewModel } from '@lib/heroContract';

export type HeroLabels = {
  fallbackTitle: string;
  heroLinkAria: string;
  shop: string;
  heroImageAlt: string;
  play: string;
  pause: string;
  previous: string;
  next: string;
};

export type HeroPreview = {
  viewport: 'desktop' | 'mobile';
};

export type HeroPresetProps = {
  view: HeroViewModel;
  locale: string;
  labels: HeroLabels;
  preview?: HeroPreview;
};
