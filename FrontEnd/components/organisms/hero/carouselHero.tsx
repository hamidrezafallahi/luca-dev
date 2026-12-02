'use client';

import { useRef, useState } from 'react';
import Link from 'next/link';

import HeroImage from './heroImage';
import { copyOf, heroViewportClass, mediaOf } from './heroShared';
import type { HeroPresetProps } from './heroTypes';

export default function CarouselHero({ view, locale, labels, preview }: HeroPresetProps) {
  const scroller = useRef<HTMLDivElement>(null);
  const [index, setIndex] = useState(0);
  const frames = view.frames;
  const primaryCopy = copyOf(view.primary, locale, labels);
  const heightClass = heroViewportClass(preview);

  const go = (next: number) => {
    const bounded = Math.max(0, Math.min(frames.length - 1, next));
    setIndex(bounded);
    const node = scroller.current?.children[bounded] as HTMLElement | undefined;
    node?.scrollIntoView({ behavior: 'smooth', inline: 'start', block: 'nearest' });
  };

  return (
    <section className={`relative luca-dark overflow-hidden ${heightClass}`} aria-roledescription="carousel" aria-labelledby="home-hero-title">
      {!view.primary.bannerTitle ? (
        <h1 id="home-hero-title" className="sr-only">
          {primaryCopy.fallbackTitle}
        </h1>
      ) : (
        <h1 id="home-hero-title" className="sr-only">
          {view.primary.bannerTitle}
        </h1>
      )}
      <div ref={scroller} className="flex h-full min-h-[inherit] overflow-x-auto snap-x snap-mandatory scroll-smooth [scrollbar-width:none] [&::-webkit-scrollbar]:hidden">
        {frames.map((slide, i) => {
          const media = mediaOf(slide);
          const copy = copyOf(slide, locale, labels);
          const active = i === index;
          return (
            <div
              key={slide.id ?? i}
              className="relative flex-[0_0_100%] snap-start min-h-[inherit]"
              aria-hidden={!active}
              inert={!active ? true : undefined}
            >
              <HeroImage
                desktopSrc={media.desktop.image}
                mobileSrc={media.mobile.image}
                alt={copy.alt}
                priority={i === 0}
                sizes="100vw"
              />
              <div className="absolute inset-0 bg-gradient-to-t from-black/60 via-black/10 to-black/40" />
              {!preview && copy.overlayHref && active ? (
                <Link href={copy.overlayHref} aria-label={copy.overlayLabel} className="z-[5] absolute inset-0" />
              ) : null}
              <div className="bottom-16 z-10 absolute inset-x-0 flex flex-col items-center px-5 pointer-events-none">
                {i === 0 && slide.bannerTitle ? (
                  <p className="text-white luca-h1">{slide.bannerTitle}</p>
                ) : slide.bannerTitle ? (
                  <p className="text-white luca-h1">{slide.bannerTitle}</p>
                ) : null}
                {slide.bannerDescription ? (
                  <p className="mt-2 max-w-[520px] text-[#d8d8d3] leading-loose">{slide.bannerDescription}</p>
                ) : null}
                {!preview && copy.secondHref && copy.secondText && active ? (
                  <Link href={copy.secondHref} className="mt-2 text-white hover:text-white pointer-events-auto luca-link">
                    {copy.secondText}
                  </Link>
                ) : null}
              </div>
            </div>
          );
        })}
      </div>
      <div className="bottom-4 z-20 absolute inset-x-0 flex justify-center items-center gap-3">
        <button type="button" className="store-btn" onClick={() => go(index - 1)} aria-label={labels.previous}>
          {labels.previous}
        </button>
        <span className="text-white text-sm">
          {index + 1} / {frames.length}
        </span>
        <button type="button" className="store-btn" onClick={() => go(index + 1)} aria-label={labels.next}>
          {labels.next}
        </button>
      </div>
    </section>
  );
}
