import type { Metadata } from 'next';
import { getTranslations, setRequestLocale } from 'next-intl/server';
import Link from 'next/link';

import EmptyState from '@components/molecules/storefront/EmptyState';
import JsonLd from '@components/molecules/storefront/JsonLd';
import PageHeader from '@components/molecules/storefront/PageHeader';
import ProductOfferTable from '@components/molecules/storefront/ProductOfferTable';
import StoreBreadcrumbs from '@components/molecules/storefront/StoreBreadcrumbs';
import { serverApiBaseUrl } from '@lib/api';
import { pickLocalized } from '@lib/utils';
import { absoluteUrl, buildPageMetadata } from '@lib/seo';
import { shopAmountToIrr, schemaPriceCurrency } from '@lib/shopCurrency';
import { safeFetchJson } from '@lib/safeFetch';
import { SimpleResponse } from '@models/base';
import type { IDetailedProduct } from '@models/product';
import ApiErrorNotice from '@components/molecules/apiErrorNotice';

export const revalidate = 36;

type Props = {
  params: Promise<{ locale: string }>;
};

async function fetchCatalog(): Promise<{
  products: IDetailedProduct[];
  error?: string;
}> {
  const result = await safeFetchJson<
    SimpleResponse<IDetailedProduct[]> | IDetailedProduct[]
  >(`${serverApiBaseUrl}/Products/getbydetail`, {
    next: { revalidate: 36, tags: ['products'] },
  });

  if (!result.ok) {
    return { products: [], error: result.error };
  }

  const envelope = result.data as SimpleResponse<IDetailedProduct[]>;
  if (envelope && typeof envelope === 'object' && 'data' in envelope) {
    if (envelope.isSuccess === false) {
      return { products: [], error: envelope.error || undefined };
    }
    return { products: envelope.data ?? [] };
  }

  return {
    products: Array.isArray(result.data) ? result.data : [],
  };
}

export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: 'priceListPage' });
  return buildPageMetadata({
    locale,
    path: 'price-list',
    title: t('title'),
    description: t('description'),
  });
}

export default async function PriceListPage({ params }: Props) {
  const { locale } = await params;
  setRequestLocale(locale);
  const t = await getTranslations({ locale, namespace: 'priceListPage' });
  const tNav = await getTranslations({ locale, namespace: 'header' });
  const tStore = await getTranslations({ locale, namespace: 'store' });
  const { products, error } = await fetchCatalog();

  const published = products.filter((product) => product.name);
  const groups = new Map<string, IDetailedProduct[]>();
  for (const product of published) {
    const category =
      pickLocalized(locale, product.categoryName, product.categoryEnglishName) ||
      t('uncategorized');
    const list = groups.get(category) ?? [];
    list.push(product);
    groups.set(category, list);
  }

  const itemListLd = {
    '@context': 'https://schema.org',
    '@type': 'ItemList',
    name: t('title'),
    url: absoluteUrl(locale, 'price-list'),
    numberOfItems: published.length,
    itemListElement: published.map((product, index) => {
      const url = absoluteUrl(locale, `products/${product.slug || product.id}`);
      const variants = product.variants ?? [];
      const prices = (
        variants.length
          ? variants.map((v) => Number(v.finalPrice ?? v.price))
          : [Number(product.finalPrice ?? product.price ?? 0)]
      ).filter((n) => Number.isFinite(n) && n >= 0);
      const irr = prices.map((n) => shopAmountToIrr(n, product.currency));
      return {
        '@type': 'ListItem',
        position: index + 1,
        url,
        name: product.name,
        ...(irr.length
          ? {
              item: {
                '@type': 'Product',
                name: product.name,
                url,
                offers: {
                  '@type': irr.length > 1 ? 'AggregateOffer' : 'Offer',
                  url,
                  priceCurrency: schemaPriceCurrency(product.currency),
                  ...(irr.length > 1
                    ? {
                        lowPrice: Math.min(...irr),
                        highPrice: Math.max(...irr),
                        offerCount: irr.length,
                      }
                    : { price: irr[0] }),
                },
              },
            }
          : {}),
      };
    }),
  };

  return (
    <article className="store-page !pt-6">
      <JsonLd data={itemListLd} />
      <StoreBreadcrumbs
        locale={locale}
        items={[
          { name: tNav('home'), path: '' },
          { name: tNav('products'), path: 'products' },
          { name: t('title') },
        ]}
      />
      <PageHeader title={t('title')} description={t('description')} align="start" />

      {error ? (
        <ApiErrorNotice message={error || tStore('fetchError')} />
      ) : published.length === 0 ? (
        <EmptyState title={t('empty')} description={t('emptyHint')} />
      ) : (
        <div className="flex flex-col gap-12">
          {[...groups.entries()].map(([category, items]) => (
            <section key={category} aria-labelledby={`cat-${category}`}>
              <h2 id={`cat-${category}`} className="mb-4 luca-h3">
                {category}
              </h2>
              <div className="flex flex-col gap-8">
                {items.map((product) => (
                  <section
                    key={product.id}
                    className="border border-store-border p-4 md:p-5"
                  >
                    <div className="mb-4 flex flex-col gap-1">
                      <h3 className="luca-h3">
                        <Link
                          href={`/${locale}/products/${product.slug || product.id}`}
                          className="hover:underline"
                        >
                          {product.name}
                        </Link>
                      </h3>
                      <p className="luca-muted text-sm">
                        {[product.brandName, category].filter(Boolean).join(' · ')}
                      </p>
                    </div>
                    <ProductOfferTable
                      product={product}
                      locale={locale}
                      linked
                    />
                  </section>
                ))}
              </div>
            </section>
          ))}
        </div>
      )}
    </article>
  );
}
