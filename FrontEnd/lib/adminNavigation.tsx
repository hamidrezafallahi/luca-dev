import React from 'react';

import { FolderIcon } from '@components/atoms/iconComponents';
import type { menuResponse } from '@models/config';

type SpecialPage = 'landingPageLayout' | 'analytics' | 'backup';

export type AdminNavigationItem = {
  endPoint: string;
  entityIconBase64?: string;
  persianDisplayName?: string;
  englishDisplayName?: string;
  specialPage?: SpecialPage;
};

const specialPages: { endPoint: SpecialPage }[] = [
  { endPoint: 'landingPageLayout' },
  { endPoint: 'analytics' },
  { endPoint: 'backup' },
];

export function getAdminNavigationItems(menu: menuResponse): AdminNavigationItem[] {
  const items = new Map<string, AdminNavigationItem>();
  for (const item of menu.data ?? []) {
    const endPoint = item.endPoint?.trim();
    if (endPoint) items.set(endPoint.toLowerCase(), { ...item, endPoint });
  }
  for (const page of specialPages) {
    // The dedicated editor has its own route even if an entity config uses the same endpoint.
    items.set(page.endPoint.toLowerCase(), { ...page, specialPage: page.endPoint });
  }
  return [...items.values()];
}

export function adminNavigationHref(locale: string, item: AdminNavigationItem): string {
  const base = `/${locale}/admin/${item.endPoint}`;
  return item.specialPage ? base : `${base}?ByConfig=true`;
}

export function AdminNavigationIcon({ item }: { item: AdminNavigationItem }) {
  if (item.specialPage === 'backup') return <FolderIcon />;
  if (item.specialPage === 'analytics') {
    return (
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        <path d="M4 20V12m5 8V7m5 13v-5m5 5V4" />
        <path d="M2 20h20" />
      </svg>
    );
  }
  if (item.specialPage === 'landingPageLayout') {
    return (
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        <rect x="3" y="3" width="18" height="18" rx="1" />
        <path d="M3 9h18M10 9v12" />
      </svg>
    );
  }
  return <span className="contents" dangerouslySetInnerHTML={{ __html: item.entityIconBase64 ?? '' }} />;
}
