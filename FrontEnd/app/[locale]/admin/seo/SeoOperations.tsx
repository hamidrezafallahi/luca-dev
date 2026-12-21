import { getTranslations } from 'next-intl/server';
import Link from 'next/link';
import { serverApiBaseUrl } from '@lib/api';
import { authHeaders, handleServerUnauthorized } from '@lib/server-auth';
import { readApiResult } from '@lib/apiError';

interface HistoryItem {
  batchId: string;
  urls: { id: number; url: string }[];
  createdAtUtc: string;
  completedAtUtc: string | null;
  status: string;
  httpStatusCode: number | null;
  errorMessage: string | null;
  jobId: string | null;
  attemptNumber: number | null;
  endpoint: string | null;
  durationMilliseconds: number | null;
}
interface HistoryPage {
  items: (HistoryItem | (Omit<HistoryItem, 'urls' | 'jobId' | 'attemptNumber' | 'endpoint' | 'durationMilliseconds'> & {
    id: number;
    url: string;
  }))[];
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
  const legacyHistory = records?.items.some(item => !('urls' in item)) ?? false;
  const date = (value: string | null) => value ? new Intl.DateTimeFormat(locale, {
    dateStyle: 'medium', timeStyle: 'medium', timeZone: 'Asia/Tehran',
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
          <div><h2 className="font-semibold text-lg">{t('history')}</h2><p className="text-[var(--admin-text-muted)] text-sm">{t(legacyHistory ? 'legacyHistoryHint' : 'historyHint')}</p></div>
          <div className="flex flex-wrap gap-2">
            <a className="admin-btn" href={pageLink(records?.page ?? page)}>{t('refreshHistory')}</a>
            {(records?.page ?? page) > 1 && <Link className="admin-btn" href={pageLink(1)}>{t('latest')}</Link>}
          </div>
        </div>
        {records ? <>
          <p className="text-[var(--admin-text-muted)] text-sm">{t(legacyHistory ? 'legacyCount' : 'count', { count: number(records.totalCount) })}</p>
          {records.items.length ? <div className="grid gap-4">
            {records.items.map(record => {
              const item: HistoryItem = 'urls' in record ? record : {
                ...record,
                urls: [{ id: record.id, url: record.url }],
                jobId: null,
                attemptNumber: null,
                endpoint: null,
                durationMilliseconds: record.completedAtUtc
                  ? Math.max(0, Date.parse(record.completedAtUtc) - Date.parse(record.createdAtUtc)) : null,
              };
              return <article key={'urls' in record ? record.batchId : record.id} className="admin-stat-card flex min-w-0 flex-col gap-4 p-4">
              <header className="flex flex-wrap items-center justify-between gap-2 border-b border-[var(--admin-border)] pb-3">
                <strong className={item.status === 'Accepted' ? 'text-[var(--success-color)]' : item.status === 'Pending' || item.status === 'RetryableFailure' ? 'text-[var(--warning-color)]' : 'text-[var(--error-color)]'}>{statusText(item.status)}</strong>
                <time dateTime={item.createdAtUtc} className="text-sm text-[var(--admin-text-muted)]">{date(item.createdAtUtc)}</time>
              </header>
              <div className="min-w-0">
                <h3 className="font-medium text-sm mb-2">{t('submittedUrls', { count: number(item.urls.length) })}</h3>
                <ul className="grid gap-2">
                  {item.urls.map(({ id, url }) => <li key={id} className="min-w-0 border border-[var(--admin-border)] bg-[var(--admin-surface-muted)] p-3">
                    <span dir="ltr" className="block break-all text-start text-sm">{url}</span>
                    <span className="mt-1 block text-xs text-[var(--admin-text-muted)]">{t('recordId')}: <bdi>{number(id)}</bdi></span>
                  </li>)}
                </ul>
              </div>
              <dl className="grid gap-3 text-sm grid-cols-1 sm:grid-cols-2 xl:grid-cols-3">
                <div><dt className="text-[var(--admin-text-muted)]">{t('attemptNumber')}</dt><dd className="mt-1 font-medium">{item.attemptNumber == null ? t('unknown') : number(item.attemptNumber)}</dd></div>
                <div><dt className="text-[var(--admin-text-muted)]">{t('httpStatus')}</dt><dd className="mt-1 font-medium"><bdi>{item.httpStatusCode ?? '—'}</bdi></dd></div>
                <div><dt className="text-[var(--admin-text-muted)]">{t('attemptedAt')}</dt><dd className="mt-1 font-medium">{date(item.createdAtUtc)}</dd></div>
                <div><dt className="text-[var(--admin-text-muted)]">{t('completed')}</dt><dd className="mt-1 font-medium">{date(item.completedAtUtc)}</dd></div>
                <div><dt className="text-[var(--admin-text-muted)]">{t('elapsedTime')}</dt><dd className="mt-1 font-medium"><bdi>{item.durationMilliseconds == null ? '—' : t('milliseconds', { count: number(item.durationMilliseconds) })}</bdi></dd></div>
                <div><dt className="text-[var(--admin-text-muted)]">{t('error')}</dt><dd className="mt-1 break-words font-medium">{item.errorMessage || '—'}</dd></div>
                <div className="min-w-0 sm:col-span-2 xl:col-span-3"><dt className="text-[var(--admin-text-muted)]">{t('batchId')}</dt><dd dir="ltr" className="mt-1 break-all text-start">{item.batchId}</dd></div>
                <div className="min-w-0"><dt className="text-[var(--admin-text-muted)]">{t('jobId')}</dt><dd dir="ltr" className="mt-1 break-all text-start">{item.jobId || '—'}</dd></div>
                <div className="min-w-0 sm:col-span-2"><dt className="text-[var(--admin-text-muted)]">{t('endpoint')}</dt><dd dir="ltr" className="mt-1 break-all text-start">{item.endpoint || '—'}</dd></div>
              </dl>
            </article>;
            })}
          </div> : <p>{t('emptyHistory')}</p>}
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
