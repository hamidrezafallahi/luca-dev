import {
  isUnsafeHref,
  type HeroDisplayType,
  type HeroMediaItem,
  type HeroMediaRole,
} from '@lib/heroContract';

export type StudioPreset = Exclude<HeroDisplayType, 'legacy'>;

export const HERO_STUDIO_CHANGES = 'heroStudioChanges';
export const HERO_MEDIA_SLOTS = [
  'desktopImage',
  'mobileImage',
  'desktopVideo',
  'mobileVideo',
] as const;
export type HeroMediaSlot = (typeof HERO_MEDIA_SLOTS)[number];

export const HERO_IMAGE_LIMIT = 8 * 1024 * 1024;
export const HERO_REQUEST_LIMIT = 80 * 1024 * 1024;
export const HERO_IMAGE_TYPE = /\.(jpe?g|png|webp)$/i;

export type StudioMediaItem = Omit<HeroMediaItem, 'id'> & {
  id?: number;
  key: string;
  // undefined keeps the stored file, null removes it, File replaces it.
  files?: Partial<Record<HeroMediaSlot, File | null>>;
};

export type HeroStudioChanges = Partial<Record<StudioPreset, StudioMediaItem[]>>;

export const studioPresets = {
  fullscreen: { role: 'main', min: 1, max: 1 },
  video: { role: 'main', min: 1, max: 1 },
  parallax: { role: 'layer', min: 2, max: 3 },
  marquee: { role: 'card', min: 2, max: 10 },
  carousel: { role: 'slide', min: 1, max: 10 },
  split: { role: 'main', min: 1, max: 1 },
} as const satisfies Record<StudioPreset, { role: HeroMediaRole; min: number; max: number }>;

export function sortedStudioItems(preset: StudioPreset, saved: HeroMediaItem[]): StudioMediaItem[] {
  return saved
    .filter((item) => item.preset === preset)
    .sort((a, b) => Number(b.role === 'background') - Number(a.role === 'background') || a.displayOrder - b.displayOrder)
    .map((item) => ({ ...item, id: item.id ?? undefined, key: `saved-${item.id}` }));
}

export function studioSlot(item: StudioMediaItem, slot: HeroMediaSlot): File | string {
  const change = item.files?.[slot];
  if (change !== undefined) return change ?? '';
  return item[`${slot}Url`] || '';
}

export function validateStudioItems(
  preset: StudioPreset,
  items: StudioMediaItem[],
): 'requiredCount' | 'requiredImage' | 'requiredVideo' | 'unsafeLink' | null {
  if (!items.length) return null;
  const { role, min, max } = studioPresets[preset];
  const count = items.filter((item) => item.role === role).length;
  if (count < min || count > max || (preset === 'parallax' && !items.some((item) => item.role === 'background'))) {
    return 'requiredCount';
  }
  for (const item of items) {
    if (!studioSlot(item, 'desktopImage') && !studioSlot(item, 'mobileImage')) return 'requiredImage';
    if (preset === 'video' && !studioSlot(item, 'desktopVideo') && !studioSlot(item, 'mobileVideo')) {
      return 'requiredVideo';
    }
    if (item.linkUrl?.trim() && isUnsafeHref(item.linkUrl)) return 'unsafeLink';
  }
  return null;
}

export function studioMediaUploads(changes: HeroStudioChanges = {}) {
  const files: File[] = [];
  const presets = (Object.keys(studioPresets) as StudioPreset[])
    .filter((preset) => changes[preset] !== undefined)
    .map((preset) => {
      const byRole: Partial<Record<HeroMediaRole, number>> = {};
      const items = (changes[preset] ?? []).map((item) => {
        const displayOrder = byRole[item.role] ?? 0;
        byRole[item.role] = displayOrder + 1;
        const media = Object.fromEntries(HERO_MEDIA_SLOTS.flatMap<[string, boolean | number]>((slot) => {
          const change = item.files?.[slot];
          if (change === undefined) return [];
          if (change === null) return [[`remove${slot[0].toUpperCase()}${slot.slice(1)}`, true]];
          return [[`${slot}File`, files.push(change) - 1]];
        }));
        return {
          id: item.id,
          role: item.role,
          displayOrder,
          linkUrl: item.linkUrl?.trim() || null,
          altFa: item.altFa?.trim() || null,
          altEn: item.altEn?.trim() || null,
          captionFa: item.captionFa?.trim() || null,
          captionEn: item.captionEn?.trim() || null,
          focalX: item.focalX,
          focalY: item.focalY,
          scrollStrength: item.scrollStrength,
          extendSections: item.extendSections,
          copyX: item.copyX,
          copyY: item.copyY,
          ...media,
        };
      });
      return { preset, items };
    });
  return { presets, files };
}
