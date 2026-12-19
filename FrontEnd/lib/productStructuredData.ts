import type { IDetailedProduct, IProductVariant } from '@models/product';

import {
  schemaPriceCurrency,
  shopAmountToIrr,
} from '@lib/shopCurrency';

function schemaAvailability(inStock?: boolean) {
  return inStock === false
    ? 'https://schema.org/OutOfStock'
    : 'https://schema.org/InStock';
}

function offerNode(input: {
  url: string;
  price: number;
  currency?: string | null;
  inStock?: boolean;
}) {
  return {
    '@type': 'Offer',
    url: input.url,
    price: shopAmountToIrr(input.price, input.currency),
    priceCurrency: schemaPriceCurrency(input.currency),
    availability: schemaAvailability(input.inStock),
    itemCondition: 'https://schema.org/NewCondition',
  };
}

function variantProductNode(
  product: IDetailedProduct,
  variant: IProductVariant,
  productUrl: string,
  images: string[],
) {
  const price = variant.finalPrice ?? variant.price;
  return {
    '@type': 'Product',
    name: `${product.name} ${variant.value}`.trim(),
    description: product.description || undefined,
    image: images.length ? images : undefined,
    sku: String(variant.offerId),
    url: productUrl,
    brand: product.brandName
      ? { '@type': 'Brand', name: product.brandName }
      : undefined,
    additionalProperty: {
      '@type': 'PropertyValue',
      name: variant.name || 'magnification',
      value: variant.value,
    },
    offers: offerNode({
      url: productUrl,
      price,
      currency: product.currency,
      inStock: variant.inStock,
    }),
  };
}

export function buildProductJsonLd(
  product: IDetailedProduct,
  productUrl: string,
  images: string[],
  categoryName?: string | null,
): Record<string, unknown> {
  const variants = product.variants ?? [];
  const brand = product.brandName
    ? { '@type': 'Brand', name: product.brandName }
    : undefined;
  const shared = {
    '@context': 'https://schema.org',
    name: product.name,
    description: product.description || undefined,
    image: images.length ? images : undefined,
    url: productUrl,
    category: categoryName || undefined,
    brand,
  };

  const rating =
    (product.rateCount ?? 0) > 0 && (product.averageRate ?? 0) > 0
      ? {
          aggregateRating: {
            '@type': 'AggregateRating',
            ratingValue: product.averageRate,
            reviewCount: product.rateCount,
            bestRating: 5,
            worstRating: 1,
          },
        }
      : {};

  if (variants.length > 1) {
    const prices = variants.map((v) =>
      shopAmountToIrr(v.finalPrice ?? v.price, product.currency),
    );
    return {
      ...shared,
      ...rating,
      '@type': 'ProductGroup',
      productGroupID: String(product.id),
      sku: String(product.id),
      hasVariant: variants.map((variant) =>
        variantProductNode(product, variant, productUrl, images),
      ),
      offers: {
        '@type': 'AggregateOffer',
        url: productUrl,
        priceCurrency: schemaPriceCurrency(product.currency),
        lowPrice: Math.min(...prices),
        highPrice: Math.max(...prices),
        offerCount: variants.length,
        availability: schemaAvailability(product.inStock),
      },
    };
  }

  if (variants.length === 1) {
    return {
    ...shared,
    ...rating,
    '@type': 'Product',
    sku: String(variants[0].offerId),
      additionalProperty: {
        '@type': 'PropertyValue',
        name: variants[0].name || 'magnification',
        value: variants[0].value,
      },
      offers: offerNode({
        url: productUrl,
        price: variants[0].finalPrice ?? variants[0].price,
        currency: product.currency,
        inStock: variants[0].inStock,
      }),
    };
  }

  const price = product.finalPrice ?? product.price;
  const productLd: Record<string, unknown> = {
    ...shared,
    ...rating,
    '@type': 'Product',
    sku: String(product.id),
  };

  if (price != null && Number(price) >= 0) {
    productLd.offers = offerNode({
      url: productUrl,
      price: Number(price),
      currency: product.currency,
      inStock: product.inStock,
    });
  }

  return productLd;
}
