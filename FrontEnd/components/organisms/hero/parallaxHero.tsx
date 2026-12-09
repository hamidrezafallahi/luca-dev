import { cn } from '@lib/utils';
import { toMediaUrl } from '@utils/toMediaUrl';

import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import ParallaxLayer from './parallaxLayer';
import { copyOf, imageOf, localizedMedia } from './heroShared';
import { heroSection } from './heroStyles';
import type { HeroPresetProps } from './heroTypes';

function placeCopy(x?: number | null, y?: number | null) {
  const axis = (value: number | null | undefined) =>
    typeof value === 'number' && Number.isFinite(value) ? Math.min(100, Math.max(0, value)) : 50;
  const place = (value: number) => (value < 34 ? 'start' : value > 66 ? 'end' : 'center');
  return { justifyItems: place(axis(x)), alignItems: place(axis(y)) } as const;
}

export function ParallaxBackground({ view, locale, labels, preview }: HeroPresetProps) {
  return (
    <div className="hero-depth-backdrop absolute inset-0 bg-[#161819]" data-hero-backdrop>
      <HeroImage {...imageOf(view.primary, locale, labels.heroImageAlt)} priority preview={preview} />
      <div className="hero-depth-scrim absolute inset-0 bg-[linear-gradient(180deg,rgb(12_14_15/54%),rgb(12_14_15/12%)_40%,transparent)]" aria-hidden />
    </div>
  );
}

export default function ParallaxHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const copy = copyOf(slide, locale, labels);
  const scenes = view.layers.slice(0, 3);
  const filler = scenes.length === 2 && view.background ? [view.background] : [];
  const panels = [...scenes, ...filler].slice(0, 3);

  return (
    <section
      className={cn(heroSection, 'hero-depth text-[color:var(--hero-media-ink)]')}
      data-preview={preview?.viewport}
      aria-labelledby="home-hero-title"
    >
      {preview && <ParallaxBackground view={view} locale={locale} labels={labels} preview={preview} />}
      {panels.map((item, index) => {
        const caption = localizedMedia(item, locale).caption;
        const placement = placeCopy(item.copyX, item.copyY);
        const first = index === 0;
        return (
          <article
            key={item.id ?? index}
            className={cn(
              'hero-depth-panel relative isolate grid min-h-[100svh] overflow-hidden',
              preview?.viewport === 'desktop' && 'min-h-[22rem]',
              preview?.viewport === 'mobile' && 'min-h-[18rem]',
              !preview && 'max-md:min-h-[100svh]',
            )}
          >
            <ParallaxLayer
              strengths={[item.scrollStrength ?? [-28, 36, -18][index] ?? 20]}
              disabled={Boolean(preview)}
              className="absolute inset-0"
            >
              <figure className="absolute inset-[-10%] overflow-hidden [translate:0_var(--hero-layer-y,0px)]">
                <HeroImage
                  desktopSrc={toMediaUrl(item.desktopImageUrl || item.mobileImageUrl)}
                  mobileSrc={toMediaUrl(item.mobileImageUrl)}
                  focalX={item.focalX}
                  focalY={item.focalY}
                  alt={localizedMedia(item, locale).alt || (first ? copy.alt : '')}
                  priority={first}
                  preview={preview}
                  sizes="100vw"
                />
              </figure>
            </ParallaxLayer>
            <div className="absolute inset-0 bg-[linear-gradient(180deg,rgb(12_14_15/42%),transparent_42%,rgb(12_14_15/58%))]" aria-hidden />
            <div
              className={cn(
                'relative z-[3] grid min-h-[inherit] px-[var(--hero-gutter)]',
                first
                  ? 'pt-[calc(var(--hero-header-inset,0px)+clamp(1.25rem,5svh,4rem))] pb-[clamp(2rem,8svh,6rem)]'
                  : 'py-[clamp(2rem,8svh,6rem)]',
              )}
              style={placement}
            >
              {first ? (
                <EditorialCopy
                  slide={slide} copy={copy} preview={Boolean(preview)} onMedia
                  headingSize="text-[clamp(2rem,4.25vw,4.4rem)]"
                  className={cn(
                    'max-w-[36rem] bg-[rgb(12_14_15/58%)] p-[clamp(1rem,2.5vw,2.25rem)]',
                    '[&:not(:has(.hero-editorial-type,.hero-editorial-actions))]:bg-transparent',
                  )}
                />
              ) : caption ? (
                <p className="max-w-[32rem] bg-[rgb(12_14_15/58%)] p-[clamp(1rem,2.5vw,2rem)] text-[clamp(1.6rem,3.4vw,3.25rem)] leading-[1.15] [overflow-wrap:anywhere] [text-wrap:balance]">
                  {caption}
                </p>
              ) : null}
            </div>
          </article>
        );
      })}
    </section>
  );
}
