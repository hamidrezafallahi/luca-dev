import Link from 'next/link';

import type { HeroResolvedSlide } from '@lib/heroContract';

import type { HeroCopyBundle } from './heroShared';

type Props = {
  slide: HeroResolvedSlide;
  copy: HeroCopyBundle;
  preview?: boolean;
  primaryAction?: boolean;
};

export default function EditorialCopy({ slide, copy, preview, primaryAction = true }: Props) {
  const visible = slide.titleOpacity > 0;
  const opacity = slide.titleOpacity / 100;
  const firstText = primaryAction && copy.overlayHref ? copy.actionLabel : undefined;
  const secondText = copy.secondHref && copy.secondText ? copy.secondText : undefined;

  return (
    <div className="hero-editorial-copy">
      <div className={visible && (slide.bannerTitle || slide.bannerDescription) ? 'hero-editorial-type' : 'sr-only'} style={visible && opacity < 1 ? { opacity } : undefined}>
        <h1 id="home-hero-title" className={slide.bannerTitle ? 'luca-h1' : 'sr-only'}>
          {slide.bannerTitle || copy.fallbackTitle}
        </h1>
        {slide.bannerDescription && <p className="hero-editorial-description">{slide.bannerDescription}</p>}
      </div>
      {(firstText || secondText) && (
        <div className="hero-editorial-actions">
          {firstText && (preview
            ? <span className="hero-action hero-action-primary">{firstText}</span>
            : <Link className="hero-action hero-action-primary" href={copy.overlayHref!}>{firstText}</Link>)}
          {secondText && (preview
            ? <span className="hero-action hero-action-secondary">{secondText}</span>
            : <Link className={firstText ? 'hero-action hero-action-secondary' : 'hero-action hero-action-primary'} href={copy.secondHref!}>{secondText}</Link>)}
        </div>
      )}
    </div>
  );
}
