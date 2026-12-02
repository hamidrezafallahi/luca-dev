'use client';

import { useEffect, useRef } from 'react';

type Props = {
  children: React.ReactNode;
  disabled?: boolean;
};

export default function ParallaxLayer({ children, disabled }: Props) {
  const layerRef = useRef<HTMLDivElement>(null);
  const frameRef = useRef(0);

  useEffect(() => {
    if (disabled) return;
    const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const mobile = window.matchMedia('(max-width: 767px)').matches;
    if (reduce || mobile) return;

    const layer = layerRef.current;
    if (!layer) return;
    const parent = layer.parentElement;
    if (!parent) return;

    const onFrame = () => {
      const rect = parent.getBoundingClientRect();
      const view = window.innerHeight || 1;
      if (rect.bottom < 0 || rect.top > view) {
        frameRef.current = 0;
        return;
      }
      const progress = (view - rect.top) / (view + rect.height);
      const shift = Math.max(-48, Math.min(48, (progress - 0.5) * 96));
      layer.style.transform = `translate3d(0, ${shift}px, 0)`;
    };

    const tick = () => {
      onFrame();
      frameRef.current = window.requestAnimationFrame(tick);
    };

    const io = new IntersectionObserver((entries) => {
      if (entries.some((entry) => entry.isIntersecting)) {
        if (!frameRef.current) frameRef.current = window.requestAnimationFrame(tick);
      } else if (frameRef.current) {
        window.cancelAnimationFrame(frameRef.current);
        frameRef.current = 0;
      }
    });
    io.observe(parent);
    return () => {
      io.disconnect();
      if (frameRef.current) window.cancelAnimationFrame(frameRef.current);
    };
  }, [disabled]);

  return (
    <div ref={layerRef} className="absolute inset-x-0 -inset-y-[12%] will-change-transform">
      {children}
    </div>
  );
}
