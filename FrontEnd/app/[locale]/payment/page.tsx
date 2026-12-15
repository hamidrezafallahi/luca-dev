import React, { Suspense } from 'react';
import PaymentCheck from '@components/templates/payment/paymantCheck';

// All receipt rendering is gated by a server-verified callback. A result-status
// query string alone is not evidence of payment.
export default function Page() {
  return (
    <Suspense fallback={
      <div className="flex justify-center items-center bg-store-surface min-h-[70vh] text-ink">
        <div className="mx-auto border-line border-t-ink border-[3px] rounded-full w-[76px] h-[76px] animate-spin" />
      </div>
    }>
      <PaymentCheck />
    </Suspense>
  );
}
