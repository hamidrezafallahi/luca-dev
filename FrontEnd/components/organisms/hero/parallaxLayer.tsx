'use client';

import { type ReactNode, useEffect, useRef } from 'react';

type Props = { children: ReactNode; strengths: number[]; disabled?: boolean; className: string };

export default function ParallaxLayer({ children, strengths, disabled, className }: Props) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const layers = ref.current;
    const region = layers?.closest('.hero-depth');
    if (!layers || !region || disabled) return;
    const mobile = matchMedia('(max-width: 767.98px)');
    const motion = matchMedia('(prefers-reduced-motion: reduce)');
    const elements = Array.from(layers.children) as HTMLElement[];
    let active = false;
    let frame = 0;

    function draw() {
      frame = 0;
      const rect = region!.getBoundingClientRect();
      const progress = Math.min(1, Math.max(-1, -rect.top / Math.max(1, rect.height)));
      const amplitude = Math.min(240, rect.height * 0.29);
      elements.forEach((element, index) => {
        const strength = strengths[index];
        const offset = progress * amplitude * Math.min(100, Math.max(-100, strength)) / 100;
        element.style.setProperty('--hero-layer-y', `${offset}px`);
      });
    }

    function request() {
      if (active && !mobile.matches && !motion.matches && !frame) frame = requestAnimationFrame(draw);
    }

    function sync() {
      if (mobile.matches || motion.matches) {
        cancelAnimationFrame(frame);
        frame = 0;
        elements.forEach((element) => element.style.removeProperty('--hero-layer-y'));
      } else {
        request();
      }
    }

    const observer = new IntersectionObserver(([entry]) => {
      active = entry.isIntersecting;
      request();
    });
    observer.observe(region);
    addEventListener('scroll', request, { passive: true });
    addEventListener('resize', request, { passive: true });
    mobile.addEventListener('change', sync);
    motion.addEventListener('change', sync);
    return () => {
      observer.disconnect();
      cancelAnimationFrame(frame);
      removeEventListener('scroll', request);
      removeEventListener('resize', request);
      mobile.removeEventListener('change', sync);
      motion.removeEventListener('change', sync);
    };
  }, [disabled, strengths]);

  return <div ref={ref} className={`hero-depth-layers relative ${className}`}>{children}</div>;
}
