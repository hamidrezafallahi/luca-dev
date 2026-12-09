import { cn } from '@lib/utils';

import EditorialCopy from './editorialCopy';
import HeroImage, { focalPosition } from './heroImage';
import { copyOf, imageOf, mediaOf } from './heroShared';
import { immersiveHeroSection } from './heroStyles';
import type { HeroPresetProps } from './heroTypes';
import VideoPlayback from './videoPlayback';

export default function VideoBackgroundHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const copy = copyOf(slide, locale, labels);
  const media = mediaOf(slide);
  const desktop = media.desktop.video || media.mobile.video;
  const mobile = media.mobile.video || media.desktop.video;
  const mobilePreview = preview?.viewport === 'mobile';

  return (
    <section
      className={cn(
        immersiveHeroSection,
        'hero-film grid bg-[color:var(--hero-media-base)] text-[color:var(--hero-media-ink)] rtl:[--hero-film-angle:270deg]',
        mobilePreview ? '[align-items:end]' : 'items-center',
        !preview && 'max-md:[align-items:end]',
      )}
      data-preview={preview?.viewport}
      aria-labelledby="home-hero-title"
    >
      <div className={cn(
        'hero-film-stage absolute inset-0 after:pointer-events-none after:absolute after:inset-0',
        '[.hero-film:not(:has(.hero-editorial-type,.hero-editorial-actions))_&]:after:hidden',
        mobilePreview
          ? 'after:bg-[linear-gradient(0deg,color-mix(in_srgb,var(--hero-media-base)_86%,transparent),transparent_75%)]'
          : 'after:bg-[linear-gradient(var(--hero-film-angle,90deg),color-mix(in_srgb,var(--hero-media-base)_84%,transparent),color-mix(in_srgb,var(--hero-media-base)_42%,transparent)_54%,transparent_82%)]',
        !preview && 'max-md:after:bg-[linear-gradient(0deg,color-mix(in_srgb,var(--hero-media-base)_90%,transparent)_0%,color-mix(in_srgb,var(--hero-media-base)_40%,transparent)_48%,transparent_78%)]',
      )}>
        <HeroImage {...imageOf(slide, locale, copy.alt)} priority preview={preview} />
        {!preview && desktop && mobile && (
          <VideoPlayback desktop={desktop} mobile={mobile} style={focalPosition(slide.artwork?.focalX, slide.artwork?.focalY)} play={labels.play} pause={labels.pause} />
        )}
      </div>
      <div className={cn(
        'hero-film-copy pointer-events-none relative w-[min(100%,56rem)] px-[var(--hero-gutter)] pt-[4vh] pb-[clamp(4.5rem,11svh,8rem)]',
        '[&_:is(a,.hero-editorial-type)]:pointer-events-auto',
        !preview && 'max-md:pb-[5.5rem]',
      )}>
        <EditorialCopy
          slide={slide} copy={copy} preview={Boolean(preview)} onMedia
          className="max-w-3xl border-s border-[color:var(--hero-media-rule)] ps-[clamp(1rem,3vw,3rem)]"
        />
      </div>
    </section>
  );
}
