import { cn } from '@lib/utils';
import { toMediaUrl } from '@utils/toMediaUrl';

import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import ParallaxLayer from './parallaxLayer';
import { copyOf, imageOf, localizedMedia } from './heroShared';
import { heroSection } from './heroStyles';
import type { HeroPresetProps } from './heroTypes';

// Reuse the storefront palette injected by the active backend theme.
// A shared media scrim provides contrast without changing the theme palette.
const mediaScrim =
  'pointer-events-none absolute inset-0 bg-[linear-gradient(180deg,color-mix(in_srgb,var(--store-hero-overlay)_52%,transparent),transparent_38%,color-mix(in_srgb,var(--store-hero-overlay)_24%,transparent))]';

const copySurface = cn(
  'min-w-0 w-fit border border-store-border text-store-text',
  'bg-[color-mix(in_srgb,var(--store-surface-solid)_94%,transparent)]',
);

const defaultStrengths = [-28, 36, -18];

function placeCopy(x?: number | null, y?: number | null) {
  const axis = (value: number | null | undefined) =>
    typeof value === 'number' && Number.isFinite(value)
      ? Math.min(100, Math.max(0, value))
      : 50;
  const place = (value: number) => (value < 34 ? 'start' : value > 66 ? 'end' : 'center');
  return { justifyItems: place(axis(x)), alignItems: place(axis(y)) } as const;
}

// Keep the decorative backdrop viewport-sized throughout the extended region.
// The absolute outer element must not create a scroll container; the inner
// sticky element then follows the viewport until the region ends.
export function ParallaxBackground({ view, locale, labels, preview }: HeroPresetProps) {
  return (
    <div
      className="hero-depth-backdrop pointer-events-none absolute inset-0 z-0 bg-store-surface"
      data-hero-backdrop
      aria-hidden="true"
    >
      <div className={cn('sticky top-0 w-full overflow-hidden', preview ? 'h-full' : 'h-[100svh]')}>
        <HeroImage
          {...imageOf(view.primary, locale, labels.heroImageAlt)}
          alt=""
          preview={preview}
        />
        <div className={cn('hero-depth-scrim', mediaScrim)} />
      </div>
    </div>
  );
}

export default function ParallaxHero({ view, locale, labels, preview }: HeroPresetProps) {
  const slide = view.primary;
  const copy = copyOf(slide, locale, labels);
  const scenes = view.layers
    .filter((item) => item.desktopImageUrl?.trim() || item.mobileImageUrl?.trim())
    .slice(0, 3);

  // Do not manufacture a third scene from the shared background. If there are
  // no usable layers, render the primary artwork and copy instead of an empty
  // section. This is a local visual fallback, not a change to the hero resolver.
  const panels = scenes.length ? scenes : [undefined];

  return (
    <section
      className={cn(heroSection, 'hero-depth text-store-text')}
      data-preview={preview?.viewport}
      aria-labelledby="home-hero-title"
    >
      {panels.map((item, index) => {
        const first = index === 0;
        const { caption, alt } = localizedMedia(item, locale);
        const placement = placeCopy(item?.copyX, item?.copyY);
        const image = item
          ? {
              desktopSrc: toMediaUrl(item.desktopImageUrl?.trim() || item.mobileImageUrl?.trim()),
              mobileSrc: toMediaUrl(item.mobileImageUrl?.trim()),
              focalX: item.focalX,
              focalY: item.focalY,
              alt: alt || (first ? copy.alt : ''),
            }
          : imageOf(slide, locale, labels.heroImageAlt);

        return (
          <article
            key={item?.id ?? index}
            className={cn(
              'hero-depth-panel relative isolate grid overflow-hidden bg-store-surface',
              preview
                ? preview.viewport === 'desktop'
                  ? 'min-h-[22rem]'
                  : 'min-h-[18rem]'
                : first
                  ? 'min-h-[100svh]'
                  : 'min-h-[60svh] md:min-h-[75svh]',
            )}
          >
            <ParallaxLayer
              strengths={[item?.scrollStrength ?? defaultStrengths[index] ?? 0]}
              disabled={Boolean(preview) || !item}
              className="absolute inset-0 z-0"
            >
              <figure
                className={cn(
                  'absolute inset-0 m-0 overflow-hidden [translate:0_var(--hero-layer-y,0px)]',
                  !preview && item && 'motion-safe:md:inset-[-10%]',
                )}
              >
                <HeroImage {...image} priority={first} preview={preview} sizes="100vw" />
              </figure>
            </ParallaxLayer>

            <div className={cn(mediaScrim, 'z-[1]')} aria-hidden="true" />

            <div
              className={cn(
                'relative z-[2] grid min-w-0 px-[var(--hero-gutter)]',
                first
                  ? 'pt-[clamp(1.25rem,5svh,4rem)] pb-[clamp(2rem,8svh,6rem)]'
                  : 'py-[clamp(1.5rem,5svh,4rem)]',
              )}
              style={placement}
            >
              {first ? (
                <EditorialCopy
                  slide={slide}
                  copy={copy}
                  preview={Boolean(preview)}
                  headingSize="text-[clamp(2rem,4.25vw,4.4rem)]"
                  className={cn(
                    copySurface,
                    'max-w-[min(36rem,100%)] p-[clamp(1rem,2.5vw,2.25rem)]',
                    '[&:not(:has(.hero-editorial-type,.hero-editorial-actions))]:border-0',
                    '[&:not(:has(.hero-editorial-type,.hero-editorial-actions))]:bg-transparent',
                    '[&:not(:has(.hero-editorial-type,.hero-editorial-actions))]:p-0',
                  )}
                />
              ) : caption ? (
                <p
                  className={cn(
                    copySurface,
                    'm-0 max-w-[min(32rem,100%)] p-[clamp(1rem,2.5vw,2rem)]',
                    'font-display text-[clamp(1.5rem,3.4vw,3.25rem)] leading-[1.2]',
                    '[overflow-wrap:anywhere] [text-wrap:balance]',
                  )}
                >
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
