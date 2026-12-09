import { useState } from 'react';
import { useTranslations } from 'next-intl';

import Uploader from '@components/atoms/defaultElements/uploader';
import VideoUploader from '@components/atoms/defaultElements/videoUploader';

import {
  HERO_IMAGE_LIMIT,
  HERO_IMAGE_TYPE,
  studioSlot,
  type HeroMediaSlot,
  type StudioMediaItem,
} from './heroStudioDraft';

const fieldClass = 'grid min-w-0 content-start gap-1.5 text-sm';
const inputClass = 'min-w-0 w-full border border-[var(--admin-border)] bg-[var(--admin-surface)] px-3 py-2 text-sm text-[var(--admin-text)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-primary';

function AssetField({
  item,
  slot,
  label,
  onChange,
}: {
  item: StudioMediaItem;
  slot: HeroMediaSlot;
  label: string;
  onChange: (item: StudioMediaItem) => void;
}) {
  const t = useTranslations('admin.heroStudio');
  const [error, setError] = useState('');
  const value = studioSlot(item, slot);
  const change = item.files?.[slot];
  const video = slot.endsWith('Video');

  function update(file: File | null | undefined) {
    setError('');
    if (file && !video) {
      if (!HERO_IMAGE_TYPE.test(file.name)) {
        setError(t('validation.imageType'));
        return;
      }
      if (file.size > HERO_IMAGE_LIMIT) {
        setError(t('validation.imageSize'));
        return;
      }
    }
    onChange({ ...item, files: { ...item.files, [slot]: file } });
  }

  return (
    <div className={fieldClass}>
      <span className="font-medium text-[var(--admin-text)]">{label}</span>
      {video ? (
        <VideoUploader value={value} placeHolder={label} onChange={update} showPreview={false} />
      ) : (
        <Uploader
          value={value}
          onChange={update}
          placeHolder={label}
          inputLabel={label}
          accept="image/jpeg,image/png,image/webp,.jpg,.jpeg,.png,.webp"
          className="border-[var(--admin-border)] bg-[var(--admin-surface)] text-[var(--admin-text-muted)] rounded-none"
        />
      )}
      {typeof value === 'string' && value && video ? (
        <span className="text-xs text-[var(--admin-text-muted)]">{t('storedFile')}</span>
      ) : null}
      {value || change === null ? (
        <button
          type="button"
          className="admin-btn admin-btn-ghost justify-self-start"
          onClick={() => update(change === undefined ? null : undefined)}
          aria-label={`${t(change === null ? 'restore' : value instanceof File ? 'undoUpload' : 'remove')} · ${label}`}
        >
          {t(change === null ? 'restore' : value instanceof File ? 'undoUpload' : 'remove')}
        </button>
      ) : null}
      {error ? <p role="alert" className="admin-field-error">{error}</p> : null}
    </div>
  );
}

export default function HeroStudioMediaFields({
  item,
  onChange,
}: {
  item: StudioMediaItem;
  onChange: (item: StudioMediaItem) => void;
}) {
  const t = useTranslations('admin.heroStudio');
  const fields = ['altFa', 'altEn', 'captionFa', 'captionEn'] as const;
  const showCampaignCopy = item.role === 'card' || item.role === 'slide';
  const showCaption = showCampaignCopy || item.preset === 'split' || item.role === 'layer';
  const video = item.preset === 'video';
  const showLink = item.role === 'main' || showCampaignCopy;

  return (
    <div className="grid gap-3 border-t border-[var(--admin-border)] p-3 sm:grid-cols-2 sm:p-4">
      <AssetField item={item} slot="desktopImage" label={t(video ? 'desktopPoster' : 'desktopImage')} onChange={onChange} />
      <AssetField item={item} slot="mobileImage" label={t(video ? 'mobilePoster' : 'mobileImage')} onChange={onChange} />
      {video ? (
        <>
          <AssetField item={item} slot="desktopVideo" label={t('desktopVideo')} onChange={onChange} />
          <AssetField item={item} slot="mobileVideo" label={t('mobileVideo')} onChange={onChange} />
        </>
      ) : null}

      {showLink ? (
        <label className={`${fieldClass} sm:col-span-2`}>
          {t('destination')}
          <input
            className={inputClass}
            inputMode="url"
            dir="ltr"
            maxLength={1000}
            placeholder="/products"
            value={item.linkUrl ?? ''}
            onChange={(event) => onChange({ ...item, linkUrl: event.currentTarget.value })}
          />
        </label>
      ) : null}
      {fields
        .filter((name) => showCaption || name.startsWith('alt'))
        .map((name) => (
          <label key={name} className={fieldClass}>
            {t(name)}
            <input
              className={inputClass}
              dir={name.endsWith('Fa') ? 'rtl' : 'ltr'}
              maxLength={240}
              value={item[name] ?? ''}
              onChange={(event) => onChange({ ...item, [name]: event.currentTarget.value })}
            />
          </label>
        ))}
      {(['focalX', 'focalY'] as const).map((dimension) => (
        <label key={dimension} className={fieldClass}>
          <span className="flex items-center justify-between gap-2">
            {t(dimension)}
            <output className="tabular-nums text-[var(--admin-text-muted)]">{item[dimension] ?? 50}%</output>
          </span>
          <input
            type="range"
            min={0}
            max={100}
            dir="ltr"
            className="w-full accent-primary"
            value={item[dimension] ?? 50}
            onChange={(event) => onChange({ ...item, [dimension]: event.currentTarget.valueAsNumber })}
          />
        </label>
      ))}
      {item.role === 'layer' ? (
        <>
          {(['copyX', 'copyY'] as const).map((dimension) => (
            <label key={dimension} className={fieldClass}>
              <span className="flex items-center justify-between gap-2">
                {t(dimension)}
                <output className="tabular-nums text-[var(--admin-text-muted)]">{item[dimension] ?? 50}%</output>
              </span>
              <input
                type="range"
                min={0}
                max={100}
                dir="ltr"
                className="w-full accent-primary"
                value={item[dimension] ?? 50}
                onChange={(event) => onChange({ ...item, [dimension]: event.currentTarget.valueAsNumber })}
              />
            </label>
          ))}
          <label className={fieldClass}>
            <span className="flex items-center justify-between gap-2">
              {t('scrollStrength')}
              <output className="tabular-nums text-[var(--admin-text-muted)]">{item.scrollStrength ?? 0}%</output>
            </span>
            <input
              type="range"
              min={-100}
              max={100}
              dir="ltr"
              className="w-full accent-primary"
              value={item.scrollStrength ?? 0}
              onChange={(event) => onChange({ ...item, scrollStrength: event.currentTarget.valueAsNumber })}
            />
          </label>
        </>
      ) : null}
      {item.role === 'background' ? (
        <label className={fieldClass}>
          {t('extendSections')}
          <select
            className={inputClass}
            value={item.extendSections ?? 2}
            onChange={(event) => onChange({ ...item, extendSections: Number(event.currentTarget.value) })}
          >
            <option value={2}>{t('subsequentSections', { count: 2 })}</option>
            <option value={3}>{t('subsequentSections', { count: 3 })}</option>
          </select>
        </label>
      ) : null}
    </div>
  );
}
