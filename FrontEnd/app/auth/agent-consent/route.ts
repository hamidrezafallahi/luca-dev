import { createHash, createHmac, timingSafeEqual } from 'node:crypto';
import { cookies } from 'next/headers';
import { ACCESS_COOKIE } from '@lib/auth-cookies';

export const dynamic = 'force-dynamic';
export const runtime = 'nodejs';

const fields = ['client_id', 'redirect_uri', 'response_type', 'scope', 'state',
  'code_challenge', 'code_challenge_method', 'resource', 'response_mode'] as const;
const scopeLabels: Record<string, string> = {
  'customer.profile.read': 'مشاهده پروفایل / Read profile',
  'customer.addresses.read': 'مشاهده آدرس‌ها / Read addresses',
  'customer.orders.read': 'مشاهده سفارش‌ها / Read orders',
  'customer.cart.read': 'مشاهده سبد خرید / Read cart',
  'customer.cart.write': 'افزودن، تغییر تعداد و حذف اقلام سبد خرید / Edit cart items',
  'customer.payments.read': 'مشاهده وضعیت و رسید پرداخت‌های خود / Read own payments and receipts',
  'customer.checkout.prepare': 'آماده‌سازی پیشنهاد خرید و لینک تأیید انسانی / Prepare human checkout and payment handoff',
};
const headers = {
  'Cache-Control': 'private, no-store',
  'Content-Security-Policy': "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'",
  'Referrer-Policy': 'no-referrer',
  'X-Content-Type-Options': 'nosniff',
  'X-Frame-Options': 'DENY',
};
function escape(value: unknown): string {
  const chars: Record<string, string> = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' };
  return String(value ?? '').replace(/[&<>"']/g, c => chars[c] ?? c);
}
function html(body: string, status = 200) {
  return new Response(`<!doctype html><html lang="fa" dir="rtl"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>لوکا — مجوز اتصال ایجنت</title><style>body{font:16px/1.7 system-ui,sans-serif;background:#f7f7f7;color:#222;margin:0}main{max-width:640px;margin:32px auto;padding:24px;background:white;border:1px solid #ddd;border-radius:12px}button,a{font:inherit}button{padding:10px 18px;margin:8px;cursor:pointer}code{overflow-wrap:anywhere;direction:ltr;unicode-bidi:isolate}li{margin:8px 0}</style><main><h1>مجوز اتصال ایجنت / Agent access</h1>${body}</main></html>`, {
    status, headers: { ...headers, 'Content-Type': 'text/html; charset=utf-8' },
  });
}
function config() {
  try {
    const issuer = new URL(process.env.CUSTOMER_OAUTH_ISSUER ?? '');
    const consent = new URL(process.env.CUSTOMER_OAUTH_CONSENT_ORIGIN ?? '');
    const secret = process.env.CUSTOMER_OAUTH_CONSENT_SECRET ?? '';
    if (issuer.protocol !== 'https:' || issuer.pathname !== '/api/service-identity/' ||
      issuer.username || issuer.password || issuer.search || issuer.hash ||
      consent.protocol !== 'https:' || consent.pathname !== '/' ||
      consent.username || consent.password || consent.search || consent.hash ||
      Buffer.byteLength(secret) < 32) return null;
    return { issuer, consent, secret };
  } catch { return null; }
}
type Config = NonNullable<ReturnType<typeof config>>;
function requestFields(params: URLSearchParams, cfg: Config): string[] | null {
  if (fields.some(k => params.getAll(k).length !== 1)) return null;
  const values = fields.map(k => params.get(k)!);
  const [id, callback, response, scope, state, challenge, method, resource, mode] = values;
  if (!/^customer-client-[a-z0-9._-]{1,48}$/.test(id) || response !== 'code' || mode !== 'query' ||
    method !== 'S256' || !/^[A-Za-z0-9_-]{43}$/.test(challenge) || state.length < 16 || state.length > 512 ||
    resource !== cfg.issuer.origin + '/mcp/customer' || callback.length > 500) return null;
  const scopes = scope.split(' ');
  if (!scopes.length || scopes.some(s => !Object.hasOwn(scopeLabels, s)) || new Set(scopes).size !== scopes.length) return null;
  try {
    const url = new URL(callback);
    if (url.protocol !== 'https:' || url.username || url.password || url.search || url.hash || url.href !== callback) return null;
  } catch { return null; }
  return values;
}
function ticket(cfg: Config, access: string, operation: string, values: string[], expires: number) {
  return createHmac('sha256', cfg.secret).update(JSON.stringify([
    operation, values, expires, createHash('sha256').update(access).digest('hex'),
  ])).digest('hex');
}
function validTicket(cfg: Config, access: string, operation: string, values: string[], params: URLSearchParams) {
  const expiry = Number(params.get('expires'));
  const provided = params.get('ticket') ?? '';
  if (!Number.isSafeInteger(expiry) || expiry < Date.now() || expiry > Date.now() + 300000 || !/^[a-f0-9]{64}$/.test(provided)) return false;
  return timingSafeEqual(Buffer.from(provided, 'hex'), Buffer.from(ticket(cfg, access, operation, values, expiry), 'hex'));
}
function hidden(name: string, value: string) { return `<input type="hidden" name="${escape(name)}" value="${escape(value)}">`; }
function signed(cfg: Config, access: string, op: string, values: string[]) {
  const expires = Date.now() + 300000;
  return hidden('operation', op) + hidden('expires', String(expires)) + hidden('ticket', ticket(cfg, access, op, values, expires));
}
async function upstream(cfg: Config, access: string, path: string, body?: URLSearchParams) {
  return fetch(new URL(path, cfg.issuer.origin), {
    method: body ? 'POST' : 'GET',
    headers: { Authorization: 'Bearer ' + access, ...(body ? { 'Content-Type': 'application/x-www-form-urlencoded' } : {}) },
    body, cache: 'no-store', redirect: 'manual', signal: AbortSignal.timeout(10000),
  });
}

export async function GET(req: Request) {
  const cfg = config();
  if (!cfg) return html('این قابلیت هنوز فعال نیست. / Not enabled.', 404);
  const params = new URL(req.url).searchParams;
  const access = (await cookies()).get(ACCESS_COOKIE)?.value;
  if (!access) return html('<p>ابتدا در تب جداگانه وارد حساب لوکا شوید، سپس همین صفحه را دوباره بارگذاری کنید.</p><a href="/fa/register" target="_blank" rel="noopener noreferrer">ورود به حساب / Sign in</a>', 401);
  try {
    const session = await upstream(cfg, access, '/api/customer-oauth/session');
    if (!session.ok) return html('<p>نشست معتبر مشتری لازم است. در تب جداگانه دوباره وارد حساب شوید و صفحه را بارگذاری کنید.</p><a href="/fa/register" target="_blank" rel="noopener noreferrer">Sign in</a>', 401);
    const account = await session.json() as { displayName: string };
    const label = `<p>حساب فعلی / Current account: <strong>${escape(account.displayName)}</strong></p>`;
    if (params.has('checkout')) {
      const proposal = params.get('checkout') ?? '';
      if (params.getAll('checkout').length !== 1 || params.has('cart_clear') || params.has('client_id') ||
          !/^[A-Za-z0-9_-]{1,4096}$/.test(proposal)) return html('Invalid checkout proposal.', 400);
      const result = await upstream(cfg, access, '/api/customer-oauth/checkout/preview?ticket=' + encodeURIComponent(proposal));
      if (!result.ok) return html('پیشنهاد خرید منقضی شده، تغییر کرده یا متعلق به این حساب نیست. / Checkout proposal expired, changed or belongs to another account.', 409);
      const review = await result.json() as { addressName: string; address: string; shippingMethod: string;
        paymentMethod: string; providerCode: string; quote: { items: number; shipping: number; discount: number; final: number };
        items: { name: string; variantName: string | null; variantValue: string | null; quantity: number; unitPrice: number; netAmount: number }[] };
      if (!review.items?.length || review.items.length > 100 || !Number.isFinite(review.quote?.final) || review.quote.final <= 0)
        return html('Invalid checkout proposal.', 409);
      const amount = (value: number) => escape(new Intl.NumberFormat('fa-IR').format(value)) + ' تومان';
      return html(label + '<h2>تأیید سفارش / Confirm order</h2><p>ثبت سفارش، رزرو کالا و مصرف تخفیف پس از تأیید شما انجام می‌شود. هیچ وجهی اکنون منتقل نمی‌شود.</p><ul>' +
        review.items.map(item => '<li>' + escape(item.name) + ' ' + escape(item.variantName) + ' ' + escape(item.variantValue) +
          ' × ' + escape(item.quantity) + ' — ' + amount(item.netAmount) + '</li>').join('') +
        '</ul><p>گیرنده: ' + escape(review.addressName) + '<br>آدرس: ' + escape(review.address) + '<br>ارسال: ' + escape(review.shippingMethod) +
        '<br>پرداخت: ' + escape(review.paymentMethod) + '</p><p>کالا: ' + amount(review.quote.items) +
        '<br>ارسال: ' + amount(review.quote.shipping) + '<br>تخفیف: ' + amount(review.quote.discount) +
        '<br><strong>مبلغ سفارش: ' + amount(review.quote.final) + '</strong></p>' +
        (review.providerCode === 'Kartik' ? '<p>مبلغ دقیق کارت‌به‌کارت و کارمزد احتمالی قبل از انتقال در مرحله پرداخت نشان داده می‌شود.</p>' : '') +
        '<form method="post" action="/auth/agent-consent">' + signed(cfg, access, 'checkout', [proposal]) +
        hidden('proposal', proposal) + '<button type="submit" name="decision" value="approve">تأیید و ثبت سفارش / Confirm order</button></form><p><a href="/fa/shoppingCart">انصراف / Cancel</a></p>');
    }
    if (params.has('cart_clear')) {
      const revision = params.get('cart_clear') ?? '';
      if (params.getAll('cart_clear').length !== 1 || params.has('client_id') || !/^[a-f0-9]{64}$/.test(revision))
        return html('Invalid cart confirmation.', 400);
      const result = await upstream(cfg, access, '/api/customer-oauth/cart/clear-preview?revision=' + revision);
      if (!result.ok) return html('سبد تغییر کرده یا متعلق به این حساب نیست. / Cart changed or belongs to another account.', 409);
      const cart = await result.json() as { revision: string; editable: boolean; items: { id: number; name: string | null; variantName: string | null; variantValue: string | null; quantity: number }[] };
      if (cart.revision !== revision || !cart.editable || !cart.items.length || cart.items.length > 100)
        return html('Invalid cart confirmation.', 409);
      return html(label + '<h2>تخلیه کامل سبد خرید / Clear entire cart</h2><p>همه اقلام زیر حذف می‌شوند. سفارش یا پرداختی انجام نمی‌شود.</p><ul>' +
        cart.items.map(item => '<li>' + escape(item.name ?? ('Item #' + item.id)) + ' ' + escape(item.variantName) + ' ' + escape(item.variantValue) + ' × ' + escape(item.quantity) + '</li>').join('') +
        '</ul><form method="post" action="/auth/agent-consent">' + signed(cfg, access, 'clear-cart', [revision]) +
        hidden('revision', revision) + '<button type="submit" name="decision" value="approve">تأیید حذف تمام اقلام / Confirm clear</button></form><p><a href="/auth/agent-consent">انصراف / Cancel</a></p>');
    }
    if (!params.has('client_id')) {
      const result = await upstream(cfg, access, '/api/customer-oauth/grants');
      if (!result.ok) return html('فهرست مجوزها در دسترس نیست.', 503);
      const data = await result.json() as { items: { id: string; clientId: string; scopes: string[] }[] };
      return html(label + '<h2>مجوزهای فعلی / Active grants</h2>' + (data.items.length ? data.items.map(g =>
        `<section><p><code>${escape(g.clientId)}</code></p><ul>${g.scopes.map(s => '<li>' + escape(scopeLabels[s] ?? s) + '</li>').join('')}</ul><form method="post" action="/auth/agent-consent">${signed(cfg, access, 'revoke', [g.id])}${hidden('id', g.id)}<button type="submit">لغو مجوز / Revoke</button></form></section>`).join('') : '<p>مجوز فعالی ندارید.</p>') + `<form method="post" action="/auth/agent-consent">${signed(cfg, access, 'revoke-all', [])}<button type="submit">لغو تمام مجوزهای ایجنت / Revoke all</button></form>`);
    }
    const values = requestFields(params, cfg);
    if (!values) return html('درخواست نامعتبر است. / Invalid request.', 400);
    return html(label + `<p>کلاینت <code>${escape(values[0])}</code> درخواست دسترسی زیر را دارد:</p><ul>${values[3].split(' ').map(s => '<li>' + escape(scopeLabels[s]) + '</li>').join('')}</ul><p>مقصد بازگشت: <code>${escape(values[1])}</code></p><p>این مجوز شامل انتقال وجه یا ثبت خودکار سفارش نیست. ایجنت فقط می‌تواند پیشنهاد خرید آماده کند؛ تأیید سفارش و پرداخت توسط خود شما انجام می‌شود. اگر مجوز تغییر سبد انتخاب شده باشد، ایجنت می‌تواند اقلام سبد را تغییر دهد. دسترسی را می‌توانید لغو کنید.</p><form method="post" action="/auth/agent-consent">${signed(cfg, access, 'consent', values)}${fields.map((k, i) => hidden(k, values[i])).join('')}<button type="submit" name="decision" value="approve">تأیید / Allow</button><button type="submit" name="decision" value="deny">رد / Deny</button></form><p><a href="/auth/agent-consent">مدیریت مجوزهای قبلی</a></p>`);
  } catch { return html('سرویس مجوز در دسترس نیست. / Service unavailable.', 503); }
}
export async function POST(req: Request) {
  const cfg = config();
  if (!cfg) return html('Not enabled.', 404);
  // Cookies are not forwarded unless the submission originated at the configured storefront.
  if (req.headers.get('origin') !== cfg.consent.origin ||
    (req.headers.has('sec-fetch-site') && req.headers.get('sec-fetch-site') !== 'same-origin') ||
    !req.headers.get('content-type')?.startsWith('application/x-www-form-urlencoded'))
    return html('Invalid origin.', 403);
  const access = (await cookies()).get(ACCESS_COOKIE)?.value;
  if (!access) return html('Sign in again.', 401);
  if (Number(req.headers.get('content-length') ?? '0') > 8192) return html('Request too large.', 413);
  const raw = await req.text();
  if (raw.length > 8192) return html('Request too large.', 413);
  const params = new URLSearchParams(raw);
  if ([...params.keys()].some(k => params.getAll(k).length !== 1)) return html('Invalid request.', 400);
  try {
    if (params.get('operation') === 'checkout') {
      const proposal = params.get('proposal') ?? '';
      if (!/^[A-Za-z0-9_-]{1,4096}$/.test(proposal) || params.get('decision') !== 'approve' ||
          !validTicket(cfg, access, 'checkout', [proposal], params)) return html('Invalid checkout confirmation.', 403);
      const result = await upstream(cfg, access, '/api/customer-oauth/checkout/confirm', new URLSearchParams({ ticket: proposal }));
      if (!result.ok) return html('سفارش تأیید نشد. وضعیت سفارش‌ها را بررسی کنید و در صورت تغییر سبد یا قیمت، پیشنهاد جدید بگیرید. / Order not confirmed; check your orders before retrying.', result.status);
      const receipt = await result.json() as { orderId: number };
      if (!Number.isSafeInteger(receipt.orderId) || receipt.orderId <= 0 || receipt.orderId > 2147483647)
        return html('نتیجه ثبت سفارش نامشخص است. سفارش‌های خود را بررسی کنید. / Outcome unknown; check orders.', 502);
      return new Response(null, { status: 303, headers: { ...headers, Location: '/fa/order?orderId=' + receipt.orderId } });
    }
    if (params.get('operation') === 'clear-cart') {
      const revision = params.get('revision') ?? '';
      if (!/^[a-f0-9]{64}$/.test(revision) || params.get('decision') !== 'approve' ||
        !validTicket(cfg, access, 'clear-cart', [revision], params)) return html('Invalid cart confirmation.', 403);
      const result = await upstream(cfg, access, '/api/customer-oauth/cart/clear', new URLSearchParams({ revision }));
      if (!result.ok) return html('تخلیه سبد تأیید نشد؛ وضعیت فعلی را دوباره بررسی کنید. / Clear not confirmed; review the current cart.', result.status);
      return html('<p>سبد خرید تأییدشده تخلیه شد. / Confirmed cart cleared.</p><p><a href="/auth/agent-consent">مدیریت مجوزها / Manage grants</a></p>');
    }
    if (params.get('operation') === 'revoke-all') {
      if (!validTicket(cfg, access, 'revoke-all', [], params)) return html('Invalid consent session.', 403);
      const result = await upstream(cfg, access, '/api/customer-oauth/grants/revoke-all', new URLSearchParams());
      if (!result.ok) return html('لغو مجوزها تأیید نشد.', result.status);
      return new Response(null, { status: 303, headers: { ...headers, Location: '/auth/agent-consent' } });
    }
    if (params.get('operation') === 'revoke') {
      const id = params.get('id') ?? '';
      if (!/^[A-Za-z0-9-]{1,100}$/.test(id) || !validTicket(cfg, access, 'revoke', [id], params)) return html('Invalid consent session.', 403);
      const result = await upstream(cfg, access, '/api/customer-oauth/grants/' + encodeURIComponent(id) + '/revoke', new URLSearchParams());
      if (!result.ok) return html('لغو مجوز تأیید نشد. / Revocation not confirmed.', result.status);
      return new Response(null, { status: 303, headers: { ...headers, Location: '/auth/agent-consent' } });
    }
    const values = requestFields(params, cfg);
    if (params.get('operation') !== 'consent' || !values || !validTicket(cfg, access, 'consent', values, params) ||
      !['approve', 'deny'].includes(params.get('decision') ?? '')) return html('Invalid consent session.', 403);
    const body = new URLSearchParams(fields.map((k, i): [string, string] => [k, values[i]]));
    body.set('decision', params.get('decision')!);
    const result = await upstream(cfg, access, '/api/service-identity/authorize', body);
    const location = result.headers.get('location');
    if (![302, 303].includes(result.status) || !location) return html('صدور مجوز تأیید نشد. / Authorization not confirmed.', 400);
    const target = new URL(location);
    const registered = new URL(values[1]);
    if (target.origin !== registered.origin || target.pathname !== registered.pathname || target.username || target.password || target.hash ||
      target.searchParams.get('state') !== values[4] ||
      (target.searchParams.has('code') === target.searchParams.has('error')))
      return html('Invalid authorization response.', 502);
    return new Response(null, { status: 303, headers: { ...headers, Location: target.href } });
  } catch { return html('Authorization service unavailable.', 503); }
}
