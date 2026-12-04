import { useTranslations } from 'next-intl';

import { TelegramIcon } from '@components/atoms/iconComponents/icons/telegramIcon';
import { WhatsAppIcon } from '@components/atoms/iconComponents/icons/whatsAppIcon';
import { storeContact } from '@lib/storeContact';

const channels = [
  { key: 'telegram', icon: <TelegramIcon config={{ size: 18 }} /> },
  { key: 'whatsapp', icon: <WhatsAppIcon config={{ size: 18 }} /> },
] as const;

export default function SupplierContactCard() {
  const t = useTranslations('shoppingCart');
  const social = useTranslations('footer.social');

  return (
    <section
      aria-labelledby="supplier-contact-title"
      className="flex min-w-0 flex-col gap-3 border border-store-border bg-store-surface p-4 text-start sm:p-6"
    >
      <h2 id="supplier-contact-title" className="font-display text-lg font-semibold text-store-text">
        {t('contactSupplier')}
      </h2>
      <ul className="flex flex-wrap gap-2">
        {channels.map(({ key, icon }) => (
          <li key={key} className="flex min-w-0 flex-1 basis-28">
            <a
              href={storeContact[key]}
              target="_blank"
              rel="noopener noreferrer"
              className="flex min-h-11 w-full min-w-0 items-center justify-center gap-2 border border-store-border bg-store-surface-muted px-2 py-2 text-center text-sm font-medium text-store-text hover:border-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
            >
              <span aria-hidden="true" className="shrink-0">{icon}</span>
              <span className="min-w-0 [overflow-wrap:anywhere]">{social(key)}</span>
            </a>
          </li>
        ))}
      </ul>
    </section>
  );
}
