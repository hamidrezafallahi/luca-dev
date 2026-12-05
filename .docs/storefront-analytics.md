# Storefront analytics

## Operation

Enable analytics from the Analytics section in the administration dashboard after applying the reviewed EF migration to the intended database. Analytics starts disabled; the administrator's Enabled setting controls collection. There is no visitor consent prompt. The tracker still honors browser Global Privacy Control and Do Not Track signals. Each LUCA deployment represents one storefront and uses its own database. The API derives that boundary from the configured database connection. Browser requests have no tenant selector. The settings and reporting APIs require Admin or SuperAdmin.

The storefront submits bounded batches to /api/Analytics/events and uses /api/Analytics/config for public policy. A route change batches the previous visit's exit and the new page view in one request. Engagement heartbeats and page exits can cause additional requests while a page remains open or closes. Production forwards same-origin /api requests to ASP.NET. Next.js has narrow rewrites for local development. The dashboard calls the authenticated BFF. Analytics uses PostgreSQL and the existing Hangfire scheduler. The retention job runs daily and deletes expired visits, conversions and stale sessions in batches.

Owners can exclude storefront path prefixes, referrer domains and internal network CIDR ranges. The server evaluates configured ranges against the client address supplied by the trusted proxy chain. Only the owner-supplied policy ranges are stored. The campaign allowlist selects among the five supported UTM fields. A disabled field is excluded from browser collection and server persistence.

The ingestion ceiling is configurable with `RateLimiting__AnalyticsPermitLimit`. The default is 600 requests per minute across a backend instance, plus the existing per-client limit. Use traffic measurements to tune this setting. Long date ranges increase database aggregation work even when the displayed results are paginated.

## Measurements

| Metric | Definition |
| --- | --- |
| Page views | One row per accepted visit identifier on an eligible localized route |
| Unique visitors | Distinct random browser identifiers among matching views |
| Sessions | Distinct server-assigned sessions among matching views. A new visit after the configured inactivity window starts a new session |
| Unique page views | Distinct session and canonical path pairs among matching views |
| Average engagement | Accepted visible-page milliseconds divided by matching views |
| Average session engagement | Accepted visible-page milliseconds divided by matching sessions |
| Engaged sessions | Matching sessions with at least two matching views, ten seconds of accepted engagement or a matching conversion |
| Conversion count | Stored successful contact or verified payment conversions in the selected period |
| Conversion rate | Matching sessions with at least one matching conversion divided by matching sessions |
| Landing views | The first tracked view in a matching session |
| Exit views | The last tracked view in a matching session once an exit has been observed or that session has expired |

Visits use locale and canonical storefront path. Query-only changes preserve the current visit and the supported UTM fields are captured on entry. A returning browser with expired inactivity starts a session on the next new visit. A document that stays open can continue to update its existing visit after inactivity without moving that visit to a different session. Campaign and traffic segments use the first touch within the session for both visits and conversions. Last non-direct attribution is stored separately and survives direct traffic. Channel classification uses known UTM media and referrer host patterns. Reports use site-local calendar dates and equal-length comparisons. Daily unique counts cannot be added to derive period uniques.

Page heartbeats carry cumulative visible time. PostgreSQL stores the highest accepted report and enforces an elapsed-time bound. Visibility time is an estimate derived from the browser and cannot measure whether someone was paying attention. Delivery is best effort. Unsent events can be lost if a tab closes during a network outage. Browser automation can mimic human traffic. Bot filtering recognizes known automation signatures.

## Privacy and conversion integrity

The tracker honors GPC and DNT and clears the browser identifier if either signal blocks collection. Disabling analytics in the admin configuration stops collection and clears the browser identifier on the next policy refresh. Earlier aggregate data ages out under the configured retention policy. Analytics tables omit raw IP addresses, raw user agents, full referrer URLs and arbitrary query strings. The existing reverse-proxy access log has its own retention and can record IP addresses, referrers and user agents. Avoid embedding personal data in storefront slugs, page titles and campaign identifiers.

Conversion attribution requires an enabled tracker and an eligible stored visit in an active session. A successful, persisted contact request can record a lead. The honeypot response has no corresponding lead. A purchase enters the report only after the payment gateway confirms it and the commerce transaction commits. Conversion failures are logged without visitor or customer details. Analytics writes are isolated from checkout and contact persistence. A lost attribution event, a closed browser or a measurement outage can omit a conversion. The purchase report therefore measures attributed activity and is not a reconciliation statement.

## SEO interpretation

The dashboard highlights relative traffic and engagement for displayed pages. Use these behavioral signals with conversion and landing-page measurements to decide which pages merit further investigation.

Search Console integration requires a separately authorized Google property and server-managed OAuth credentials. A future connector should request read-only access and persist Search Console measurements in a distinct dataset keyed by verified property, calendar date and Google-reported page URL. Join measurements by normalized canonical URL for combined reports. Google Search clicks, impressions, query data, CTR and average position come from that separate source.
