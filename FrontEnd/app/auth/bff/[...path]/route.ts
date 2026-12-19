import { cookies } from 'next/headers';
import { NextRequest, NextResponse } from 'next/server';
import { revalidatePath, revalidateTag } from 'next/cache';

import { serverApiBaseUrl } from '@lib/api';
import {
  ACCESS_COOKIE,
  REFRESH_COOKIE,
} from '@lib/auth-cookies';
import { clientIpHeaders } from '@lib/client-ip';
import {
  clearSessionCookies,
  refreshTokens,
  writeSessionCookies,
} from '@lib/session-refresh';
import { describeStatus } from '@lib/apiError';

export const dynamic = 'force-dynamic';
/** Allow large banner/product image uploads through the BFF. */
export const maxDuration = 120;

type RouteContext = {
  params: Promise<{ path: string[] }>;
};

async function proxyToBackend(req: NextRequest, pathParts: string[]) {
  // The consent bridge has stricter origin, request binding and redirect controls.
  // Never send storefront credentials through this generic proxy to its endpoints.
  if (pathParts.some(p => p === '.' || p === '..' || /[\\/%]/.test(p)) ||
    ['customer-oauth', 'service-identity'].includes(pathParts[0]?.toLowerCase())) {
    return NextResponse.json({ isSuccess: false, error: 'Forbidden' }, { status: 403 });
  }
  const path = pathParts.map(encodeURIComponent).join('/');
  const incomingUrl = new URL(req.url);
  const targetUrl = `${serverApiBaseUrl}/${path}${incomingUrl.search}`;

  const cookieStore = await cookies();
  let accessToken = cookieStore.get(ACCESS_COOKIE)?.value;
  const refreshToken = cookieStore.get(REFRESH_COOKIE)?.value;

  const headers = new Headers(clientIpHeaders(req.headers));
  const contentType = req.headers.get('content-type');
  if (contentType) {
    headers.set('content-type', contentType);
  }
  const accept = req.headers.get('accept');
  if (accept) {
    headers.set('accept', accept);
  }
  if (accessToken) {
    headers.set('Authorization', `Bearer ${accessToken}`);
  }

  const method = req.method.toUpperCase();
  const analyticsVisit = req.headers.get('x-analytics-visit');
  if (
    method === 'POST' &&
    ['payments/request', 'contactrequests'].includes(path.toLowerCase()) &&
    analyticsVisit &&
    /^[\da-f-]{36}:[\da-f-]{36}$/i.test(analyticsVisit)
  ) {
    headers.set('x-analytics-visit', analyticsVisit);
  }
  const refreshContent = (response: Response) => {
    if (!response.ok || !['POST', 'PUT', 'PATCH', 'DELETE'].includes(method)) return;
    const entity = pathParts[0]?.toLowerCase();
    if (entity === 'landingfeatures') {
      revalidateTag('landingFeatures');
      revalidatePath('/fa');
      revalidatePath('/en');
    } else if (entity === 'landing') {
      revalidateTag('landing');
      revalidateTag('Landing/slide');
      revalidatePath('/fa');
      revalidatePath('/en');
    } else if (entity === 'landingexperiences' || entity === 'landingpagecomponents') {
      revalidateTag(entity === 'landingexperiences' ? 'landingExperience' : 'landingPageComponents');
      revalidatePath('/fa');
      revalidatePath('/en');
    } else if (entity === 'aboutsections') {
      revalidateTag('aboutSections');
      revalidatePath('/fa/story');
      revalidatePath('/en/story');
    } else if (
      entity === 'products' ||
      entity === 'productoffers' ||
      entity === 'discounts'
    ) {
      revalidateTag('products');
      revalidatePath('/fa/price-list');
      revalidatePath('/en/price-list');
    }
  };

  // Backup restore uploads can be hundreds of MB: stream the body straight through
  // instead of buffering it in memory. A streamed body cannot be replayed, so there
  // is no refresh-and-retry here (the admin page refreshes the session first and
  // re-sends the upload itself after a 401).
  if (method === 'POST' && path === 'Backup/restore') {
    const streamed = await fetch(targetUrl, {
      method,
      headers,
      body: req.body,
      // Node's fetch requires this when the request body is a stream.
      duplex: 'half',
      cache: 'no-store',
    } as RequestInit & { duplex: 'half' });
    const streamedHeaders = new Headers();
    const streamedType = streamed.headers.get('content-type');
    if (streamedType) {
      streamedHeaders.set('content-type', streamedType);
    }
    return new NextResponse(streamed.body, {
      status: streamed.status,
      headers: streamedHeaders,
    });
  }

  const body =
    method === 'GET' || method === 'HEAD' ? undefined : await req.arrayBuffer();

  let upstream = await fetch(targetUrl, {
    method,
    headers,
    body,
    cache: 'no-store',
  });

  if (upstream.status === 401 && refreshToken) {
    const refreshed = await refreshTokens(accessToken, refreshToken, req.headers);
    if (refreshed.kind === 'refreshed') {
      accessToken = refreshed.accessToken;
      headers.set('Authorization', `Bearer ${accessToken}`);
      upstream = await fetch(targetUrl, {
        method,
        headers,
        body,
        cache: 'no-store',
      });

      const res = toClientResponse(upstream, path);
      refreshContent(upstream);
      writeSessionCookies(res.cookies, refreshed);
      return res;
    }
    if (refreshed.kind === 'invalid') {
      // Dead session: drop its cookies. The client then gets 401 from /auth/refresh
      // too and goes to the login page.
      const res = toClientResponse(upstream, path);
      clearSessionCookies(res.cookies);
      return res;
    }
  }

  const res = toClientResponse(upstream, path);
  refreshContent(upstream);
  return res;
}

function toClientResponse(upstream: Response, path: string) {
  const responseHeaders = new Headers();
  const upstreamType = upstream.headers.get('content-type');
  if (upstreamType) {
    responseHeaders.set('content-type', upstreamType);
  }
  copyDownloadHeaders(upstream, responseHeaders);
  if (/^(analytics\/|payments(?:\/|$)|paymentmethods(?:\/|$)|admin\/payment)/i.test(path)) {
    responseHeaders.set('cache-control', 'private, no-store');
  }

  return new NextResponse(upstream.body, {
    status: upstream.status,
    headers: responseHeaders,
  });
}

/** Keeps the file name of downloads (e.g. Excel exports) when proxying. */
function copyDownloadHeaders(upstream: Response, target: Headers) {
  const disposition = upstream.headers.get('content-disposition');
  if (disposition) {
    target.set('content-disposition', disposition);
  }
}

async function handle(req: NextRequest, context: RouteContext) {
  const { path } = await context.params;
  if (!path?.length) {
    return NextResponse.json(
      {
        isSuccess: false,
        error: 'آدرس سرویس در درخواست مشخص نشده است.',
        errorCode: 'BAD_REQUEST',
      },
      { status: 400 },
    );
  }
  try {
    return await proxyToBackend(req, path);
  } catch (error) {
    console.error('BFF: no answer from the backend', req.nextUrl.pathname, error);
    return NextResponse.json(
      {
        isSuccess: false,
        error: describeStatus(503),
        errorCode: 'SERVICE_UNAVAILABLE',
      },
      { status: 502 }
    );
  }
}

export const GET = handle;
export const POST = handle;
export const PUT = handle;
export const PATCH = handle;
export const DELETE = handle;
