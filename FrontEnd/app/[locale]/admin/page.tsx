import React from 'react';

import { getLocale, getTranslations } from 'next-intl/server';
import Link from 'next/link';

import { getMenu } from '@lib/config';
import { AdminNavigationIcon, adminNavigationHref, getAdminNavigationItems, type AdminNavigationItem } from '@lib/adminNavigation';
import ApiErrorNotice from '@components/molecules/apiErrorNotice';

export const dynamic = 'force-dynamic';

export default async function AdminPage() {
  const t = await getTranslations();
  const locale = await getLocale();
  const menu = await getMenu();
  const items = getAdminNavigationItems(menu);
  const label = (item: AdminNavigationItem) => item.specialPage === 'landingPageLayout'
    ? t('admin.landingLayoutNav')
    : item.specialPage === 'analytics'
      ? t('analytics.title')
      : item.specialPage === 'backup'
        ? t('admin.backupNav')
        : locale === 'fa' ? item.persianDisplayName : item.englishDisplayName;

  return (
    <div className="admin-page">
      <header className="admin-page-header">
        <div>
          <h1 className="admin-page-title">{t('admin.dashboardTitle')}</h1>
          <p className="admin-page-subtitle">{t('admin.dashboardSubtitle')}</p>
        </div>
        <Link href={`/${locale}`} className="admin-btn w-full sm:w-auto justify-center">
          {t('admin.openStore')}
        </Link>
      </header>

      <ApiErrorNotice message={menu.error} />

      <section className="gap-4 grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4">
        <div className="admin-stat-card">
          <span className="text-[var(--admin-text-muted)] text-xs uppercase tracking-wide">
            {t('admin.dashboardSections')}
          </span>
          <strong className="text-3xl text-[var(--admin-text)]">{items.length}</strong>
          <p className="text-[var(--admin-text-muted)] text-sm">
            {t('admin.quickAccessHint')}
          </p>
        </div>
        <div className="admin-stat-card sm:col-span-1 xl:col-span-3">
          <span className="font-medium text-[var(--admin-text)]">
            {t('admin.welcome')}
          </span>
          <p className="max-w-2xl text-[var(--admin-text-muted)] text-sm leading-relaxed">
            {t('admin.dashboardSubtitle')}
          </p>
        </div>
      </section>

      <section className="flex flex-col gap-4">
        <div className="admin-page-header">
          <div>
            <h2 className="font-semibold text-[var(--admin-text)] text-lg">
              {t('admin.quickAccess')}
            </h2>
            <p className="admin-page-subtitle">{t('admin.quickAccessHint')}</p>
          </div>
        </div>

        <div className="gap-3 grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
            {items.map((item) => (
              <Link
                key={item.endPoint.toLowerCase()}
                href={adminNavigationHref(locale, item)}
                className="admin-stat-card group"
              >
                <div className="flex items-center gap-3">
                  <span className="flex justify-center items-center border border-[var(--admin-border)] w-11 h-11 text-[var(--admin-text)] [&_svg]:w-5 [&_svg]:h-5">
                    <AdminNavigationIcon item={item} />
                  </span>
                  <div className="min-w-0">
                    <p className="font-medium text-[var(--admin-text)] group-hover:underline truncate transition-colors">
                      {label(item)}
                    </p>
                    <p className="text-[var(--admin-text-muted)] text-xs truncate">
                      /admin/{item.endPoint}
                    </p>
                  </div>
                </div>
              </Link>
            ))}
        </div>
      </section>
    </div>
  );
}
