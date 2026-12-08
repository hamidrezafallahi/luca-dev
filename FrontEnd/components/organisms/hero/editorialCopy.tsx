import Link from 'next/link';

import type { HeroResolvedSlide } from '@lib/heroContract';
import { cn } from '@lib/utils';

import type { HeroCopyBundle } from './heroShared';

type Props = {
  slide: HeroResolvedSlide;
  copy: HeroCopyBundle;
  preview?: boolean;
  primaryAction?: boolean;
  onMedia?: boolean;
  className?: string;
  headingSize?: string;
};

const action = 'hero-action inline-flex min-h-11 items-center justify-center border px-4 py-2 text-center text-[.9rem] font-semibold leading-normal';
const actionLink = 'hover:underline hover:underline-offset-[.24em]';

export default function EditorialCopy({
  slide, copy, preview, primaryAction = true, onMedia, className,
  headingSize = 'text-[clamp(2.15rem,5.15vw,5.125rem)]',
}: Props) {
  const visible = slide.titleOpacity > 0;
  const opacity = slide.titleOpacity / 100;
  const secondText = copy.secondHref && copy.secondText ? copy.secondText : undefined;
  const hasCustomLabelForPrimary = secondText && copy.secondHref === copy.overlayHref;
  const firstText = primaryAction && copy.overlayHref && !hasCustomLabelForPrimary ? copy.actionLabel : undefined;
  const primaryClass = cn(action, 'hero-action-primary', onMedia
    ? 'border-[color:var(--hero-media-ink)] bg-[color:var(--hero-media-ink)] text-[color:var(--hero-media-base)]'
    : 'border-primary bg-primary text-store-surface');
  const secondClass = firstText
    ? cn(action, 'hero-action-secondary border-current text-inherit', onMedia && 'bg-[rgb(20_22_23/48%)]')
    : primaryClass;

  return (
    <div className={cn('hero-editorial-copy grid min-w-0 justify-items-start gap-[clamp(1rem,2.4vw,2rem)] [overflow-wrap:anywhere]', className ?? 'max-w-3xl')}>
      <div className={visible && (slide.bannerTitle || slide.bannerDescription) ? 'hero-editorial-type grid min-w-0 gap-3' : 'sr-only'} style={visible && opacity < 1 ? { opacity } : undefined}>
        <h1 id="home-hero-title" className={slide.bannerTitle && visible ? cn(
          'luca-h1 m-0 text-inherit leading-[1.06] [text-wrap:balance] [&:lang(fa)]:leading-[1.24]',
          preview ? 'text-[clamp(1.55rem,5cqi,2.9rem)]' : cn(headingSize, 'max-md:text-[clamp(1.9rem,7.8vw,3.25rem)]'),
        ) : slide.bannerTitle ? 'luca-h1' : 'sr-only'}>
          {slide.bannerTitle || copy.fallbackTitle}
        </h1>
        {slide.bannerDescription && <p className="hero-editorial-description max-w-[48ch] text-[1rem] leading-[1.65]">{slide.bannerDescription}</p>}
      </div>
      {(firstText || secondText) && (
        <div className="hero-editorial-actions flex flex-wrap gap-[.6rem]">
          {firstText && (preview
            ? <span className={primaryClass}>{firstText}</span>
            : <Link className={cn(primaryClass, actionLink)} href={copy.overlayHref!}>{firstText}</Link>)}
          {secondText && (preview
            ? <span className={secondClass}>{secondText}</span>
            : <Link className={cn(secondClass, actionLink)} href={copy.secondHref!}>{secondText}</Link>)}
        </div>
      )}
    </div>
  );
}
