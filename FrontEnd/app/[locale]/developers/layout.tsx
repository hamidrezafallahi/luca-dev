import React, { ReactNode } from 'react';

import { setRequestLocale } from 'next-intl/server';

import Footer from '@layout/footer';
import Header from '@layout/header';

type Props = {
  children: ReactNode;
  params: Promise<{ locale: string }>;
};

export default async function DevelopersLayout({ children, params }: Props) {
  const { locale } = await params;
  setRequestLocale(locale);

  return (
    <>
      <Header />
      <div className="min-h-[70vh]">{children}</div>
      <Footer />
    </>
  );
}
