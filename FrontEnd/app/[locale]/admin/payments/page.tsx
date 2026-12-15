'use client';

import { useEffect, useState } from 'react';

import {
  ApiRequestError,
  describeStatus,
  describeThrown,
  readApiResult,
} from '@lib/apiError';
import { fetchWithAuth } from '@lib/client-auth';
import PaymentProviderSettings from './providerSettings';

type Payment = {
  id: number;
  orderId: number;
  amount: number;
  status: string | number;
  paymentDate: string;
  transactionId?: string | null;
  providerCode?: string | null;
  providerEnvironment?: string | null;
  providerPaymentId?: string | null;
  externalOrderId?: string | null;
  actualPayableAmount?: number | null;
  providerFee?: number | null;
  feePayer?: string | null;
  reconciliationState?: number | null;
  confirmationSource?: string | null;
  providerExpiresAt?: string | null;
  lastReconciledAt?: string | null;
};

type PaymentsResponse = {
  isSuccess?: boolean;
  error?: string | null;
  data?: {
    records?: Payment[];
    totalCount?: number;
  };
};

const pageSize = 10;
const statusStyleMap: Record<string, string> = {
  success: 'luca-badge-solid',
  failed: '',
  pending: 'luca-badge-mute',
  cancelled: 'luca-badge-mute',
};

const statusLabelMap: Record<string, string> = {
  success: 'موفق',
  failed: 'ناموفق',
  pending: 'در انتظار',
  cancelled: 'لغو شده',
  unknown: 'نامعلوم / در انتظار تطبیق',
};

function normalizeStatus(status: string | number) {
  if (typeof status === 'number') {
    return ({ 1: 'pending', 2: 'success', 3: 'failed', 4: 'cancelled', 5: 'unknown' } as Record<number, string>)[status] ?? 'unknown';
  }
  return status.toLowerCase();
}

function formatDate(value: string) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  return new Intl.DateTimeFormat('fa-IR-u-ca-persian', {
    dateStyle: 'medium',
    timeZone: 'Asia/Tehran',
  }).format(date);
}

export default function AdminPaymentsPage() {
  const [payments, setPayments] = useState<Payment[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState('all');
  const [providerFilter, setProviderFilter] = useState('all');
  const [currentPage, setCurrentPage] = useState(1);
  const [refresh, setRefresh] = useState(0);

  useEffect(() => {
    const controller = new AbortController();

    async function loadPayments() {
      setIsLoading(true);
      setError(null);
      try {
        const params = new URLSearchParams({ page: String(currentPage), pageSize: String(pageSize) });
        const search = query.trim();
        if (search) {
          if (/^[1-9][0-9]{0,9}$/.test(search) && Number(search) <= 2147483647) params.set('orderId', search);
          else params.set('q', search);
        }
        if (providerFilter !== 'all') params.set('providerCode', providerFilter);
        if (statusFilter === 'review') params.set('reviewOnly', 'true');
        else if (statusFilter !== 'all') params.set('status', statusFilter);
        const response = await fetchWithAuth('/auth/bff/admin/payments?' + params, {
          cache: 'no-store',
          signal: controller.signal,
        });
        const payload = await readApiResult<PaymentsResponse['data']>(response);
        if (!payload.isSuccess) {
          throw new ApiRequestError(payload.error ?? describeStatus(response.status));
        }
        setPayments(payload.data?.records ?? []);
        setTotalCount(payload.data?.totalCount ?? payload.data?.records?.length ?? 0);
      } catch (loadError) {
        if (!controller.signal.aborted) {
          setError(describeThrown(loadError));
        }
      } finally {
        if (!controller.signal.aborted) setIsLoading(false);
      }
    }

    void loadPayments();
    return () => controller.abort();
  }, [currentPage, query, statusFilter, providerFilter, refresh]);

  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize));
  const safePage = Math.min(currentPage, totalPages);
  const paginatedPayments = payments;

  const formatAmount = (amount: number) =>
    new Intl.NumberFormat('fa-IR').format(amount) + ' تومان';

  return (
    <div className="admin-page">
      <div className="flex flex-col gap-3 md:flex-row md:items-center md:justify-between">
        <div>
          <h1 className="admin-page-title">لیست تراکنش‌های پرداخت</h1>
          <p className="admin-page-subtitle">نمایش وضعیت پرداخت‌ها و تاریخ انجام تراکنش‌ها</p>
        </div>
        <span className="luca-badge luca-badge-mute">
          {totalCount} تراکنش
        </span>
      </div>

      <PaymentProviderSettings />
      <div>
        <div className="grid gap-3 md:grid-cols-4">
          <input
            value={query}
            onChange={(e) => {
              setQuery(e.target.value);
              setCurrentPage(1);
            }}
            placeholder="شناسه سفارش یا شناسه تراکنش"
            className="!h-11 text-sm luca-input"
          />

          <select
            value={statusFilter}
            onChange={(e) => {
              setStatusFilter(e.target.value);
              setCurrentPage(1);
            }}
            className="!h-11 text-sm luca-input"
          >
            <option value="all">همه وضعیت‌ها</option>
            <option value="2">موفق</option>
            <option value="1">در انتظار</option>
            <option value="3">ناموفق</option>
            <option value="4">لغو شده</option>
            <option value="5">نامعلوم</option>
            <option value="review">نیازمند بررسی</option>
          </select>

          <select className="!h-11 text-sm luca-input" value={providerFilter} onChange={event => {
            setProviderFilter(event.target.value); setCurrentPage(1);
          }}>
            <option value="all">همه ارائه‌دهندگان</option>
            <option value="Kartik">Kartik</option>
          </select>
          <div className="flex items-center justify-end text-sm text-slate-500">
            صفحه {safePage} از {totalPages}
            <button type="button" className="admin-btn ms-2" onClick={() => setRefresh(x => x + 1)}>به‌روزرسانی</button>
          </div>
        </div>
      </div>

      <div className="border luca-line">
        <div className="overflow-x-auto">
          <table className="admin-table">
            <thead>
              <tr>
                <th className="px-4 py-3">ID</th>
                <th className="px-4 py-3">سفارش</th>
                <th className="px-4 py-3">مبلغ</th>
                <th className="px-4 py-3">ارائه‌دهنده / تطبیق</th>
                <th className="px-4 py-3">وضعیت</th>
                <th className="px-4 py-3">تاریخ</th>
                <th className="px-4 py-3">شناسه تراکنش</th>
              </tr>
            </thead>
            <tbody>
              {isLoading ? (
                <tr>
                  <td colSpan={7} className="px-4 py-8 text-center text-slate-500">در حال دریافت پرداخت‌ها...</td>
                </tr>
              ) : error ? (
                <tr>
                  <td colSpan={7} className="px-4 py-8 text-center text-error">{error}</td>
                </tr>
              ) : paginatedPayments.length === 0 ? (
                <tr>
                  <td colSpan={7} className="px-4 py-8 text-center text-slate-500">
                    رکوردی پیدا نشد.
                  </td>
                </tr>
              ) : (
                paginatedPayments.map((payment) => (
                  <tr key={payment.id}>
                    <td className="px-4 py-3 font-medium">#{payment.id}</td>
                    <td className="px-4 py-3">#{payment.orderId}</td>
                    <td className="px-4 py-3">
                      {formatAmount(payment.amount)}
                      {payment.actualPayableAmount != null && <div className="text-xs text-mute">واریزی: {formatAmount(payment.actualPayableAmount)}</div>}
                      {payment.providerFee != null && <div className="text-xs text-mute">کارمزد: {formatAmount(payment.providerFee)} ({payment.feePayer === 'customer' ? 'مشتری' : 'فروشگاه'})</div>}
                    </td>
                    <td className="px-4 py-3 text-sm">
                      <div>{payment.providerCode ?? 'قدیمی'} {payment.providerEnvironment && '(' + payment.providerEnvironment + ')'}</div>
                      <div className="text-xs">{({ 1: 'در انتظار ارسال', 2: 'در انتظار تأیید', 3: 'نیازمند بررسی', 4: 'تسویه شده', 5: 'ارسال ثبت شده', 6: 'رزرو آزاد شده', 7: 'واریز دیرهنگام' } as Record<number, string>)[payment.reconciliationState ?? 0] ?? '—'}</div>
                      {payment.confirmationSource && <div className="text-xs">{payment.confirmationSource}</div>}
                      {payment.providerExpiresAt && <div className="text-xs">انقضا: {formatDate(payment.providerExpiresAt)}</div>}
                      {payment.lastReconciledAt && <div className="text-xs">آخرین بررسی: {formatDate(payment.lastReconciledAt)}</div>}
                    </td>
                    <td className="px-4 py-3">
                      <span
                          className={`luca-badge ${statusStyleMap[normalizeStatus(payment.status)] ?? 'luca-badge-mute'}`}
                      >
                        {statusLabelMap[normalizeStatus(payment.status)] ?? payment.status}
                      </span>
                    </td>
                    <td className="px-4 py-3">{formatDate(payment.paymentDate)}</td>
                    <td className="px-4 py-3 font-mono text-xs">{payment.providerPaymentId || payment.transactionId || 'بدون شناسه'}{payment.externalOrderId && <div className="text-xs break-all">{payment.externalOrderId}</div>}</td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>

        <div className="flex justify-between items-center px-4 py-3 border-t luca-line">
          <button
            type="button"
            onClick={() => setCurrentPage((p) => Math.max(1, p - 1))}
            disabled={safePage <= 1}
            className="disabled:opacity-40 disabled:cursor-not-allowed admin-btn"
          >
            قبلی
          </button>

          <span className="text-sm text-slate-600">
            {safePage} / {totalPages}
          </span>

          <button
            type="button"
            onClick={() => setCurrentPage((p) => Math.min(totalPages, p + 1))}
            disabled={safePage >= totalPages}
            className="disabled:opacity-40 disabled:cursor-not-allowed admin-btn"
          >
            بعدی
          </button>
        </div>
      </div>
    </div>
  );
}
