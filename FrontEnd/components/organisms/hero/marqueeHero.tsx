import Link from 'next/link';

import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import MarqueeMotion from './marqueeMotion';
import { copyOf, imageOf, localizedMedia } from './heroShared';
import type { HeroPresetProps } from './heroTypes';

export default function MarqueeHero({ view, locale, labels, preview }: HeroPresetProps) {
  const fa = locale === 'fa';
  const primary = copyOf(view.primary, locale, labels);
  const cards = (clone: boolean) => view.frames.map((frame, i) => {
    const copy = copyOf(frame, locale, labels);
    const caption = localizedMedia(frame.artwork, locale).caption;
    const image = imageOf(frame, locale, copy.alt);
    const art = (
      <figure className="hero-gallery-frame">
        <div className="hero-gallery-art">
          <HeroImage {...image} alt={clone ? '' : image.alt} priority={!preview && !clone && i === 0} preview={preview} sizes="(max-width: 767px) 68vw, (max-width: 1500px) 37vw, 540px" />
        </div>
        {caption && <figcaption>{caption}</figcaption>}
      </figure>
    );
    return (
      <li key={frame.id ?? i} className="hero-gallery-card">
        {!preview && copy.overlayHref
          ? <Link href={copy.overlayHref} prefetch={clone ? false : undefined} tabIndex={clone ? -1 : undefined} data-gallery-repeat-link={clone || undefined}>{art}</Link>
          : art}
      </li>
    );
  });

  return (
    <section className="hero-v2 hero-gallery" data-preview={preview?.viewport} aria-labelledby="home-hero-title">
      <div className="hero-gallery-foreword">
        <EditorialCopy slide={view.primary} copy={primary} preview={Boolean(preview)} />
      </div>
      <MarqueeMotion
        play={fa ? 'حرکت گالری' : 'Play gallery'}
        pause={fa ? 'توقف حرکت گالری' : 'Pause gallery'}
        preview={Boolean(preview)}
        galleryLabel={fa ? 'گالری بنرها' : 'Banner gallery'}
      >
        <ul className="hero-gallery-group">{cards(false)}</ul>
        {!preview && [1, 2].map((repeat) => (
          <ul key={repeat} className="hero-gallery-group hero-gallery-repeat" aria-hidden>{cards(true)}</ul>
        ))}
      </MarqueeMotion>
    </section>
  );
}
