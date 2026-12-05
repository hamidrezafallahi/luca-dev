'use client';

import { useEffect, useState, type FormEvent } from 'react';
import { useLocale, useTranslations } from 'next-intl';

import { browserApiBaseUrl } from '@lib/api';

type Metrics = {
  views: number;
  sessions: number;
  uniqueVisitors: number;
  uniqueViews: number;
  averageEngagementMs: number;
  averageSessionEngagementMs: number;
  engagedSessions: number;
  conversions: number;
  conversionRate: number;
  landingViews: number;
  exitViews: number;
};

type Row = {
  key: string;
  title?: string;
  path?: string;
  source?: string;
  medium?: string;
  locale?: string;
  pageType?: string;
  landingPath?: string;
  campaign?: string;
  metrics: Metrics;
};

type Report = {
  from: string;
  toExclusive: string;
  timeZone: string;
  totals: Metrics;
  previousTotals: Metrics;
  daily: { date: string; metrics: Metrics }[];
  rows: Row[];
  totalRows: number;
};

type Settings = {
  enabled: boolean;
  trackPageViews: boolean;
  trackEngagement: boolean;
  requireConsent: boolean;
  filterBots: boolean;
  sessionTimeoutMinutes: number;
  retentionDays: number;
  defaultRangeDays: number;
  reportingTimeZone: string;
  excludedPaths: string[];
  allowedUtmParameters?: string[];
  excludedReferrers?: string[];
  excludedNetworks?: string[];
};

const metrics = [
  'views', 'uniqueVisitors', 'sessions', 'uniqueViews', 'averageEngagementMs',
  'averageSessionEngagementMs', 'engagedSessions', 'conversions', 'conversionRate',
  'landingViews', 'exitViews',
] as const;

const tabs = ['page', 'source', 'campaign', 'conversion', 'settings'] as const;
type Tab = typeof tabs[number];

const settingsToggles = [
  'enabled', 'trackPageViews', 'trackEngagement', 'filterBots',
] as const;

const settingsNumbers = [
  { key: 'sessionTimeoutMinutes', min: 5, max: 120 },
  { key: 'retentionDays', min: 7, max: 730 },
  { key: 'defaultRangeDays', min: 1, max: 90 },
] as const;
const utmParameters = ['utm_source', 'utm_medium', 'utm_campaign', 'utm_term', 'utm_content'] as const;

const api = browserApiBaseUrl + '/Analytics';

async function request<T>(path: string, options?: RequestInit): Promise<T> {
  const response = await fetch(api + path, { cache: 'no-store', ...options });
  if (!response.ok) throw new Error(String(response.status));
  const envelope = await response.json();
  if (!envelope.isSuccess || envelope.data == null) throw new Error('Analytics request failed');
  return envelope.data;
}

function csvCell(raw: string | number) {
  const value = String(raw);
  const safe = /^[\s]*[=+@-]|^[\t\r\n]/.test(value) ? "'" + value : value;
  return '"' + safe.replaceAll('"', '""') + '"';
}

export default function AnalyticsDashboard() {
  const t = useTranslations('analytics');
  const locale = useLocale();
  const [tab, setTab] = useState<Tab>('page');
  const [filters, setFilters] = useState<Record<string, string>>({});
  const [page, setPage] = useState(1);
  const [report, setReport] = useState<Report>();
  const [settings, setSettings] = useState<Settings>();
  const [error, setError] = useState(false);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [saved, setSaved] = useState(false);
  const [revision, setRevision] = useState(0);
  const rowMetrics = tab === 'conversion' ? ['conversions'] as const : metrics;

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(false);

    async function load() {
      try {
        if (tab === 'settings') {
          const data = await request<Settings>('/settings', { signal: controller.signal });
          if (!controller.signal.aborted) setSettings(data);
        } else {
          const params = new URLSearchParams({ ...filters, groupBy: tab, page: String(page) });
          const data = await request<Report>('/report?' + params, { signal: controller.signal });
          if (!controller.signal.aborted) setReport(data);
        }
      } catch {
        if (!controller.signal.aborted) setError(true);
      } finally {
        if (!controller.signal.aborted) setLoading(false);
      }
    }

    void load();
    return () => controller.abort();
  }, [filters, page, revision, tab]);

  const number = new Intl.NumberFormat(locale, { maximumFractionDigits: 1 });
  const percent = new Intl.NumberFormat(locale, { style: 'percent', maximumFractionDigits: 1 });
  const seconds = new Intl.NumberFormat(locale, { style: 'unit', unit: 'second', maximumFractionDigits: 1 });
  const metricValue = (key: keyof Metrics, value: number) => {
    if (key === 'conversionRate') return percent.format(value);
    if (key.endsWith('Ms')) return seconds.format(value / 1000);
    return number.format(value);
  };

  function applyFilters(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const entries = Array.from(new FormData(event.currentTarget).entries());
    const next = Object.fromEntries(entries.filter(([, value]) => value !== '')) as Record<string, string>;
    if (next.to) {
      const end = new Date(next.to + 'T00:00:00Z');
      end.setUTCDate(end.getUTCDate() + 1);
      next.to = end.toISOString().slice(0, 10);
    }
    setFilters(next);
    setPage(1);
  }

  async function saveSettings(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!settings || saving) return;
    setSaving(true);
    setSaved(false);
    setError(false);
    const form = new FormData(event.currentTarget);
    const lines = (key: string) => String(form.get(key)).split(/\r?\n/).map(value => value.trim()).filter(Boolean);
    const payload = {
      ...Object.fromEntries(settingsToggles.map(key => [key, form.has(key)])),
      requireConsent: false,
      ...Object.fromEntries(settingsNumbers.map(({ key }) => [key, Number(form.get(key))])),
      reportingTimeZone: String(form.get('reportingTimeZone')).trim(),
      excludedPaths: lines('excludedPaths'),
      excludedReferrers: lines('excludedReferrers'),
      excludedNetworks: lines('excludedNetworks'),
      allowedUtmParameters: form.getAll('allowedUtmParameters').map(String),
    };
    try {
      setSettings(await request<Settings>('/settings', {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload),
      }));
      setSaved(true);
    } catch {
      setError(true);
    } finally {
      setSaving(false);
    }
  }

  function exportPage() {
    if (!report) return;
    const heading = [
      t('segment'), t('path'), t('source'), t('medium'), t('campaign'), t('landingPath'),
      ...rowMetrics.map(key => t(key)),
    ];
    const values = report.rows.map(row => [
      row.title ?? row.key, row.path ?? '', row.source ?? '', row.medium ?? '',
      row.campaign ?? '', row.landingPath ?? '', ...rowMetrics.map(key => row.metrics[key]),
    ]);
    const csv = [heading, ...values].map(row => row.map(csvCell).join(',')).join('\r\n');
    const url = URL.createObjectURL(new Blob(['\uFEFF', csv], { type: 'text/csv;charset=utf-8' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = 'analytics-' + tab + '-' + report.from + '.csv';
    link.click();
    window.setTimeout(() => URL.revokeObjectURL(url), 1000);
  }

  const pageCount = Math.max(1, Math.ceil((report?.totalRows ?? 0) / 25));
  const chartDays = report?.daily.slice(-31) ?? [];
  const peakViews = Math.max(1, ...chartDays.map(day => day.metrics.views));
  const peakEngagement = Math.max(1, ...chartDays.map(day => day.metrics.averageEngagementMs));
  const viewsPerPage = report?.totalRows ? report.totals.views / report.totalRows : 0;
  const opportunities = tab === 'page' && !filters.path && report ? report.rows.flatMap<{
    row: Row;
    label: 'reviewPage' | 'promotePage';
  }>(row => {
    if (!row.path || row.metrics.views === 0) return [];
    const engagement = row.metrics.averageEngagementMs;
    const typical = report.totals.averageEngagementMs;
    if (row.metrics.views >= viewsPerPage && engagement < typical)
      return [{ row, label: 'reviewPage' }];
    if (row.metrics.views < viewsPerPage && engagement > typical)
      return [{ row, label: 'promotePage' }];
    return [];
  }) : [];
  const defaultEnd = filters.to ? new Date(Date.parse(filters.to) - 86400000).toISOString().slice(0, 10) : '';
  const inputClass = 'border border-[var(--admin-border)] bg-[var(--admin-surface)] px-3 py-2 min-w-0';

  return (
    <div className="admin-page">
      <header className="admin-page-header">
        <div>
          <h1 className="admin-page-title">{t('title')}</h1>
          <p className="admin-page-subtitle">{t('description')}</p>
        </div>
      </header>
      <nav aria-label={t('title')} className="flex flex-wrap gap-2">
        {tabs.map(item => (
          <button key={item} type="button" className="admin-btn" aria-pressed={tab === item}
            onClick={() => { setTab(item); setPage(1); setSaved(false); }}>
            {t(item)}
          </button>
        ))}
      </nav>
      {loading && <p role="status" className="admin-panel p-4">{t('loading')}</p>}
      {error && <div role="alert" className="admin-panel flex flex-wrap items-center gap-3 p-4">
        <p>{t('error')}</p>
        <button type="button" className="admin-btn" onClick={() => setRevision(value => value + 1)}>
          {t('retry')}
        </button>
      </div>}

      {tab === 'settings' && settings && !loading && (
        <form onSubmit={saveSettings} className="admin-panel grid gap-4 p-4 sm:grid-cols-2">
          {settingsToggles.map(key => (
            <label key={key} className="flex items-center gap-3">
              <input type="checkbox" name={key} defaultChecked={settings[key]} />
              {t(key)}
            </label>
          ))}
          {settingsNumbers.map(({ key, min, max }) => (
            <label key={key} className="grid gap-1">
              {t(key)}
              <input className={inputClass} type="number" name={key} min={min} max={max}
                required defaultValue={settings[key]} />
            </label>
          ))}
          <label className="grid gap-1">
            {t('reportingTimeZone')}
            <input className={inputClass} name="reportingTimeZone" required
              defaultValue={settings.reportingTimeZone} dir="ltr" />
          </label>
          <label className="grid gap-1 sm:col-span-2">
            {t('excludedPaths')}
            <textarea className={inputClass} rows={4} name="excludedPaths"
              defaultValue={settings.excludedPaths.join('\n')} dir="ltr" />
          </label>
          <label className="grid gap-1">
            {t('excludedReferrers')}
            <textarea className={inputClass} rows={3} name="excludedReferrers"
              defaultValue={settings.excludedReferrers?.join('\n')} dir="ltr" />
          </label>
          <label className="grid gap-1">
            {t('excludedNetworks')}
            <textarea className={inputClass} rows={3} name="excludedNetworks"
              defaultValue={settings.excludedNetworks?.join('\n')} dir="ltr" />
          </label>
          <fieldset className="grid gap-2 sm:col-span-2">
            <legend>{t('allowedUtmParameters')}</legend>
            <div className="flex flex-wrap gap-3">
              {utmParameters.map(parameter => (
                <label key={parameter} className="flex items-center gap-2">
                  <input type="checkbox" name="allowedUtmParameters" value={parameter}
                    defaultChecked={settings.allowedUtmParameters?.includes(parameter) ?? true} />
                  <bdi>{parameter}</bdi>
                </label>
              ))}
            </div>
          </fieldset>
          <div className="flex flex-wrap items-center gap-3 sm:col-span-2">
            <button className="admin-btn" disabled={saving}>{t('save')}</button>
            {saved && <p role="status">{t('saved')}</p>}
          </div>
        </form>
      )}

      {tab !== 'settings' && (
        <>
          <form onSubmit={applyFilters} className="admin-panel grid gap-3 p-4 sm:grid-cols-2 lg:grid-cols-4">
            <label className="grid gap-1">{t('from')}
              <input className={inputClass} type="date" name="from" defaultValue={filters.from} />
            </label>
            <label className="grid gap-1">{t('through')}
              <input className={inputClass} type="date" name="to" defaultValue={defaultEnd} />
            </label>
            <label className="grid gap-1">{t('locale')}
              <select className={inputClass} name="locale" defaultValue={filters.locale ?? ''}>
                <option value="">{t('all')}</option>
                <option value="fa">فارسی</option><option value="en">English</option>
              </select>
            </label>
            <label className="grid gap-1">{t('source')}
              <select className={inputClass} name="source" defaultValue={filters.source ?? ''}>
                <option value="">{t('all')}</option>
                {['direct', 'organic', 'social', 'referral', 'paid', 'email', 'other'].map(channel => (
                  <option key={channel} value={channel}>{t(channel)}</option>
                ))}
              </select>
            </label>
            <label className="grid gap-1">{t('campaign')}
              <input className={inputClass} name="campaign" defaultValue={filters.campaign} maxLength={128} />
            </label>
            <label className="grid gap-1">{t('pageType')}
              <select className={inputClass} name="pageType" defaultValue={filters.pageType ?? ''}>
                <option value="">{t('all')}</option>
                {['home', 'products', 'blog', 'story', 'other'].map(type => (
                  <option key={type} value={type}>{t(type)}</option>
                ))}
              </select>
            </label>
            <label className="grid gap-1">{t('sort')}
              <select className={inputClass} name="sort" defaultValue={filters.sort ?? 'views'}>
                <option value="views">{t('views')}</option>
                <option value="sessions">{t('sessions')}</option>
                <option value="visitors">{t('uniqueVisitors')}</option>
                <option value="engagement">{t('averageEngagementMs')}</option>
                <option value="conversions">{t('conversions')}</option>
              </select>
            </label>
            <div className="flex items-end">
              <button className="admin-btn" disabled={loading}>{t('apply')}</button>
            </div>
            {filters.path && <input type="hidden" name="path" value={filters.path} />}
          </form>
          {filters.path && <div className="flex items-center gap-3">
            <bdi>{filters.path}</bdi>
            <button className="admin-btn" type="button" onClick={() => {
              setFilters(current => {
                const next = { ...current };
                delete next.path;
                return next;
              });
              setPage(1);
            }}>{t('clearPage')}</button>
          </div>}

          {report && !loading && !error && (
            <>
              <p className="text-[var(--admin-text-muted)]"><bdi>{report.from} – {report.toExclusive} · {report.timeZone}</bdi> {t('exclusiveEnd')}</p>
              <section className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
                {metrics.map(key => (
                  <div key={key} className="admin-stat-card">
                    <h2>{t(key)}</h2>
                    <strong className="text-2xl">{metricValue(key, report.totals[key])}</strong>
                    <p className="text-sm text-[var(--admin-text-muted)]">
                      {t('previous')} {metricValue(key, report.previousTotals[key])}
                    </p>
                  </div>
                ))}
              </section>
              <section className="admin-panel grid gap-3 p-4">
                <h2 className="font-semibold">{t('trend')}</h2>
                <p className="text-sm text-[var(--admin-text-muted)]">{t('engagementHint')}</p>
                <div aria-hidden="true" className="flex h-28 items-end gap-1" dir="ltr">
                  {chartDays.map(day => (
                    <div key={day.date} className="min-w-0 flex-1 bg-[var(--primary-color)]"
                      style={{ height: (day.metrics.views / peakViews) * 100 + '%' }} />
                  ))}
                </div>
                <h3>{t('engagementTrend')}</h3>
                <div aria-hidden="true" className="flex h-20 items-end gap-1" dir="ltr">
                  {chartDays.map(day => (
                    <div key={day.date} className="min-w-0 flex-1 bg-[var(--secondary-color)]"
                      style={{ height: (day.metrics.averageEngagementMs / peakEngagement) * 100 + '%' }} />
                  ))}
                </div>
                <details>
                  <summary>{t('dailyValues')}</summary>
                  <ul className="mt-2 grid gap-1">
                    {report.daily.map(day => (
                      <li key={day.date}><bdi>{day.date}</bdi> · {number.format(day.metrics.views)} {t('views')}
                        {' · '}{number.format(day.metrics.uniqueVisitors)} {t('uniqueVisitors')}
                        {' · '}{metricValue('averageEngagementMs', day.metrics.averageEngagementMs)}</li>
                    ))}
                  </ul>
                </details>
              </section>
              {opportunities.length > 0 && (
                <section className="admin-panel grid gap-3 p-4">
                  <h2 className="font-semibold">{t('seoSignals')}</h2>
                  <p className="text-sm text-[var(--admin-text-muted)]">{t('seoDescription')}</p>
                  <ul className="grid gap-2">
                    {opportunities.slice(0, 5).map(({ row, label }) => (
                      <li key={row.key}>
                        <button type="button" className="text-start underline" onClick={() => {
                          if (row.path) setFilters(current => ({ ...current, path: row.path! }));
                          setPage(1);
                        }}>{row.title || row.path}</button>
                        {' · '}{t(label)}
                      </li>
                    ))}
                  </ul>
                </section>
              )}
              <section className="admin-panel grid gap-3 p-4">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <h2 className="font-semibold">{t(tab)}</h2>
                  <button type="button" className="admin-btn" onClick={exportPage}
                    disabled={report.rows.length === 0}>{t('export')}</button>
                </div>
                {report.rows.length === 0 ? <p>{t('empty')}</p> : (
                  <div className="overflow-x-auto">
                    <table className="w-full text-start">
                      <thead><tr className="border-b border-[var(--admin-border)]">
                        {[t('segment'), ...rowMetrics.map(key => t(key))].map(label => (
                          <th key={label} scope="col" className="whitespace-nowrap px-3 py-2 text-start">{label}</th>
                        ))}
                      </tr></thead>
                      <tbody>{report.rows.map(row => (
                        <tr key={row.key} className="border-b border-[var(--admin-border)]">
                          <th scope="row" className="px-3 py-2 text-start">
                            {tab === 'page' && row.path ? (
                              <button type="button" className="text-start underline" onClick={() => {
                                setFilters(current => ({ ...current, path: row.path! }));
                                setPage(1);
                              }}>{row.title || row.path}</button>
                            ) : tab === 'source' && ['direct', 'organic', 'social', 'referral', 'paid', 'email', 'other'].includes(row.key)
                              ? t(row.key)
                              : tab === 'conversion' && (row.title === 'purchase' || row.title === 'lead_submit')
                                ? t(row.title)
                                : row.title || row.path || t('unattributed')}
                            {row.path && <div className="font-normal"><bdi>{row.path}</bdi></div>}
                            {(row.source || row.medium) && <div className="font-normal"><bdi>{[row.source, row.medium].filter(Boolean).join(' / ')}</bdi></div>}
                            {tab === 'conversion' && row.campaign && <div className="font-normal">{t('campaign')} <bdi>{row.campaign}</bdi></div>}
                            {row.landingPath && <div className="font-normal">{t('landingPath')} <bdi>{row.landingPath}</bdi></div>}
                            {row.pageType && <div className="font-normal">{t(row.pageType)}</div>}
                          </th>
                          {rowMetrics.map(key => <td key={key} className="whitespace-nowrap px-3 py-2">
                            {metricValue(key, row.metrics[key])}
                          </td>)}
                        </tr>
                      ))}</tbody>
                    </table>
                  </div>
                )}
                <div className="flex flex-wrap items-center gap-3">
                  <button className="admin-btn" type="button" disabled={page <= 1}
                    onClick={() => setPage(value => value - 1)}>{t('back')}</button>
                  <span>{number.format(page)} / {number.format(pageCount)}</span>
                  <button className="admin-btn" type="button" disabled={page >= pageCount}
                    onClick={() => setPage(value => value + 1)}>{t('next')}</button>
                </div>
              </section>
            </>
          )}
        </>
      )}
    </div>
  );
}
