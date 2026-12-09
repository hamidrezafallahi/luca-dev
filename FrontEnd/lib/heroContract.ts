export const HERO_DISPLAY_TYPES = [
  'legacy',
  'fullscreen',
  'video',
  'parallax',
  'marquee',
  'carousel',
  'split',
] as const;

export type HeroDisplayType = (typeof HERO_DISPLAY_TYPES)[number];

export type HeroMediaPreset = Exclude<HeroDisplayType, 'legacy'>;
export type HeroMediaRole = 'main' | 'background' | 'layer' | 'card' | 'slide';

export type HeroMediaItem = {
  id?: number;
  preset: HeroMediaPreset;
  role: HeroMediaRole;
  displayOrder: number;
  desktopImageUrl?: string | null;
  mobileImageUrl?: string | null;
  desktopVideoUrl?: string | null;
  mobileVideoUrl?: string | null;
  linkUrl?: string | null;
  altFa?: string | null;
  altEn?: string | null;
  captionFa?: string | null;
  captionEn?: string | null;
  focalX?: number | null;
  focalY?: number | null;
  scrollStrength?: number | null;
  extendSections?: number | null;
  copyX?: number | null;
  copyY?: number | null;
};

export type HeroSlideInput = {
  id?: number;
  bannerUrl?: string;
  videoUrl?: string;
  mobileBannerUrl?: string;
  mobileVideoUrl?: string;
  firstUrl?: string;
  secondUrl?: string;
  secondUrlTextFa?: string;
  secondUrlTextEn?: string;
  titleOpacity?: number;
  bannerTitle?: string;
  bannerDescription?: string;
  isHero?: boolean;
  isActive?: boolean;
  heroDisplayType?: string | number | null;
  heroItemSlideIds?: number[] | string | null;
  heroMedia?: HeroMediaItem[] | null;
};

export type HeroResolvedSlide = {
  id?: number;
  bannerUrl: string;
  videoUrl?: string;
  mobileBannerUrl?: string;
  mobileVideoUrl?: string;
  firstUrl?: string;
  secondUrl?: string;
  secondUrlTextFa?: string;
  secondUrlTextEn?: string;
  titleOpacity: number;
  bannerTitle: string;
  bannerDescription: string;
  isActive?: boolean;
  artwork?: HeroMediaItem;
};

export type HeroViewModel = {
  requestedType: HeroDisplayType;
  renderType: HeroDisplayType;
  primary: HeroResolvedSlide;
  frames: HeroResolvedSlide[];
  layers: HeroMediaItem[];
  background?: HeroMediaItem;
  extendSections: number;
  warning?: string;
};

const TYPE_BY_NAME = new Map<string, HeroDisplayType>(
  HERO_DISPLAY_TYPES.map((key) => [key, key]),
);

const TYPE_BY_NUMBER: HeroDisplayType[] = [
  'legacy',
  'fullscreen',
  'video',
  'parallax',
  'marquee',
  'carousel',
  'split',
];

export function normalizeHeroDisplayType(raw: unknown): HeroDisplayType {
  if (typeof raw === 'number' && Number.isInteger(raw) && raw >= 0 && raw < TYPE_BY_NUMBER.length) {
    return TYPE_BY_NUMBER[raw];
  }
  if (typeof raw === 'string') {
    const key = raw.trim().toLowerCase();
    return TYPE_BY_NAME.get(key) ?? 'legacy';
  }
  return 'legacy';
}

export function parseHeroItemSlideIds(raw: unknown): number[] {
  if (Array.isArray(raw)) {
    return raw
      .map((value) => Number(value))
      .filter((value) => Number.isInteger(value) && value > 0);
  }
  if (typeof raw === 'string') {
    return raw
      .split(',')
      .map((part) => Number(part.trim()))
      .filter((value) => Number.isInteger(value) && value > 0);
  }
  return [];
}

export function isUnsafeHref(url: string): boolean {
  const trimmed = url.trim();
  if (!trimmed) return true;
  if (trimmed.startsWith('//') || /[\\\u0000-\u0020\u007f]/.test(trimmed)) return true;
  if (/^(javascript|data|vbscript):/i.test(trimmed)) return true;
  try {
    if (/^[a-z][a-z0-9+.-]*:/i.test(trimmed) && !/^https?:\/\//i.test(trimmed)) {
      return true;
    }
  } catch {
    return true;
  }
  return false;
}

/** Only the resolved fullscreen preset shares the header's grid row. */
export function heroOverlaysHeader(type: HeroDisplayType | undefined): boolean {
  return type === 'fullscreen';
}

export function toHeroHref(locale: string, url?: string | null): string | null {
  const raw = url?.trim();
  if (!raw || isUnsafeHref(raw)) return null;
  if (/^https?:\/\//i.test(raw)) return raw;
  const clean = raw.replace(/^\/+/, '');
  return clean ? `/${locale}/${clean}` : null;
}

function resolveSlide(input: HeroSlideInput | null | undefined): HeroResolvedSlide | null {
  const bannerUrl = input?.bannerUrl?.trim() ?? '';
  if (!input || !bannerUrl) return null;
  return {
    id: input.id,
    bannerUrl,
    videoUrl: input.videoUrl?.trim() || undefined,
    mobileBannerUrl: input.mobileBannerUrl?.trim() || undefined,
    mobileVideoUrl: input.mobileVideoUrl?.trim() || undefined,
    firstUrl: input.firstUrl,
    secondUrl: input.secondUrl,
    secondUrlTextFa: input.secondUrlTextFa,
    secondUrlTextEn: input.secondUrlTextEn,
    titleOpacity: Math.min(100, Math.max(0, input.titleOpacity ?? 100)),
    bannerTitle: input.bannerTitle?.trim() ?? '',
    bannerDescription: input.bannerDescription?.trim() ?? '',
    isActive: input.isActive,
  };
}

function hasSplitCopy(slide: HeroResolvedSlide): boolean {
  return Boolean(slide.bannerTitle || slide.bannerDescription || slide.secondUrl?.trim());
}

function hasVideo(slide: HeroResolvedSlide): boolean {
  return Boolean(slide.videoUrl || slide.mobileVideoUrl);
}

export function resolveHeroView(
  primaryInput: HeroSlideInput | null | undefined,
  catalog: HeroSlideInput[] = [],
): HeroViewModel | null {
  const primary = resolveSlide(primaryInput);
  if (!primary) return null;

  const requestedType = normalizeHeroDisplayType(primaryInput?.heroDisplayType);
  const byId = new Map<number, HeroSlideInput>();
  for (const item of catalog) {
    if (typeof item.id === 'number' && item.id > 0) byId.set(item.id, item);
  }

  const companionIds = parseHeroItemSlideIds(primaryInput?.heroItemSlideIds);
  const companions = companionIds
    .filter((id) => id !== primary.id)
    .map((id) => byId.get(id))
    .map(resolveSlide)
    .filter((slide): slide is HeroResolvedSlide => Boolean(slide));

  const media = (primaryInput?.heroMedia ?? [])
    .filter((item) => item.preset === requestedType && (item.desktopImageUrl || item.mobileImageUrl))
    .sort((a, b) => a.displayOrder - b.displayOrder || (a.id ?? 0) - (b.id ?? 0));
  const artwork = media.find((item) => item.role === (requestedType === 'parallax' ? 'background' : 'main'));
  const background = media.find((item) => item.role === 'background');
  const layers = media.filter((item) => item.role === 'layer').slice(0, 3);
  const items = media.filter((item) => item.role === (requestedType === 'marquee' ? 'card' : 'slide')).slice(0, 10);
  const frames = items.length ? items.map((item, index): HeroResolvedSlide => ({
    ...(index === 0 ? primary : { bannerTitle: '', bannerDescription: '', titleOpacity: 100 }),
    id: item.id,
    bannerUrl: item.desktopImageUrl || item.mobileImageUrl || primary.bannerUrl,
    mobileBannerUrl: item.mobileImageUrl || undefined,
    firstUrl: item.linkUrl || undefined,
    artwork: item,
  })) : [primary, ...companions].slice(0, 10);
  const resolvedPrimary = artwork ? {
    ...primary,
    artwork,
    bannerUrl: artwork.desktopImageUrl || artwork.mobileImageUrl || primary.bannerUrl,
    mobileBannerUrl: artwork.mobileImageUrl || undefined,
    videoUrl: artwork.desktopVideoUrl || undefined,
    mobileVideoUrl: artwork.mobileVideoUrl || undefined,
    firstUrl: artwork.linkUrl ?? primary.firstUrl,
  } : primary;
  let renderType = requestedType;
  let warning: string | undefined;

  if (requestedType === 'video' && !hasVideo(resolvedPrimary)) {
    renderType = 'fullscreen';
    warning = 'videoFallback';
  } else if (
    (requestedType === 'marquee' || requestedType === 'carousel') &&
    frames.length < (requestedType === 'carousel' && items.length ? 1 : 2)
  ) {
    renderType = 'fullscreen';
    warning = 'multiFallback';
  } else if (requestedType === 'split' && !hasSplitCopy(primary)) {
    renderType = 'fullscreen';
    warning = 'splitFallback';
  }

  return {
    requestedType, renderType, primary: resolvedPrimary, frames, layers, background,
    extendSections: background?.extendSections === 2 ? 2 : 3,
    warning,
  };
}

export function serializeHeroItemIds(ids: number[]): string {
  return ids.join(',');
}
