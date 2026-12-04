import assert from 'node:assert/strict';
import { test } from 'node:test';

const options = { trackEngagement: true, consentGranted: true };
const productPath = '/en/products/item';
const waitForDelivery = () => new Promise(resolve => setImmediate(resolve));

let browserIndex = 0;

async function createBrowser(t, { fetchImpl, beaconAccepted = true } = {}) {
  const tracker = await import(`./storefrontAnalytics.ts?browser=${browserIndex++}`);
  const storage = new Map();
  const requests = [];
  const beacons = [];
  const clock = { now: 0 };
  const location = {
    origin: 'https://store.example',
    pathname: productPath,
    search: '',
  };
  const document = {
    title: 'Store',
    referrer: 'https://google.com/search?private=1',
    visibilityState: 'visible',
  };
  const navigator = {
    onLine: true,
    globalPrivacyControl: false,
    sendBeacon(url, data) {
      beacons.push({ url, data });
      return beaconAccepted;
    },
  };

  for (const [key, value] of Object.entries({
    localStorage: {
      getItem: key => storage.get(key) ?? null,
      setItem: (key, value) => storage.set(key, value),
      removeItem: key => storage.delete(key),
    },
    window: globalThis,
    location,
    document,
    navigator,
    performance: { now: () => clock.now },
    fetch: async (url, init) => {
      requests.push({ url, ...init, payload: JSON.parse(init.body) });
      return fetchImpl ? fetchImpl(requests.length) : { ok: true };
    },
  })) {
    const original = Object.getOwnPropertyDescriptor(globalThis, key);
    Object.defineProperty(globalThis, key, { value, configurable: true });
    t.after(() => {
      if (original) Object.defineProperty(globalThis, key, original);
      else Reflect.deleteProperty(globalThis, key);
    });
  }

  return { tracker, clock, document, location, navigator, storage, requests, beacons };
}

test('canonicalizes localized catalog paths and excludes protected and malformed routes', async t => {
  const { tracker } = await createBrowser(t);
  assert.equal(tracker.storefrontAnalyticsPath('/fa/products/کفش/'), '/fa/products/%DA%A9%D9%81%D8%B4');
  assert.equal(tracker.storefrontAnalyticsPath('/en'), '/en');
  for (const path of [
    '/fr/products/item', '/fa/admin/reports', '/en/register', '/en/payment',
    '/en/order', '/fa/products/%2e%2e', '/fa/blog/bad%3Fquery',
  ]) assert.equal(tracker.storefrontAnalyticsPath(path), null, path);
});

test('reuses a visit for repeated setup and query changes, then opens new localized and restored visits', async t => {
  const { tracker, requests, location } = await createBrowser(t);
  location.search = '?utm_source=google&utm_medium=cpc&utm_campaign=summer&email=private';
  tracker.openAnalyticsVisit(productPath, 'en', options);
  await waitForDelivery();

  location.search = '?utm_campaign=changed';
  tracker.openAnalyticsVisit(productPath, 'en', options);
  await waitForDelivery();
  assert.equal(requests.length, 1);
  const first = requests[0].payload.events[0];
  assert.equal(first.campaign, 'summer');
  assert.equal(first.source, 'google');
  assert.equal(first.medium, 'cpc');
  assert.equal(first.referrerHost, 'google.com');
  assert.equal(first.path, productPath);
  assert.ok(!requests[0].body.includes('private'));

  location.search = '';
  location.pathname = '/fa/products/item';
  tracker.openAnalyticsVisit(location.pathname, 'fa', options);
  await waitForDelivery();
  const afterNavigation = requests.flatMap(({ payload }) => payload.events);
  assert.ok(afterNavigation.some(event => event.kind === 'exit' && event.visitId === first.visitId));
  const second = afterNavigation.find(event => event.kind === 'page_view' && event.locale === 'fa');
  assert.ok(second);
  assert.notEqual(second.visitId, first.visitId);
  assert.equal(second.referrerHost, undefined);

  tracker.closeAnalyticsVisit(true);
  tracker.openAnalyticsVisit(location.pathname, 'fa', options);
  await waitForDelivery();
  const pageViews = requests.flatMap(({ payload }) => payload.events).filter(event => event.kind === 'page_view');
  assert.equal(new Set(pageViews.map(event => event.visitId)).size, 3);
  assert.equal(new Set(requests.map(({ payload }) => payload.visitorId)).size, 1);
});

test('sends cumulative visible time and preserves it in the final beacon', async t => {
  const { tracker, requests, beacons, document, clock, location } = await createBrowser(t);
  tracker.openAnalyticsVisit(productPath, 'en', options);
  await waitForDelivery();
  const visitId = requests[0].payload.events[0].visitId;

  clock.now = 3_000;
  document.visibilityState = 'hidden';
  location.search = '?private=1';
  tracker.analyticsVisibilityChanged();
  await waitForDelivery();
  assert.equal(beacons.length, 0);
  assert.equal(requests[1].keepalive, true);
  assert.equal(requests[1].referrerPolicy, 'no-referrer');
  assert.equal(requests[1].payload.events[0].engagementMs, 3_000);

  clock.now = 7_700;
  document.visibilityState = 'visible';
  tracker.analyticsVisibilityChanged();
  clock.now = 8_500;
  tracker.analyticsHeartbeat();
  await waitForDelivery();
  assert.equal(requests[2].payload.events[0].engagementMs, 3_800);
  assert.equal(requests[2].payload.events[0].visitId, visitId);

  location.search = '';
  tracker.closeAnalyticsVisit(true);
  assert.equal(beacons.length, 1);
  assert.equal(beacons[0].url, '/api/Analytics/events');
  const final = JSON.parse(await beacons[0].data.text()).events[0];
  assert.equal(final.kind, 'exit');
  assert.equal(final.engagementMs, 3_800);
  assert.equal(final.visitId, visitId);
});

test('applies the configured UTM allowlist to new visits and pending snapshots', async t => {
  const { tracker, requests, location, navigator } = await createBrowser(t);
  location.search =
    '?utm_source=search&utm_medium=cpc&utm_campaign=summer&utm_term=shoe&utm_content=banner&gclid=private';
  tracker.openAnalyticsVisit(productPath, 'en', {
    ...options,
    allowedUtmParameters: ['utm_source', 'utm_content', 'gclid'],
  });
  await waitForDelivery();
  const first = requests[0].payload.events[0];
  assert.equal(first.source, 'search');
  assert.equal(first.content, 'banner');
  for (const field of ['medium', 'campaign', 'term']) assert.ok(!(field in first));
  assert.ok(!requests[0].body.includes('private'));

  navigator.onLine = false;
  tracker.analyticsHeartbeat();
  tracker.openAnalyticsVisit(productPath, 'en', { ...options, allowedUtmParameters: [] });
  location.pathname = '/en/categories';
  tracker.openAnalyticsVisit(location.pathname, 'en', { ...options, allowedUtmParameters: [] });
  navigator.onLine = true;
  tracker.analyticsHeartbeat();
  await waitForDelivery();
  const restricted = requests.slice(1).flatMap(({ payload }) => payload.events);
  assert.ok(restricted.some(event => event.visitId === first.visitId && event.kind === 'exit'));
  assert.ok(restricted.some(event => event.path === '/en/categories'));
  for (const event of restricted) {
    for (const field of ['source', 'medium', 'campaign', 'term', 'content']) assert.ok(!(field in event));
  }

  location.pathname = '/en/blog';
  tracker.openAnalyticsVisit(location.pathname, 'en', options);
  await waitForDelivery();
  const legacy = requests.flatMap(({ payload }) => payload.events).find(event => event.path === '/en/blog');
  assert.equal(legacy?.source, 'search');
  assert.equal(legacy?.medium, 'cpc');
  assert.equal(legacy?.campaign, 'summer');
  assert.equal(legacy?.term, 'shoe');
  assert.equal(legacy?.content, 'banner');
});

test('retries a failed request and uses keepalive fetch when the beacon queue rejects', async t => {
  const { tracker, requests, beacons, clock } = await createBrowser(t, {
    fetchImpl: attempt => {
      if (attempt === 1) throw new TypeError('Network error');
      return { ok: true };
    },
    beaconAccepted: false,
  });
  tracker.openAnalyticsVisit(productPath, 'en', options);
  await waitForDelivery();
  clock.now = 9_000;
  tracker.analyticsHeartbeat();
  await waitForDelivery();

  assert.equal(requests.length, 2);
  const [first, retry] = requests.map(({ payload }) => payload.events[0]);
  assert.equal(retry.visitId, first.visitId);
  assert.equal(retry.engagementMs, 9_000);

  tracker.closeAnalyticsVisit(true);
  await waitForDelivery();
  assert.equal(beacons.length, 1);
  assert.equal(requests[2].keepalive, true);
  assert.equal(requests[2].payload.events[0].kind, 'exit');
});

test('includes conversion attribution only after explicit consent and removes the identifier on withdrawal', async t => {
  const { tracker, requests, storage } = await createBrowser(t);
  tracker.openAnalyticsVisit(productPath, 'en', { ...options, consentGranted: false });
  await waitForDelivery();
  assert.deepEqual(tracker.storefrontAnalyticsHeaders(), {});
  assert.equal(requests[0].payload.consentGranted, false);

  tracker.saveAnalyticsConsent('granted');
  tracker.openAnalyticsVisit(productPath, 'en', options);
  const { visitorId, events } = requests[0].payload;
  assert.deepEqual(tracker.storefrontAnalyticsHeaders(), { 'X-Analytics-Visit': `${visitorId}:${events[0].visitId}` });
  tracker.saveAnalyticsConsent('denied');
  assert.deepEqual(tracker.storefrontAnalyticsHeaders(), {});
  assert.equal(tracker.readAnalyticsConsent(), 'denied');
  assert.ok(!Array.from(storage.values()).includes(visitorId));
});

test('honors global privacy control even with explicit consent', async t => {
  const { tracker, requests, navigator, storage } = await createBrowser(t);
  navigator.globalPrivacyControl = true;
  tracker.openAnalyticsVisit(productPath, 'en', options);
  tracker.analyticsHeartbeat();
  await waitForDelivery();
  assert.equal(requests.length, 0);
  assert.equal(storage.size, 0);
});
