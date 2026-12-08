export const heroSection = [
  'hero-v2 relative isolate min-w-0 overflow-clip',
  '[--hero-gutter:clamp(1.25rem,5vw,6.25rem)]',
  '[--hero-media-ink:#fff] [--hero-media-base:#161819] [--hero-media-rule:rgb(255_255_255/48%)]',
  '[&[data-preview]]:[--hero-gutter:clamp(.75rem,4cqi,2rem)] [&[data-preview]]:[--hero-header-inset:0px]',
  '[&_:is(a,button,[tabindex]):focus-visible]:[outline:2px_solid_currentColor]',
  '[&_:is(a,button,[tabindex]):focus-visible]:outline-offset-[-4px]',
].join(' ');

export const immersiveHeroSection = [
  heroSection,
  'hero-immersive min-h-[100svh] data-[preview=desktop]:min-h-96 data-[preview=mobile]:min-h-[30rem]',
].join(' ');

export const heroControl = [
  'hero-control inline-grid size-11 place-items-center border border-[color:var(--hero-media-rule)]',
  'bg-[rgb(20_22_23/84%)] text-[color:var(--hero-media-ink)]',
  '[&:not(:disabled):hover]:bg-[color:var(--hero-media-base)] disabled:opacity-[.46]',
].join(' ');
