import type { Metadata } from 'next';
import {
  getTranslations,
  setRequestLocale,
} from 'next-intl/server';

import ApiErrorNotice from '@components/molecules/apiErrorNotice';
import { BlogCard } from '@components/molecules/blog';
import CustomPagination from '@components/molecules/pagination';
import EmptyState from '@components/molecules/storefront/EmptyState';
import PageHeader from '@components/molecules/storefront/PageHeader';
import { getAll } from '@lib/getAll';
import { buildPageMetadata } from '@lib/seo';
import { IBlog } from '@models/Blog';

type Props = {
  params: Promise<{ locale: string }>;
  searchParams?: Promise<{ [key: string]: string | string[] | undefined }>;
};

export const revalidate = 60;

export async function generateMetadata({ params, searchParams }: Props): Promise<Metadata> {
  const { locale } = await params;
  const resolvedSearch = searchParams ? await searchParams : {};
  const t = await getTranslations({ locale, namespace: 'blog' });

  return buildPageMetadata({
    locale,
    path: 'blog',
    title: t('title'),
    description: t('subtitle'),
    
    
    listingSearchParams: resolvedSearch,
  });
}

export default async function Page({ params, searchParams }: Props) {
  const { locale } = await params;
  setRequestLocale(locale);
  const query = searchParams ? await searchParams : undefined;
  const t = await getTranslations({ locale, namespace: 'blog' });
  const page = parseInt((query?.page as string) ?? '1');
  const pageRecordCount = 12;

  const response = await getAll<IBlog>('blogs', {
    page,
    pageSize: pageRecordCount,
    byConfig: false,
  });

  const posts = response?.data.records ?? [];

  return (
    <article className="!pt-6 store-page">
      <PageHeader title={t('title')} description={t('subtitle')} />

      {!response.isSuccess ? (
        <ApiErrorNotice message={response.error} />
      ) : posts.length === 0 ? (
        <EmptyState title={t('empty')} description={t('emptyHint')} />
      ) : (
        <section className="gap-x-4 gap-y-10 lg:gap-x-6 grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3">
          {posts.map((item) => (
            <BlogCard key={item.slug} blog={item} />
          ))}
        </section>
      )}

      <div className="flex justify-center">
        <CustomPagination
          pageSize={pageRecordCount}
          total={response?.data.totalCount || 0}
          current={page}
        />
      </div>
    </article>
  );
}
