'use client';

import { useCallback, useEffect, useRef, useState, useSyncExternalStore } from 'react';

import { browserApiBaseUrl } from '@lib/api';
import { fetchWithAuth } from '@lib/client-auth';
import type { DataResponse, PagedResponse } from '@models/base';

export type AdminRecord = Record<string, unknown> & { id: string | number };

// Match the lg breakpoint used by the wide DataTable layout and paginator.
const desktopQuery = '(min-width: 1024px)';

function subscribeToViewport(callback: () => void) {
  const media = window.matchMedia(desktopQuery);
  media.addEventListener('change', callback);
  return () => media.removeEventListener('change', callback);
}

function isMobileViewport() {
  return !window.matchMedia(desktopQuery).matches;
}

export function useMobileLandingPages(initial: DataResponse<AdminRecord> | undefined, filter?: string) {
  const mobile = useSyncExternalStore(subscribeToViewport, isMobileViewport, () => false);
  const sentinel = useRef<HTMLDivElement>(null);
  const request = useRef<AbortController | null>(null);
  const [feed, setFeed] = useState<{
    initial: DataResponse<AdminRecord>;
    result: DataResponse<AdminRecord>;
  }>();
  const [loading, setLoading] = useState(false);
  const [failed, setFailed] = useState<DataResponse<AdminRecord>>();
  const result = mobile && feed && feed.initial === initial ? feed.result : initial;
  const hasMore = Boolean(mobile && result && result.pageNumber * result.pageSize < result.totalCount);
  const error = Boolean(initial && failed === initial);

  useEffect(() => {
    return () => request.current?.abort();
  }, [initial, filter, mobile]);

  const loadNext = useCallback(async () => {
    if (!initial || !result || !hasMore || request.current) return;

    const controller = new AbortController();
    request.current = controller;
    setLoading(true);
    setFailed(undefined);
    try {
      const nextPage = result.pageNumber + 1;
      const params = new URLSearchParams({ page: String(nextPage), pageSize: String(result.pageSize) });
      if (filter) params.set('q', filter);
      const response = await fetchWithAuth(`${browserApiBaseUrl}/landing?${params}`, {
        signal: controller.signal,
        cache: 'no-store',
      });
      if (!response.ok) throw new Error('Landing page request failed');
      const body: PagedResponse<AdminRecord> = await response.json();
      if (!body.isSuccess || body.data?.pageNumber !== nextPage || !Array.isArray(body.data.records)) {
        throw new Error('Invalid landing page response');
      }
      if (controller.signal.aborted) return;

      const seen = new Set(result.records.map((record) => record.id));
      setFeed({
        initial,
        result: {
          ...body.data,
          records: [...result.records, ...body.data.records.filter((record) => !seen.has(record.id))],
        },
      });
    } catch {
      if (!controller.signal.aborted) setFailed(initial);
    } finally {
      request.current = null;
      setLoading(false);
    }
  }, [filter, hasMore, initial, result]);

  useEffect(() => {
    const node = sentinel.current;
    if (!node || !hasMore || loading || error || typeof IntersectionObserver === 'undefined') return;
    const observer = new IntersectionObserver(([entry]) => {
      if (entry.isIntersecting) void loadNext();
    }, { rootMargin: '0px 0px 120px' });
    observer.observe(node);
    return () => observer.disconnect();
  }, [error, hasMore, loadNext, loading]);

  return { records: result?.records, sentinel, hasMore, loading, error, loadNext };
}
