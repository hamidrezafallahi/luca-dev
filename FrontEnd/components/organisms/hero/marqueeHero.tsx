'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';

import type { HeroResolvedSlide } from '@lib/heroContract';
import { toHeroHref } from '@lib/heroContract';

import HeroImage from './heroImage';
import { HeroCopy } from './heroCopy';
import { copyOf, mediaOf } from './heroShared';
import type { HeroPresetProps } from './heroTypes';

function Card({
  slide,
  locale,
  alt,
  href,
  priority,
  inert,
}: {
  slide: HeroResolvedSlide;
  locale: string;
  alt: string;
  href: string | null;
  priority?: boolean;
  inert?: boolean;
}) {
  const media = mediaOf(slide);
  const inner = (
    <div className="relative w-[min(280px,72vw)] md:w-[min(320px,36vw)] xl:w-[280px] aspect-[4/5] overflow-hidden">
      <HeroImage
        desktopSrc={media.desktop.image}
        mobileSrc={media.mobile.image}
        alt={alt}
        priority={priority}
        sizes="(max-width: 768px) 72vw, 280px"
      />
    </div>
  );
  if (inert || !href) return inner;
  return (
    <Link href={toHeroHref(locale, slide.firstUrl) ?? href} className="block">
      {inner}
    </Link>
  );
}

export default function MarqueeHero({ view, locale, labels, preview }: HeroPresetProps) {
  const [paused, setPaused] = useState(false);
  const [reduce, setReduce] = useState(false);
  const copy = copyOf(view.primary, locale, labels);

  useEffect(() => {
    const mq = window.matchMedia('(prefers-reduced-motion: reduce)');
    const sync = () => setReduce(mq.matches);
    sync();
    mq.addEventListener('change', sync);
    return () => mq.removeEventListener('change', sync);
  }, []);

  const frames = view.frames;
  return (
    <section className="bg-store-surface px-5 md:px-10 py-10 md:py-14" aria-labelledby="home-hero-title">
      <div
        className="overflow-hidden"
        onMouseEnter={() => setPaused(true)}
        onMouseLeave={() => setPaused(false)}
        onFocus={() => setPaused(true)}
        onBlur={() => setPaused(false)}
      >
        <div
          className={`flex w-max gap-3.5 ${
            reduce
              ? 'animate-none'
              : 'ltr:animate-hero-marquee rtl:animate-hero-marquee-rtl motion-reduce:animate-none'
          } ${paused ? '[animation-play-state:paused]' : ''}`}
        >
          {frames.map((slide, index) => (
            <Card
              key={`live-${slide.id ?? index}`}
              slide={slide}
              locale={locale}
              alt={slide.bannerTitle || labels.heroImageAlt}
              href={preview ? null : copy.overlayHref}
              priority={index === 0}
            />
          ))}
          {frames.map((slide, index) => (
            <div key={`clone-${slide.id ?? index}`} aria-hidden inert>
              <Card
                slide={slide}
                locale={locale}
                alt=""
                href={null}
                inert
              />
            </div>
          ))}
        </div>
      </div>
      <div className="flex flex-col items-center mt-8">
        <HeroCopy
          slide={view.primary}
          secondHref={preview ? null : copy.secondHref}
          secondText={copy.secondText}
          overlayHref={null}
          overlayLabel={copy.overlayLabel}
          fallbackTitle={copy.fallbackTitle}
          variant="onSurface"
        />
        <button
          type="button"
          className="mt-4 store-btn"
          onClick={() => setPaused((value) => !value)}
          aria-pressed={paused || reduce}
        >
          {paused || reduce ? labels.play : labels.pause}
        </button>
      </div>
    </section>
  );
}
