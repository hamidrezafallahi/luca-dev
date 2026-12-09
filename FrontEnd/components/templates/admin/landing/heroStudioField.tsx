'use client';

import { useEffect, useMemo, useRef, useState } from 'react';
import { useTranslations } from 'next-intl';

import { browserApiBaseUrl } from '@lib/api';
import { fetchWithAuth } from '@lib/client-auth';
import {
  normalizeHeroDisplayType,
  parseHeroItemSlideIds,
  type HeroDisplayType,
  type HeroMediaItem,
  type HeroMediaRole,
  type HeroSlideInput,
} from '@lib/heroContract';

import HeroPresetPicker from './heroPresetPicker';
import HeroStudioMediaFields from './heroStudioMediaFields';
import HeroStudioPreview, { type StudioBaseMedia } from './heroStudioPreview';
import {
  sortedStudioItems,
  studioPresets,
  validateStudioItems,
  type HeroStudioChanges,
  type StudioMediaItem,
} from './heroStudioDraft';

const NO_MEDIA: HeroMediaItem[] = [];
const NO_ITEMS: StudioMediaItem[] = [];

type Props = {
  value?: unknown;
  itemIds?: unknown;
  draft: HeroSlideInput;
  baseMedia: StudioBaseMedia;
  saved?: HeroMediaItem[];
  changes?: HeroStudioChanges;
  error?: string;
  onTypeChange: (type: HeroDisplayType) => void;
  onItemsChange: (ids: number[]) => void;
  onMediaChange: (changes: HeroStudioChanges) => void;
};

function moveItem<T>(items: T[], from: number, to: number) {
  const next = [...items];
  next.splice(to, 0, ...next.splice(from, 1));
  return next;
}

export default function HeroStudioField({
  value,
  itemIds,
  draft,
  baseMedia,
  saved = NO_MEDIA,
  changes,
  error,
  onTypeChange,
  onItemsChange,
  onMediaChange,
}: Props) {
  const t = useTranslations('admin.heroStudio');
  const type = normalizeHeroDisplayType(value);
  const selectedIds = parseHeroItemSlideIds(itemIds);
  const [catalog, setCatalog] = useState<HeroSlideInput[]>([]);
  const [catalogError, setCatalogError] = useState(false);
  const [retryCatalog, setRetryCatalog] = useState(0);
  const [expandedKey, setExpandedKey] = useState<string | null>(null);
  const [dragging, setDragging] = useState<string | null>(null);
  const dragSource = useRef<string | null>(null);
  const nextId = useRef(0);

  const items = useMemo(() => (
    type === 'legacy' ? NO_ITEMS : changes?.[type] ?? sortedStudioItems(type, saved)
  ), [type, changes, saved]);
  const needsCompanions = (type === 'marquee' || type === 'carousel') && items.length === 0;
  const policy = type !== 'legacy' ? studioPresets[type] : null;
  const mediaCount = policy ? items.filter((item) => item.role === policy.role).length : 0;
  const canAdd = policy && mediaCount < policy.max;
  const needsBackground = (type === 'parallax' || type === 'marquee') &&
    !items.some((item) => item.role === 'background');
  const issue = type !== 'legacy' ? validateStudioItems(type, items) : null;

  useEffect(() => {
    if (!needsCompanions) return;
    const controller = new AbortController();
    setCatalogError(false);
    void (async () => {
      try {
        const res = await fetchWithAuth(
          `${browserApiBaseUrl}/landing?OnlyActives=false&pageSize=100&page=1`,
          { signal: controller.signal, cache: 'no-store' },
        );
        if (!res.ok) throw new Error();
        const json = await res.json();
        if (!Array.isArray(json?.data?.records)) throw new Error();
        if (!controller.signal.aborted) setCatalog(json.data.records);
      } catch {
        if (!controller.signal.aborted) setCatalogError(true);
      }
    })();
    return () => controller.abort();
  }, [needsCompanions, retryCatalog]);

  function updateItems(next: StudioMediaItem[]) {
    if (type !== 'legacy') onMediaChange({ ...changes, [type]: next });
  }

  function addItem(role: HeroMediaRole) {
    if (type === 'legacy') return;
    const key = `draft-${++nextId.current}`;
    const item: StudioMediaItem = {
      key,
      role,
      preset: type,
      displayOrder: mediaCount,
      focalX: 50,
      focalY: 50,
      ...(role === 'background' ? { extendSections: 2 } : {}),
      ...(role === 'layer' ? { scrollStrength: [22, -18, 30][mediaCount], copyX: 18, copyY: 72 } : {}),
    };
    updateItems(role === 'background' ? [item, ...items] : [...items, item]);
    setExpandedKey(key);
  }

  function reorder(from: number, to: number) {
    if (from >= 0 && to >= 0 && from !== to && items[from]?.role === items[to]?.role) {
      updateItems(moveItem(items, from, to));
    }
  }

  const candidates = catalog.filter((slide) => (
    slide.id && slide.id !== draft.id && slide.isActive !== false &&
    slide.bannerUrl && !selectedIds.includes(slide.id)
  ));

  return (
    <div className="space-y-5 text-[var(--admin-text)]">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <p className="max-w-[65ch] text-sm leading-relaxed text-[var(--admin-text-muted)]">
          {t('saveHint')}
        </p>
        <span className={`admin-badge ${draft.isHero && draft.isActive !== false ? 'admin-badge-success' : ''}`}>
          {t(draft.isHero && draft.isActive !== false ? 'live' : 'storedPreset')}
        </span>
      </div>
      <div className="grid items-start gap-5 min-[1400px]:grid-cols-[minmax(19rem,0.82fr)_minmax(0,1.18fr)]">
        <HeroPresetPicker selected={type} onChange={(preset) => { setExpandedKey(null); onTypeChange(preset); }} />
        <HeroStudioPreview draft={draft} items={items} media={baseMedia} type={type} catalog={catalog} selectedIds={selectedIds} />
      </div>

      {policy ? (
        <section className="border-t border-[var(--admin-border)] pt-4">
          <div className="mb-3 flex flex-wrap items-start justify-between gap-2">
            <div className="min-w-0">
              <h3 className="font-semibold">{t('configuration')}</h3>
              <p className="mt-1 text-sm text-[var(--admin-text-muted)]">
                {type === 'parallax' ? t('parallaxGuide') : type === 'marquee' ? t('marqueeGuide') : policy.max > 1 ? t('collectionGuide', { max: policy.max }) : t('singleGuide')}
              </p>
            </div>
            <div className="flex flex-wrap gap-2">
              {needsBackground ? (
                <button type="button" className="admin-btn" onClick={() => addItem('background')}>{t('add.background')}</button>
              ) : null}
              {canAdd ? (
                <button type="button" className="admin-btn" onClick={() => addItem(policy.role)}>
                  {t(`add.${policy.role}`)}
                </button>
              ) : null}
            </div>
          </div>

          {items.length > 0 ? (
            <ol aria-label={t('configuration')} className="grid gap-2">
              {items.map((item, index) => {
                const sortable = policy.max > 1 && item.role === policy.role;
                const number = items.slice(0, index + 1).filter((entry) => entry.role === item.role).length;
                const name = sortable
                  ? t('numberedItem', { item: t(`role.${item.role}`), number })
                  : t(`role.${item.role}`);
                const expanded = item.key === (expandedKey ?? items[0]?.key);
                const rowId = `hero-media-${item.key}`;
                return (
                  <li
                    key={item.key}
                    className={`min-w-0 border bg-[var(--admin-surface)] ${dragging === item.key ? 'border-primary' : 'border-[var(--admin-border)]'}`}
                    onDragOver={(event) => {
                      if (sortable && dragSource.current && dragSource.current !== item.key) {
                        event.preventDefault();
                        event.dataTransfer.dropEffect = 'move';
                      }
                    }}
                    onDrop={(event) => {
                      const source = dragSource.current;
                      if (!sortable || !source) return;
                      event.preventDefault();
                      reorder(items.findIndex((entry) => entry.key === source), index);
                      dragSource.current = null;
                      setDragging(null);
                    }}
                  >
                    <div className="flex flex-wrap items-center gap-1 p-2 sm:px-3">
                      {sortable ? (
                        <span
                          draggable
                          aria-hidden="true"
                          className="grid size-8 cursor-grab select-none place-content-center text-[var(--admin-text-muted)] active:cursor-grabbing"
                          onDragStart={(event) => {
                            event.dataTransfer.effectAllowed = 'move';
                            event.dataTransfer.setData('text/plain', item.key);
                            dragSource.current = item.key;
                            setDragging(item.key);
                          }}
                          onDragEnd={() => {
                            dragSource.current = null;
                            setDragging(null);
                          }}
                        >
                          <svg width="12" height="16" viewBox="0 0 12 16" fill="currentColor">
                            <circle cx="3" cy="3" r="1" /><circle cx="9" cy="3" r="1" />
                            <circle cx="3" cy="8" r="1" /><circle cx="9" cy="8" r="1" />
                            <circle cx="3" cy="13" r="1" /><circle cx="9" cy="13" r="1" />
                          </svg>
                        </span>
                      ) : null}
                      <button
                        type="button"
                        className="flex min-w-[6ch] flex-1 items-baseline gap-2 px-2 py-2 text-start text-sm font-medium hover:bg-[var(--admin-hover)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
                        aria-expanded={expanded}
                        aria-controls={rowId}
                        onClick={() => setExpandedKey(expanded ? '' : item.key)}
                      >
                        <svg aria-hidden="true" width="12" height="12" viewBox="0 0 12 12" fill="none" className={expanded ? 'shrink-0 rotate-180' : 'shrink-0'}>
                          <path d="m2 4 4 4 4-4" stroke="currentColor" strokeWidth="1.25" />
                        </svg>
                        <span>{name}</span>
                      </button>
                      {sortable ? (
                        <>
                          <button
                            type="button"
                            className="admin-btn admin-btn-ghost"
                            disabled={items[index - 1]?.role !== item.role}
                            onClick={() => reorder(index, index - 1)}
                            aria-label={t('moveUpNamed', { item: name })}
                          >
                            {t('moveUp')}
                          </button>
                          <button
                            type="button"
                            className="admin-btn admin-btn-ghost"
                            disabled={items[index + 1]?.role !== item.role}
                            onClick={() => reorder(index, index + 1)}
                            aria-label={t('moveDownNamed', { item: name })}
                          >
                            {t('moveDown')}
                          </button>
                        </>
                      ) : null}
                      <button
                        type="button"
                        className="admin-btn admin-btn-ghost"
                        onClick={() => {
                          updateItems(items.filter((entry) => entry.key !== item.key));
                          if (expanded) setExpandedKey(null);
                        }}
                        aria-label={t('removeNamed', { item: name })}
                      >
                        {t('remove')}
                      </button>
                    </div>
                    <div id={rowId} hidden={!expanded}>
                      {expanded ? (
                        <HeroStudioMediaFields
                          item={item}
                          onChange={(next) => updateItems(items.map((entry) => entry.key === item.key ? next : entry))}
                        />
                      ) : null}
                    </div>
                  </li>
                );
              })}
            </ol>
          ) : (
            <p className="border border-dashed border-[var(--admin-border)] px-3 py-4 text-sm text-[var(--admin-text-muted)]">
              {t(type === 'parallax' ? 'parallaxEmpty' : 'mediaEmpty')}
            </p>
          )}
          {issue ? <p className="mt-2 text-sm text-[var(--warning-color)]">{t(`validation.${issue}`)}</p> : null}
        </section>
      ) : null}

      {needsCompanions ? (
        <details className="border-t border-[var(--admin-border)] pt-4">
          <summary className="cursor-pointer text-sm font-semibold">{t('items')}</summary>
          <div className="mt-3 grid gap-2">
            {selectedIds.map((id, index) => {
              const slide = catalog.find((entry) => entry.id === id);
              const name = slide?.bannerTitle || t('existingBanner', { id });
              return (
                <div key={id} className="flex flex-wrap items-center gap-2 border border-[var(--admin-border)] p-2 text-sm">
                  <span className="flex-1">{name}{slide?.isActive === false ? ` · ${t('inactive')}` : ''}</span>
                  <button type="button" className="admin-btn admin-btn-ghost" aria-label={t('moveUpNamed', { item: name })} disabled={index === 0} onClick={() => onItemsChange(moveItem(selectedIds, index, index - 1))}>{t('moveUp')}</button>
                  <button type="button" className="admin-btn admin-btn-ghost" aria-label={t('moveDownNamed', { item: name })} disabled={index === selectedIds.length - 1} onClick={() => onItemsChange(moveItem(selectedIds, index, index + 1))}>{t('moveDown')}</button>
                  <button type="button" className="admin-btn admin-btn-ghost" aria-label={t('removeNamed', { item: name })} onClick={() => onItemsChange(selectedIds.filter((entry) => entry !== id))}>{t('remove')}</button>
                </div>
              );
            })}
            {catalogError ? (
              <div className="flex flex-wrap items-center gap-2 text-sm">
                <p role="status">{t('catalogError')}</p>
                <button type="button" className="admin-btn" onClick={() => setRetryCatalog((previous) => previous + 1)}>{t('retry')}</button>
              </div>
            ) : candidates.length > 0 && selectedIds.length < 7 ? (
              <label className="grid gap-1 text-sm">
                {t('addItem')}
                <select
                  className="w-full border border-[var(--admin-border)] bg-[var(--admin-surface)] p-2"
                  value=""
                  onChange={(event) => {
                    const id = Number(event.currentTarget.value);
                    if (id > 0 && !selectedIds.includes(id)) onItemsChange([...selectedIds, id]);
                  }}
                >
                  <option value="">{t('selectExisting')}</option>
                  {candidates.map((slide) => <option key={slide.id} value={slide.id}>{slide.bannerTitle || t('existingBanner', { id: slide.id! })}</option>)}
                </select>
              </label>
            ) : null}
          </div>
        </details>
      ) : null}
      {error ? <p role="alert" className="admin-field-error" tabIndex={-1}>{error}</p> : null}
    </div>
  );
}
