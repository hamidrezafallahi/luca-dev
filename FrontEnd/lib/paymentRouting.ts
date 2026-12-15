// Callback inputs are routing hints only. Backend checks ownership and exact persisted evidence.
export function trustedKartikUrl(value: string): boolean {
  return /^https:\/\/panel\.kartik\.club\/p\/[A-Za-z0-9_-]{1,200}$/.test(value);
}

type Callback = { authority: string; status: string; orderId?: number; providerCode?: string; externalOrderId?: string };

export function parsePaymentCallback(params: Pick<URLSearchParams, 'get' | 'getAll'>): Callback | null {
  const status = params.get('status') ?? params.get('Status') ?? '';
  const order = params.get('orderId') ?? params.get('OrderId');
  const paymentId = params.get('paymentId');
  const legacy = params.get('Authority') ?? params.get('authority');
  if (paymentId !== null) {
    if (legacy !== null || params.getAll('paymentId').length !== 1 || params.getAll('orderId').length !== 1 ||
        params.get('OrderId') !== null ||
        !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/.test(paymentId)) return null;
    const match = order?.match(/^luca-[A-Za-z0-9-]{1,48}-live-([1-9][0-9]{0,9})$/);
    if (!match) return null;
    const id = Number(match[1]);
    if (id > 2147483647) return null;
    return { authority: paymentId, status, orderId: id, providerCode: 'Kartik', externalOrderId: order! };
  }
  if (!legacy || !/^[A-Za-z0-9_-]{1,200}$/.test(legacy)) return null;
  if (order && (!/^[1-9][0-9]{0,9}$/.test(order) || Number(order) > 2147483647)) return null;
  return { authority: legacy, status, orderId: order ? Number(order) : undefined };
}
