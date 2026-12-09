import Link from 'next/link';

import { cn } from '@lib/utils';
import { toMediaUrl } from '@utils/toMediaUrl';

import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import MarqueeMotion from './marqueeMotion';
import { copyOf, imageOf, localizedMedia } from './heroShared';
import { heroSection } from './heroStyles';
import type { HeroPresetProps } from './heroTypes';

const cardLayouts = [
  { card: 'mt-2 w-[clamp(15rem,37vw,34rem)]', mobile: 'max-md:w-[68vw]', aspect: 'aspect-[8/5]' },
  { card: 'mt-[clamp(2.25rem,9vw,8rem)] w-[clamp(10rem,21vw,19rem)]', mobile: 'max-md:w-[45vw]', aspect: 'aspect-[4/5]' },
  { card: 'mt-5 w-[clamp(11rem,25vw,23rem)]', mobile: undefined, aspect: 'aspect-square' },
];
const galleryGroup = 'hero-gallery-group flex w-max [align-items:start] gap-[var(--hero-gallery-gap)] ps-[var(--hero-gutter)]';

export default function MarqueeHero({ view, locale, labels, preview }: HeroPresetProps) {
  const fa = locale === 'fa';
  const primary = copyOf(view.primary, locale, labels);
  const background = view.background;
  const cards = (clone: boolean) => view.frames.map((frame, i) => {
    const copy = copyOf(frame, locale, labels);
    const caption = localizedMedia(frame.artwork, locale).caption;
    const image = imageOf(frame, locale, copy.alt);
    const layout = cardLayouts[i % cardLayouts.length];
    const art = (
      <figure className="hero-gallery-frame relative min-w-0 overflow-hidden rounded-[1.05rem] border border-store-border bg-store-surface shadow-[0_22px_48px_color-mix(in_srgb,var(--store-text)_18%,transparent)] group-hover/gallery-card:border-primary">
        <div className={cn('hero-gallery-art relative overflow-hidden bg-store-muted', layout.aspect)}>
          <HeroImage {...image} alt={clone ? '' : image.alt} priority={!preview && !clone && i === 0} preview={preview} sizes="(max-width: 767px) 68vw, (max-width: 1500px) 37vw, 540px" />
        </div>
        {caption && <figcaption className="px-3 py-2 text-[.875rem] [overflow-wrap:anywhere]">{caption}</figcaption>}
      </figure>
    );
    return (
      <li key={frame.id ?? i} className={cn(
        'hero-gallery-card',
        preview?.viewport === 'mobile' && i % cardLayouts.length === 0
          ? 'mt-2 w-56'
          : cn(layout.card, !preview && layout.mobile),
      )}>
        {!preview && copy.overlayHref
          ? <Link className="group/gallery-card block focus-visible:outline-offset-[3px]" href={copy.overlayHref} prefetch={clone ? false : undefined} tabIndex={clone ? -1 : undefined} data-gallery-repeat-link={clone || undefined}>{art}</Link>
          : art}
      </li>
    );
  });

  return (
    <section className={cn(
      heroSection,
      'hero-gallery bg-store-muted pt-[calc(var(--hero-header-inset,0px)+clamp(1.25rem,4svh,3.25rem))] pb-[clamp(1.5rem,6svh,5rem)] text-store-text',
      '[--hero-gallery-gap:clamp(.85rem,3vw,2.75rem)] rtl:[--hero-gallery-shift:33.333333%]',
    )} data-preview={preview?.viewport} aria-labelledby="home-hero-title">
      {background ? (
        <div className="absolute inset-0" aria-hidden>
          <HeroImage
            desktopSrc={toMediaUrl(background.desktopImageUrl || background.mobileImageUrl)}
            mobileSrc={toMediaUrl(background.mobileImageUrl)}
            alt=""
            focalX={background.focalX}
            focalY={background.focalY}
            preview={preview}
          />
          <div className="absolute inset-0 bg-[color-mix(in_srgb,var(--store-surface)_62%,transparent)]" />
        </div>
      ) : null}
      <div className={cn('hero-gallery-foreword relative z-[1] mx-[var(--hero-gutter)] pb-7', !preview && 'max-md:pb-5')}>
        <EditorialCopy
          slide={view.primary} copy={primary} preview={Boolean(preview)}
          headingSize="text-[clamp(2.15rem,4.5vw,4.75rem)]" className="max-w-[58rem]"
        />
      </div>
      <MarqueeMotion
        play={fa ? 'حرکت گالری' : 'Play gallery'}
        pause={fa ? 'توقف حرکت گالری' : 'Pause gallery'}
        preview={Boolean(preview)}
        galleryLabel={fa ? 'گالری بنرها' : 'Banner gallery'}
      >
        <ul className={galleryGroup}>{cards(false)}</ul>
        {!preview && [1, 2].map((repeat) => (
          <ul key={repeat} className={cn(galleryGroup, 'hero-gallery-repeat motion-reduce:hidden group-focus-within/gallery-window:hidden')} aria-hidden>{cards(true)}</ul>
        ))}
      </MarqueeMotion>
    </section>
  );
}
