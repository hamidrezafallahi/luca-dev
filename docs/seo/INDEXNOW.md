# IndexNow and sitemap freshness

IndexNow notifies participating search engines, including Bing, when a public Luca URL is added, updated, unpublished, or deleted. Google does not use IndexNow. Google discovery still depends on the existing sitemap, canonical tags, hreflang, and crawlable server-rendered pages.

An accepted IndexNow response (`200` or `202`) means the ping was received. It is not proof that a URL was indexed.

## Configuration

IndexNow is disabled until it is fully configured.

Backend (`IndexNow__*` environment variables or `IndexNow` in appsettings):

| Setting | Purpose |
| --- | --- |
| `IndexNow:Enabled` | Master switch. Keep `false` until the key and public site URL are ready. |
| `IndexNow:Key` | Ownership key, 8–128 characters, only `A–Z`, `a–z`, `0–9`, and `-`. |
| `IndexNow:SiteUrl` | Canonical public origin, for production `https://lucaloupe.ir`. |
| `IndexNow:Endpoint` | Defaults to `https://api.indexnow.org/indexnow`. |

Frontend (server-only, never `NEXT_PUBLIC_`):

- `INDEXNOW_KEY` or `IndexNow__Key` must be the same value as the backend key.

Generate a key locally, for example:

```bash
openssl rand -hex 16
```

Put the real values in the host environment or secret store. Do not commit them. `.env.example` and appsettings keep empty placeholders and `Enabled=false`.

## Key verification

Search engines fetch:

`https://lucaloupe.ir/{key}.txt`

The response body must be exactly the key. Next.js rewrites that path to the IndexNow key route. Locale middleware already excludes `.txt` files, so the file is not redirected to `/fa` or `/en`. Production Nginx must pass `/{key}.txt` through to the frontend without authentication.

After deploy, confirm:

```bash
curl -fsS "https://lucaloupe.ir/${INDEXNOW_KEY}.txt"
```

## What triggers a notification

Notifications are queued only after a successful database commit, on Hangfire, so IndexNow outages do not fail publishing.

Public localized URLs (`/fa/...` and `/en/...`) are submitted for:

- Products: create when active, public updates, image changes, activate/deactivate, delete, slug changes (old and new URL)
- Blogs: first publication, published updates, unpublish, delete, slug changes
- MCP / Content Studio publish and revision publish, through the same notifier
- Categories, brands, tags, and discounts when their public URL is created, updated, unpublished, or removed
- Home, FAQ, and story pages when their public landing content changes

Drafts, inactive content, admin routes, and private checkout/account paths are not submitted. Duplicate URLs are collapsed, and the same URL is not resubmitted within a short window.

## Sitemap, Google, and Bing

`/sitemap.xml` remains the dynamic sitemap. `lastmod` uses the content `UpdatedAt`/`CreatedAt` timestamp when the API provides one. Unknown dates are omitted. Static listing pages no longer receive the current request time. Failed backend fetches are not cached as a complete sitemap.

Google Search Console, one-time:

1. Open the `lucaloupe.ir` property.
2. Go to Sitemaps.
3. Submit `https://lucaloupe.ir/sitemap.xml`.

Bing Webmaster Tools, one-time:

1. Add or open the `lucaloupe.ir` site.
2. Submit `https://lucaloupe.ir/sitemap.xml`.
3. Optionally confirm IndexNow in Bing Webmaster Tools after the key file is live.

Do not use Google’s Indexing API for ordinary products or articles.

## Monitoring and troubleshooting

- Backend logs: `IndexNow accepted`, `retryable HTTP`, `rejected`, or enqueue failures. Logs never include the key.
- Hangfire dashboard (when enabled): `IndexNowNotificationJob` with up to 3 retries.
- `403`: key file missing, wrong body, or key mismatch between backend and frontend.
- `422`: submitted URL host does not match `IndexNow:SiteUrl`.
- `429` / `5xx`: retried with backoff; publishing still succeeds.
- No notifications: `IndexNow:Enabled` is false, key is empty, Hangfire/PostgreSQL is unavailable, or the change was a draft/private update.
