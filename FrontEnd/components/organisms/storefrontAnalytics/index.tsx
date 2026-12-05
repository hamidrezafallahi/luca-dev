'use client';

import { usePathname } from 'next/navigation';
import { useEffect, useState } from 'react';

import {
  analyticsHeartbeat,
  analyticsPrivacySignal,
  analyticsVisibilityChanged,
  clearAnalytics,
  closeAnalyticsVisit,
  openAnalyticsVisit,
  stopAnalytics,
  storefrontAnalyticsPath,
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
  const pathname = usePathname();
  const path = pathname ? storefrontAnalyticsPath(pathname) : null;
  const eligible = path !== null;
  const [config, setConfig] = useState<TrackingConfig | null>();
  const [privacyBlocked, setPrivacyBlocked] = useState<boolean | null>(null);

  useEffect(() => {
    const syncPrivacy = () => {
      const blocked = analyticsPrivacySignal();
      if (blocked) clearAnalytics();
      setPrivacyBlocked(blocked);
    };
    syncPrivacy();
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
  const tracking = available;
  const allowedPath = tracking && path && !isExcluded(path, config.excludedPaths) ? path : null;
  const trackEngagement = config?.trackEngagement === true;
  const allowedUtmParameters = config?.allowedUtmParameters;

  useEffect(() => {
    if (!tracking) {
      if (privacyBlocked || config) clearAnalytics();
      else if (config === null) stopAnalytics();
      return;
    }
    openAnalyticsVisit(allowedPath, locale, { trackEngagement, allowedUtmParameters });
  }, [allowedPath, allowedUtmParameters, config, locale, privacyBlocked, trackEngagement, tracking]);

  useEffect(() => {
    if (!tracking) return;
    const pageHide = () => closeAnalyticsVisit(true);
    const pageShow = (event: PageTransitionEvent) => {
      if (event.persisted && !analyticsPrivacySignal()) {
        openAnalyticsVisit(allowedPath, locale, { trackEngagement, allowedUtmParameters });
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
  }, [allowedPath, allowedUtmParameters, locale, trackEngagement, tracking]);

  return null;
}
