import { useState } from 'react';
import { useLocale, useTranslations } from 'next-intl';
import { PaymentTransferDetails, type PaymentStart } from '@components/molecules/finalizeOrder';
import { useGetConditionallyMutation } from '@services/base';
import { IBaseQueryResponse } from '@services/base/type';
import { trustedKartikUrl } from '@lib/paymentRouting';
import { describeThrown } from '@lib/apiError';
import { showErrorToast } from '@utils/core';

import { OrderStatus, OrderStatusText } from '@models/order';
import { useGetData } from '@services/base';
import { toMediaUrl } from '@utils/toMediaUrl';

import { IOrder } from './type';

export default function OrderDetails({
  selectedOrderId,
}: {
  selectedOrderId: number | null;
}) {
  const t = useTranslations();
  const { data, isLoading } = useGetData<IOrder>({
    url: `/orders/${selectedOrderId}`,
    method: "GET",
    skip: !selectedOrderId,
    reportFailure: true,
  });

  if (!selectedOrderId)
    return (
      <div className="py-24 text-mute text-center">
        {t("order.selectOrder")}
      </div>
    );

  const order = data?.data;
  return (
    <>
      {isLoading ? (
        <div className="flex justify-center items-center w-full h-full">
          <div className="mx-auto mb-4 border-line border-t-ink border-[3px] rounded-full w-14 h-14 animate-spin"></div>
        </div>
      ) : (
        <div className="flex flex-col gap-5">
          <h2 className="luca-h3">{t("order.orderDetails")}</h2>
          <div className="py-3 border-line border-t border-b">
            <div className="flex justify-between">
              <span>{t("order.status")}</span>
              {order?.status !== undefined && (
                <span>{t(OrderStatusText[order.status])}</span>
              )}
            </div>
          </div>

          {order?.status === OrderStatus.pending && order.id === selectedOrderId &&
            <ContinueOrderPayment key={order.id} orderId={order.id} />}

          {/* Items */}
          <div className="flex flex-col border-line border-b">
            {order?.items.map((item, index) => (
              <div
                key={index}
                className="flex items-center gap-4 py-3.5 border-line border-t"
              >
                <img
                  src={toMediaUrl(item.product.image)}
                  className="w-16 h-16 object-cover luca-ph"
                />

                <div className="flex flex-col flex-1 justify-between">
                  <div className="text-sm">{item.product.name}</div>
                  <div className="text-mute text-xs">
                    {t("common.quantityCount", { count: item.quantity })}
                  </div>
                  <div className="text-mute text-xs">
                    {item.product.description}
                  </div>
                </div>

                <div className="text-right">
                  <div className="font-semibold text-sm">
                    {item.unitPrice} {t("common.currency")}
                  </div>
                </div>
              </div>
            ))}
          </div>

          {/* Summary */}
          <div className="flex flex-col">
            <div className="flex justify-between mb-1 text-sm">
              <span>{t("order.orderTotal")}</span>
              <span>
                {order?.totalPrice} {t("common.currency")}
              </span>
            </div>
            <div className="flex justify-between mb-1 text-mute text-sm">
              <span>{t("order.shippingCost")}</span>
              <span>
                {order?.shippingMethod.cost} {t("common.currency")}
              </span>
            </div>
            <div className="flex justify-between mb-1 text-mute text-sm">
              <span>{t("order.discount")}</span>
              <span>
                {order?.discountPrice} {t("common.currency")}
              </span>
            </div>

            <div className="flex justify-between mt-3 pt-3 border-line border-t font-semibold text-[17px]">
              <span>{t("order.finalAmount")}</span>
              <span>
                {(order?.totalPrice! + order?.shippingMethod?.cost!) -
                  order?.discountPrice!}{" "}
                {t("common.currency")}
              </span>
            </div>
          </div>
        </div>
      )}
    </>
  );
}

function ContinueOrderPayment({ orderId }: { orderId: number }) {
  const fa = useLocale() === 'fa';
  const [payment, setPayment] = useState<PaymentStart | null>(null);
  const [start, { isLoading }] = useGetConditionallyMutation();
  const [redirecting, setRedirecting] = useState(false);
  async function resume() {
    try {
      // The server owns the order and either creates its first reserved attempt
      // or inquires the original attempt. Never create a replacement order.
      const res: IBaseQueryResponse<PaymentStart> = await start({
        url: '/Payments/request', method: 'POST', body: { orderId },
      }).unwrap();
      if (!res.isSuccess || !res.data?.paymentUrl) {
        showErrorToast(res.error ?? (fa ? 'وضعیت پرداخت نیازمند بررسی است.' : 'Payment needs review.'));
        return;
      }
      if (res.data.providerCode === 'Kartik') {
        if (!trustedKartikUrl(res.data.paymentUrl) || !Number.isSafeInteger(res.data.actualPayableAmount) ||
            !Number.isSafeInteger(res.data.originalAmount) || !res.data.expiresAt ||
            !Number.isFinite(Date.parse(res.data.expiresAt)) || Date.parse(res.data.expiresAt) <= Date.now()) {
          showErrorToast(fa ? 'اطلاعات پرداخت معتبر نیست.' : 'Invalid payment details.');
          return;
        }
        setPayment(res.data);
        return;
      }
      setRedirecting(true);
      window.location.assign(res.data.paymentUrl);
    } catch (error) { showErrorToast(describeThrown(error)); }
  }
  if (payment && !redirecting)
    return <PaymentTransferDetails payment={payment} onClose={() => setPayment(null)} onRedirect={() => setRedirecting(true)} />;
  return <div className="space-y-2">
    <p className="text-sm text-mute">{fa ? 'اگر قبلاً واریز کرده‌اید، پرداخت مجدد انجام ندهید. نتیجه همین سفارش را بررسی کنید.' : 'If you already transferred funds, do not pay again. Check this order.'}</p>
    <button className="store-btn store-btn-primary" disabled={isLoading || redirecting} onClick={() => void resume()}>
      {fa ? 'ادامه پرداخت همین سفارش' : 'Continue this order payment'}
    </button>
  </div>;
}
