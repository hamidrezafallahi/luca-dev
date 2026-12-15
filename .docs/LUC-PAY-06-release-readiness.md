# LUC-PAY-06 — Validation and release readiness

Baseline: master 68da93a3ecef22eadcab4208d7441670b53528ba. PR #14 merged; PR checks 49113719421, T05 Content API 49113719399 and T05 Service Identity 49113719388 all passed on 88df2b296f364b301a5b149fe173818f43e4aa5e. These are historical results, not the final candidate CI result.

## Final implementation scope
- PAY-00 through PAY-05 are implemented and merged. PAY-06 adds safe default configuration, backend-only optional payment env file in dev Compose, persistent configurable checkout key ring, and focused release acceptance coverage.
- No new migration, payment ledger, arbitrary provider scripting, public settlement endpoint, or changes to the existing bank adapter. Kartik is the first bound provider. Production activation and merchant onboarding are separate owner-controlled operations.
- The provider can be installed but unavailable; Kartik requires the live key, matching canonical nonempty store UUID, unique stable namespace, valid HTTPS callback, webhook secret, fee payer, explicit ReleaseApproved=true AND an active online method. Test mode never dispatches a real storefront order. The admin health action checks GET /me but does not create payments.

## Acceptance matrix
| Requirement | Evidence |
| --- | --- |
| Original price/fee/unique amount and exact hosted URL | KartikPaymentGatewayTests + paymentRouting.test.mjs |
| Fake callback, owner checks, one-way claim, timeout recovery, concurrent settlement | CommerceOwnershipTests + CheckoutPaymentSecurityTests |
| Expiry/cancellation, late transfer, coupon/stock once, webhook replay | CommerceOwnershipTests + KartikPaymentGatewayTests |
| Historical Zarinpal verification and no unknown adapter fallback | CheckoutPaymentSecurityTests + CommerceOwnershipTests |
| Scoped MCP human approval, stale quote, foreign order, verified receipt | CustomerOAuthTests + CommerceOwnershipTests |
| Release gate, malformed configuration and backend-only Docker env | PAY-06 targeted adapter/Compose tests |
| Activated storefront checkout -> start -> disable -> resume -> verify -> receipt | PAY-06 synthetic PostgreSQL scenario |
| Real Kartik connectivity, production currency confirmation, browser and Docker runtime smoke | Operator acceptance required; not executed by this PR |

## Local development (no real funds)
1. Use Docker Compose >=2.24. Copy .env.example to .env for the existing development stack. Copy .env.payments.example to .env.payments only when required. Never add keys to shared .env, frontend, Dockerfile, image, Git or browser bundle. Test credentials go only into backend-only .env.payments. Keep ReleaseApproved=false; leave method inactive.
2. Run docker compose -f docker-compose.dev.yml config --quiet. This validates configuration without printing secrets. Build/start the backend and frontend only in a disposable environment. Use the existing admin payments page for registered providers and explicit health probe. Check that the shop does not offer Kartik in test mode.
3. For live-format synthetic tests use the committed CI fixtures, not a real live key. For genuine sandbox acceptance use a separate Kartik test store/key and isolated database; create a sandbox payment using the official documented test API, simulate paid and expired, verify original amount/order and inspect sandbox webhook delivery. The website intentionally has no tool or endpoint to simulate a live customer payment. Do not copy test records into production or enable real storefront for test mode. Official documentation: https://kartik.club/docs.
4. Inspect the human checkout confirmation on an HTTPS staging storefront. Test scoped consent, cart changes after proposal, double submission, owned pending order resume and verified receipt. Real hosted payment UI can be verified in provider sandbox separately. No card numbers or actual transfer required.

## Production integration (review only, not applied)
Reviewed luca-prod master 945d5c850c5790738c7a857b489aee576de311eb: docker-compose.prod.yml already has backend-only .env.mcp and exposes backend only on loopback; nginx /api/ forwards to backend, and /mcp/customer routes to backend. Its deploy.yml can deploy on master push; luca-dev main.yml can build/push/deploy on master push. Do not merge either candidate without release approval. No production repo modification or production action in PAY-06.

Option A (no Compose env change): use existing operator-managed backend-only .env.mcp for the Kartik variables. Option B (recommended separation): add optional .env.payments under backend.env_file, after .env.mcp, using the same mapping syntax. Never attach it to frontend, nginx, postgres, pgAdmin or automation containers. Confirm file permissions and gitignore on the target server. Do not print docker compose config or docker inspect environment to a shared terminal/log.

Required key configuration (examples only; fill on server):
```dotenv
Kartik__Environment=live
Kartik__ApiKey=
Kartik__WebhookSecret=
Kartik__StoreId=
Kartik__OrderNamespace=luca-production
Kartik__CallbackUrl=https://lucaloupe.ir/fa/payment
Kartik__FeePayer=merchant
Kartik__ReleaseApproved=false
```
Use a dedicated merchant account/key for Luca and a stable unique deployment namespace; store ID comes from Kartik, not the example. Confirm the canonical HTTPS origin on the VPS. Register https://lucaloupe.ir/api/payments/webhooks/kartik in the matching provider dashboard. Keep clocks synchronized (signature tolerance 300s). Egress only to the official API origin https://panel.kartik.club; preserve raw webhook body and Kartik-Signature through nginx. No caching of callbacks, BFF, consent or webhook endpoints; avoid logging query strings or hosted tokens, in particular /auth/agent-consent and /api/customer-oauth/checkout/preview. Existing /api/ route must allow POST and pass Authorization/signature; confirm configuration with nginx -t and staging smoke test.

For customer MCP handoffs, mount an access-restricted persistent writable directory (encrypted storage) into backend and configure CustomerOAuth__DataProtectionKeyDirectory=/run/luca-checkout-keys. Example backend volume: ./.mcp-secrets/checkout-keys:/run/luca-checkout-keys. Create the directory on the host outside Git with ownership matching the non-root runtime user; resolve uid/gid from the actual image, no chmod 777. Share the same protected key ring among replicas of this deployment, never between test/live. Do not use the read-only OAuth identity certificate directory for writable keys. Back up keys securely. Directory configuration is optional for existing deployments; without persistent storage, restart can invalidate outstanding five-minute proposals (fail closed). File-system key persistence does not itself encrypt keys at rest; operator must provide encrypted disk/storage and access control. Existing OAuth certificate and consent-secret setup remains unchanged. Provision new client scopes customer.payments.read + customer.checkout.prepare and their prerequisites only for permitted clients; existing grants need fresh consent.

## Release checklist / owner sign-off
- [ ] All exact-head PR CI green, including Compose config check, content PostgreSQL migrations/tests and service identity tests; no new model drift.
- [ ] Confirm shop stored order units match Kartik TOMAN, including product price, shipping, coupons, checkout preview and receipt. Do not silently multiply/divide historic stored values. Existing storefront locale formatting has historic inconsistencies; actual merchant/store unit validation is mandatory before enabling.
- [ ] Verify a recent recoverable database backup (restore tested outside production), both application images pinned to accepted release SHA, no pending incompatible migration or unrelated open PR conflict. Review deploy automation before merge.
- [ ] Staging HTTPS browser checkout, expired/cancelled/late review, recovery and MCP consent checked with synthetic/sandbox data; admin connection probe confirms exact merchant and environment. Verify webhook ping and rejection of unsigned input. Confirm recurring Hangfire payment-reconciliation is registered, running, and has no recurring failure.
- [ ] Obtain explicit owner acceptance for live activation. No live test transfer or API create without owner consent. Enable release gate via backend-only server config and enable the method in admin; keep bank adapter unchanged unless a valid bank merchant has been configured. Verify default order, method availability, exact payable amount and provider identity before any owner-approved transaction.

## Operations and rollback
Stop new Kartik payments by disabling the method and/or setting ReleaseApproved=false (recreate backend only through authorized deploy procedure). Keep the original API key/account/environment/namespace/fee policy and webhook secret while attempts remain unresolved. Do not remove the adapter, delete payment rows, reassign method code, force paid/cancelled, release stock from time alone, or down-migrate a populated ledger. Existing bound attempts may still be verified/reconciled after new dispatch is disabled. A lost create response is inquiry-only by stable order; do not retry create. Late/manual/ambiguous deposits stay in review; do not fulfill or promise refunds until evidence is resolved. Restore an older binary only after compatibility review: pre-bound implementations cannot safely manage outstanding bound attempts. Prefer rolling forward and keeping compatible worker/webhook code. Keep Zarinpal historical receipt evidence intact.

Read-only monitoring (run against the correct database, authorized operator, no PII/credentials):
```sql
SELECT "ProviderCode", "ProviderEnvironment", "ReconciliationState", COUNT(*)
FROM "Payment" WHERE "ProviderCode" IS NOT NULL AND NOT "IsDeleted"
GROUP BY 1,2,3 ORDER BY 1,2,3;
SELECT COUNT(*) AS pending_webhooks, MIN("ReceivedAt") AS oldest_pending
FROM "PaymentWebhookEvents" WHERE "ProcessedAt" IS NULL;
```
Check admin payment review filter and Hangfire logs. Unknown and late-review cases require operator reconciliation with provider dashboard/support. Polling retries every five minutes; released attempts are polled seven days, later signed notices still enter inbox. An unresolved notice is not automatically discarded. Do not enable provider if backlog or evidence mismatches are unexplained.

Final status: code candidate prepared, exact-head CI and runtime/merchant acceptance still required. No local .NET SDK or Docker engine in execution environment, no actual provider calls, payment, deploy or production release.
