const visitorKey = 'luca.analytics.visitor.v1';
const consentKey = 'luca.analytics.consent.v1';
const ingestUrl = '/api/Analytics/events';
const batchSize = 6;
const queueSize = 30;
const maxEngagementMs = 24 * 60 * 60 * 1000;
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;

export type AnalyticsConsent = 'granted' | 'denied' | null;

type EventKind = 'page_view' | 'engagement' | 'exit';
type Snapshot = {
  visitId: string;
  path: string;
  locale: string;
  title?: string;
  referrerHost?: string;
  source?: string;
  medium?: string;
  campaign?: string;
  term?: string;
  content?: string;
  engagementMs: number;
  kind: EventKind;
};

const campaignFields = [
  ['utm_source', 'source', 80],
  ['utm_medium', 'medium', 80],
  ['utm_campaign', 'campaign', 120],
  ['utm_term', 'term', 120],
  ['utm_content', 'content', 120],
] as const;
type Visit = {
  snapshot: Snapshot;
  visibleSince: number | null;
  engagementMs: number;
};

// Keep state for the lifetime of the document so layout remounts and Strict Mode
// reuse the current visit. A full load has its own document and visit.
let visitorId: string | null = null;
let visit: Visit | null = null;
let engagementEnabled = false;
let consentGranted = false;
let requestPending = false;
let firstTrackedVisit = true;
const pending = new Map<string, Snapshot>();

const simpleRoutes = new Set([
  '', 'story', 'faq', 'sitemap', 'cooperation', 'shoppingcart', 'checkout',
]);
const catalogRoutes = new Set([
  'products', 'brands', 'categories', 'discounts', 'blog', 'suppliers', 'tags',
]);

export function storefrontAnalyticsPath(pathname: string): string | null {
  const path = pathname.replace(/\/+$/, '');
  if (path.length > 512 || !path.startsWith('/') || /%(?:2f|5c|00)/i.test(path)) return null;
  let segments: string[];
  try {
    segments = path.split('/').map(decodeURIComponent);
  } catch {
    return null;
  }
  if (segments.some(segment => segment === '.' || segment === '..' ||
      /[%?#\\\u0000-\u001f\u007f]/.test(segment))) return null;

  const [, locale, section = '', ...rest] = segments;
  if (locale !== 'fa' && locale !== 'en') return null;
  const isSimple = rest.length === 0 && simpleRoutes.has(section.toLowerCase());
  const isCatalog = rest.length <= 1 && catalogRoutes.has(section) && rest.every(Boolean);
  if (!isSimple && !isCatalog) return null;

  const canonical = segments.map(encodeURIComponent).join('/');
  return canonical.length <= 512 ? canonical : null;
}

export function analyticsPrivacySignal(): boolean {
  const browser = navigator as Navigator & { globalPrivacyControl?: boolean };
  return browser.globalPrivacyControl === true || browser.doNotTrack === '1' ||
    browser.doNotTrack === 'yes';
}

export function readAnalyticsConsent(): AnalyticsConsent {
  try {
    const value = localStorage.getItem(consentKey);
    return value === 'granted' || value === 'denied' ? value : null;
  } catch {
    return null;
  }
}

export function saveAnalyticsConsent(value: Exclude<AnalyticsConsent, null>) {
  try {
    localStorage.setItem(consentKey, value);
  } catch {
    // The explicit choice still applies in the current document.
  }
  if (value === 'denied') clearAnalytics();
}

export function clearAnalytics() {
  stopAnalytics();
  try {
    localStorage.removeItem(visitorKey);
  } catch {
    // Storage may be unavailable in private browsing.
  }
}

export function stopAnalytics() {
  visitorId = null;
  visit = null;
  pending.clear();
}

function getVisitorId(): string {
  if (visitorId) return visitorId;
  try {
    const stored = localStorage.getItem(visitorKey);
    visitorId = stored && uuid.test(stored) ? stored : crypto.randomUUID();
    localStorage.setItem(visitorKey, visitorId);
  } catch {
    visitorId ??= crypto.randomUUID();
  }
  return visitorId;
}

function campaignValue(value: string | null, max: number): string | undefined {
  const normalized = value?.trim();
  if (!normalized || /[@\u0000-\u001f\u007f]|https?:\/\//i.test(normalized)) return;
  return normalized.slice(0, max).replace(/[\ud800-\udbff]$/, '');
}

function externalReferrerHost(): string | undefined {
  if (!document.referrer) return;
  try {
    const referrer = new URL(document.referrer);
    if ((referrer.protocol === 'https:' || referrer.protocol === 'http:') &&
        referrer.origin !== location.origin && /^[a-z\d-]+(?:\.[a-z\d-]+)+$/i.test(referrer.hostname) &&
        !/^\d+\.\d+\.\d+\.\d+$/.test(referrer.hostname)) return referrer.hostname.slice(0, 253);
  } catch {
    // The referrer is optional.
  }
}

function accrueEngagement(resume: boolean) {
  if (!visit || !engagementEnabled) return;
  const now = performance.now();
  if (visit.visibleSince !== null) visit.engagementMs += Math.max(0, now - visit.visibleSince);
  visit.visibleSince = resume && document.visibilityState === 'visible' ? now : null;
}

function queueSnapshot(kind: EventKind) {
  if (!visit) return;
  const snapshot: Snapshot = {
    ...visit.snapshot,
    engagementMs: Math.min(maxEngagementMs, Math.floor(visit.engagementMs)),
    kind,
  };
  pending.set(snapshot.visitId, snapshot);
  if (pending.size > queueSize) {
    const oldest = pending.keys().next().value;
    if (oldest) pending.delete(oldest);
  }
}

function acknowledge(batch: Snapshot[]) {
  for (const snapshot of batch) {
    // Preserve any newer heartbeat queued while this request was in flight.
    if (pending.get(snapshot.visitId) === snapshot) pending.delete(snapshot.visitId);
  }
}

async function flush(keepalive = false) {
  if (analyticsPrivacySignal()) {
    clearAnalytics();
    return;
  }
  const id = visitorId;
  if (!id || !pending.size || (!keepalive && requestPending) || !navigator.onLine) return;
  const batch = Array.from(pending.values()).slice(0, batchSize);
  const body = JSON.stringify({ visitorId: id, consentGranted, events: batch });
  if (keepalive && !location.search && storefrontAnalyticsPath(location.pathname)) {
    try {
      if (navigator.sendBeacon?.(ingestUrl, new Blob([body], { type: 'application/json' }))) {
        // Beacon only confirms queueing. Keep snapshots available for a later
        // retry if the document survives. The backend handles duplicates.
        return;
      }
    } catch {
      // Use the fetch fallback if the browser cannot queue a beacon.
    }
  }
  if (!keepalive) requestPending = true;
  const controller = keepalive ? undefined : new AbortController();
  const timeout = controller ? window.setTimeout(() => controller.abort(), 8_000) : undefined;
  let acknowledged = false;
  try {
    const response = await fetch(ingestUrl, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body,
      keepalive,
      cache: 'no-store',
      referrerPolicy: 'no-referrer',
      credentials: 'omit',
      signal: controller?.signal,
    });
    if (response.ok || [400, 403, 413, 415, 422].includes(response.status)) {
      acknowledge(batch);
      acknowledged = true;
    }
  } catch {
    // Retry the latest cumulative snapshots after connectivity returns.
  } finally {
    window.clearTimeout(timeout);
    if (!keepalive) requestPending = false;
    if (!keepalive && acknowledged && pending.size) void flush();
  }
}

export function openAnalyticsVisit(
  path: string | null,
  locale: string,
  options: { trackEngagement: boolean; consentGranted: boolean; allowedUtmParameters?: readonly string[] },
) {
  if (analyticsPrivacySignal()) return;
  consentGranted = options.consentGranted;
  const { allowedUtmParameters } = options;
  if (allowedUtmParameters) {
    for (const [parameter, field] of campaignFields) {
      if (allowedUtmParameters.includes(parameter)) continue;
      if (visit) delete visit.snapshot[field];
      for (const snapshot of pending.values()) delete snapshot[field];
    }
  }
  if (visit?.snapshot.path !== path) closeAnalyticsVisit(false);
  if (!path) return;
  if (engagementEnabled !== options.trackEngagement) {
    accrueEngagement(false);
    engagementEnabled = options.trackEngagement;
    accrueEngagement(true);
  }
  if (visit || typeof crypto.randomUUID !== 'function') return;

  getVisitorId();
  const query = new URLSearchParams(location.search);
  const campaign: Partial<Snapshot> = {};
  for (const [parameter, field, limit] of campaignFields) {
    if (!allowedUtmParameters || allowedUtmParameters.includes(parameter)) {
      campaign[field] = campaignValue(query.get(parameter), limit);
    }
  }
  visit = {
    visibleSince: engagementEnabled && document.visibilityState === 'visible' ? performance.now() : null,
    engagementMs: 0,
    snapshot: {
      visitId: crypto.randomUUID(),
      path,
      locale,
      title: campaignValue(document.title, 200),
      referrerHost: firstTrackedVisit ? externalReferrerHost() : undefined,
      ...campaign,
      engagementMs: 0,
      kind: 'page_view',
    },
  };
  firstTrackedVisit = false;
  queueSnapshot('page_view');
  void flush();
}

export function closeAnalyticsVisit(keepalive: boolean) {
  if (!visit) return;
  accrueEngagement(false);
  queueSnapshot('exit');
  visit = null;
  void flush(keepalive);
}

export function analyticsHeartbeat() {
  if (visit && engagementEnabled && document.visibilityState === 'visible') {
    accrueEngagement(true);
    queueSnapshot('engagement');
  }
  void flush();
}

export function analyticsVisibilityChanged() {
  if (!visit || !engagementEnabled) return;
  const visible = document.visibilityState === 'visible';
  accrueEngagement(visible);
  if (!visible) {
    queueSnapshot('engagement');
    void flush(true);
  }
}

export function storefrontAnalyticsHeaders(): Record<string, string> {
  if (!consentGranted || !visitorId || !visit || analyticsPrivacySignal() ||
      visit.snapshot.path !== storefrontAnalyticsPath(location.pathname)) return {};
  return { 'X-Analytics-Visit': `${visitorId}:${visit.snapshot.visitId}` };
}
