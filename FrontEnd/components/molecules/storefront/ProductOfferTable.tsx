import { getTranslations } from 'next-intl/server';
import Link from 'next/link';

import type { IDetailedProduct, IProductVariant } from '@models/product';

type Row = {
  key: string;
  magnification: string;
  price: number;
  inStock: boolean;
};

function rowsOf(product: IDetailedProduct): Row[] {
  const variants = product.variants ?? [];
  if (variants.length) {
    return variants.map((variant: IProductVariant) => ({
      key: String(variant.offerId),
      magnification: variant.value,
      price: variant.finalPrice ?? variant.price,
      inStock: variant.inStock,
    }));
  }

  const price = product.finalPrice ?? product.price;
  if (price == null) return [];

  return [
    {
      key: String(product.id),
      magnification: '—',
      price: Number(price),
      inStock: product.inStock !== false,
    },
  ];
}

type Props = {
  product: IDetailedProduct;
  locale: string;
  /** Link each row to the product page (price-list). */
  linked?: boolean;
};

export default async function ProductOfferTable({
  product,
  locale,
  linked = false,
}: Props) {
  const t = await getTranslations({ locale, namespace: 'priceListPage' });
  const tCommon = await getTranslations({ locale, namespace: 'common' });
  const money = new Intl.NumberFormat(locale === 'fa' ? 'fa-IR' : 'en-US');
  const rows = rowsOf(product);
  if (!rows.length) return null;

  const href = `/${locale}/products/${product.slug || product.id}`;

  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[28rem] border-collapse text-start text-sm">
        <caption className="mb-3 text-start luca-muted">
          {t('variantCaption', { name: product.name })}
        </caption>
        <thead>
          <tr className="border-b luca-line">
            <th scope="col" className="py-2 pe-3 font-medium">
              {t('magnification')}
            </th>
            <th scope="col" className="py-2 pe-3 font-medium">
              {t('price')}
            </th>
            <th scope="col" className="py-2 pe-3 font-medium">
              {t('availability')}
            </th>
            {linked ? (
              <th scope="col" className="py-2 font-medium">
                {t('productLink')}
              </th>
            ) : null}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={row.key} className="border-b luca-line">
              <td className="py-2 pe-3" dir="ltr">
                {row.magnification}
              </td>
              <td className="py-2 pe-3">
                {money.format(row.price)}{' '}
                <span className="luca-muted">{tCommon('currency')}</span>
              </td>
              <td className="py-2 pe-3">
                {row.inStock ? tCommon('inStock') : tCommon('outOfStock')}
              </td>
              {linked ? (
                <td className="py-2">
                  <Link href={href} className="luca-link">
                    {t('viewProduct')}
                  </Link>
                </td>
              ) : null}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
