import { cn } from '@lib/utils';
import { toMediaUrl } from '@utils/toMediaUrl';

import EditorialCopy from './editorialCopy';
import HeroImage from './heroImage';
import ParallaxLayer from './parallaxLayer';
import { copyOf, imageOf, localizedMedia } from './heroShared';
import { immersiveHeroSection } from './heroStyles';
import type { HeroPresetProps } from './heroTypes';

const layerPositions = [
  '[inset-block:0_19%] [inset-inline:23%_0]',
  '[inset-block:36%_1%] [inset-inline:0_38%]',
  '[inset-block:55%_0] [inset-inline:62%_0]',
];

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
  return (
    <section
      className={cn(
        immersiveHeroSection,
        'hero-depth grid items-center px-[var(--hero-gutter)] pt-[calc(var(--hero-header-inset,0px)+clamp(1.5rem,5svh,4.5rem))] pb-[clamp(2.5rem,8svh,7rem)] text-[color:var(--hero-media-ink)]',
        preview?.viewport === 'mobile' ? 'grid-cols-1 gap-4' : 'grid-cols-[minmax(0,.9fr)_minmax(0,1.1fr)]',
        !preview && 'max-md:grid-cols-1 max-md:[align-content:end] max-md:gap-5',
      )}
      data-preview={preview?.viewport}
      aria-labelledby="home-hero-title"
    >
      {preview && <ParallaxBackground view={view} locale={locale} labels={labels} preview={preview} />}
      <div className="hero-depth-copy relative z-[3]">
        <EditorialCopy
          slide={slide} copy={copy} preview={Boolean(preview)} onMedia
          headingSize="text-[clamp(2rem,4.25vw,4.4rem)]"
          className={cn(
            'max-w-[35rem] bg-[rgb(12_14_15/68%)] p-[clamp(1rem,2.5vw,2.5rem)]',
            '[&:not(:has(.hero-editorial-type,.hero-editorial-actions))]:bg-transparent',
            !preview && 'max-md:max-w-none',
          )}
        />
      </div>
      {view.layers.length > 0 && (
        <ParallaxLayer
          strengths={view.layers.map((item, index) => item.scrollStrength ?? [-34, 48, -22][index])}
          disabled={Boolean(preview)}
          className={cn(
            preview?.viewport === 'mobile' ? 'h-60' : 'h-[clamp(19rem,49svh,35rem)]',
            !preview && 'max-md:row-start-1 max-md:h-[clamp(14rem,33svh,21rem)]',
          )}
        >
          {view.layers.map((item, i) => (
            <figure
              className={cn(
                'hero-depth-layer absolute isolate overflow-hidden border border-[color:var(--hero-media-rule)] [translate:0_var(--hero-layer-y,0px)]',
                view.layers.length === 1 ? '[inset-block:4%] [inset-inline:12%_4%]' : layerPositions[i],
                !preview && i === 2 && 'max-md:[inset-block-start:60%] max-md:[inset-inline-start:69%]',
              )}
              key={item.id ?? i}
            >
              <HeroImage
                desktopSrc={toMediaUrl(item.desktopImageUrl || item.mobileImageUrl)}
                mobileSrc={toMediaUrl(item.mobileImageUrl)}
                focalX={item.focalX}
                focalY={item.focalY}
                alt={localizedMedia(item, locale).alt || ''}
                preview={preview}
                sizes="(max-width: 767px) 64vw, 35vw"
              />
            </figure>
          ))}
        </ParallaxLayer>
      )}
    </section>
  );
}
