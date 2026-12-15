"use client";

import React, { useState } from 'react';

import { useLocale, useTranslations } from 'next-intl';
import { trustedKartikUrl } from '@lib/paymentRouting';

import {
  Card,
  CardContent,
  CardDescription,
  CardFooter,
  CardHeader,
  CardTitle,
} from '@/components/atoms/defaultElements/card';
import RedirectToPayment from '@components/templates/payment/redirectToPayment';
import { useGetConditionallyMutation } from '@services/base';
import { IBaseQueryResponse } from '@services/base/type';
import { showErrorToast } from '@utils/core';
import { describeThrown } from '@lib/apiError';
import { storefrontAnalyticsHeaders } from '@lib/storefrontAnalytics';

export interface IOrderSummarySnapshot {
  addressName: string;
  shippingMethodTitle: string;
  paymentMethodTitle: string;
  itemsTotal: number;
  shippingCost: number;
  discountCodeAmount: number;
  finalAmount: number;
}

export type PaymentStart = {
  paymentUrl: string;
  providerCode?: string | null;
  originalAmount?: number;
  actualPayableAmount?: number;
  providerFee?: number;
  feePayer?: string;
  uniqueAmountAdjustment?: number;
  expiresAt?: string;
};

interface OrderConfirmModalProps {
  onClose: () => void;
  orderId: number;
  snapshot: IOrderSummarySnapshot;
}

export default function FinalizeOrder({
  onClose,
  orderId,
  snapshot,
}: OrderConfirmModalProps) {
  const t = useTranslations();
  const fa = useLocale() === 'fa';
  const [payment, setPayment] = useState<PaymentStart | null>(null);
  const [itemMutate, { isLoading }] = useGetConditionallyMutation();
  const [redirecting, setRedirecting] = useState(false);

  const handleFinalizeOrder = async () => {
    try {
      const res: IBaseQueryResponse<PaymentStart> = await itemMutate({
        url: '/Payments/request',
        method: 'POST',
        headers: storefrontAnalyticsHeaders(),
        body: { orderId },
      }).unwrap();

      if (res.isSuccess && res.data?.paymentUrl) {
        if (res.data.providerCode === 'Kartik') {
          if (!trustedKartikUrl(res.data.paymentUrl) || !Number.isSafeInteger(res.data.actualPayableAmount) ||
              !Number.isSafeInteger(res.data.originalAmount) || !res.data.expiresAt ||
              !Number.isFinite(Date.parse(res.data.expiresAt)) || Date.parse(res.data.expiresAt) <= Date.now()) {
            showErrorToast(fa ? 'اطلاعات پرداخت معتبر نیست؛ با پشتیبانی تماس بگیرید.' : 'Invalid payment details; contact support.');
            return;
          }
          setPayment(res.data);
          return;
        }
        setRedirecting(true);
        window.location.href = res.data.paymentUrl;
        return;
      }

      showErrorToast(res.error ?? t('payment.payment_error'));
    } catch (err) {
      showErrorToast(describeThrown(err));
    }
  };

  if (payment && !redirecting)
    return <PaymentTransferDetails payment={payment} onClose={onClose} onRedirect={() => setRedirecting(true)} />;

  if (redirecting || isLoading) {
    return (
      <Card className="bg-store-surface w-full max-w-[560px] text-start">
        <RedirectToPayment paymentMethodTitle={snapshot.paymentMethodTitle} />
      </Card>
    );
  }

  return (
    <Card className="bg-store-surface w-full max-w-[560px] text-start">
      <CardHeader>
        <CardTitle>{t('payment.final_confirm_title')}</CardTitle>
        <CardDescription>{t('payment.final_confirm_desc')}</CardDescription>
      </CardHeader>

      <CardContent className="space-y-3 text-sm">
        <div className="flex justify-between">
          <span className="text-mute">{t('payment.shipping_address')}</span>
          <span className="font-medium">{snapshot.addressName}</span>
        </div>

        <div className="flex justify-between">
          <span className="text-mute">{t('payment.shipping_method')}</span>
          <span className="font-medium">{snapshot.shippingMethodTitle}</span>
        </div>

        <div className="flex justify-between">
          <span className="text-mute">{t('payment.payment_method')}</span>
          <span className="font-medium">{snapshot.paymentMethodTitle}</span>
        </div>

        <hr />

        <div className="flex justify-between">
          <span>{t('payment.items_total')}</span>
          <span>
            {snapshot.itemsTotal.toLocaleString()} {t('payment.currency')}
          </span>
        </div>

        <div className="flex justify-between">
          <span>{t('payment.shipping_cost')}</span>
          <span>
            {snapshot.shippingCost.toLocaleString()} {t('payment.currency')}
          </span>
        </div>

        {snapshot.discountCodeAmount > 0 && (
          <div className="flex justify-between text-mute">
            <span>{t('payment.discount')}</span>
            <span>
              -{snapshot.discountCodeAmount.toLocaleString()}{' '}
              {t('payment.currency')}
            </span>
          </div>
        )}

        <div className="flex justify-between pt-3 border-line border-t font-semibold text-[17px]">
          <span>{t('payment.final_amount')}</span>
          <span>
            {snapshot.finalAmount.toLocaleString()} {t('payment.currency')}
          </span>
        </div>
      </CardContent>

      <CardFooter className="flex gap-2">
        <button
          onClick={onClose}
          disabled={isLoading}
          className="flex-1 px-4 store-btn"
        >
          {t('payment.cancel')}
        </button>

        <button
          onClick={handleFinalizeOrder}
          disabled={isLoading}
          className="flex-[2] disabled:opacity-60 px-4 store-btn store-btn-primary"
        >
          {isLoading
            ? t('payment.connecting_gateway')
            : t('payment.confirm_and_pay')}
        </button>
      </CardFooter>
    </Card>
  );
}

export function PaymentTransferDetails({ payment, onClose, onRedirect }: {
  payment: PaymentStart; onClose: () => void; onRedirect: () => void;
}) {
  const fa = useLocale() === 'fa';
  const t = useTranslations();
    const money = (value?: number) => value == null ? '—' : value.toLocaleString(fa ? 'fa-IR' : 'en-US') + ' ' + (fa ? 'تومان' : 'toman');
    return (
      <Card className="bg-store-surface w-full max-w-[560px] text-start">
        <CardHeader>
          <CardTitle>{fa ? 'مبلغ دقیق کارت‌به‌کارت' : 'Exact transfer amount'}</CardTitle>
          <CardDescription>{fa ? 'برای تطبیق خودکار، فقط مبلغ دقیق زیر را در صفحه امن کارتیک واریز کنید.' : 'Transfer exactly the amount below on the secure Kartik page for automatic matching.'}</CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <div className="flex justify-between"><span>{t('payment.final_amount')}</span><span>{money(payment.originalAmount)}</span></div>
          <div className="flex justify-between"><span>{fa ? 'اختلاف مبلغ یکتا' : 'Unique amount adjustment'}</span><span>{money(payment.uniqueAmountAdjustment)}</span></div>
          {payment.feePayer === 'customer' && <div className="flex justify-between"><span>{fa ? 'کارمزد پرداخت' : 'Payment fee'}</span><span>{money(payment.providerFee)}</span></div>}
          <div className="flex justify-between border-t border-line pt-3 font-semibold"><span>{fa ? 'مبلغ قابل واریز' : 'Amount to transfer'}</span><span>{money(payment.actualPayableAmount)}</span></div>
          <p className="text-mute">{fa ? 'مهلت پرداخت: ' : 'Expires: '}{new Date(payment.expiresAt!).toLocaleString(fa ? 'fa-IR' : 'en-US')}</p>
          <p className="text-mute">{fa ? 'در صورت واریز، پرداخت جدید ایجاد نکنید.' : 'If you have transferred funds, do not start a new payment.'}</p>
        </CardContent>
        <CardFooter className="flex gap-2">
          <button onClick={onClose} className="flex-1 store-btn">{fa ? 'بستن' : 'Close'}</button>
          <button className="flex-[2] store-btn store-btn-primary" onClick={() => {
            if (!trustedKartikUrl(payment.paymentUrl) || Date.parse(payment.expiresAt!) <= Date.now()) {
              showErrorToast(fa ? 'مهلت پرداخت گذشته است؛ وضعیت سفارش را بررسی کنید.' : 'Payment expired; check your order.');
              return;
            }
            onRedirect();
            window.location.assign(payment.paymentUrl);
          }}>{fa ? 'رفتن به کارتیک' : 'Continue to Kartik'}</button>
        </CardFooter>
      </Card>
    );

}
