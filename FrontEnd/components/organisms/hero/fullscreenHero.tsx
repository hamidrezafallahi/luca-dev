import HeroMedia from '@components/organisms/heroMedia';

import { HeroCopy } from './heroCopy';
import { copyOf, heroViewportClass, mediaOf } from './heroShared';
import type { HeroPresetProps } from './heroTypes';

export default function FullscreenHero({ view, locale, labels, preview, video }: HeroPresetProps & { video?: boolean }) {
  const slide = view.primary;
  const media = mediaOf(slide);
  const copy = copyOf(slide, locale, labels);
  const textVisible =
    Boolean((slide.bannerTitle || slide.bannerDescription) && slide.titleOpacity > 0) ||
    Boolean(copy.secondHref && copy.secondText);
  const heightClass = heroViewportClass(preview);

  return (
    <section
      className={`relative flex flex-col justify-end items-center px-5 md:px-10 pb-10 md:pb-14 overflow-hidden text-center luca-dark ${heightClass}`}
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
        imageOnly={!video}
        forceViewport={preview?.viewport}
        pauseWhenHidden={Boolean(video)}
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
