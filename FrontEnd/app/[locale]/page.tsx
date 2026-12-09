import type { Metadata } from 'next';
import {
  getTranslations,
  setRequestLocale,
} from 'next-intl/server';

import BlogSection from '@components/molecules/landing Elements/blogSection';
import LandingCategory
  from '@components/molecules/landing Elements/landingCategory';
import LandingContactBand
  from '@components/molecules/landing Elements/landingContactBand';
import LandingExperience
  from '@components/molecules/landing Elements/landingExperience';
import LandingFaq from '@components/molecules/landing Elements/landingFaq';
import LandingFeatures
  from '@components/molecules/landing Elements/landingFeatures';
import LandingSlider
  from '@components/molecules/landing Elements/landingSlider';
import LandingSpecialOffer
  from '@components/molecules/landing Elements/landingSpecialOffer';
import TestimonialsSection
  from '@components/molecules/landing Elements/testimonialsSection';
import TheMostProducts
  from '@components/molecules/landing Elements/theMostProducts';
import TrustSection from '@components/molecules/landing Elements/trustSection';
import USPSection from '@components/molecules/landing Elements/uspSection';
import JsonLd from '@components/molecules/storefront/JsonLd';
import LandingHero from '@components/organisms/landingHero';
import Footer from '@layout/footer';
import Header from '@layout/header';
import { siteBaseUrl } from '@lib/api';
import { getLandingCategories } from '@lib/category';
import { heroOverlaysHeader, resolveHeroView } from '@lib/heroContract';
import {
  getLandingPageComponents,
} from '@lib/landingPage';
import { landingKeys, type LandingKey } from '@lib/landingPageContract';
import {
  getHomeSlides,
  getSlides,
  pickHeroSlide,
} from '@lib/landing';
import {
  absoluteUrl,
  buildPageMetadata,
} from '@lib/seo';

/** ISR: homepage cacheable; regenerate every 60s. */
export const revalidate = 60;

type Props = {
  params: Promise<{ locale: string }>;
};

export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: 'seo' });

  return buildPageMetadata({
    locale,
    path: '',
    title: t('homeTitle'),
    description: t('homeDescription'),
    keywords: t('homeKeywords').split(',').map((k) => k.trim()),
    // Avoid streaming metadata after </head> (Lighthouse SEO fails otherwise).
    skipSeoOverride: true,
  });
}

export default async function Home({ params }: Props) {
  const { locale } = await params;
  setRequestLocale(locale);
  const tBrand = await getTranslations({ locale, namespace: 'brand' });
  const tSeo = await getTranslations({ locale, namespace: 'seo' });

  // Hero banner (Slides) and mid-page slider (HomeSlides) are separate tables and APIs.
  const [heroSlides, homeSlides, composition] = await Promise.all([
    getSlides(), getHomeSlides(), getLandingPageComponents(),
  ]);
  const hero = resolveHeroView(pickHeroSlide(heroSlides), heroSlides);
  // Use the resolved renderer, including the existing fullscreen fallback.
  const overlay = heroOverlaysHeader(hero?.renderType);
  const { categories, error: categoriesError } = await getLandingCategories();
  // Database keys select from this server-owned allowlist; they never become import paths.
  const sections: Record<Exclude<LandingKey, 'hero'>, React.ReactNode> = {
    products: <TheMostProducts />,
    homeSlider: <LandingSlider slides={homeSlides} />,
    categories: <LandingCategory categories={categories} error={categoriesError} />,
    features: <LandingFeatures />,
    specialOffers: <LandingSpecialOffer />,
    experience: <LandingExperience />,
    usp: <USPSection />,
    trust: <TrustSection />,
    blog: <BlogSection />,
    testimonials: <TestimonialsSection />,
    faq: <LandingFaq locale={locale} />,
    contactBand: <LandingContactBand />,
  };
  const allowed = new Set<string>(landingKeys);
  const ordered = [...composition]
    .filter((part) => part.isEnabled && part.componentKey !== 'hero' && allowed.has(part.componentKey))
    .sort((a, b) => a.displayOrder - b.displayOrder || a.componentKey.localeCompare(b.componentKey))
    .map(({ componentKey }) => componentKey as Exclude<LandingKey, 'hero'>);
  // Resolve only transparent candidates to count sections with actual content.
  // Opaque sections keep their position and surface inside or outside the region.
  const depthSections: Partial<Record<Exclude<LandingKey, 'hero'>, () => React.ReactNode | Promise<React.ReactNode>>> = {
    products: TheMostProducts,
    categories: () => LandingCategory({ categories, error: categoriesError }),
    experience: LandingExperience,
    trust: () => <TrustSection />,
    blog: BlogSection,
    faq: () => LandingFaq({ locale }),
  };
  let through = 0;
  if (hero?.renderType === 'parallax') {
    await Promise.all(ordered.map(async (key) => {
      const render = depthSections[key];
      if (render) sections[key] = await render();
    }));
    let remaining = hero.extendSections;
    ordered.forEach((key, index) => {
      if (remaining > 0 && depthSections[key] && sections[key]) {
        through = index + 1;
        remaining--;
      }
    });
  }

  const organizationLd = {
    '@context': 'https://schema.org',
    '@type': 'OnlineStore',
    '@id': `${absoluteUrl(locale, '')}#organization`,
    name: tBrand('name'),
    url: absoluteUrl(locale, ''),
    // Root-absolute assets (never locale-prefixed).
    logo: `${siteBaseUrl}/logo.png`,
    image: `${siteBaseUrl}/logo.png`,
    // TODO(luca): replace contact details and social profiles with the brand's real ones.
    email: 'info@lucaloupe.ir',
    telephone: '+98-935-5716386',
  
    sameAs: [
      'https://instagram.com/lucaloupe.ir',
      'https://wa.me/989355716386',
      'https://t.me/Raha_aku'
    ],
  
    address: {
      '@type': 'PostalAddress',
      addressCountry: 'IR',
    },
  };

  const websiteLd = {
    '@context': 'https://schema.org',
    '@type': 'WebSite',
    '@id': `${absoluteUrl(locale, '')}#website`,
    name: tBrand('name'),
    url: absoluteUrl(locale, ''),
    description: tSeo('homeDescription'),
    inLanguage: locale,
    publisher: {
      '@id': `${absoluteUrl(locale, '')}#organization`,
    },
    potentialAction: {
      '@type': 'SearchAction',
      target: `${absoluteUrl(locale, 'products')}?q={search_term_string}`,
      'query-input': 'required name=search_term_string',
    },
  };

  return (
    <>
      <JsonLd data={[organizationLd, websiteLd]} />
      <div className={overlay
        ? 'hero-home-overlay grid grid-cols-1 [--hero-header-inset:calc(var(--store-announce-h,0px)+var(--store-nav-row-h))]'
        : 'hero-home-flow [--hero-header-inset:0px] [&>.store-nav[data-scroll-state=top]]:bg-store-surface [&_[data-store-wordmark]]:[background:linear-gradient(var(--store-hero-overlay),var(--store-hero-overlay))_no-repeat_center/100%_74%]'
      }>
        <Header overlay={overlay} />
        <div className={overlay ? 'hero-home-body col-start-1 row-start-1 min-w-0' : 'contents'}>
          <main className="flex flex-col min-h-screen">
            <LandingHero view={hero} extendedSections={ordered.slice(0, through).filter((key) => sections[key]).map((key) => (
              <div key={key} className={depthSections[key] ? 'hero-depth-section bg-[color-mix(in_srgb,var(--store-surface-solid)_90%,transparent)]' : 'contents'}>
                {sections[key]}
              </div>
            ))} />
            {ordered.slice(through).map((key) => (
              <div key={key} className="contents">{sections[key]}</div>
            ))}
          </main>
          <Footer />
        </div>
      </div>
    </>
  );
}
