import OrderTemplate from '@components/templates/orderTemplate';

export default async function OrdersPage({ searchParams }: {
  searchParams: Promise<{ orderId?: string | string[] }>;
}) {
  const { orderId } = await searchParams;
  const id = typeof orderId === 'string' && /^[1-9][0-9]{0,9}$/.test(orderId) ? Number(orderId) : null;
  return <OrderTemplate initialOrderId={id != null && id <= 2147483647 ? id : null} />;
}
