import HeroImage from './heroImage';
import { HeroCopy } from './heroCopy';
import ParallaxLayer from './parallaxLayer';
import { copyOf, heroViewportClass, mediaOf } from './heroShared';
import type { HeroPresetProps } from './heroTypes';

export default function ParallaxHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const media = mediaOf(slide);
  const copy = copyOf(slide, locale, labels);
  const heightClass = heroViewportClass(preview);

  return (
    <section
      className={`relative flex flex-col justify-end items-center px-5 md:px-10 pb-10 md:pb-14 overflow-hidden text-center luca-dark ${heightClass}`}
      aria-labelledby="home-hero-title"
    >
      <ParallaxLayer disabled={Boolean(preview)}>
        <HeroImage
          desktopSrc={media.desktop.image}
          mobileSrc={media.mobile.image}
          alt={copy.alt}
          priority
          sizes="100vw"
        />
        <div className="absolute inset-0 bg-gradient-to-t from-black/60 via-black/10 to-black/40" />
      </ParallaxLayer>
      <HeroCopy
        slide={slide}
        secondHref={copy.secondHref}
        secondText={copy.secondText}
        overlayHref={preview ? null : copy.overlayHref}
        overlayLabel={copy.overlayLabel}
        fallbackTitle={copy.fallbackTitle}
        variant="onMedia"
      />
    </section>
  );
}
