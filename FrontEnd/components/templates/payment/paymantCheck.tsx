'use client';

import { useEffect, useRef, useState } from 'react';
import { useLocale, useTranslations } from 'next-intl';
import { useSearchParams } from 'next/navigation';
import Link from 'next/link';
import { useGetConditionallyMutation } from '@services/base';
import { IBaseQueryResponse } from '@services/base/type';
import PaymentSuccess from './paymentSuccess';
import { parsePaymentCallback } from '@lib/paymentRouting';

interface PaymentVerifyData {
  isSuccess: boolean;
  orderId: number;
  transactionId: string;
  amount: number;
  requiresReconciliation?: boolean;
  outcome?: string;
  actualPayableAmount?: number;
}

export default function PaymentCheck() {
  const t = useTranslations();
  const locale = useLocale();
  const fa = locale === 'fa';
  const searchParams = useSearchParams()!;
  const callback = parsePaymentCallback(searchParams);
  const authority = callback?.authority;
  const gatewayStatus = callback?.status ?? '';
  const [verifyPayment] = useGetConditionallyMutation();
  const started = useRef(false);
  const inFlight = useRef(false);
  const [busy, setBusy] = useState(true);
  const [receipt, setReceipt] = useState<PaymentVerifyData | null>(null);
  const [outcome, setOutcome] = useState<string>('review');

  async function verify(status: string) {
    if (inFlight.current) return;
    if (!authority) { setBusy(false); return; }
    inFlight.current = true;
    setBusy(true);
    try {
      const res: IBaseQueryResponse<PaymentVerifyData> = await verifyPayment({
        url: '/Payments/verify',
        method: 'POST',
        body: {
          authority,
          status,
          orderId: callback?.orderId,
          providerCode: callback?.providerCode,
          externalOrderId: callback?.externalOrderId,
        },
      }).unwrap();
      // Never derive a successful receipt from URL parameters.
      if (res.isSuccess && res.data?.isSuccess) setReceipt(res.data);
      else setOutcome(res.isSuccess ? res.data?.outcome ?? 'review' : 'review');
    } catch {
      // The outcome is unknown, not a reason to start another payment.
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
  }

  useEffect(() => {
    if (started.current) return;
    started.current = true;
    void verify(gatewayStatus);
    // Initial callback is processed once; retry is explicitly user initiated.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  if (receipt) return <PaymentSuccess searchParams={{
    orderId: String(receipt.orderId),
    transactionId: receipt.transactionId,
    amount: String(receipt.actualPayableAmount ?? receipt.amount),
    currency: receipt.actualPayableAmount != null ? 'toman' : undefined,
  }} />;

  if (!busy) return (
    <div className="flex items-center justify-center bg-store-surface min-h-[70vh] text-ink p-6">
      <div className="max-w-[520px] space-y-4 text-center">
        <h1 className="luca-h2">{outcome === 'pending' ? (fa ? 'در انتظار تأیید واریز' : 'Awaiting transfer confirmation') :
          outcome === 'cancelled' ? (fa ? 'پرداخت لغو شده است' : 'Payment cancelled') :
          outcome === 'late_review' ? (fa ? 'واریز دیرهنگام نیازمند بررسی است' : 'Late transfer needs review') :
          (fa ? 'وضعیت پرداخت نیازمند بررسی است' : 'Payment needs verification')}</h1>
        <p className="text-mute">{outcome === 'cancelled'
          ? (fa ? 'رزرو سفارش آزاد شده است. اگر وجهی واریز کرده‌اید، با پشتیبانی تماس بگیرید.' : 'The order reservation has been released. If you transferred funds, contact support.')
          : (fa ? 'تا مشخص شدن نتیجه این تراکنش، پرداخت جدید انجام ندهید. در صورت کسر مبلغ، با پشتیبانی تماس بگیرید.'
          : 'Do not make another payment until this transaction is resolved. If you were charged, contact support.')}</p>
        {authority && outcome !== 'cancelled' && <button className="store-btn store-btn-primary" onClick={() => void verify(callback?.providerCode === 'Kartik' ? gatewayStatus : 'OK')}>
          {fa ? 'بررسی مجدد همین تراکنش' : 'Recheck this transaction'}
        </button>}
        <div className="flex justify-center gap-4">
          <Link className="store-btn" href={`/${locale}/orders`}>{fa ? 'سفارش‌های من' : 'My orders'}</Link>
          <Link className="store-btn" href={`/${locale}/contact`}>{fa ? 'پشتیبانی' : 'Support'}</Link>
        </div>
      </div>
    </div>
  );

  return (
    <div className="flex justify-center items-center bg-store-surface min-h-[70vh] text-ink">
      <div className="text-center">
        <div className="mx-auto mb-4 border-line border-t-ink border-[3px] rounded-full w-[76px] h-[76px] animate-spin"></div>
        <p className="luca-h3">{t('payment.verifying')}</p>
        <p className="mt-2 text-mute text-sm">{t('payment.waiting')}</p>
      </div>
    </div>
  );
}
