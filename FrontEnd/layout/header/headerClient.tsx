'use client';

import React from 'react';

import {
  useLocale,
  useTranslations,
} from 'next-intl';
import Image from 'next/image';
import Link from 'next/link';

import {
  IcPin,
  IcUser,
} from '@components/atoms/lucaIcons';
import AdminDock from '@components/organisms/adminDock';
import LangSwitcher from '@components/molecules/lang';

import MobileMenu from './mobileMenu';
import ShoppingCart from './shoppingCart';

export type HeaderAnnouncement = {
  message: string;
  link: { href: string; external: boolean } | null;
  backgroundColor: string;
  textColor: string;
  backgroundImage: string | null;
};

type HeaderProps = {
  /** Admin-managed bar above the header; null = nothing scheduled right now. */
  announcement?: HeaderAnnouncement | null;
  overlay?: boolean;
};

const HEADER_TOP_THRESHOLD = 8;
const HEADER_SCROLL_THRESHOLD = 4;
type HeaderScrollState = 'top' | 'visible' | 'hidden';

// The fullscreen header uses the shared media contrast palette. Normal headers
// continue to inherit the active storefront surface and text tokens.
const overlayStyles = [
  'col-start-1 row-start-1 min-w-0 self-start',
  'data-[scroll-state=top]:bg-[color-mix(in_srgb,var(--store-hero-overlay)_78%,transparent)] data-[scroll-state=top]:text-[color:var(--store-text-on-dark)]',
  '[&[data-scroll-state=top]_:is(.store-nav-link,.store-icon-btn,.store-nav-bar>div>a)]:text-[color:var(--store-text-on-dark)]',
  '[&[data-scroll-state=top]_.luca-line]:border-[color:color-mix(in_srgb,var(--store-text-on-dark)_27%,transparent)]',
  '[&:not([data-scroll-state=top])_[data-store-wordmark]]:[background:linear-gradient(var(--store-hero-overlay),var(--store-hero-overlay))_no-repeat_center/100%_74%]',
].join(' ');

export default function HeaderClient({ announcement = null, overlay = false }: HeaderProps) {
  const locale = useLocale();
  const t = useTranslations('header');
  const tBrand = useTranslations('brand');
  const [scrollState, setScrollState] = React.useState<HeaderScrollState>('top');
  const headerRef = React.useRef<HTMLElement>(null);

  React.useEffect(() => {
    const header = headerRef.current;
    const home = header?.closest<HTMLElement>('.hero-home-overlay');
    if (!overlay || !header || !home) return;
    const sync = () => home.style.setProperty('--hero-header-inset', `${header.offsetHeight}px`);
    const observer = new ResizeObserver(sync);
    observer.observe(header);
    sync();
    return () => {
      observer.disconnect();
      home.style.removeProperty('--hero-header-inset');
    };
  }, [overlay]);

  React.useEffect(() => {
    let previousY = Math.max(0, window.scrollY);
    let currentState: HeaderScrollState = previousY <= HEADER_TOP_THRESHOLD ? 'top' : 'hidden';
    setScrollState(currentState);

    function handleScroll() {
      const y = Math.max(0, window.scrollY);
      const delta = y - previousY;

      if (y > HEADER_TOP_THRESHOLD && Math.abs(delta) < HEADER_SCROLL_THRESHOLD && currentState !== 'top') {
        return;
      }

      const nextState = y <= HEADER_TOP_THRESHOLD ? 'top' : delta < 0 ? 'visible' : 'hidden';
      previousY = y;

      if (nextState !== currentState) {
        currentState = nextState;
        setScrollState(nextState);
      }
    }

    window.addEventListener('scroll', handleScroll, { passive: true });
    return () => window.removeEventListener('scroll', handleScroll);
  }, []);

  return (
    <header ref={headerRef} className={overlay ? `store-nav ${overlayStyles}` : 'store-nav'} data-scroll-state={scrollState} data-hero-overlay={overlay || undefined} role="banner">
      {announcement ? <AnnouncementStrip bar={announcement} /> : null}

      {/* Main row: utilities · wordmark · actions.
          Mobile: the menu button always sits on the physical RIGHT edge (thumb side for
          right-handers) in both languages, and the account + cart pair sits tight against
          the left edge as its counterweight. */}
      <div className="items-center grid grid-cols-[1fr_auto_1fr] px-1 md:px-10 xl:px-16 border-b h-[var(--store-nav-row-h)] store-nav-bar luca-line">
        <div className="flex max-md:ltr:justify-end items-center gap-4 md:gap-6 max-md:ltr:order-3 text-[13px]">
          <div className="flex">
            <MobileMenu />
          </div>
          <Link
            href={`/${locale}/suppliers`}
            className="hidden md:inline-flex items-center gap-1.5 min-h-[44px] hover:underline underline-offset-4"
          >
            <IcPin size={18} />
            <span>{t('dealers')}</span>
          </Link>
          <Link
            href={`/${locale}/cooperation`}
            className="hidden md:inline-flex items-center min-h-[44px] hover:underline underline-offset-4"
          >
            {t('contact')}
          </Link>
        </div>

        <Link
          href={`/${locale}`}
          aria-label={tBrand('homeLink')}
          data-store-wordmark
          className="inline-flex items-center max-md:ltr:order-2"
        >
          {/* 640×166 artwork; the height drives the size so the ratio is kept. */}
          <Image
            src="/logo-wordmark.png"
            alt={tBrand('name')}
            width={640}
            height={166}
            priority
            sizes="(min-width: 1280px) 170px, (min-width: 768px) 139px, 116px"
            className="w-auto h-[30px] md:h-9 xl:h-11"
          />
        </Link>

        <div className="flex max-md:ltr:flex-row-reverse justify-end items-center gap-0 md:gap-1 max-md:ltr:order-1">
          <div className="hidden md:flex">
            <LangSwitcher />
          </div>
          <AdminDock />
          <Link
            href={`/${locale}/register`}
            aria-label={t('register')}
            className="store-icon-btn !w-10"
          >
            <IcUser />
          </Link>
          <ShoppingCart />
        </div>
      </div>

    </header>
  );
}

function AnnouncementStrip({ bar }: { bar: HeaderAnnouncement }) {
  const t = useTranslations('header');
  const className =
    'flex justify-center items-center gap-2.5 px-5 py-1 w-full min-h-[var(--store-announce-h)] text-[13px] text-center bg-cover bg-center';
  const style: React.CSSProperties = {
    backgroundColor: bar.backgroundColor,
    color: bar.textColor,
    backgroundImage: bar.backgroundImage ? `url("${bar.backgroundImage}")` : undefined,
  };
  const content = (
    <>
      <span className="line-clamp-2 leading-tight">{bar.message}</span>
      {bar.link ? (
        <span className="underline underline-offset-4 shrink-0">{t('announcementCta')}</span>
      ) : null}
    </>
  );

  if (!bar.link) {
    return (
      <p className={className} style={style}>
        {content}
      </p>
    );
  }

  return bar.link.external ? (
    <a
      href={bar.link.href}
      target="_blank"
      rel="noopener noreferrer"
      className={className}
      style={style}
    >
      {content}
    </a>
  ) : (
    <Link href={bar.link.href} className={className} style={style}>
      {content}
    </Link>
  );
}
