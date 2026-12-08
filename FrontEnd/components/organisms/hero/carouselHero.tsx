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
  const frames = view.frames.map((frame, index) => {
    const copy = copyOf(frame, locale, labels);
    const caption = localizedMedia(frame.artwork, locale).caption || (index > 0 ? frame.bannerTitle : null);
    const label = caption || copy.alt;
    return (
      <div key={frame.id ?? index} className="hero-campaign-slide relative isolate min-w-0 flex-[0_0_100%] snap-start" role="group" inert={index > 0} aria-label={`${number.format(index + 1)} / ${number.format(view.frames.length)}`}>
        <HeroImage {...imageOf(frame, locale, copy.alt)} priority={index === 0} preview={preview} />
        {caption && (
          <p className={cn(
            'hero-campaign-caption absolute bottom-[1.7rem] start-[calc(var(--hero-gutter)+.6rem)] max-w-[min(calc(100%-var(--hero-gutter)*2-23rem),32rem)] bg-[rgb(20_22_23/84%)] px-[.7rem] py-[.45rem] text-[.875rem] text-[color:var(--hero-media-ink)] [overflow-wrap:anywhere]',
            !preview && 'max-md:bottom-[4.8rem] max-md:max-w-[calc(100%-var(--hero-gutter)*2-1.2rem)]',
          )}>{caption}</p>
        )}
        {copy.overlayHref && !preview && (
          <Link className={cn(heroControl, 'hero-slide-link absolute z-[1] end-[calc(var(--hero-gutter)+.6rem)] top-[calc(var(--hero-header-inset,0px)+1.35rem)]')} href={copy.overlayHref} aria-label={`${labels.heroLinkAria} · ${label}`}>
            <span aria-hidden className="hero-diagonal-arrow relative size-[.85rem] border-e border-e-current border-t border-t-current after:absolute after:end-[-.12rem] after:top-[.29rem] after:w-[1.05rem] after:border-t after:border-t-current after:[rotate:-45deg] rtl:after:[rotate:45deg]" />
          </Link>
        )}
      </div>
    );
  });

  return (
    <section className={cn(immersiveHeroSection, 'hero-campaign flex flex-col bg-store-surface')} data-preview={preview?.viewport} aria-roledescription={fa ? 'کاروسل' : 'carousel'} aria-labelledby="home-hero-title">
      <CarouselTrack previous={labels.previous} next={labels.next} slidePicker={fa ? 'انتخاب بنر' : 'Choose a banner'} locale={locale} count={frames.length} preview={Boolean(preview)}>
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
