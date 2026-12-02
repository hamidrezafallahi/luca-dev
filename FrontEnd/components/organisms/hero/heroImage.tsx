import { getImageProps } from 'next/image';

import { isUploadMediaPath } from '@utils/toMediaUrl';

const MOBILE_QUERY = '(max-width: 767px)';

type Props = {
  desktopSrc: string;
  mobileSrc?: string;
  alt: string;
  priority?: boolean;
  sizes?: string;
  className?: string;
};

export default function HeroImage({
  desktopSrc,
  mobileSrc,
  alt,
  priority = false,
  sizes = '100vw',
  className = 'object-cover',
}: Props) {
  const build = (src: string, fetchPriority: 'high' | 'auto') =>
    getImageProps({
      src,
      alt,
      fill: true,
      priority: fetchPriority === 'high',
      fetchPriority,
      sizes,
      unoptimized: isUploadMediaPath(src),
      className,
    }).props;

  const desktop = build(desktopSrc, priority ? 'high' : 'auto');
  const mobile = mobileSrc && mobileSrc !== desktopSrc ? build(mobileSrc, priority ? 'high' : 'auto') : null;

  return (
    <picture>
      {mobile ? (
        <source media={MOBILE_QUERY} srcSet={mobile.srcSet ?? mobile.src} sizes={sizes} />
      ) : null}
      <img {...desktop} alt={alt} />
    </picture>
  );
}
