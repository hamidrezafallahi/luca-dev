import HeroMedia from '@components/organisms/heroMedia';

import { HeroCopy } from './heroCopy';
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
      className="relative flex flex-col justify-end items-center px-5 md:px-10 pb-10 md:pb-14 h-[520px] xl:h-[640px] overflow-hidden text-center luca-dark"
      aria-labelledby="home-hero-title"
    >
      <HeroMedia
        desktop={media.desktop}
        mobile={media.mobile}
        alt={copy.alt}
        playLabel={copy.playLabel}
        pauseLabel={copy.pauseLabel}
        noScrim={!textVisible}
        dim={textVisible}
        forceViewport={preview?.viewport}
      />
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
