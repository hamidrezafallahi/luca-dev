'use client';

import { type KeyboardEvent, type ReactNode, useEffect, useRef, useState } from 'react';

import { cn } from '@lib/utils';

import { heroControl } from './heroStyles';

type Props = {
  children: ReactNode;
  previous: string;
  next: string;
  slidePicker: string;
  locale: string;
  count: number;
  preview: boolean;
};

const chevron = 'hero-chevron size-[.55rem] border-r border-r-current border-t border-t-current';

export default function CarouselTrack({ children, previous, next, slidePicker, locale, count, preview }: Props) {
  const trackRef = useRef<HTMLDivElement>(null);
  const [index, setIndex] = useState(0);
  const rtl = locale === 'fa';
  const number = new Intl.NumberFormat(locale, { minimumIntegerDigits: 2 });

  useEffect(() => {
    const track = trackRef.current;
    if (!track || preview) return;
    const slides = Array.from(track.children) as HTMLElement[];
    function sync(active: number) {
      slides.forEach((slide, i) => { slide.inert = active !== i; });
      setIndex(active);
    }
    const observer = new IntersectionObserver((entries) => {
      const current = entries.find((entry) => entry.intersectionRatio >= 0.6);
      if (current) sync(slides.indexOf(current.target as HTMLElement));
    }, { root: track, threshold: 0.6 });
    sync(0);
    slides.forEach((slide) => observer.observe(slide));
    return () => observer.disconnect();
  }, [count, preview]);

  function go(nextIndex: number) {
    const track = trackRef.current;
    const target = track?.children[Math.max(0, Math.min(count - 1, nextIndex))] as HTMLElement | undefined;
    if (!track || !target) return;
    const trackRect = track.getBoundingClientRect();
    const targetRect = target.getBoundingClientRect();
    const left = rtl ? targetRect.right - trackRect.right : targetRect.left - trackRect.left;
    track.scrollTo({ left: track.scrollLeft + left, behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' });
  }

  function onKeyDown(event: KeyboardEvent) {
    if (event.altKey || event.ctrlKey || event.metaKey) return;
    const delta = event.key === 'ArrowRight' ? 1 : event.key === 'ArrowLeft' ? -1 : 0;
    if (delta || event.key === 'Home' || event.key === 'End') {
      event.preventDefault();
      if (event.target instanceof Element && event.target.closest('.hero-campaign-slide')) {
        trackRef.current?.focus({ preventScroll: true });
      }
      go(delta ? index + (rtl ? -delta : delta) : event.key === 'Home' ? 0 : count - 1);
    }
  }

  return (
    <div
      className={cn(
        'hero-campaign-stage relative flex flex-1 bg-[color:var(--hero-media-base)]',
        'after:pointer-events-none after:absolute after:inset-x-[var(--hero-gutter)] after:top-[calc(var(--hero-header-inset,0px)+.75rem)] after:bottom-[1.05rem] after:border after:border-[color:var(--hero-media-rule)]',
        preview ? 'min-h-[17rem]' : 'min-h-[max(75svh,calc(var(--hero-header-inset,0px)+17rem))] max-md:min-h-[max(69svh,calc(var(--hero-header-inset,0px)+15rem))]',
      )}
      onKeyDown={preview ? undefined : onKeyDown}
    >
      <div className="hero-campaign-track flex w-full min-w-0 snap-x snap-mandatory overflow-x-auto [overscroll-behavior-inline:contain] [scrollbar-width:none] [&::-webkit-scrollbar]:hidden" ref={trackRef} tabIndex={preview || count < 2 ? undefined : 0} aria-label={slidePicker}>
        {preview && Array.isArray(children) ? children[0] : children}
      </div>
      {count > 1 && !preview && (
        <div className="hero-campaign-controls absolute bottom-[1.7rem] end-[calc(var(--hero-gutter)+.6rem)] z-[2] flex items-center bg-[rgb(20_22_23/84%)] text-[color:var(--hero-media-ink)]">
          <button type="button" className={heroControl} onClick={() => go(index - 1)} disabled={index === 0} aria-label={previous}>
            <span className={cn(chevron, 'hero-chevron-prev [rotate:-135deg] rtl:[rotate:45deg]')} aria-hidden />
          </button>
          <div className="hero-campaign-index grid px-2 text-center text-[.8125rem] tabular-nums">
            <span dir="ltr" aria-live="polite" aria-atomic>{number.format(index + 1)} / {number.format(count)}</span>
            <div className="hero-campaign-progress hidden md:flex" role="group" aria-label={slidePicker}>
              {Array.from({ length: count }, (_, i) => (
                <button
                  key={i} type="button" onClick={() => go(i)}
                  className="relative h-6 min-w-6 before:absolute before:inset-x-px before:inset-y-[40%] before:min-h-0.5 before:bg-[color:var(--hero-media-rule)] aria-[current=true]:before:bg-[color:var(--hero-media-ink)]"
                  aria-current={index === i ? 'true' : undefined}
                  aria-label={`${slidePicker} ${number.format(i + 1)}`}
                />
              ))}
            </div>
          </div>
          <button type="button" className={heroControl} onClick={() => go(index + 1)} disabled={index === count - 1} aria-label={next}>
            <span className={cn(chevron, '[rotate:45deg] rtl:[rotate:-135deg]')} aria-hidden />
          </button>
        </div>
      )}
    </div>
  );
}
