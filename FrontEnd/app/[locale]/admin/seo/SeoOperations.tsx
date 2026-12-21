import { getTranslations } from 'next-intl/server';
import Link from 'next/link';
import { serverApiBaseUrl } from '@lib/api';
import { authHeaders, handleServerUnauthorized } from '@lib/server-auth';
import { readApiResult } from '@lib/apiError';

interface HistoryItem {
  id: string | number;
  batchId: string;
  url: string;
  createdAtUtc: string;
  completedAtUtc: string | null;
  status: string;
  httpStatusCode: number | null;
  errorMessage: string | null;
}
interface HistoryPage {
  items: HistoryItem[];
  totalCount: number;
  page: number;
  pageSize: number;
}
interface InventoryItem {
  id: number;
  titleFa: string;
  ageDays: number | null;
  issues: string[];
  isActive: boolean;
}
interface Snapshot {
  activeBlogs: number;
  activeProducts: number;
  activeCategories: number;
  activeBrands: number;
  weakMetaCount: number;
  staleBlogCount: number;
  refreshCandidates: InventoryItem[];
}
interface MetaItem {
  blogId: number;
  currentTitleFa: string;
  issues: string[];
}
interface LinkReport {
  blogTitleFa: string;
  existingInternalLinkCount: number;
  suggestions: { type: string; id: number; titleFa: string; path: string; score: number; reason: string }[];
}
interface HealthReport {
  checkedAtUtc: string;
  checks: { name: string; url: string; statusCode: number | null; elapsedMs: number; ok: boolean; error: string | null }[];
}

async function getReport<T>(path: string): Promise<{ data: T | null; forbidden?: boolean }> {
  const response = await fetch(`${serverApiBaseUrl}/SeoOps/${path}`, {
    headers: await authHeaders(), cache: 'no-store',
  }).catch(() => null);
  if (!response) return { data: null };
  if (response.status === 401) await handleServerUnauthorized();
  if (response.status === 403) return { data: null, forbidden: true };
  const result = await readApiResult<T>(response);
  return { data: response.ok && result?.isSuccess ? result.data : null };
}

export default async function SeoOperations({ locale, page, checkHealth, linkArticle }: {
  locale: string; page: number; checkHealth: boolean; linkArticle?: number;
}) {
  const t = await getTranslations('admin.seoOperations');
  const [inventory, audit, history, health, links] = await Promise.all([
    getReport<Snapshot>('snapshot?staleDays=90&take=10'),
    getReport<MetaItem[]>('meta-audit?take=10'),
    getReport<HistoryPage>(`indexnow-history?page=${page}&pageSize=20`),
    checkHealth ? getReport<HealthReport>('health') : Promise.resolve({ data: null }),
    linkArticle ? getReport<LinkReport>(`internal-links/${linkArticle}?take=8`) : Promise.resolve({ data: null }),
  ]);
  const snapshot = inventory.data;
  const records = history.data;
  const date = (value: string | null) => value ? new Intl.DateTimeFormat(locale, {
    dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Tehran',
  }).format(new Date(value)) : '—';
  const number = (value: number) => new Intl.NumberFormat(locale).format(value);
  const pageLink = (n: number) => `/${locale}/admin/seo?ByConfig=true&indexNowPage=${n}#indexnow-history`;
  const linksHref = (id: number) => `/${locale}/admin/seo?ByConfig=true&indexNowPage=${page}&linkArticle=${id}#seo-links`;
  const issueText = (issue: string) => t.has(`issues.${issue}`) ? t(`issues.${issue}`) : issue;
  const statusText = (status: string) => t.has(`statuses.${status}`) ? t(`statuses.${status}`) : status;
  return (
    <>
      <section className="admin-panel flex flex-col gap-4">
        <h2 className="font-semibold text-lg">{t('inventory')}</h2>
        {snapshot ? <div className="grid grid-cols-2 md:grid-cols-3 xl:grid-cols-6 gap-3">
          {(['activeBlogs', 'activeProducts', 'activeCategories', 'activeBrands', 'weakMetaCount', 'staleBlogCount'] as const).map(key => (
            <div className="admin-stat-card" key={key}>
              <span className="text-[var(--admin-text-muted)] text-sm">{t(key)}</span>
              <strong className="text-2xl">{number(snapshot[key])}</strong>
            </div>
          ))}
        </div> : <p role="status">{t('unavailable')}</p>}
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
          <div>
            <h3 className="font-medium mb-2">{t('metaAudit')}</h3>
            {audit.data ? audit.data.length ? <ul className="divide-y divide-[var(--admin-border)]">
              {audit.data.map(item => <li key={item.blogId} className="py-3">
                <Link className="font-medium underline" href={`/${locale}/admin/blogs/${item.blogId}`}>{item.currentTitleFa || `#${item.blogId}`}</Link>
                <p className="text-sm text-[var(--admin-text-muted)]">{item.issues.map(issueText).join(' · ')}</p>
              </li>)}
            </ul> : <p>{t('noIssues')}</p> : <p role="status">{t('unavailable')}</p>}
          </div>
          <div>
            <h3 className="font-medium mb-2">{t('refreshCandidates')}</h3>
            {snapshot ? snapshot.refreshCandidates.length ? <ul className="divide-y divide-[var(--admin-border)]">
              {snapshot.refreshCandidates.map(item => <li key={item.id} className="py-3">
                <Link className="font-medium underline" href={`/${locale}/admin/blogs/${item.id}`}>{item.titleFa || `#${item.id}`}</Link>
                {item.ageDays != null && <p className="text-sm text-[var(--admin-text-muted)]">{t('ageDays', { days: number(item.ageDays) })}</p>}
                <Link className="text-sm underline" href={linksHref(item.id)}>{t('suggestLinks')}</Link>
              </li>)}
            </ul> : <p>{t('noCandidates')}</p> : <p role="status">{t('unavailable')}</p>}
          </div>
        </div>
      </section>
      {linkArticle && <section id="seo-links" className="admin-panel flex flex-col gap-3 scroll-mt-6">
        <h2 className="font-semibold text-lg">{t('suggestLinks')}</h2>
        {links.data ? <>
          <Link className="font-medium underline" href={`/${locale}/admin/blogs/${linkArticle}`}>{links.data.blogTitleFa}</Link>
          <p className="text-sm text-[var(--admin-text-muted)]">{t('existingLinks', { count: number(links.data.existingInternalLinkCount) })}</p>
          <p className="text-sm text-[var(--admin-text-muted)]">{t('linksHint')}</p>
          {links.data.suggestions.length ? <ul className="divide-y divide-[var(--admin-border)]">
            {links.data.suggestions.map(item => <li className="py-3" key={`${item.type}-${item.id}`}>
              <strong>{item.titleFa}</strong><p dir="ltr" className="break-all text-start text-sm">{item.path}</p>
              <p className="text-sm text-[var(--admin-text-muted)]">{t('linkScore', { score: number(item.score) })}</p>
            </li>)}
          </ul> : <p>{t('noLinks')}</p>}
        </> : <p role="status">{t('unavailable')}</p>}
      </section>}
      <section id="seo-health" className="admin-panel flex flex-col gap-3 scroll-mt-6">
        <div className="flex flex-wrap gap-3 items-center justify-between">
          <div><h2 className="font-semibold text-lg">{t('health')}</h2><p className="text-sm text-[var(--admin-text-muted)]">{t('healthHint')}</p></div>
          <a className="admin-btn" href={`/${locale}/admin/seo?ByConfig=true&indexNowPage=${page}&checkHealth=true#seo-health`}>{t('runHealth')}</a>
        </div>
        {checkHealth && (health.data ? <>
          <p className="text-sm text-[var(--admin-text-muted)]">{t('checkedAt', { date: date(health.data.checkedAtUtc) })}</p>
          <div className="admin-table-scroll"><table className="admin-table">
            <thead><tr>{['url', 'status', 'httpStatus', 'duration', 'details'].map(k => <th scope="col" key={k}>{t(k)}</th>)}</tr></thead>
            <tbody>{health.data.checks.map(check => <tr key={check.name}>
              <td><span dir="ltr" className="break-all">{check.url}</span></td><td>{check.ok ? t('healthy') : t('unhealthy')}</td><td>{check.statusCode ?? '—'}</td><td>{number(check.elapsedMs)} ms</td><td>{check.error ?? '—'}</td>
            </tr>)}</tbody>
          </table></div>
        </> : <p role="status">{t('unavailable')}</p>)}
      </section>
      <section id="indexnow-history" className="admin-panel flex flex-col gap-3 scroll-mt-6">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div><h2 className="font-semibold text-lg">{t('history')}</h2><p className="text-[var(--admin-text-muted)] text-sm">{t('historyHint')}</p></div>
          <a className="admin-btn" href={pageLink(1)}>{t('latest')}</a>
        </div>
        {records ? <>
          <p className="text-[var(--admin-text-muted)] text-sm">{t('count', { count: number(records.totalCount) })}</p>
          {records.items.length ? <div className="admin-table-scroll"><table className="admin-table">
            <thead><tr>{['url', 'status', 'httpStatus', 'created', 'completed', 'details'].map(k => <th scope="col" key={k}>{t(k)}</th>)}</tr></thead>
            <tbody>{records.items.map(item => <tr key={item.id}>
              <td className="min-w-60"><span dir="ltr" className="block break-all">{item.url}</span></td>
              <td>{statusText(item.status)}</td><td>{item.httpStatusCode ?? '—'}</td>
              <td className="whitespace-nowrap">{date(item.createdAtUtc)}</td><td className="whitespace-nowrap">{date(item.completedAtUtc)}</td>
              <td><details><summary className="cursor-pointer">{t('details')}</summary><dl className="text-sm mt-2 space-y-2">
                <div><dt>{t('recordId')}</dt><dd dir="ltr" className="break-all">{item.id}</dd></div>
                <div><dt>{t('batchId')}</dt><dd dir="ltr" className="break-all">{item.batchId}</dd></div>
                <div><dt>{t('error')}</dt><dd className="break-all">{item.errorMessage || '—'}</dd></div>
              </dl></details></td>
            </tr>)}</tbody>
          </table></div> : <p>{t('emptyHistory')}</p>}
          <nav aria-label={t('history')} className="flex flex-wrap gap-3 items-center justify-between">
            {records.page > 1 ? <Link className="admin-btn" href={pageLink(records.page - 1)}>{t('previous')}</Link> : <span />}
            <span>{t('page', { current: number(records.page), total: number(Math.max(1, Math.ceil(records.totalCount / records.pageSize))) })}</span>
            {records.page * records.pageSize < records.totalCount ? <Link className="admin-btn" href={pageLink(records.page + 1)}>{t('next')}</Link> : <span />}
          </nav>
        </> : <p role="status">{t(history.forbidden ? 'forbidden' : 'unavailable')}</p>}
      </section>
    </>
  );
}
