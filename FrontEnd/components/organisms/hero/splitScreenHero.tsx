import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import { copyOf, imageOf, localizedMedia } from './heroShared';
import type { HeroPresetProps } from './heroTypes';

export default function SplitScreenHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const copy = copyOf(slide, locale, labels);
  const caption = localizedMedia(slide.artwork, locale).caption;
  return (
    <section className="hero-v2 hero-split" data-preview={preview?.viewport} aria-labelledby="home-hero-title">
      <div className="hero-split-grid">
        <figure className="hero-split-frame">
          <div className="hero-split-art">
            <HeroImage {...imageOf(slide, locale, copy.alt)} priority preview={preview} sizes="(max-width: 767px) 92vw, 64vw" />
          </div>
          {caption && <figcaption>{caption}</figcaption>}
        </figure>
        <div className="hero-split-copy">
          <EditorialCopy slide={slide} copy={copy} preview={Boolean(preview)} />
        </div>
      </div>
    </section>
  );
}
