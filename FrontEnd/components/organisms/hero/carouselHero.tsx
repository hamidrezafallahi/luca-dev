import Link from 'next/link';

import CarouselTrack from './carouselTrack';
import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import { copyOf, imageOf, localizedMedia } from './heroShared';
import type { HeroPresetProps } from './heroTypes';

export default function CarouselHero({ view, locale, labels, preview }: HeroPresetProps) {
  const fa = locale === 'fa';
  const primary = copyOf(view.primary, locale, labels);
  const number = new Intl.NumberFormat(locale);
  const frames = view.frames.map((frame, index) => {
    const copy = copyOf(frame, locale, labels);
    const caption = localizedMedia(frame.artwork, locale).caption || (index > 0 ? frame.bannerTitle : null);
    const label = caption || copy.alt;
    return (
      <div key={frame.id ?? index} className="hero-campaign-slide" role="group" inert={index > 0} aria-label={`${number.format(index + 1)} / ${number.format(view.frames.length)}`}>
        <HeroImage {...imageOf(frame, locale, copy.alt)} priority={index === 0} preview={preview} />
        {caption && <p className="hero-campaign-caption">{caption}</p>}
        {copy.overlayHref && !preview && (
          <Link className="hero-slide-link hero-control" href={copy.overlayHref} aria-label={`${labels.heroLinkAria} · ${label}`}>
            <span aria-hidden className="hero-diagonal-arrow" />
          </Link>
        )}
      </div>
    );
  });

  return (
    <section className="hero-v2 hero-immersive hero-campaign" data-preview={preview?.viewport} aria-roledescription={fa ? 'کاروسل' : 'carousel'} aria-labelledby="home-hero-title">
      <CarouselTrack previous={labels.previous} next={labels.next} slidePicker={fa ? 'انتخاب بنر' : 'Choose a banner'} locale={locale} count={frames.length} preview={Boolean(preview)}>
        {frames}
      </CarouselTrack>
      <div className="hero-campaign-copy">
        <EditorialCopy slide={view.primary} copy={primary} primaryAction={false} preview={Boolean(preview)} />
      </div>
    </section>
  );
}
