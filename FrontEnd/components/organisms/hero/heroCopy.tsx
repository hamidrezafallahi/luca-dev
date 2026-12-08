import Link from 'next/link';

import type { HeroResolvedSlide } from '@lib/heroContract';

type Props = {
  slide: HeroResolvedSlide;
  secondHref: string | null;
  secondText?: string;
  overlayHref?: string | null;
  overlayLabel: string;
  fallbackTitle: string;
  variant: 'onMedia' | 'onSurface';
  headingVisible?: boolean;
  preview?: boolean;
};

export function HeroCopy({
  slide,
  secondHref,
  secondText,
  overlayHref,
  overlayLabel,
  fallbackTitle,
  variant,
  headingVisible = true,
  preview = false,
}: Props) {
  const title = slide.bannerTitle;
  const description = slide.bannerDescription;
  const showSecond = Boolean(secondHref && secondText);
  const opacity = slide.titleOpacity / 100;
  const onMedia = variant === 'onMedia';
  const titleClass = onMedia ? 'text-[color:var(--store-text-on-dark)] luca-h1' : 'text-store-text luca-h1';
  const bodyClass = onMedia
    ? 'max-w-[520px] text-[color:color-mix(in_srgb,var(--store-text-on-dark)_82%,transparent)] leading-loose'
    : 'max-w-[520px] text-store-subtle leading-loose';
  const ctaClass = onMedia
    ? 'text-[color:var(--store-text-on-dark)] hover:text-[color:var(--store-text-on-dark)] pointer-events-auto luca-link'
    : 'pointer-events-auto luca-link';

  return (
    <>
      {overlayHref ? (
        <Link href={overlayHref} aria-label={overlayLabel} className="z-[5] absolute inset-0" />
      ) : null}
      {!title ? (
        <h1 id="home-hero-title" className="sr-only">
          {fallbackTitle}
        </h1>
      ) : null}
      {title || description || showSecond ? (
        <div
          className={`z-10 relative flex flex-col gap-2.5 pointer-events-none ${
            onMedia ? 'items-center text-center' : 'items-start text-start'
          }`}
        >
          {title || description ? (
            <div
              className={`flex flex-col gap-2.5 ${onMedia ? 'items-center' : 'items-start'}`}
              style={opacity < 1 ? { opacity } : undefined}
            >
              {title ? (
                headingVisible ? (
                  <h1 id="home-hero-title" className={titleClass}>
                    {title}
                  </h1>
                ) : (
                  <p className={titleClass}>{title}</p>
                )
              ) : null}
              {description ? <p className={bodyClass}>{description}</p> : null}
            </div>
          ) : null}
          {showSecond && preview ? (
            <span className={ctaClass}>{secondText}</span>
          ) : showSecond ? (
            <Link href={secondHref!} className={ctaClass}>
              {secondText}
            </Link>
          ) : null}
        </div>
      ) : null}
    </>
  );
}
