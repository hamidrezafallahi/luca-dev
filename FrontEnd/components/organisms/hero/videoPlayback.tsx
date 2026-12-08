'use client';

import { type CSSProperties, useEffect, useRef, useState } from 'react';

import { HERO_MOBILE_QUERY } from './heroImage';
import { heroControl } from './heroStyles';

type Props = { desktop: string; mobile: string; style: CSSProperties; play: string; pause: string };

export default function VideoPlayback({ desktop, mobile, style, play, pause }: Props) {
  const areaRef = useRef<HTMLDivElement>(null);
  const videoRef = useRef<HTMLVideoElement>(null);
  const manual = useRef<boolean | null>(null);
  const [settings, setSettings] = useState<{ source: string; automatic: boolean } | null>(null);
  const [visible, setVisible] = useState(false);
  const [requested, setRequested] = useState(false);
  const [playing, setPlaying] = useState(false);
  const [readySource, setReadySource] = useState<string>();
  const [failedSource, setFailedSource] = useState<string>();

  useEffect(() => {
    const viewport = window.matchMedia(HERO_MOBILE_QUERY);
    const motion = window.matchMedia('(prefers-reduced-motion: reduce)');
    const network = (navigator as Navigator & { connection?: { saveData?: boolean; effectiveType?: string } }).connection;
    const sync = () => setSettings({
      source: viewport.matches ? mobile : desktop,
      automatic: !motion.matches && !network?.saveData && !/(^|-)2g$/.test(network?.effectiveType ?? ''),
    });
    sync();
    viewport.addEventListener('change', sync);
    motion.addEventListener('change', sync);
    return () => {
      viewport.removeEventListener('change', sync);
      motion.removeEventListener('change', sync);
    };
  }, [desktop, mobile]);

  useEffect(() => {
    const area = areaRef.current;
    if (!area) return;
    let inView = false;
    const sync = () => setVisible(inView && !document.hidden);
    const observer = new IntersectionObserver(([entry]) => {
      inView = entry.isIntersecting;
      sync();
    }, { threshold: 0.15 });
    observer.observe(area);
    document.addEventListener('visibilitychange', sync);
    return () => {
      observer.disconnect();
      document.removeEventListener('visibilitychange', sync);
    };
  }, []);

  const allowed = settings && (settings.automatic || requested) && failedSource !== settings.source;
  const [activatedSource, setActivatedSource] = useState<string>();
  useEffect(() => {
    if (visible && allowed) setActivatedSource(settings.source);
  }, [allowed, settings, visible]);

  const source = allowed && activatedSource === settings.source ? activatedSource : undefined;

  useEffect(() => {
    const video = videoRef.current;
    if (!video) return;
    if (visible && manual.current !== false) void video.play().catch(() => undefined);
    else video.pause();
  }, [source, visible]);

  function toggle() {
    const video = videoRef.current;
    if (video && !video.paused) {
      manual.current = false;
      video.pause();
      return;
    }
    manual.current = true;
    setRequested(true);
    if (video) void video.play().catch(() => undefined);
  }

  return (
    <div className="pointer-events-none absolute inset-0" ref={areaRef}>
      {source && (
        <video
          key={source} ref={videoRef}
          className={`hero-film-video absolute inset-0 size-full object-cover transition-opacity duration-[450ms] ease-[ease-out] motion-reduce:transition-none motion-reduce:duration-0 ${readySource === source ? 'is-ready opacity-100' : 'opacity-0'}`}
          src={source} style={style} muted playsInline loop preload="none" aria-hidden tabIndex={-1}
          onPlaying={() => { setReadySource(source); setPlaying(true); }}
          onPause={() => setPlaying(false)}
          onError={() => { setPlaying(false); setFailedSource(source); }}
        />
      )}
      {settings && failedSource !== settings.source && (
        <button type="button" className={`${heroControl} hero-film-control pointer-events-auto absolute z-[3] end-[var(--hero-gutter)] bottom-6 max-md:bottom-4`} aria-label={playing ? pause : play} onClick={toggle}>
          <svg width="16" height="16" viewBox="0 0 16 16" fill="currentColor" aria-hidden>
            {playing ? <path d="M4 2h2.5v12H4zm5.5 0H12v12H9.5z" /> : <path d="M5 2l9 6-9 6z" />}
          </svg>
        </button>
      )}
    </div>
  );
}
