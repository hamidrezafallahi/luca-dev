'use client';

import { useLocale, useTranslations } from 'next-intl';
import Link from 'next/link';
import { useEffect, useState } from 'react';

import { IcGrid } from '@components/atoms/lucaIcons';
import { refreshSession } from '@lib/client-auth';

const VISIBLE_ROLES = new Set([
  'SuperAdmin',
  'Admin',
  'StoreManager',
  'ContentEditor',
]);

/**
 * Client-only: reading auth cookies in an RSC would force Cache-Control: no-store
 * on every public page that renders the header (breaks bfcache / ISR).
 */
export default function AdminDock() {
  const locale = useLocale();
  const t = useTranslations('admin');
  const [visible, setVisible] = useState(false);

  useEffect(() => {
    let active = true;
    async function loadRole() {
      try {
        let response = await fetch('/auth/session', { cache: 'no-store' });
        if (response.status === 401 && await refreshSession() === 'refreshed') {
          response = await fetch('/auth/session', { cache: 'no-store' });
        }
        const data = response.ok ? await response.json() as { role?: string } : null;
        if (active) setVisible(Boolean(data?.role && VISIBLE_ROLES.has(data.role)));
      } catch {
        if (active) setVisible(false);
      }
    }
    void loadRole();
    return () => { active = false; };
  }, []);

  if (!visible) return null;

  return (
    <Link
      href={`/${locale}/admin`}
      className="store-icon-btn"
      aria-label={t('dock.aria')}
      title={t('dock.panel')}
    >
      <IcGrid />
    </Link>
  );
}
