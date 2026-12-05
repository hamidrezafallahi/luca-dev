'use client';

import React, { useMemo } from 'react';

import {
  useLocale,
  useTranslations,
} from 'next-intl';
import Image from 'next/image';
import Link from 'next/link';
import { usePathname } from 'next/navigation';

import {
  CloseIcon,
} from '@components/atoms/iconComponents';
import { AdminNavigationIcon, adminNavigationHref, getAdminNavigationItems, type AdminNavigationItem } from '@lib/adminNavigation';
import { cn } from '@lib/utils';
import { menuResponse } from '@models/config';

interface SidebarProps {
  menu: menuResponse;
  open?: boolean;
  onClose?: () => void;
}

export default function Sidebar({
  menu,
  open = false,
  onClose,
}: SidebarProps) {
  const t = useTranslations();
  const locale = useLocale();
  const pathname = usePathname()!;

  const items = getAdminNavigationItems(menu);
  const label = (item: AdminNavigationItem) => item.specialPage === 'landingPageLayout'
    ? t('admin.landingLayoutNav')
    : item.specialPage === 'analytics'
      ? t('analytics.title')
      : item.specialPage === 'backup'
        ? t('admin.backupNav')
        : locale === 'fa' ? item.persianDisplayName : item.englishDisplayName;

  const activeEndpoint = useMemo(() => {
    const parts = pathname?.split('/') ?? [];
    const adminIndex = parts.findIndex((part) => part === 'admin');
    if (adminIndex < 0) return '';
    return parts[adminIndex + 1] ?? '';
  }, [pathname]);

  return (
    <aside
      id="admin-sidebar"
      data-open={open ? 'true' : 'false'}
      className={cn('admin-sidebar', open && 'is-open')}
    >
      <div className="admin-sidebar-panel">
        <div className="flex justify-between items-center gap-2 px-8 pt-8 pb-6">
          <div className="flex flex-col justify-center items-start min-w-0">
            <Link
              href={`/${locale}/admin`}
              onClick={onClose}
              aria-label={t('admin.dashboardTitle')}
              className="inline-flex"
            >
              <Image
            src="/logo-wordmark.png"
            alt="LUCA"
            width={640}
            height={166}
            sizes="160px"
            className="w-auto h-8"
          />
            </Link>
            <p className="pt-1.5 text-[var(--admin-text-muted)] text-xs">
              {t('admin.dashboardTitle')}
            </p>
          </div>

          <button
            type="button"
            className="admin-icon-btn shrink-0"
            aria-label={t('admin.closeMenu')}
            onClick={onClose}
          >
            <CloseIcon config={{ size: 16 }} />
          </button>
        </div>

        <nav className="flex flex-col flex-1 gap-0.5 px-4 pb-4 min-h-0 overflow-y-auto">
          {items.map((item) => {
            const isActive = activeEndpoint.toLowerCase() === item.endPoint.toLowerCase();
            return (
              <Link
                key={item.endPoint.toLowerCase()}
                href={adminNavigationHref(locale, item)}
                title={label(item)}
                onClick={onClose}
                aria-current={isActive ? 'page' : undefined}
                className={cn('admin-nav-item', isActive && 'admin-nav-item-active')}
              >
                <span className="flex justify-center items-center w-6 h-6 shrink-0 [&_svg]:w-5 [&_svg]:h-5">
                  <AdminNavigationIcon item={item} />
                </span>
                <span className="truncate">{label(item)}</span>
              </Link>
            );
          })}
        </nav>

        <div className="flex justify-center items-center gap-2 px-3 border-[var(--admin-border)] border-t min-h-16">
          <Link
            href={`/${locale}`}
            onClick={onClose}
            className="admin-btn admin-btn-ghost justify-center text-xs w-full"
          >
            {t('admin.openStore')}
          </Link>
        </div>
      </div>
    </aside>
  );
}
