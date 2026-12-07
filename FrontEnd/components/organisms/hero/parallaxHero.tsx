import { toMediaUrl } from '@utils/toMediaUrl';

import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import ParallaxLayer from './parallaxLayer';
import { copyOf, imageOf, localizedMedia } from './heroShared';
import type { HeroPresetProps } from './heroTypes';

export function ParallaxBackground({ view, locale, labels, preview }: HeroPresetProps) {
  return (
    <div className="hero-depth-backdrop" data-hero-backdrop>
      <HeroImage {...imageOf(view.primary, locale, labels.heroImageAlt)} priority preview={preview} />
      <div className="hero-depth-scrim" aria-hidden />
    </div>
  );
}

export default function ParallaxHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const copy = copyOf(slide, locale, labels);
  return (
    <section className="hero-v2 hero-immersive hero-depth" data-preview={preview?.viewport} aria-labelledby="home-hero-title">
      {preview && <ParallaxBackground view={view} locale={locale} labels={labels} preview={preview} />}
      <div className="hero-depth-copy">
        <EditorialCopy slide={slide} copy={copy} preview={Boolean(preview)} />
      </div>
      {view.layers.length > 0 && (
        <ParallaxLayer strengths={view.layers.map((item, index) => item.scrollStrength ?? [-34, 48, -22][index])} disabled={Boolean(preview)}>
          {view.layers.map((item, i) => (
            <figure className="hero-depth-layer" key={item.id ?? i}>
              <HeroImage
                desktopSrc={toMediaUrl(item.desktopImageUrl || item.mobileImageUrl)}
                mobileSrc={toMediaUrl(item.mobileImageUrl)}
                focalX={item.focalX}
                focalY={item.focalY}
                alt={localizedMedia(item, locale).alt || ''}
                preview={preview}
                sizes="(max-width: 767px) 64vw, 35vw"
              />
            </figure>
          ))}
        </ParallaxLayer>
      )}
    </section>
  );
}
