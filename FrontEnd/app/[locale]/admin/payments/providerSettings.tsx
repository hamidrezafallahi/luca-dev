'use client';

import { useCallback, useEffect, useState } from 'react';
import { fetchWithAuth } from '@lib/client-auth';
import { ApiRequestError, describeThrown, readApiResult } from '@lib/apiError';

type Method = { id: number; title: string; displayOrder: number; isActive: boolean; isOnline: boolean; available: boolean };
type Provider = { code: string; configured: boolean; environment: string; releaseApproved: boolean; supportsHealth: boolean; methods: Method[] };
type Health = { environment: string; canCreatePayments: boolean };

async function request<T>(path: string, method = 'GET', body?: object): Promise<T> {
  const response = await fetchWithAuth('/auth/bff/' + path, {
    method, cache: 'no-store', ...(body ? { headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) } : {}),
  });
  const result = await readApiResult<T>(response);
  if (!result.isSuccess) throw new ApiRequestError(result.error ?? 'عملیات انجام نشد.');
  return result.data;
}

function MethodEditor({ method, busy, onSave }: {
  method: Method; busy: boolean; onSave: (id: number, title: string, order: number, enabled: boolean) => Promise<void>;
}) {
  const [title, setTitle] = useState(method.title);
  const [order, setOrder] = useState(String(method.displayOrder));
  const [enabled, setEnabled] = useState(method.isActive);
  useEffect(() => {
    setTitle(method.title); setOrder(String(method.displayOrder)); setEnabled(method.isActive);
  }, [method.title, method.displayOrder, method.isActive]);

  return <form className="grid gap-3 md:grid-cols-4 md:items-end" onSubmit={event => {
    event.preventDefault();
    void onSave(method.id, title.trim(), Number(order), enabled);
  }}>
    <label className="text-sm space-y-1"><span>عنوان روش پرداخت</span>
      <input className="luca-input w-full" required maxLength={100} value={title} onChange={event => setTitle(event.target.value)} />
    </label>
    <label className="text-sm space-y-1"><span>اولویت (عدد کمتر = پیش‌فرض)</span>
      <input className="luca-input w-full" type="number" min={0} max={2147483647} step={1} required value={order} onChange={event => setOrder(event.target.value)} />
    </label>
    <label className="text-sm flex items-center gap-2 min-h-11">
      <input type="checkbox" checked={enabled} onChange={event => setEnabled(event.target.checked)} /> فعال
    </label>
    <button className="admin-btn disabled:opacity-50" type="submit" disabled={busy || !title.trim() || order === '' || !Number.isInteger(Number(order)) || Number(order) < 0 || Number(order) > 2147483647}>ذخیره تنظیمات</button>
    <p className="text-xs text-mute md:col-span-4">{method.available ? 'قابل انتخاب در فروشگاه' : 'در فروشگاه نمایش داده نمی‌شود'}</p>
  </form>;
}

export default function PaymentProviderSettings() {
  const [providers, setProviders] = useState<Provider[]>([]);
  const [health, setHealth] = useState<Record<string, Health>>({});
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const load = useCallback(async () => {
    setProviders(await request<Provider[]>('admin/payment-providers'));
  }, []);
  useEffect(() => { void load().catch(error => setError(describeThrown(error))); }, [load]);

  async function run(action: () => Promise<void>) {
    setBusy(true); setError(''); setNotice('');
    try { await action(); } catch (error) { setError(describeThrown(error)); }
    finally { setBusy(false); }
  }

  return <section className="border luca-line p-4 space-y-4">
    <div className="flex items-center justify-between gap-2 flex-wrap">
      <h2 className="font-semibold">تنظیمات ارائه‌دهندگان پرداخت</h2>
      <button type="button" className="admin-btn" disabled={busy} onClick={() => void run(load)}>به‌روزرسانی</button>
    </div>
    <p className="text-sm text-mute">کلیدها، محیط، پذیرنده و آدرس بازگشت از طریق تنظیمات امن سرور مدیریت می‌شوند. فعال‌کردن روش پرداخت به‌تنهایی مجوز انتشار کارتیک نیست.</p>
    {error && <p className="text-error text-sm" role="alert">{error}</p>}
    {notice && <p className="text-sm" role="status">{notice}</p>}
    {providers.map(provider => <div key={provider.code} className="border luca-line p-3 space-y-3">
      <div className="flex items-center gap-3 flex-wrap">
        <h3 className="font-semibold">{provider.code}</h3>
        <span className="luca-badge luca-badge-mute">{provider.configured ? 'تنظیمات اولیه معتبر' : 'تنظیم نشده / ناقص'}</span>
        <span className="luca-badge luca-badge-mute">{provider.environment}</span>
        {!provider.releaseApproved && <span className="luca-badge luca-badge-mute">قفل انتشار</span>}
        {provider.supportsHealth && <button className="admin-btn" type="button" disabled={busy} onClick={() => void run(async () => {
          setHealth(previous => { const next = { ...previous }; delete next[provider.code]; return next; });
          const result = await request<Health>('admin/payment-providers/' + encodeURIComponent(provider.code) + '/health', 'POST');
          setHealth(previous => ({ ...previous, [provider.code]: result }));
        })}>بررسی اتصال</button>}
      </div>
      {health[provider.code] && <p className="text-sm" role="status">اتصال تأیید شد ({health[provider.code].environment})؛ {health[provider.code].canCreatePayments ? 'پذیرنده آماده ساخت پرداخت است.' : 'پذیرنده آماده ساخت پرداخت نیست.'}</p>}
      {provider.methods.length === 0 && <button type="button" className="admin-btn" disabled={busy} onClick={() => void run(async () => {
        await request('paymentMethods', 'POST', { code: provider.code, title: provider.code === 'Kartik' ? 'کارت‌به‌کارت هوشمند' : 'درگاه بانکی', isOnline: true, displayOrder: 10 });
        await load(); setNotice('روش پرداخت ثبت شد.');
      })}>ثبت روش پرداخت</button>}
      {provider.methods.map(method => <MethodEditor key={method.id} method={method} busy={busy} onSave={(id, title, displayOrder, isActive) => run(async () => {
        await request('paymentMethods', 'PUT', { id, title, displayOrder, isOnline: true, isActive });
        await load(); setNotice('تنظیمات ذخیره شد.');
      })} />)}
    </div>)}
  </section>;
}
