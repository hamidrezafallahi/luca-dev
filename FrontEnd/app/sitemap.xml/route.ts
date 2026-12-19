import {
  serverApiBaseUrl,
  siteBaseUrl,
} from '@lib/api';
import {
  absoluteUrl,
  DEFAULT_LOCALE,
  LOCALES,
} from '@lib/seo';
import { toMediaUrl } from '@utils/toMediaUrl';

// Must be rendered per request: the backend is unreachable during `next build`,
// so a prerendered sitemap would be frozen with only the static paths.
export const dynamic = 'force-dynamic';

type ChangeFreq =
  | 'always'
  | 'hourly'
  | 'daily'
  | 'weekly'
  | 'monthly'
  | 'yearly'
  | 'never';

type SitemapRecord = {
  key: string;
  lastmod?: string;
  images?: string[];
};

type SitemapEntry = {
  path: string;
  priority: number;
  changeFrequency: ChangeFreq;
};

type FetchResult = {
  ok: boolean;
  records: SitemapRecord[];
};

const FETCH_TIMEOUT_MS = 2500;

function xmlEscape(value: string): string {
  return value
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&apos;');
}

// The API serializes .NET DateTimes without a timezone (e.g.
// "2026-10-21T09:20:28.661977"), which W3C Datetime / Google reject.
// Backend timestamps are UTC, so treat zone-less values as UTC.
function toW3cDate(value?: string | null): string | undefined {
  if (!value) return undefined;
  const trimmed = value.trim();
  const hasZone = /(Z|[+-]\d{2}:?\d{2})$/i.test(trimmed);
  const date = new Date(hasZone || !trimmed.includes('T') ? trimmed : `${trimmed}Z`);
  if (Number.isNaN(date.getTime()) || date.getUTCFullYear() < 2000) return undefined;
  return date.toISOString().replace(/\.\d{3}Z$/, 'Z');
}

function toAbsoluteImage(url?: string | null) {
  if (!url) return '';
  if (url.startsWith('http://') || url.startsWith('https://')) return url;
  const mediaPath = toMediaUrl(url);
  return mediaPath ? `${siteBaseUrl}${mediaPath}` : '';
}

function extractRecords(payload: unknown): SitemapRecord[] {
  if (!payload) return [];

  const list = Array.isArray(payload)
    ? payload
    : Array.isArray((payload as { records?: unknown[] }).records)
      ? (payload as { records: unknown[] }).records
      : Array.isArray((payload as { data?: unknown[] }).data)
        ? (payload as { data: unknown[] }).data
        : [];

  return list
    .map((item) => {
      if (typeof item === 'string' || typeof item === 'number') {
        return { key: String(item) };
      }
      if (!item || typeof item !== 'object') return { key: '' };
      const record = item as {
        slug?: string | number | null;
        id?: string | number | null;
        name?: string | null;
        updatedAt?: string | null;
        UpdatedAt?: string | null;
        imageUrls?: string[] | null;
        ImageUrls?: string[] | null;
        isActive?: boolean | null;
        IsActive?: boolean | null;
        isDeleted?: boolean | null;
        IsDeleted?: boolean | null;
      };
      if (record.isActive === false || record.IsActive === false) return { key: '' };
      if (record.isDeleted === true || record.IsDeleted === true) return { key: '' };
      const key = String(record.slug ?? record.id ?? record.name ?? '').trim();
      const images = (record.imageUrls || record.ImageUrls || [])
        .map((img) => toAbsoluteImage(img))
        .filter(Boolean);
      return {
        key,
        lastmod: toW3cDate(record.updatedAt ?? record.UpdatedAt),
        images,
      };
    })
    .filter((item) => Boolean(item.key));
}

async function fetchRecords(endpoint: string): Promise<FetchResult> {
  try {
    const res = await fetch(`${serverApiBaseUrl}/${endpoint}`, {
      cache: 'no-store',
      signal: AbortSignal.timeout(FETCH_TIMEOUT_MS),
    });

    if (!res.ok) return { ok: false, records: [] };

    const json = await res.json();
    return { ok: true, records: extractRecords(json?.data ?? json) };
  } catch {
    return { ok: false, records: [] };
  }
}

async function fetchRecordsWithFallback(primary: string, fallback: string): Promise<FetchResult> {
  const primaryResult = await fetchRecords(primary);
  if (primaryResult.ok && primaryResult.records.length > 0) return primaryResult;
  const fallbackResult = await fetchRecords(fallback);
  if (fallbackResult.ok) return fallbackResult;
  return primaryResult.ok ? primaryResult : fallbackResult;
}

function buildUrlXml(
  path: string,
  priority: number,
  changeFrequency: ChangeFreq,
  lastmod?: string,
  images: string[] = [],
) {
  const links = LOCALES.map(
    (locale) =>
      `    <xhtml:link rel="alternate" hreflang="${locale}" href="${xmlEscape(absoluteUrl(locale, path))}" />`,
  ).join('\n');

  const imageXml = images
    .slice(0, 10)
    .map(
      (img) => `  <image:image>
    <image:loc>${xmlEscape(img)}</image:loc>
  </image:image>`,
    )
    .join('\n');

  const lastmodXml = lastmod ? `  <lastmod>${xmlEscape(lastmod)}</lastmod>\n` : '';

  return LOCALES.map((locale) => {
    const loc = absoluteUrl(locale, path);
    return `<url>
  <loc>${xmlEscape(loc)}</loc>
${links}
    <xhtml:link rel="alternate" hreflang="x-default" href="${xmlEscape(absoluteUrl(DEFAULT_LOCALE, path))}" />
${lastmodXml}  <changefreq>${changeFrequency}</changefreq>
  <priority>${priority.toFixed(1)}</priority>
${imageXml}
</url>`;
  }).join('\n');
}

export async function GET() {
  const [products, blogs, brands, categories, tags, discounts] =
    await Promise.all([
      fetchRecords('products/getslugs'),
      fetchRecords('blogs/getslugs'),
      fetchRecordsWithFallback('brands/getslugs', 'brands/getids'),
      fetchRecordsWithFallback('categories/getslugs', 'categories/getids'),
      fetchRecordsWithFallback('tags/getslugs', 'tags/getids'),
      fetchRecordsWithFallback('discounts/getslugs', 'discounts/active'),
    ]);

  const sources = [products, blogs, brands, categories, tags, discounts];
  const anyFailed = sources.some((source) => !source.ok);
  const allFailed = sources.every((source) => !source.ok);

  const staticPaths: SitemapEntry[] = [
    { path: '', priority: 1.0, changeFrequency: 'weekly' },
    { path: 'products', priority: 0.9, changeFrequency: 'daily' },
    { path: 'price-list', priority: 0.8, changeFrequency: 'daily' },
    { path: 'developers/mcp', priority: 0.4, changeFrequency: 'monthly' },
    { path: 'blog', priority: 0.9, changeFrequency: 'weekly' },
    { path: 'brands', priority: 0.8, changeFrequency: 'weekly' },
    { path: 'categories', priority: 0.8, changeFrequency: 'weekly' },
    { path: 'tags', priority: 0.7, changeFrequency: 'weekly' },
    { path: 'discounts', priority: 0.8, changeFrequency: 'daily' },
    { path: 'faq', priority: 0.6, changeFrequency: 'weekly' },
    { path: 'cooperation', priority: 0.5, changeFrequency: 'monthly' },
    { path: 'story', priority: 0.5, changeFrequency: 'monthly' },
  ];

  const chunks = [
    ...staticPaths.map((item) =>
      buildUrlXml(item.path, item.priority, item.changeFrequency),
    ),
    ...products.records.map((item) =>
      buildUrlXml(
        `products/${item.key}`,
        0.7,
        'weekly',
        item.lastmod,
        item.images,
      ),
    ),
    ...blogs.records.map((item) =>
      buildUrlXml(
        `blog/${item.key}`,
        0.6,
        'monthly',
        item.lastmod,
        item.images,
      ),
    ),
    ...brands.records.map((item) =>
      buildUrlXml(
        `brands/${item.key}`,
        0.6,
        'monthly',
        item.lastmod,
        item.images,
      ),
    ),
    ...categories.records.map((item) =>
      buildUrlXml(
        `categories/${item.key}`,
        0.6,
        'monthly',
        item.lastmod,
        item.images,
      ),
    ),
    ...tags.records.map((item) =>
      buildUrlXml(
        `tags/${item.key}`,
        0.5,
        'monthly',
        item.lastmod,
      ),
    ),
    ...discounts.records.map((item) =>
      buildUrlXml(
        `discounts/${item.key}`,
        0.6,
        'weekly',
        item.lastmod,
      ),
    ),
  ];

  const xml = `<?xml version="1.0" encoding="UTF-8"?>
<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml" xmlns:image="http://www.google.com/schemas/sitemap-image/1.1">
${chunks.join('\n')}
</urlset>`;

  if (allFailed) {
    return new Response('Sitemap temporarily unavailable.', {
      status: 503,
      headers: {
        'Content-Type': 'text/plain; charset=utf-8',
        'Cache-Control': 'no-store',
        'Retry-After': '60',
      },
    });
  }

  return new Response(xml, {
    status: 200,
    headers: {
      'Content-Type': 'application/xml; charset=utf-8',
      'Cache-Control': anyFailed
        ? 'no-store'
        : 'public, s-maxage=60, stale-while-revalidate=300',
    },
  });
}
