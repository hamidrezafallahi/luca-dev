'use client';

import { useEffect, useMemo, useState } from 'react';
import { useLocale, useTranslations } from 'next-intl';

import { browserApiBaseUrl } from '@lib/api';
import { fetchWithAuth } from '@lib/client-auth';
import {
  type HeroDisplayType,
  normalizeHeroDisplayType,
  parseHeroItemSlideIds,
  resolveHeroView,
  serializeHeroItemIds,
  type HeroSlideInput,
} from '@lib/heroContract';
import HeroRenderer from '@components/organisms/hero/heroRenderer';

type Props = {
  value?: unknown;
  itemIds?: unknown;
  draft: HeroSlideInput;
  onTypeChange: (type: HeroDisplayType) => void;
  onItemsChange: (ids: number[]) => void;
};

const PRESETS: { key: HeroDisplayType; fa: string; en: string }[] = [
  { key: 'legacy', fa: 'کلاسیک', en: 'Classic' },
  { key: 'fullscreen', fa: 'تمام‌صفحه', en: 'Fullscreen' },
  { key: 'video', fa: 'ویدیو', en: 'Video' },
  { key: 'parallax', fa: 'پارالاکس', en: 'Parallax' },
  { key: 'marquee', fa: 'مارکی', en: 'Marquee' },
  { key: 'carousel', fa: 'اسلایدر', en: 'Carousel' },
  { key: 'split', fa: 'دو بخشی', en: 'Split' },
];

export default function HeroStudioField({
  value,
  itemIds,
  draft,
  onTypeChange,
  onItemsChange,
}: Props) {
  const locale = useLocale();
  const t = useTranslations('admin.heroStudio');
  const home = useTranslations('homePage');
  const type = normalizeHeroDisplayType(value);
  const selectedIds = parseHeroItemSlideIds(itemIds);
  const [viewport, setViewport] = useState<'desktop' | 'mobile'>('desktop');
  const [catalog, setCatalog] = useState<HeroSlideInput[]>([]);

  useEffect(() => {
    let cancelled = false;
    void (async () => {
      try {
        const res = await fetchWithAuth(
          `${browserApiBaseUrl}/landing?OnlyActives=false&pageSize=100&page=1`,
        );
        const json = await res.json();
        const records = (json?.data?.records ?? []) as HeroSlideInput[];
        if (!cancelled) setCatalog(Array.isArray(records) ? records : []);
      } catch {
        if (!cancelled) setCatalog([]);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  const previewDraft: HeroSlideInput = {
    ...draft,
    heroDisplayType: type,
    heroItemSlideIds: selectedIds,
  };
  const view = resolveHeroView(previewDraft, catalog);
  const labels = useMemo(
    () => ({
      fallbackTitle: home('title'),
      heroLinkAria: home('heroLinkAria'),
      heroImageAlt: home('heroImageAlt'),
      play: home('videoPlay'),
      pause: home('videoPause'),
      previous: home('heroPrevious'),
      next: home('heroNext'),
    }),
    [home],
  );

  const candidates = catalog.filter(
    (slide) =>
      slide.id &&
      slide.id !== draft.id &&
      slide.bannerUrl &&
      !selectedIds.includes(slide.id),
  );

  const needsItems = type === 'marquee' || type === 'carousel';

  return (
    <div className="flex flex-col gap-4 md:col-span-2">
      <div
        role="radiogroup"
        aria-label={t('displayType')}
        className="gap-2 grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3"
      >
        {PRESETS.map((preset) => {
          const selected = type === preset.key;
          return (
            <button
              key={preset.key}
              type="button"
              role="radio"
              aria-checked={selected}
              onClick={() => onTypeChange(preset.key)}
              className={`text-start border px-3 py-3 ${
                selected
                  ? 'border-[var(--primary-color)] bg-[var(--admin-surface-muted)]'
                  : 'border-[var(--admin-border)] bg-[var(--admin-surface)]'
              }`}
            >
              <span className="block font-medium text-[var(--admin-text)]">
                {locale === 'fa' ? preset.fa : preset.en}
              </span>
              <span className="block mt-1 text-[var(--admin-text-muted)] text-xs">
                {t(`hint.${preset.key}`)}
              </span>
            </button>
          );
        })}
      </div>

      {(type === 'video' || type === 'fullscreen' || type === 'parallax') && (
        <p className="text-[var(--admin-text-muted)] text-sm">{t('videoKept')}</p>
      )}

      {needsItems ? (
        <div className="flex flex-col gap-2">
          <p className="text-[var(--admin-text)] text-sm">{t('items')}</p>
          {selectedIds.map((id, index) => {
            const slide = catalog.find((item) => item.id === id);
            return (
              <div
                key={id}
                className="flex flex-wrap items-center gap-2 border border-[var(--admin-border)] px-2 py-2"
              >
                <span className="flex-1 text-sm">
                  {slide?.bannerTitle || `#${id}`}
                  {slide && slide.isActive === false ? ` — ${t('inactive')}` : ''}
                </span>
                <button type="button" className="admin-btn" disabled={index === 0} onClick={() => {
                  const next = [...selectedIds];
                  [next[index - 1], next[index]] = [next[index], next[index - 1]];
                  onItemsChange(next);
                }}>
                  {t('moveUp')}
                </button>
                <button type="button" className="admin-btn" disabled={index === selectedIds.length - 1} onClick={() => {
                  const next = [...selectedIds];
                  [next[index + 1], next[index]] = [next[index], next[index + 1]];
                  onItemsChange(next);
                }}>
                  {t('moveDown')}
                </button>
                <button type="button" className="admin-btn" onClick={() => onItemsChange(selectedIds.filter((item) => item !== id))}>
                  {t('remove')}
                </button>
              </div>
            );
          })}
          <label className="text-sm">
            {t('addItem')}
            <select
              className="bg-[var(--admin-surface)] mt-1 px-2 py-2 border border-[var(--admin-border)] w-full text-[var(--admin-text)]"
              value=""
              onChange={(event) => {
                const id = Number(event.target.value);
                if (id && !selectedIds.includes(id) && selectedIds.length < 7) {
                  onItemsChange([...selectedIds, id]);
                }
              }}
            >
              <option value="">{t('addItem')}</option>
              {candidates.map((slide) => (
                <option key={slide.id} value={slide.id}>
                  {slide.bannerTitle || `#${slide.id}`}
                </option>
              ))}
            </select>
          </label>
        </div>
      ) : null}

      <div>
        <div className="flex gap-2 mb-2">
          <button type="button" className="admin-btn" onClick={() => setViewport('desktop')} aria-pressed={viewport === 'desktop'}>
            {t('previewDesktop')}
          </button>
          <button type="button" className="admin-btn" onClick={() => setViewport('mobile')} aria-pressed={viewport === 'mobile'}>
            {t('previewMobile')}
          </button>
        </div>
        <div
          className={`border border-[var(--admin-border)] overflow-hidden ${
            viewport === 'mobile' ? 'max-w-[360px]' : 'max-w-3xl'
          }`}
        >
          {view ? (
            <HeroRenderer
              view={view}
              locale={locale}
              labels={labels}
              preview={{ viewport }}
            />
          ) : (
            <p className="p-4 text-[var(--admin-text-muted)] text-sm">{t('previewEmpty')}</p>
          )}
        </div>
      </div>
    </div>
  );
}

export { serializeHeroItemIds };
