import { cn } from '@lib/utils';

import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import { copyOf, imageOf, localizedMedia } from './heroShared';
import { heroSection } from './heroStyles';
import type { HeroPresetProps } from './heroTypes';

export default function SplitScreenHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const copy = copyOf(slide, locale, labels);
  const caption = localizedMedia(slide.artwork, locale).caption;
  const mobilePreview = preview?.viewport === 'mobile';
  return (
    <section className={cn(heroSection, 'hero-split bg-store-surface text-store-text')} data-preview={preview?.viewport} aria-labelledby="home-hero-title">
      <div className={cn(
        'hero-split-grid mx-auto grid max-w-[116rem] px-[var(--hero-gutter)] pt-[calc(var(--hero-header-inset,0px)+clamp(1.25rem,4vw,3.5rem))] pb-[clamp(1.5rem,5vw,5rem)] before:border before:border-store-border before:bg-store-muted',
        mobilePreview
          ? 'grid-cols-10 grid-rows-[1.5rem_auto_auto] before:[grid-area:1/1/3/8]'
          : 'grid-cols-[repeat(14,minmax(0,1fr))] grid-rows-[clamp(1.25rem,6vw,5.5rem)_minmax(0,1fr)_clamp(1.25rem,5vw,4rem)] before:[grid-area:1/1/3/10]',
        !preview && 'max-md:grid-cols-10 max-md:grid-rows-[1.5rem_auto_auto] max-md:before:[grid-area:1/1/3/8]',
      )}>
        <figure className={cn(
          'hero-split-frame z-[1] min-w-0 self-stretch border border-store-border bg-store-surface p-[clamp(.35rem,1vw,.85rem)]',
          mobilePreview ? '[grid-area:2/2/3/-1]' : 'me-[1ch] [grid-area:2/6/4/-1]',
          !preview && 'max-md:m-0 max-md:[grid-area:2/2/3/-1]',
        )}>
          <div className={cn('hero-split-art relative aspect-[5/4] bg-store-muted', !caption && 'min-h-full')}>
            <HeroImage {...imageOf(slide, locale, copy.alt)} priority preview={preview} sizes="(max-width: 767px) 92vw, 64vw" />
          </div>
          {caption && <figcaption className="mx-[.3rem] mt-2 mb-[.1rem] text-[.875rem] text-store-subtle [overflow-wrap:anywhere]">{caption}</figcaption>}
        </figure>
        <div className={cn(
          'hero-split-copy z-[2] self-center border-s border-store-border bg-store-surface p-[clamp(1.25rem,4vw,4.25rem)]',
          '[&:not(:has(.hero-editorial-type,.hero-editorial-actions))]:border-0 [&:not(:has(.hero-editorial-type,.hero-editorial-actions))]:p-0',
          mobilePreview ? '[grid-area:3/1/4/10]' : 'ms-[clamp(.8rem,2.5vw,2.5rem)] [grid-area:2/1/3/8]',
          !preview && 'max-md:m-0 max-md:[grid-area:3/1/4/10]',
        )}>
          <EditorialCopy slide={slide} copy={copy} preview={Boolean(preview)} headingSize="text-[clamp(2.1rem,4.25vw,4.5rem)]" />
        </div>
      </div>
    </section>
  );
}
