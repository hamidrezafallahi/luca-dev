import HeroMedia from '@components/organisms/heroMedia';

import { HeroCopy } from './heroCopy';
import HeroImage from './heroImage';
import { copyOf, mediaOf } from './heroShared';
import type { HeroPresetProps } from './heroTypes';

export default function LegacyHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const media = mediaOf(slide);
  const copy = copyOf(slide, locale, labels);
  const textVisible =
    Boolean((slide.bannerTitle || slide.bannerDescription) && slide.titleOpacity > 0) ||
    Boolean(copy.secondHref && copy.secondText);

  return (
    <section
      className="relative flex flex-col justify-end items-center px-5 md:px-10 pt-5 pb-10 md:pb-14 min-h-[520px] xl:min-h-[640px] overflow-hidden text-center bg-[color:var(--store-hero-overlay)] text-[color:var(--store-text-on-dark)]"
      aria-labelledby="home-hero-title"
    >
      {preview ? (
        <div className="absolute inset-0">
          <HeroImage desktopSrc={media.desktop.image} mobileSrc={media.mobile.image} alt={copy.alt} preview={preview} className={textVisible ? 'object-cover opacity-60' : 'object-cover'} />
          {textVisible && <div className="absolute inset-0 bg-gradient-to-t from-[color:color-mix(in_srgb,var(--store-hero-overlay)_60%,transparent)] via-[color:color-mix(in_srgb,var(--store-hero-overlay)_10%,transparent)] to-[color:color-mix(in_srgb,var(--store-hero-overlay)_40%,transparent)]" />}
        </div>
      ) : <HeroMedia
        desktop={media.desktop}
        mobile={media.mobile}
        alt={copy.alt}
        playLabel={copy.playLabel}
        pauseLabel={copy.pauseLabel}
        noScrim={!textVisible}
        dim={textVisible}
      />}
      <HeroCopy
        slide={slide}
        secondHref={copy.secondHref}
        secondText={copy.secondText}
        overlayHref={preview ? null : copy.overlayHref}
        overlayLabel={copy.overlayLabel}
        fallbackTitle={copy.fallbackTitle}
        variant="onMedia"
        preview={Boolean(preview)}
      />
    </section>
  );
}
