import Link from 'next/link';

import { cn } from '@lib/utils';

import CarouselTrack from './carouselTrack';
import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import { copyOf, imageOf, localizedMedia } from './heroShared';
import { heroControl, immersiveHeroSection } from './heroStyles';
import type { HeroPresetProps } from './heroTypes';

export default function CarouselHero({ view, locale, labels, preview }: HeroPresetProps) {
  const fa = locale === 'fa';
  const primary = copyOf(view.primary, locale, labels);
  const number = new Intl.NumberFormat(locale);
  const hasControls = !preview && view.frames.length > 1;
  // Reset the track only when its slide identities, locale, or preview mode change.
  const trackKey = JSON.stringify([locale, Boolean(preview), view.frames.map((frame, index) => frame.id ?? index)]);
  const frames = view.frames.map((frame, index) => {
    const copy = copyOf(frame, locale, labels);
    const caption = localizedMedia(frame.artwork, locale).caption || (index > 0 ? frame.bannerTitle : null);
    const label = caption || copy.alt;
    return (
      <div key={frame.id ?? index} className="hero-campaign-slide relative isolate w-full min-w-0 flex-1" role="group" aria-label={`${number.format(index + 1)} / ${number.format(view.frames.length)}`}>
        <HeroImage {...imageOf(frame, locale, copy.alt)} priority={index === 0} preview={preview} />
        {caption && (
          <p className={cn(
            'hero-campaign-caption absolute start-[var(--hero-gutter)] max-w-[min(calc(100%_-_var(--hero-gutter)_-_var(--hero-gutter)),28rem)] bg-[color-mix(in_srgb,var(--store-surface-solid)_86%,transparent)] px-3 py-1.5 font-body text-[.8125rem] text-store-text [overflow-wrap:anywhere]',
            hasControls ? 'bottom-[calc(max(1.25rem,env(safe-area-inset-bottom))_+_3.5rem)]' : 'bottom-4',
          )}>{caption}</p>
        )}
        {copy.overlayHref && !preview && (
          <Link className={cn(heroControl, 'hero-slide-link absolute z-[1] end-[var(--hero-gutter)] top-[calc(var(--hero-header-inset,0px)+1.1rem)]')} href={copy.overlayHref} aria-label={`${labels.heroLinkAria} · ${label}`}>
            <span aria-hidden className="hero-diagonal-arrow relative size-[.85rem] border-e border-e-current border-t border-t-current after:absolute after:end-[-.12rem] after:top-[.29rem] after:w-[1.05rem] after:border-t after:border-t-current after:[rotate:-45deg] rtl:after:[rotate:45deg]" />
          </Link>
        )}
      </div>
    );
  });

  return (
    <section className={cn(immersiveHeroSection, 'hero-campaign flex flex-col bg-store-surface')} data-preview={preview?.viewport} aria-roledescription={fa ? 'کاروسل' : 'carousel'} aria-labelledby="home-hero-title">
      <CarouselTrack
        key={trackKey}
        previous={labels.previous}
        next={labels.next}
        play={labels.play}
        pause={labels.pause}
        slidePicker={fa ? 'انتخاب بنر' : 'Choose a banner'}
        locale={locale}
        count={frames.length}
        preview={Boolean(preview)}
      >
        {frames}
      </CarouselTrack>
      <div className="hero-campaign-copy border-b border-store-border px-[var(--hero-gutter)] py-[clamp(1.25rem,4svh,3rem)] text-store-text [&:not(:has(.hero-editorial-type,.hero-editorial-actions))]:p-0">
        <EditorialCopy
          slide={view.primary} copy={primary} primaryAction={false} preview={Boolean(preview)}
          headingSize="text-[clamp(2rem,3.55vw,3.75rem)]"
          className={cn(
            '[align-items:end]',
            preview?.viewport === 'mobile' ? 'grid-cols-1' : 'grid-cols-[minmax(0,1fr)_auto]',
            !preview && 'max-md:grid-cols-1',
          )}
        />
      </div>
    </section>
  );
}
