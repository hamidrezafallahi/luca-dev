import { useId } from 'react';
import { useTranslations } from 'next-intl';

import { HERO_DISPLAY_TYPES, type HeroDisplayType } from '@lib/heroContract';

import styles from './heroStudio.module.css';

export default function HeroPresetPicker({
  selected,
  onChange,
}: {
  selected: HeroDisplayType;
  onChange: (preset: HeroDisplayType) => void;
}) {
  const name = useId();
  const t = useTranslations('admin.heroStudio');

  return (
    <fieldset className="min-w-0">
      <legend className="mb-3 text-sm font-semibold text-[var(--admin-text)]">{t('displayType')}</legend>
      <div className="grid gap-2 min-[350px]:grid-cols-2 sm:grid-cols-3">
        {HERO_DISPLAY_TYPES.map((preset) => (
          <label key={preset} className="min-w-0 cursor-pointer">
            <input
              type="radio"
              name={name}
              value={preset}
              checked={selected === preset}
              onChange={() => onChange(preset)}
              className="sr-only peer"
            />
            <span className="flex h-full flex-col gap-2 border border-[var(--admin-border)] bg-[var(--admin-surface)] p-2.5 hover:bg-[var(--admin-hover)] peer-checked:border-primary peer-checked:bg-[var(--admin-active)] peer-focus-visible:outline peer-focus-visible:outline-2 peer-focus-visible:outline-offset-2 peer-focus-visible:outline-primary">
              <span className={styles.sketch} aria-hidden="true" data-preset={preset}>
                <span /><span /><span /><span />
              </span>
              <span className="text-sm font-semibold leading-snug text-[var(--admin-text)]">{t(`preset.${preset}`)}</span>
              <span className="text-xs leading-relaxed text-[var(--admin-text-muted)]">{t(`hint.${preset}`)}</span>
            </span>
          </label>
        ))}
      </div>
    </fieldset>
  );
}
