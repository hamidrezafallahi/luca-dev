import type { Metadata } from 'next';
import { getTranslations, setRequestLocale } from 'next-intl/server';

import PageHeader from '@components/molecules/storefront/PageHeader';
import { PUBLIC_MCP_TOOLS } from '@lib/mcpPublicTools';
import { buildPageMetadata } from '@lib/seo';

type Props = { params: Promise<{ locale: string }> };

export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: 'mcpPage' });
  return buildPageMetadata({ locale, path: 'developers/mcp', title: t('title'), description: t('description') });
}

const resources = [
  { key: 'public', path: '/mcp' },
  { key: 'customer', path: '/mcp/customer' },
  { key: 'service', path: '/mcp/service' },
] as const;

export default async function Page({ params }: Props) {
  const { locale } = await params;
  setRequestLocale(locale);
  const t = await getTranslations({ locale, namespace: 'mcpPage' });

  return (
    <article className="store-page !pt-6">
      <PageHeader title={t('title')} description={t('description')} align="center" />
      <div className="mx-auto flex max-w-3xl flex-col gap-8 text-store-text">
        <p>{t('intro')}</p>
        {resources.map(({ key, path }) => (
          <section key={key} className="border border-store-border bg-store-surface p-5">
            <h2 className="luca-h3 mb-3">{t(`${key}.title`)}</h2>
            <p className="mb-3">{t(`${key}.description`)}</p>
            <code dir="ltr" className="block break-all text-start">https://lucaloupe.ir{path}</code>
          </section>
        ))}
        <section>
          <h2 className="luca-h3 mb-3">{t('publicToolsTitle')}</h2>
          <p className="mb-3">{t('publicToolsNote')}</p>
          <ul className="list-disc ps-6" dir="ltr">
            {PUBLIC_MCP_TOOLS.map((name) => (
              <li key={name}>
                <code>{name}</code>
              </li>
            ))}
          </ul>
        </section>
        {(['registration', 'discovery', 'confirmation', 'connection'] as const).map((key) => (
          <section key={key}>
            <h2 className="luca-h3 mb-3">{t(`${key}.title`)}</h2>
            <p>{t(`${key}.description`)}</p>
          </section>
        ))}
        <pre dir="ltr" className="overflow-x-auto border border-store-border bg-store-muted p-5 text-start text-sm">
          <code>{'{"mcpServers":{"luca":{"type":"http","url":"https://lucaloupe.ir/mcp"}}}'}</code>
        </pre>
        <p className="luca-muted">{t('exampleNote')}</p>
      </div>
    </article>
  );
}
