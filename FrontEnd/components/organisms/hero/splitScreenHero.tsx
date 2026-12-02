import Link from 'next/link';

import HeroImage from './heroImage';
import { HeroCopy } from './heroCopy';
import { copyOf, mediaOf } from './heroShared';
import type { HeroPresetProps } from './heroTypes';

export default function SplitScreenHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const media = mediaOf(slide);
  const copy = copyOf(slide, locale, labels);

  return (
    <section
      className="bg-store-surface grid grid-cols-1 md:grid-cols-[minmax(0,45%)_minmax(0,55%)]"
      aria-labelledby="home-hero-title"
    >
      <div className="order-2 md:order-1 flex flex-col justify-center items-start gap-4 px-5 md:px-10 py-10 md:py-16">
        <HeroCopy
          slide={slide}
          secondHref={preview ? null : copy.secondHref}
          secondText={copy.secondText}
          overlayHref={null}
          overlayLabel={copy.overlayLabel}
          fallbackTitle={copy.fallbackTitle}
          variant="onSurface"
        />
      </div>
      <div className="relative order-1 md:order-2 min-h-[320px] md:min-h-[520px]">
        {preview ? null : copy.overlayHref ? (
          <Link href={copy.overlayHref} aria-label={copy.overlayLabel} className="z-[5] absolute inset-0" />
        ) : null}
        <HeroImage
          desktopSrc={media.desktop.image}
          mobileSrc={media.mobile.image}
          alt={copy.alt}
          priority
          sizes="(max-width: 768px) 100vw, 55vw"
        />
      </div>
    </section>
  );
}
