'use client';

import { usePathname } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { useEffect, useState } from 'react';

import {
  analyticsHeartbeat,
  analyticsPrivacySignal,
  analyticsVisibilityChanged,
  clearAnalytics,
  closeAnalyticsVisit,
  openAnalyticsVisit,
  readAnalyticsConsent,
  saveAnalyticsConsent,
  stopAnalytics,
  storefrontAnalyticsPath,
  type AnalyticsConsent,
} from '@lib/storefrontAnalytics';

type TrackingConfig = {
  enabled: boolean;
  trackPageViews: boolean;
  trackEngagement: boolean;
  requireConsent: boolean;
  excludedPaths: string[];
  allowedUtmParameters?: string[];
};

const heartbeatMs = 20_000;
const configRefreshMs = 60_000;

function isTrackingConfig(value: unknown): value is TrackingConfig {
  if (!value || typeof value !== 'object') return false;
  const config = value as Partial<TrackingConfig>;
  return typeof config.enabled === 'boolean' && typeof config.trackPageViews === 'boolean' &&
    typeof config.trackEngagement === 'boolean' && typeof config.requireConsent === 'boolean' &&
    Array.isArray(config.excludedPaths) && config.excludedPaths.every(path => typeof path === 'string') &&
    (config.allowedUtmParameters === undefined ||
      (Array.isArray(config.allowedUtmParameters) &&
        config.allowedUtmParameters.every(parameter => typeof parameter === 'string')));
}

function isExcluded(path: string, excluded: string[]): boolean {
  let normalized: string;
  try {
    normalized = decodeURIComponent(path).toLowerCase();
  } catch {
    return true;
  }
  const withoutLocale = normalized.replace(/^\/(fa|en)(?=\/|$)/, '') || '/';
  return excluded.some(value => {
    const rule = value.trim().toLowerCase().replace(/\/+$/, '') || '/';
    return rule === '/' || normalized === rule || withoutLocale === rule ||
      normalized.startsWith(`${rule}/`) || withoutLocale.startsWith(`${rule}/`);
  });
}

export default function StorefrontAnalytics({ locale }: { locale: string }) {
  const t = useTranslations('analyticsPreferences');
  const pathname = usePathname();
  const path = pathname ? storefrontAnalyticsPath(pathname) : null;
  const eligible = path !== null;
  const [config, setConfig] = useState<TrackingConfig | null>();
  const [consent, setConsent] = useState<AnalyticsConsent>(null);
  const [privacyBlocked, setPrivacyBlocked] = useState<boolean | null>(null);

  useEffect(() => {
    const syncConsent = () => {
      const blocked = analyticsPrivacySignal();
      const choice = readAnalyticsConsent();
      if (blocked || choice === 'denied') clearAnalytics();
      setPrivacyBlocked(blocked);
      setConsent(choice);
    };
    syncConsent();
    window.addEventListener('storage', syncConsent);
    return () => window.removeEventListener('storage', syncConsent);
  }, []);

  useEffect(() => {
    if (!eligible || privacyBlocked !== false) return;
    let disposed = false;
    let request: AbortController | undefined;

    async function loadConfig() {
      if (request) return;
      request = new AbortController();
      const timeout = window.setTimeout(() => request?.abort(), 8_000);
      try {
        const response = await fetch('/api/Analytics/config', {
          cache: 'no-store',
          credentials: 'omit',
          referrerPolicy: 'no-referrer',
          signal: request.signal,
        });
        const result = response.ok ? await response.json() : null;
        if (!disposed && result?.isSuccess && isTrackingConfig(result.data)) setConfig(result.data);
      } catch {
        // Keep the last valid policy and visit through a transient refresh failure.
        // The ingestion API applies the current policy independently.
      } finally {
        window.clearTimeout(timeout);
        request = undefined;
      }
    }

    void loadConfig();
    const refresh = window.setInterval(() => {
      if (document.visibilityState === 'visible') void loadConfig();
    }, configRefreshMs);
    window.addEventListener('online', loadConfig);

    return () => {
      disposed = true;
      request?.abort();
      window.clearInterval(refresh);
      window.removeEventListener('online', loadConfig);
    };
  }, [eligible, privacyBlocked]);

  const available = privacyBlocked === false && config?.enabled === true && config.trackPageViews;
  const tracking = available && consent !== 'denied' && (!config.requireConsent || consent === 'granted');
  const allowedPath = tracking && path && !isExcluded(path, config.excludedPaths) ? path : null;
  const trackEngagement = config?.trackEngagement === true;
  const allowedUtmParameters = config?.allowedUtmParameters;

  useEffect(() => {
    if (!tracking) {
      if (privacyBlocked || consent === 'denied' || config) clearAnalytics();
      else if (config === null) stopAnalytics();
      return;
    }
    openAnalyticsVisit(allowedPath, locale, { trackEngagement, consentGranted: consent === 'granted', allowedUtmParameters });
  }, [allowedPath, allowedUtmParameters, config, consent, locale, privacyBlocked, trackEngagement, tracking]);

  useEffect(() => {
    if (!tracking) return;
    const pageHide = () => closeAnalyticsVisit(true);
    const pageShow = (event: PageTransitionEvent) => {
      if (event.persisted && !analyticsPrivacySignal() && readAnalyticsConsent() !== 'denied') {
        openAnalyticsVisit(allowedPath, locale, { trackEngagement, consentGranted: consent === 'granted', allowedUtmParameters });
      }
    };
    const timer = window.setInterval(analyticsHeartbeat, heartbeatMs);
    document.addEventListener('visibilitychange', analyticsVisibilityChanged);
    window.addEventListener('pagehide', pageHide);
    window.addEventListener('pageshow', pageShow);
    window.addEventListener('online', analyticsHeartbeat);
    return () => {
      window.clearInterval(timer);
      document.removeEventListener('visibilitychange', analyticsVisibilityChanged);
      window.removeEventListener('pagehide', pageHide);
      window.removeEventListener('pageshow', pageShow);
      window.removeEventListener('online', analyticsHeartbeat);
    };
  }, [allowedPath, allowedUtmParameters, consent, locale, trackEngagement, tracking]);

  if (!available || !path || isExcluded(path, config.excludedPaths)) return null;

  const updateConsent = (value: Exclude<AnalyticsConsent, null>) => {
    saveAnalyticsConsent(value);
    setConsent(value);
  };

  return (
    <details className="fixed bottom-2 end-2 z-40 max-w-[calc(100vw-1rem)] border border-store-border bg-store-surface px-3 py-2 text-sm text-store-text">
      <summary className="cursor-pointer focus-visible:outline-primary">{t('privacy')}</summary>
      <div className="mt-2 max-w-xs space-y-2">
        <p>{t('purpose')}</p>
        <p aria-live="polite" className="text-store-subtle">
          {consent === 'granted' ? t('allowed') : consent === 'denied' ? t('declined') : ''}
        </p>
        <div className="flex flex-wrap gap-2">
          <button type="button" onClick={() => updateConsent('granted')} className="border border-primary px-2 py-1">
            {t('allow')}
          </button>
          <button type="button" onClick={() => updateConsent('denied')} className="border border-store-border px-2 py-1">
            {t('decline')}
          </button>
        </div>
      </div>
    </details>
  );
}
