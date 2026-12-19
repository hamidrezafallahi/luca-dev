/**
 * Storefront and PostgreSQL amounts are Iranian toman.
 * Product DTOs label that unit as `IRR` (ISO rial), which is incorrect for Schema.org.
 * Visible copy uses `common.currency` ("تومان" / "Toman") whenever currency is IRR/empty.
 * 1 toman = 10 rial. Never apply this twice to an amount that is already rial.
 */
export function isShopToman(currency?: string | null): boolean {
  const code = (currency ?? 'IRR').trim().toUpperCase();
  return code === '' || code === 'IRR' || code === 'IRT' || code === 'TOMAN';
}

export function shopAmountToIrr(
  amount: number,
  currency?: string | null,
): number {
  const value = Number(amount);
  if (!Number.isFinite(value)) return 0;
  const rounded = Math.round(value);
  return isShopToman(currency) ? rounded * 10 : rounded;
}

export function schemaPriceCurrency(currency?: string | null): string {
  return isShopToman(currency) ? 'IRR' : (currency || 'IRR').trim().toUpperCase();
}
