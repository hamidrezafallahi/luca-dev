import type { MetadataRoute } from 'next';

import { siteBaseUrl } from '@lib/api';

const BASE_URL = siteBaseUrl;

const privatePaths = [
  '/api/',
  '/auth/',
  '/fa/admin/',
  '/en/admin/',
  '/fa/checkout',
  '/en/checkout',
  '/fa/shoppingCart',
  '/en/shoppingCart',
  '/fa/payment',
  '/en/payment',
  '/fa/order',
  '/en/order',
];

const searchCrawlers = [
  'Googlebot',
  'Bingbot',
  'OAI-SearchBot',
  'ChatGPT-User',
  'PerplexityBot',
  'Claude-SearchBot',
  'Applebot',
  'DuckDuckBot',
];

const trainingCrawlers = [
  'GPTBot',
  'Google-Extended',
  'ClaudeBot',
  'anthropic-ai',
  'CCBot',
  'Bytespider',
];

export default function robots(): MetadataRoute.Robots {
  return {
    rules: [
      {
        userAgent: '*',
        allow: '/',
        disallow: privatePaths,
      },
      ...searchCrawlers.map((userAgent) => ({
        userAgent,
        allow: '/',
        disallow: privatePaths,
      })),
      ...trainingCrawlers.map((userAgent) => ({
        userAgent,
        disallow: '/',
      })),
    ],
    sitemap: `${BASE_URL}/sitemap.xml`,
    host: BASE_URL,
  };
}
