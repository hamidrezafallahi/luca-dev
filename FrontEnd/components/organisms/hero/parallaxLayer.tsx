'use client';

import { type ReactNode, useEffect, useRef } from 'react';

import { cn } from '@lib/utils';

type Props = {
  children: ReactNode;
  strengths: number[];
  disabled?: boolean;
  className: string;
};

export default function ParallaxLayer({ children, strengths, disabled, className }: Props) {
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const layers = ref.current;
    if (!layers) return;

    const elements = Array.from(layers.children) as HTMLElement[];
    const reset = () => {
      elements.forEach((element) => element.style.removeProperty('--hero-layer-y'));
    };

    if (disabled) {
      reset();
      return;
    }

    const mobile = window.matchMedia('(max-width: 767.98px)');
    const motion = window.matchMedia('(prefers-reduced-motion: reduce)');
    let active = typeof IntersectionObserver === 'undefined';
    let frame: number | null = null;

    function cancelFrame() {
      if (frame !== null) {
        window.cancelAnimationFrame(frame);
        frame = null;
      }
    }

    function draw() {
      frame = null;
      if (!active || motion.matches || !layers) return;

      // Use the stationary panel, not the translated card, as the scroll reference.
      const panel = layers.closest<HTMLElement>('.hero-depth-panel') ?? layers;
      const rect = panel.getBoundingClientRect();
      const viewport = Math.max(1, window.innerHeight);
      const progress = Math.min(1, Math.max(-1,
        (viewport / 2 - (rect.top + rect.height / 2)) / ((viewport + rect.height) / 2),
      ));
      // Match the vertical space reserved in parallaxHero. Mobile uses
      // gentler motion; desktop allows enough travel to see the card float.
      const amplitude = mobile.matches ? Math.min(48, viewport * 0.10) : Math.min(160, viewport * 0.22);

      elements.forEach((element, index) => {
        const rawStrength = strengths[index] ?? 0;
        const strength = Number.isFinite(rawStrength)
          ? Math.min(100, Math.max(-100, rawStrength))
          : 0;
        const offset = progress * amplitude * strength / 100;
        element.style.setProperty('--hero-layer-y', `${offset}px`);
      });
    }

    function request() {
      if (active && !motion.matches && frame === null) {
        frame = window.requestAnimationFrame(draw);
      }
    }

    function sync() {
      if (motion.matches) {
        cancelFrame();
        reset();
      } else {
        request();
      }
    }

    const observer = typeof IntersectionObserver !== 'undefined'
      ? new IntersectionObserver(([entry]) => {
          active = Boolean(entry?.isIntersecting);
          if (active) request();
          else cancelFrame();
        })
      : null;

    observer?.observe(layers.closest<HTMLElement>('.hero-depth-panel') ?? layers);
    window.addEventListener('scroll', request, { passive: true });
    window.addEventListener('resize', sync, { passive: true });
    mobile.addEventListener('change', sync);
    motion.addEventListener('change', sync);
    sync();

    return () => {
      observer?.disconnect();
      cancelFrame();
      reset();
      window.removeEventListener('scroll', request);
      window.removeEventListener('resize', sync);
      mobile.removeEventListener('change', sync);
      motion.removeEventListener('change', sync);
    };
  }, [disabled, strengths]);

  // Luca's cn() joins classes without resolving Tailwind conflicts.
  // The caller owns positioning, so never add a competing `relative` class.
  return <div ref={ref} className={cn('hero-depth-layers', className)}>{children}</div>;
}
