import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import { copyOf, imageOf } from './heroShared';
import { immersiveHeroSection } from './heroStyles';
import type { HeroPresetProps } from './heroTypes';

export default function FullscreenHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const copy = copyOf(slide, locale, labels);

  return (
    <section
      className={`${immersiveHeroSection} hero-fullscreen grid [align-items:end] bg-[color:var(--hero-media-base)] text-[color:var(--hero-media-ink)]`}
      data-preview={preview?.viewport}
      aria-labelledby="home-hero-title"
    >
      <div className="absolute inset-0">
        <HeroImage {...imageOf(slide, locale, copy.alt)} priority preview={preview} />
        <div
          className="hero-fullscreen-scrim absolute inset-0 bg-[linear-gradient(0deg,color-mix(in_srgb,var(--hero-media-base)_82%,transparent)_0%,color-mix(in_srgb,var(--hero-media-base)_56%,transparent)_28%,transparent_72%)] [.hero-fullscreen:not(:has(.hero-editorial-type,.hero-editorial-actions))_&]:hidden"
          aria-hidden
        />
      </div>
      <div className="hero-fullscreen-content relative px-[var(--hero-gutter)] pt-[calc(var(--hero-header-inset,0px)+2rem)] pb-[clamp(2rem,7svh,6.5rem)]">
        <EditorialCopy slide={slide} copy={copy} preview={Boolean(preview)} onMedia className="max-w-[43rem]" />
      </div>
    </section>
  );
}
