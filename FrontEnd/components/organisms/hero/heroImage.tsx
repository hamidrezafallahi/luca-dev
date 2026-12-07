import type { CSSProperties } from 'react';
import { getImageProps } from 'next/image';

import { isUploadMediaPath } from '@utils/toMediaUrl';

import type { HeroPreview } from './heroTypes';

export const HERO_MOBILE_QUERY = '(max-width: 767.98px)';

type Props = {
  desktopSrc: string;
  mobileSrc?: string;
  alt: string;
  priority?: boolean;
  sizes?: string;
  className?: string;
  focalX?: number | null;
  focalY?: number | null;
  preview?: HeroPreview;
};

export function focalPosition(x?: number | null, y?: number | null): CSSProperties {
  const clamp = (value: number | null | undefined) =>
    typeof value === 'number' && Number.isFinite(value) ? Math.min(100, Math.max(0, value)) : 50;
  return { objectPosition: `${clamp(x)}% ${clamp(y)}%` };
}

export default function HeroImage({
  desktopSrc, mobileSrc, alt, priority = false, sizes = '100vw',
  className = 'object-cover', focalX, focalY, preview,
}: Props) {
  const build = (src: string) => getImageProps({
    src,
    alt,
    fill: true,
    loading: priority ? 'eager' : 'lazy',
    fetchPriority: priority ? 'high' : undefined,
    sizes,
    unoptimized: isUploadMediaPath(src) || /^(blob:|https?:)/i.test(src),
    className,
    style: focalPosition(focalX, focalY),
  }).props;

  const desktop = build(preview?.viewport === 'mobile' ? mobileSrc || desktopSrc : desktopSrc);
  const mobile = !preview && mobileSrc && mobileSrc !== desktopSrc ? build(mobileSrc) : null;

  return (
    <picture>
      {mobile && <source media={HERO_MOBILE_QUERY} srcSet={mobile.srcSet ?? mobile.src} sizes={sizes} />}
      {/* getImageProps provides Next's optimized srcset without a second <img> for mobile. */}
      <img {...desktop} alt={alt} />
    </picture>
  );
}
