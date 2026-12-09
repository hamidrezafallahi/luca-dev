export const heroSection = [
  'hero-v2 relative isolate min-w-0 overflow-clip',
  '[--hero-gutter:clamp(1.25rem,5vw,6.25rem)]',
  '[--hero-media-ink:var(--store-text-on-dark)] [--hero-media-base:var(--store-hero-overlay)] [--hero-media-rule:color-mix(in_srgb,var(--store-text-on-dark)_48%,transparent)]',
  '[&[data-preview]]:[--hero-gutter:clamp(.75rem,4cqi,2rem)] [&[data-preview]]:[--hero-header-inset:0px]',
  '[&_:is(a,button,[tabindex]):focus-visible]:[outline:2px_solid_currentColor]',
  '[&_:is(a,button,[tabindex]):focus-visible]:outline-offset-[-4px]',
].join(' ');

export const immersiveHeroSection = [
  heroSection,
  'hero-immersive min-h-[100svh] data-[preview=desktop]:min-h-96 data-[preview=mobile]:min-h-[30rem]',
].join(' ');

export const heroControl = [
  'hero-control inline-grid size-9 place-items-center border border-store-border',
  'bg-[color-mix(in_srgb,var(--store-surface-solid)_78%,transparent)] text-store-text',
  '[&:not(:disabled):hover]:bg-store-surface disabled:opacity-45',
].join(' ');
