import React, { useEffect } from 'react';

import { useLocale, useTranslations } from 'next-intl';
import { useDispatch } from 'react-redux';

import { RadioList } from '@components/atoms/defaultElements/customRadio';
import { DataResponse } from '@models/base';
import { IPaymentMethod } from '@models/paymentMethod';
import { useGetData } from '@services/base';
import { setPaymentMethod } from '@slice/shoppingCartSlice';
import { useAppSelector } from '@store/index';

export default function PaymentMethod() {
     const selectedPaymentMethod = useAppSelector(
      (state) => state.withPersist.ShoppingCart.paymentMethod?.id
    );
    const t = useTranslations();
    const fa = useLocale() === 'fa';
  const dispatch = useDispatch();
  const { data } = useGetData<DataResponse<IPaymentMethod>>({
    url: '/paymentMethods?storefront=true&pageSize=100',
    method: 'GET',
    reportFailure: true,
  });
const handleChangePaymentMethod = (e:string|number)=>{
const selectedMethod = data?.data?.records.find((method) => method.id === Number(e));
if (selectedMethod) {
  dispatch(setPaymentMethod(selectedMethod));
}
}
  useEffect(() => {
    if (!data?.isSuccess) return;
    const methods = data.data.records ?? [];
    if ((!methods.length && selectedPaymentMethod != null) || (methods.length > 0 && !methods.some(method => method.id === selectedPaymentMethod))) {
      dispatch(setPaymentMethod(methods[0]));
    }
  }, [data, selectedPaymentMethod, dispatch]);
  return (
    <div>
      <h3 className="mb-2 font-body font-semibold text-[15px]">{t("general.paymentMethod")}</h3>
      <div className="px-4 py-3 border luca-line">
          {data?.isSuccess && !data.data.records.length && <p className="text-mute text-sm">{fa ? 'در حال حاضر روش پرداخت فعالی وجود ندارد.' : 'No payment method is currently available.'}</p>}
          <RadioList
          name='paymentMethods'
          className='!flex-row flex-wrap justify-between gap-3 text-sm'
            options={data?.data?.records?.map((method) => ({label:method.title,value:method.id}))||[]}
             onChange={handleChangePaymentMethod}
             value={selectedPaymentMethod}
            // checked={selectedPaymentMethod === method.id}
            // onChange={() => dispatch(setPaymentMethodId({ paymentMethodId: method.id }))}
          />
      </div>
    </div>
  );
}
