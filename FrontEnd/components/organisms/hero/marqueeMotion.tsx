'use client';

import { type ReactNode, useState } from 'react';

import { cn } from '@lib/utils';

type Props = { play: string; pause: string; children: ReactNode; preview: boolean; galleryLabel: string };

export default function MarqueeMotion({ play, pause, children, preview, galleryLabel }: Props) {
  const [paused, setPaused] = useState(false);
  return (
    <div
      className={cn('hero-gallery-motion group/gallery relative', !preview && 'motion-safe:pb-11')}
      data-paused={paused || preview}
    >
      {!preview && (
        <button
          type="button"
          className={cn(
            'hero-gallery-control absolute bottom-0 end-[var(--hero-gutter)] z-[2]',
            'inline-grid size-11 place-items-center border border-store-border text-store-text',
            'bg-[color-mix(in_srgb,var(--store-surface-solid)_35%,transparent)]',
            'transition-colors hover:border-primary hover:text-primary',
            'hover:bg-[color-mix(in_srgb,var(--store-surface-solid)_70%,transparent)]',
            'motion-reduce:hidden',
          )}
          onClick={() => setPaused(!paused)}
          aria-label={paused ? play : pause}
        >
          <svg width="14" height="14" viewBox="0 0 16 16" fill="currentColor" aria-hidden>
            {paused ? <path d="M5 2l9 6-9 6z" /> : <path d="M4 2h2.5v12H4zm5.5 0H12v12H9.5z" />}
          </svg>
        </button>
      )}
      <div
        className={cn(
          'hero-gallery-window group/gallery-window mx-auto max-w-[116rem] overflow-x-auto pt-6 pb-4 [overscroll-behavior-inline:contain] [scroll-padding-inline:var(--hero-gutter)]',
          !preview && 'motion-safe:overflow-x-hidden motion-safe:focus-within:overflow-x-auto',
        )}
        tabIndex={preview ? undefined : 0}
        role="group"
        aria-label={galleryLabel}
        onMouseDown={(event) => {
          if (event.target instanceof Element && event.target.closest('[data-gallery-repeat-link]')) {
            event.preventDefault();
          }
        }}
      >
        <div className={cn(
          'hero-gallery-track flex w-max',
          !preview && 'motion-safe:animate-hero-gallery motion-safe:group-focus-within/gallery-window:animate-none',
          !preview && 'motion-safe:group-hover/gallery-window:[animation-play-state:paused] motion-safe:group-data-[paused=true]/gallery:[animation-play-state:paused]',
        )}>{children}</div>
      </div>
    </div>
  );
}
