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

const chevron = 'hero-chevron size-[.45rem] border-r border-r-current border-t border-t-current';
const AUTOPLAY_MS = 5500;

export default function CarouselTrack({ children, previous, next, slidePicker, locale, count, preview }: Props) {
  const trackRef = useRef<HTMLDivElement>(null);
  const indexRef = useRef(0);
  const pauseRef = useRef(false);
  const [index, setIndex] = useState(0);
  const rtl = locale === 'fa';

  useEffect(() => {
    const track = trackRef.current;
    if (!track || preview) return;
    const slides = Array.from(track.children) as HTMLElement[];
    function sync(active: number) {
      slides.forEach((slide, i) => { slide.inert = active !== i; });
      indexRef.current = active;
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
    if (!track || count < 1) return;
    const wrapped = ((nextIndex % count) + count) % count;
    const target = track.children[wrapped] as HTMLElement | undefined;
    if (!target) return;
    const trackRect = track.getBoundingClientRect();
    const targetRect = target.getBoundingClientRect();
    const left = rtl ? targetRect.right - trackRect.right : targetRect.left - trackRect.left;
    track.scrollTo({ left: track.scrollLeft + left, behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' });
  }

  useEffect(() => {
    if (preview || count < 2) return;
    const reduced = matchMedia('(prefers-reduced-motion: reduce)');
    if (reduced.matches) return;
    const stage = trackRef.current?.parentElement;
    const pause = () => { pauseRef.current = true; };
    const resume = () => { pauseRef.current = false; };
    stage?.addEventListener('pointerenter', pause);
    stage?.addEventListener('pointerleave', resume);
    stage?.addEventListener('focusin', pause);
    stage?.addEventListener('focusout', resume);
    const timer = window.setInterval(() => {
      if (document.hidden || pauseRef.current || reduced.matches) return;
      go(indexRef.current + 1);
    }, AUTOPLAY_MS);
    return () => {
      window.clearInterval(timer);
      stage?.removeEventListener('pointerenter', pause);
      stage?.removeEventListener('pointerleave', resume);
      stage?.removeEventListener('focusin', pause);
      stage?.removeEventListener('focusout', resume);
    };
  }, [count, preview, rtl]);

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
        preview ? 'min-h-[17rem]' : 'min-h-[max(100svh,calc(var(--hero-header-inset,0px)+17rem))] max-md:min-h-[max(100svh,calc(var(--hero-header-inset,0px)+15rem))]',
      )}
      onKeyDown={preview ? undefined : onKeyDown}
    >
      <div className="hero-campaign-track flex w-full min-w-0 snap-x snap-mandatory overflow-x-auto [overscroll-behavior-inline:contain] [scrollbar-width:none] [&::-webkit-scrollbar]:hidden" ref={trackRef} tabIndex={preview || count < 2 ? undefined : 0} aria-label={slidePicker}>
        {preview && Array.isArray(children) ? children[0] : children}
      </div>
      {count > 1 && !preview && (
        <div className="hero-campaign-controls absolute inset-x-[var(--hero-gutter)] bottom-[1.35rem] z-[2] flex items-center justify-between gap-3">
          <div className="hero-campaign-progress flex items-center gap-1.5" role="group" aria-label={slidePicker}>
            {Array.from({ length: count }, (_, i) => (
              <button
                key={i} type="button" onClick={() => go(i)}
                className={cn(
                  'size-1.5 border border-store-border bg-[color-mix(in_srgb,var(--store-surface-solid)_55%,transparent)]',
                  index === i && 'w-5 bg-primary border-primary',
                )}
                aria-current={index === i ? 'true' : undefined}
                aria-label={`${slidePicker} ${i + 1}`}
              />
            ))}
          </div>
          <div className="flex items-center gap-1">
            <button type="button" className={heroControl} onClick={() => go(index - 1)} aria-label={previous}>
              <span className={cn(chevron, 'hero-chevron-prev [rotate:-135deg] rtl:[rotate:45deg]')} aria-hidden />
            </button>
            <button type="button" className={heroControl} onClick={() => go(index + 1)} aria-label={next}>
              <span className={cn(chevron, '[rotate:45deg] rtl:[rotate:-135deg]')} aria-hidden />
            </button>
          </div>
        </div>
      )}
    </div>
  );
}
