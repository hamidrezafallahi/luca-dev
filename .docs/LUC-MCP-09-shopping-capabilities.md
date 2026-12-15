# LUC-MCP-09 — Shopping Capabilities (customer-mcp-v1)

Baseline: `15857453a04561845c4f88c22147c6326f069b0a`. Recovered the previous uncommitted candidate tree `c39d6bd05daa2753f3cd165524cddd9b50188178` (13 changed files, no deletions). This stage remains pending exact-head CI and operational acceptance; no deployment, merge or real payment work.

## Contract

The existing /mcp/customer endpoint exposes the following additional tools via explicit per-request allowlisting and current delegation checks:

| Tool | Scope | Behavior |
| --- | --- | --- |
| get_my_cart | customer.cart.read | Own cart, revision, bounded lines and observed availability |
| validate_cart | customer.cart.read | Observational stock and price validation |
| preview_cart_total | customer.cart.read | Estimated total, optional active shipping method and coupon |
| validate_discount_code | customer.cart.read | Validate supplied coupon without consumption |
| add_cart_item | cart.read + cart.write | Add absent offer, absolute quantity 1–100 |
| update_cart_item | cart.read + cart.write | Set owned item quantity 1–100 |
| remove_cart_item | cart.read + cart.write | Remove one owned item |
| clear_my_cart | cart.read + cart.write | Read-only human confirmation URL; never clears through MCP |

Scope shorthand in table means customer.cart.read and customer.cart.write. Existing grants are not automatically expanded. Delegated identity supplies the actor; no arbitrary owner, cart ID, price or payment arguments. Unknown nested inputs are rejected. Current active role-6 actor and owner predicates apply; 100 active/non-deleted-line response boundary (101 rows detect overflow), quantity bound, no stock reservation. Missing/foreign coupons indistinguishable. Quotes share CheckoutPricing and are not orders, reservations or gateway amounts.

Mutations use exact expected_revision (SHA-256 of owner and persisted cart/item stamps) as compare-and-set, not a durable idempotency ledger. A shared PostgreSQL owner/cart/item lock serializes storefront writes, MCP mutation and existing checkout. On stale revision re-read, never blindly retry. Revocation is rechecked at dispatch and before response; no cross-database atomicity guarantee. For full clear, human JWT storefront review and short-lived session-bound HMAC ticket, origin checks, revision recheck and no-store response; no clear mutation tool. Human authorization is separate from delegated OAuth. No new schema or dependency.

## Validation

Existing CustomerOAuthTests exercise actual OAuth/SDK discovery, scoped calls and clear-link/confirmation boundaries using synthetic transport handlers. CommerceOwnershipTests extends real disposable PostgreSQL fixture with cross-owner denial, quantity/offer bounds, coupon privacy, server-price preview, competing same-revision changes, REST revision invalidation, remove/add/clear, and no stock/coupon/order writes. Existing checkout and payment-safety regression suites remain unchanged in intent. No tests were run locally (.NET unavailable); require the three existing PR workflows on the resulting exact HEAD. No independent project subagent execution is available in this environment. Browser consent and live external-client tests remain operational gates. Payment milestones 05C.2 and 10 deferred; after CI acceptance proceed to 11A, not payment.


## Application CI acceptance — 2026-12-12

Accepted exact HEAD `d385d7490a278aa494858db804ea213d8f9802e7`. Verified completed PR checks 48971237614 (Next typegen and tsc), T05 Service Identity 48971237671 (16 passed, 0 failed/skipped), T05 Content API 48971237620 (98 passed, 0 failed/skipped), both model drift and migration gates. Acceptance: eight typed tools, current scope and actor checks, foreign IDs and coupons denied, observed stock and server quote, concurrent revision conflict and REST invalidation, human-only clear boundary, no inventory/coupon consumption or order creation in shopping scenarios, existing regressions retained. This is Application CI acceptance only; browser confirmation, external client acceptance, independent review and existing ImageSharp NU1903 remain open. No merge/deploy. Payment milestones deferred.
