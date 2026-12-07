import EditorialCopy from './editorialCopy';
import HeroImage, { focalPosition } from './heroImage';
import { copyOf, imageOf, mediaOf } from './heroShared';
import type { HeroPresetProps } from './heroTypes';
import VideoPlayback from './videoPlayback';

export default function VideoBackgroundHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const copy = copyOf(slide, locale, labels);
  const media = mediaOf(slide);
  const desktop = media.desktop.video || media.mobile.video;
  const mobile = media.mobile.video || media.desktop.video;

  return (
    <section className="hero-v2 hero-immersive hero-film" data-preview={preview?.viewport} aria-labelledby="home-hero-title">
      <div className="hero-film-stage">
        <HeroImage {...imageOf(slide, locale, copy.alt)} priority preview={preview} />
        {!preview && desktop && mobile && (
          <VideoPlayback desktop={desktop} mobile={mobile} style={focalPosition(slide.artwork?.focalX, slide.artwork?.focalY)} play={labels.play} pause={labels.pause} />
        )}
      </div>
      <div className="hero-film-copy">
        <EditorialCopy slide={slide} copy={copy} preview={Boolean(preview)} />
      </div>
    </section>
  );
}
