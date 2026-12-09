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

const defaultStrengths = [-70, 85, -65];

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

  const desktopPreview = preview?.viewport === 'desktop';
  const visiblePrimaryCopy = Boolean(
    ((slide.bannerTitle || slide.bannerDescription) && slide.titleOpacity > 0) ||
    copy.overlayHref || (copy.secondHref && copy.secondText),
  );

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
        const hasCopy = first ? visiblePrimaryCopy : Boolean(caption);
        // Put the image on the opposite side of the configured copy. With no
        // copy, stagger the cards so their motion is visible against the backdrop.
        const copyFirst = placement.justifyItems === 'start' ||
          (placement.justifyItems === 'center' && index % 2 === 0);
        const cardAlignment = index % 3 === 0 ? 'justify-items-end'
          : index % 3 === 1 ? 'justify-items-start' : 'justify-items-center';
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
              'hero-depth-panel relative isolate overflow-hidden',
              // The backdrop remains visible between the cards; no full-bleed
              // layer image or opaque panel is placed over it.
              preview ? 'py-6' : 'py-12 md:py-16 motion-safe:md:py-[160px]',
              preview ? 'bg-store-muted' : 'bg-[color-mix(in_srgb,var(--store-surface-solid)_16%,transparent)]',
            )}
          >
            <div className={cn(
              'mx-auto grid min-w-0 max-w-[82rem] items-stretch gap-6 px-[var(--hero-gutter)]',
              !preview && 'md:gap-10',
              !preview && hasCopy && 'motion-safe:max-md:gap-16',
              hasCopy && (desktopPreview ? 'grid-cols-2' : !preview && 'md:grid-cols-2'),
            )}>
              <ParallaxLayer
                strengths={[item?.scrollStrength ?? defaultStrengths[index] ?? 0]}
                disabled={Boolean(preview) || !item}
                className={cn(
                  'grid min-w-0 items-center',
                  hasCopy ? 'justify-items-center' : desktopPreview ? cardAlignment
                    : cn('justify-items-center', !preview && (
                      index % 3 === 0 ? 'md:justify-items-end' : index % 3 === 1 ? 'md:justify-items-start' : 'md:justify-items-center'
                    )),
                )}
              >
                {/* Translate the whole card, not a viewport-sized image. The
                    reserved vertical space keeps the moving card inside its panel. */}
                <figure className={cn(
                  'hero-depth-card relative m-0 w-full max-w-[32rem] overflow-hidden border border-store-border bg-store-surface',
                  'rounded-[var(--store-radius)] shadow-[0_18px_48px_color-mix(in_srgb,var(--store-text)_20%,transparent)]',
                  '[translate:0_var(--hero-layer-y,0px)] motion-reduce:[translate:none]',
                )}>
                  <div className="relative aspect-[4/3] overflow-hidden bg-store-muted">
                    <HeroImage
                      {...image}
                      priority={first}
                      preview={preview}
                      sizes="(max-width: 767px) 90vw, (max-width: 1280px) 45vw, 512px"
                      className="object-contain"
                    />
                  </div>
                </figure>
              </ParallaxLayer>

              {(first || caption) && (
                <div
                  className={cn(
                    hasCopy ? 'relative z-[1] grid min-w-0' : 'sr-only',
                    hasCopy && copyFirst && (desktopPreview ? 'order-first' : !preview && 'md:order-first'),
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
                  ) : (
                    <p className={cn(
                      copySurface,
                      'm-0 max-w-[min(32rem,100%)] p-[clamp(1rem,2.5vw,2rem)]',
                      'font-display text-[clamp(1.5rem,3.4vw,3.25rem)] leading-[1.2]',
                      '[overflow-wrap:anywhere] [text-wrap:balance]',
                    )}>
                      {caption}
                    </p>
                  )}
                </div>
              )}
            </div>
          </article>
        );
      })}
    </section>
  );
}
