import { useEffect, useMemo, useRef, useState } from 'react';
import { useLocale, useTranslations } from 'next-intl';

import HeroRenderer from '@components/organisms/hero/heroRenderer';
import {
  resolveHeroView,
  type HeroDisplayType,
  type HeroMediaItem,
  type HeroSlideInput,
} from '@lib/heroContract';

import { HERO_MEDIA_SLOTS, studioSlot, type StudioMediaItem } from './heroStudioDraft';

const BASE_SLOTS = ['bannerUrl', 'mobileBannerUrl', 'videoUrl', 'mobileVideoUrl'] as const;
export type StudioBaseMedia = Partial<Record<(typeof BASE_SLOTS)[number], string | File>>;

export default function HeroStudioPreview({
  draft,
  items,
  media,
  type,
  catalog,
  selectedIds,
}: {
  draft: HeroSlideInput;
  items: StudioMediaItem[];
  media: StudioBaseMedia;
  type: HeroDisplayType;
  catalog: HeroSlideInput[];
  selectedIds: number[];
}) {
  const t = useTranslations('admin.heroStudio');
  const home = useTranslations('homePage');
  const locale = useLocale();
  const [viewport, setViewport] = useState<'desktop' | 'mobile'>('desktop');
  const [urls, setUrls] = useState<Map<File, string>>(() => new Map());
  const urlStore = useRef(new Map<File, string>());
  const { bannerUrl, mobileBannerUrl, videoUrl, mobileVideoUrl } = media;

  // Lease URLs by File identity so changing title, position, or metadata cannot
  // revoke images already displayed in the preview.
  const selectedFiles = useMemo(() => new Set(
    [
      bannerUrl, mobileBannerUrl, videoUrl, mobileVideoUrl,
      ...items.flatMap((item) => HERO_MEDIA_SLOTS.map((slot) => item.files?.[slot])),
    ].filter((source): source is File => typeof File !== 'undefined' && source instanceof File),
  ), [bannerUrl, mobileBannerUrl, videoUrl, mobileVideoUrl, items]);

  useEffect(() => {
    const current = urlStore.current;
    if (current.size === selectedFiles.size && [...selectedFiles].every((file) => current.has(file))) return;
    const next = new Map<File, string>();
    for (const file of selectedFiles) next.set(file, current.get(file) ?? URL.createObjectURL(file));
    for (const [file, url] of current) if (!next.has(file)) URL.revokeObjectURL(url);
    urlStore.current = next;
    setUrls(next);
  }, [selectedFiles]);

  useEffect(() => () => {
    for (const url of urlStore.current.values()) URL.revokeObjectURL(url);
    urlStore.current.clear();
  }, []);

  const previewSrc = (value: string | File | undefined) => (
    typeof value === 'string' ? value : value ? urls.get(value) : undefined
  );
  const sortedByRole = new Map<string, number>();
  const heroMedia = items.map((item) => {
    const displayOrder = sortedByRole.get(item.role) ?? 0;
    sortedByRole.set(item.role, displayOrder + 1);
    return {
      id: item.id ?? displayOrder + 1,
      preset: item.preset,
      role: item.role,
      displayOrder,
      linkUrl: item.linkUrl,
      altFa: item.altFa,
      altEn: item.altEn,
      captionFa: item.captionFa,
      captionEn: item.captionEn,
      focalX: item.focalX,
      focalY: item.focalY,
      scrollStrength: item.scrollStrength,
      extendSections: item.extendSections,
      copyX: item.copyX,
      copyY: item.copyY,
      desktopImageUrl: previewSrc(studioSlot(item, 'desktopImage')),
      mobileImageUrl: previewSrc(studioSlot(item, 'mobileImage')),
      desktopVideoUrl: previewSrc(studioSlot(item, 'desktopVideo')),
      mobileVideoUrl: previewSrc(studioSlot(item, 'mobileVideo')),
    } satisfies HeroMediaItem;
  });
  const base = Object.fromEntries(BASE_SLOTS.map((slot) => [slot, previewSrc(media[slot])]));
  const view = resolveHeroView({ ...draft, ...base, heroDisplayType: type, heroItemSlideIds: selectedIds, heroMedia }, catalog);
  const labels = {
    fallbackTitle: home('title'),
    heroLinkAria: home('heroLinkAria'),
    shop: home('ctaProducts'),
    heroImageAlt: home('heroImageAlt'),
    play: home('videoPlay'),
    pause: home('videoPause'),
    previous: home('heroPrevious'),
    next: home('heroNext'),
  };

  return (
    <section className="min-w-0">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-sm font-semibold text-[var(--admin-text)]">{t('preview')}</h3>
        <div className="flex flex-wrap divide-x divide-[var(--admin-border)] border border-[var(--admin-border)] rtl:divide-x-reverse">
          {(['desktop', 'mobile'] as const).map((mode) => (
            <button
              key={mode}
              type="button"
              className="px-3 py-2 text-xs text-[var(--admin-text)] hover:bg-[var(--admin-hover)] aria-pressed:bg-[var(--admin-active)] aria-pressed:font-semibold focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
              aria-pressed={viewport === mode}
              onClick={() => setViewport(mode)}
            >
              {t(mode === 'desktop' ? 'previewDesktop' : 'previewMobile')}
            </button>
          ))}
        </div>
      </div>
      <div className="flex min-w-0 justify-center overflow-hidden border border-[var(--admin-border)] bg-[var(--admin-surface-muted)]">
        <div
          data-hero-preview={viewport}
          dir={locale === 'fa' ? 'rtl' : 'ltr'}
          className={`w-full min-w-0 isolate overflow-hidden bg-store-surface text-store-text [container-type:inline-size] ${viewport === 'mobile' ? 'max-w-[360px]' : ''}`}
        >
          {view ? (
            <HeroRenderer view={view} locale={locale} labels={labels} preview={{ viewport }} />
          ) : (
            <p className="grid min-h-44 place-content-center p-4 text-center text-sm text-[var(--admin-text-muted)]">
              {t('previewEmpty')}
            </p>
          )}
        </div>
      </div>
      {view?.warning ? <p role="status" className="mt-2 text-xs text-[var(--admin-text-muted)]">{t('previewFallback')}</p> : null}
    </section>
  );
}
