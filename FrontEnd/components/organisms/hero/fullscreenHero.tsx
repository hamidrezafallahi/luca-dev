import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import { copyOf, imageOf } from './heroShared';
import type { HeroPresetProps } from './heroTypes';

export default function FullscreenHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const copy = copyOf(slide, locale, labels);

  return (
    <section className="hero-v2 hero-immersive hero-fullscreen" data-preview={preview?.viewport} aria-labelledby="home-hero-title">
      <div className="absolute inset-0">
        <HeroImage {...imageOf(slide, locale, copy.alt)} priority preview={preview} />
        <div className="hero-fullscreen-scrim" aria-hidden />
      </div>
      <div className="hero-fullscreen-content">
        <EditorialCopy slide={slide} copy={copy} preview={Boolean(preview)} />
      </div>
    </section>
  );
}
