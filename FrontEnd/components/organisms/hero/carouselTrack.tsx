'use client';

import {
  Children,
  type KeyboardEvent,
  type MouseEvent,
  type PointerEvent,
  type ReactNode,
  useCallback,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
} from 'react';

import { cn } from '@lib/utils';

type Props = {
  children: ReactNode;
  previous: string;
  next: string;
  play: string;
  pause: string;
  slidePicker: string;
  locale: string;
  count: number;
  preview: boolean;
};

type Direction = -1 | 1;
type Motion = { from: number; to: number; direction: Direction };
type Position = { index: number; motion: Motion | null };
type Gesture = { id: number; x: number; y: number };

// Time spent on a settled slide, and the separate movement duration.
const AUTOPLAY_MS = 3500;
const TRANSITION_MS = 420;
const REDUCED_MOTION = '(prefers-reduced-motion: reduce)';
const MAX_DOTS = 7;

const controlButton = [
  'inline-grid size-10 shrink-0 place-items-center border-0 bg-transparent text-store-text',
  'transition-colors duration-150 hover:bg-store-muted hover:text-primary',
  'focus-visible:text-primary disabled:cursor-not-allowed disabled:opacity-45',
  'motion-reduce:transition-none',
].join(' ');

function wrap(index: number, count: number) {
  return ((index % count) + count) % count;
}

function Chevron({ next, rtl }: { next: boolean; rtl: boolean }) {
  const right = next !== rtl;
  return (
    <svg aria-hidden="true" focusable="false" viewBox="0 0 24 24" fill="none" className="size-4">
      <path d={right ? 'm9 6 6 6-6 6' : 'm15 6-6 6 6 6'} stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  );
}

export default function CarouselTrack({
  children, previous, next, play, pause, slidePicker, locale, count, preview,
}: Props) {
  const trackRef = useRef<HTMLDivElement>(null);
  const slideRefs = useRef<Array<HTMLDivElement | null>>([]);
  const indexRef = useRef(0);
  const movingRef = useRef(false);
  const gestureRef = useRef<Gesture | null>(null);
  const suppressClickRef = useRef(false);

  const [position, setPosition] = useState<Position>({ index: 0, motion: null });
  const [userPaused, setUserPaused] = useState(false);
  const [keyboardPaused, setKeyboardPaused] = useState(false);
  const [controlsHovered, setControlsHovered] = useState(false);
  const [touching, setTouching] = useState(false);
  const [reducedMotion, setReducedMotion] = useState(false);

  const rtl = locale === 'fa';
  const slides = Children.toArray(children);
  const canNavigate = !preview && count > 1;
  const paused = userPaused || keyboardPaused;
  const number = new Intl.NumberFormat(locale);

  useEffect(() => {
    const media = window.matchMedia(REDUCED_MOTION);
    const sync = () => setReducedMotion(media.matches);
    sync();
    media.addEventListener('change', sync);
    return () => media.removeEventListener('change', sync);
  }, []);

  const navigate = useCallback((target: number, direction: Direction) => {
    if (!canNavigate || movingRef.current) return;

    const from = indexRef.current;
    const to = wrap(target, count);
    if (from === to) return;

    // Do not leave keyboard focus inside a slide that is about to become inert.
    if (slideRefs.current[from]?.contains(document.activeElement)) {
      trackRef.current?.focus({ preventScroll: true });
    }

    indexRef.current = to;
    const animate = !window.matchMedia(REDUCED_MOTION).matches;
    movingRef.current = animate;
    setPosition({ index: to, motion: animate ? { from, to, direction } : null });
  }, [canNavigate, count]);

  const step = useCallback((direction: Direction) => {
    navigate(indexRef.current + direction, direction);
  }, [navigate]);

  const select = useCallback((target: number) => {
    if (!canNavigate) return;
    // Pick the shortest circular direction, including the last/first boundary.
    const forward = wrap(target - indexRef.current, count);
    const backward = wrap(indexRef.current - target, count);
    navigate(target, forward <= backward ? 1 : -1);
  }, [canNavigate, count, navigate]);

  useLayoutEffect(() => {
    const motion = position.motion;
    if (!motion) {
      movingRef.current = false;
      return;
    }

    const outgoing = slideRefs.current[motion.from];
    const incoming = slideRefs.current[motion.to];
    const finish = () => setPosition((current) => (
      current.motion === motion ? { index: current.index, motion: null } : current
    ));

    if (!outgoing || !incoming || reducedMotion || typeof incoming.animate !== 'function') {
      finish();
      return;
    }

    // Both real slides occupy the same grid cell. Only these two move, so
    // the loop has no cloned images, scroll reset, or animated rewind.
    // In RTL a forward slide enters from the left; in LTR from the right.
    const offset = motion.direction * (rtl ? -100 : 100);
    const options: KeyframeAnimationOptions = {
      duration: TRANSITION_MS,
      easing: 'cubic-bezier(0.22, 0.61, 0.36, 1)',
      fill: 'both',
    };
    const exit = outgoing.animate([
      { transform: 'translate3d(0, 0, 0)' },
      { transform: `translate3d(${-offset}%, 0, 0)` },
    ], options);
    const enter = incoming.animate([
      { transform: `translate3d(${offset}%, 0, 0)` },
      { transform: 'translate3d(0, 0, 0)' },
    ], options);

    let disposed = false;
    // Recover if a browser interrupts an animation without resolving finished.
    const fallback = window.setTimeout(finish, TRANSITION_MS + 200);
    void Promise.all([exit.finished, enter.finished]).then(
      () => { if (!disposed) finish(); },
      () => { /* An interrupted/unmounted effect cancels its own animations. */ },
    );

    return () => {
      disposed = true;
      window.clearTimeout(fallback);
      // Cleanup runs before paint: the incoming slide stays at zero and the
      // outgoing slide becomes invisible in the same commit.
      exit.cancel();
      enter.cancel();
    };
  }, [position.motion, rtl, reducedMotion]);

  useEffect(() => {
    if (!canNavigate || paused || controlsHovered || touching || reducedMotion || position.motion) return;

    let timer: number | undefined;
    const schedule = () => {
      window.clearTimeout(timer);
      if (document.hidden || window.matchMedia(REDUCED_MOTION).matches) return;
      timer = window.setTimeout(() => step(1), AUTOPLAY_MS);
    };

    schedule();
    document.addEventListener('visibilitychange', schedule);
    return () => {
      window.clearTimeout(timer);
      document.removeEventListener('visibilitychange', schedule);
    };
  }, [canNavigate, paused, controlsHovered, touching, reducedMotion, position, step]);

  function onKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (!canNavigate || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
    if (event.target instanceof Element && event.target.closest('input, select, textarea, [contenteditable="true"]')) return;

    switch (event.key) {
      case 'ArrowRight':
        event.preventDefault();
        step(rtl ? -1 : 1);
        break;
      case 'ArrowLeft':
        event.preventDefault();
        step(rtl ? 1 : -1);
        break;
      case 'Home':
        event.preventDefault();
        select(0);
        break;
      case 'End':
        event.preventDefault();
        select(count - 1);
        break;
    }
  }

  function onPointerDown(event: PointerEvent<HTMLDivElement>) {
    suppressClickRef.current = false;
    if (!canNavigate || !event.isPrimary || event.pointerType === 'mouse') return;
    gestureRef.current = { id: event.pointerId, x: event.clientX, y: event.clientY };
    setTouching(true);
  }

  function onPointerUp(event: PointerEvent<HTMLDivElement>) {
    const gesture = gestureRef.current;
    if (!gesture || gesture.id !== event.pointerId) return;
    gestureRef.current = null;
    setTouching(false);

    const dx = event.clientX - gesture.x;
    const dy = event.clientY - gesture.y;
    if (Math.abs(dx) < 42 || Math.abs(dx) <= Math.abs(dy) * 1.25) return;

    suppressClickRef.current = true;
    step((dx < 0) !== rtl ? 1 : -1);
  }

  function onPointerCancel(event: PointerEvent<HTMLDivElement>) {
    if (gestureRef.current?.id !== event.pointerId) return;
    gestureRef.current = null;
    setTouching(false);
  }

  function onClickCapture(event: MouseEvent<HTMLDivElement>) {
    if (!suppressClickRef.current || event.detail === 0) return;
    suppressClickRef.current = false;
    event.preventDefault();
    event.stopPropagation();
  }

  return (
    <div
      dir={rtl ? 'rtl' : 'ltr'}
      className={cn(
        'hero-campaign-stage relative flex min-w-0 flex-1 bg-store-surface',
        preview ? 'min-h-[17rem]' : 'min-h-[max(100svh,17rem)] max-md:min-h-[max(100svh,15rem)]',
      )}
      onKeyDown={canNavigate ? onKeyDown : undefined}
      onFocusCapture={canNavigate ? (event) => {
        if (event.target.matches(':focus-visible')) setKeyboardPaused(true);
      } : undefined}
      onBlurCapture={canNavigate ? (event) => {
        if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setKeyboardPaused(false);
      } : undefined}
    >
      <div
        ref={trackRef}
        className="hero-campaign-track relative isolate grid w-full min-w-0 flex-1 grid-cols-1 overflow-hidden [touch-action:pan-y_pinch-zoom]"
        tabIndex={canNavigate ? 0 : undefined}
        aria-label={slidePicker}
        aria-live={paused || reducedMotion ? 'polite' : 'off'}
        onPointerDown={onPointerDown}
        onPointerUp={onPointerUp}
        onPointerCancel={onPointerCancel}
        onLostPointerCapture={onPointerCancel}
        onClickCapture={onClickCapture}
      >
        {(preview ? slides.slice(0, 1) : slides).map((slide, i) => {
          const active = i === position.index;
          const visible = active || i === position.motion?.from;
          return (
            <div
              key={i}
              ref={(node) => { slideRefs.current[i] = node; }}
              className={cn(
                'relative col-start-1 row-start-1 flex min-w-0 overflow-hidden',
                !visible && 'invisible',
                !active && 'pointer-events-none',
              )}
              aria-hidden={!active || undefined}
              inert={!active}
            >
              {slide}
            </div>
          );
        })}
      </div>

      {canNavigate && (
        <div className="hero-campaign-controls pointer-events-none absolute inset-x-0 bottom-[max(1.25rem,env(safe-area-inset-bottom))] z-[2] flex justify-center px-3">
          <div
            role="group"
            aria-label={slidePicker}
            className="pointer-events-auto inline-flex max-w-full items-center gap-0.5 border border-store-border bg-[color-mix(in_srgb,var(--store-surface-solid)_86%,transparent)] px-1 text-store-text font-body backdrop-blur-md"
            onPointerEnter={(event) => { if (event.pointerType === 'mouse') setControlsHovered(true); }}
            onPointerLeave={() => setControlsHovered(false)}
          >
            <button type="button" className={controlButton} onClick={() => step(-1)} aria-label={previous}>
              <Chevron next={false} rtl={rtl} />
            </button>

            {count <= MAX_DOTS ? (
              <div className="hero-campaign-progress flex min-w-0 items-center" role="group" aria-label={slidePicker}>
                {Array.from({ length: count }, (_, i) => (
                  <button
                    key={i}
                    type="button"
                    onClick={() => select(i)}
                    className="group inline-grid h-10 w-5 shrink-0 place-items-center text-store-text sm:w-6 focus-visible:text-primary"
                    aria-current={position.index === i ? 'true' : undefined}
                    aria-label={`${slidePicker} ${number.format(i + 1)} / ${number.format(count)}`}
                  >
                    <span
                      aria-hidden="true"
                      className={cn(
                        'block h-[2px] transition-[width,background-color] duration-200 motion-reduce:transition-none',
                        position.index === i ? 'w-4 bg-primary' : 'w-2 bg-store-subtle group-hover:bg-primary',
                      )}
                    />
                  </button>
                ))}
              </div>
            ) : (
              <select
                aria-label={slidePicker}
                value={position.index}
                onChange={(event) => select(Number(event.target.value))}
                className="h-10 min-w-0 max-w-[8rem] bg-transparent px-1 text-xs tabular-nums text-store-text focus-visible:text-primary [&_option]:bg-store-surface"
              >
                {Array.from({ length: count }, (_, i) => (
                  <option key={i} value={i}>{number.format(i + 1)} / {number.format(count)}</option>
                ))}
              </select>
            )}

            <button type="button" className={controlButton} onClick={() => step(1)} aria-label={next}>
              <Chevron next rtl={rtl} />
            </button>

            <span aria-hidden="true" className="mx-0.5 h-4 w-px shrink-0 bg-[color:var(--store-border)]" />
            <button
              type="button"
              className={controlButton}
              aria-label={paused || reducedMotion ? play : pause}
              disabled={reducedMotion}
              onClick={() => { setUserPaused(!paused); setKeyboardPaused(false); }}
            >
              <svg aria-hidden="true" focusable="false" viewBox="0 0 24 24" className="size-4" fill="none">
                {paused || reducedMotion ? (
                  <path d="M9 5.5v13l10-6.5-10-6.5Z" fill="currentColor" />
                ) : (
                  <path d="M9 6v12m6-12v12" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" />
                )}
              </svg>
            </button>
          </div>
        </div>
      )}
    </div>
  );
}
