'use client';

import { type ReactNode, useState } from 'react';

type Props = { play: string; pause: string; children: ReactNode; preview: boolean; galleryLabel: string };

export default function MarqueeMotion({ play, pause, children, preview, galleryLabel }: Props) {
  const [paused, setPaused] = useState(false);
  return (
    <div className="hero-gallery-motion" data-paused={paused || preview}>
      {!preview && (
        <button type="button" className="hero-gallery-control hero-control" onClick={() => setPaused(!paused)} aria-label={paused ? play : pause}>
          <svg width="16" height="16" viewBox="0 0 16 16" fill="currentColor" aria-hidden>
            {paused ? <path d="M5 2l9 6-9 6z" /> : <path d="M4 2h2.5v12H4zm5.5 0H12v12H9.5z" />}
          </svg>
        </button>
      )}
      <div
        className="hero-gallery-window"
        tabIndex={preview ? undefined : 0}
        role="group"
        aria-label={galleryLabel}
        onMouseDown={(event) => {
          if (event.target instanceof Element && event.target.closest('[data-gallery-repeat-link]')) {
            event.preventDefault();
          }
        }}
      >
        <div className="hero-gallery-track">{children}</div>
      </div>
    </div>
  );
}
