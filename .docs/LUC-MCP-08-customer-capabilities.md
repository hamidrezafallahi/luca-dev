# LUC-MCP-08 — Customer Capabilities (customer-mcp-v1)

Baseline: 890a79ff9780f449388fa29359bbda2d67282ba7. Verified on GitHub: PR checks 48962802263, T05 Service Identity 48962802252, T05 Content API 48962802290 all completed successfully. 07 application CI accepted; actual browser consent and external client acceptance remain operational gates. 05C.2 and 10 payment work deferred per owner; no payment development.

## Contract

Existing stateless MCP host, exact HTTPS /mcp/customer resource and delegated OpenIddict grants. Default disabled, Development/Staging only. No additional route, OAuth scope, new package, database migration or REST behavior change. Public and workload contracts unchanged.

| Tool | Required scope | Arguments |
| --- | --- | --- |
| customer_health | Any valid customer grant | None |
| get_my_profile | customer.profile.read | None |
| list_my_addresses | customer.addresses.read | Optional request: after_id, limit |
| get_my_address | customer.addresses.read | request: address_id |
| list_my_orders | customer.orders.read | Optional request: after_id, limit |
| get_my_order | customer.orders.read | request: order_id, optional after_item_id, limit |
| get_my_order_status | customer.orders.read | request: order_id |

No customer_id/user_id arguments; trusted actor ID is derived only from validated delegated identity. Scope governs discovery and each call. Typed nested requests reject unknown fields and string-to-number coercion; all IDs positive, after_id / after_item_id nonnegative, limit 1–20 (default 10). Keyset pagination, exclusive public-to-owner record ID, stable ascending order, no snapshot guarantee; repeat with same grant/tool/filter. No arbitrary query or wildcard scope. Structured results use ok/error/data; invalid_arguments, denied or not_found; missing and foreign records indistinguishable. Tool-level errors set IsError. Transport still performs 401/403 authorization. No content logs introduced.

MediatR Application handlers project bounded DTOs through existing repository interfaces; owner and current active non-deleted role-6 predicates are enforced in the actual SQL for every data projection, including items under the parent order. No staff override. Profile: name/email/phone only, no password/role/tokens/audit. Address list: label/city/state/default, no street/postal/phone; address details include those fields only with address scope. Only active non-deleted addresses. Orders include non-deleted historical/cancelled orders, stored totals and status, current catalog product/variant names (not a historical product-name snapshot), bounded order items, shipping method title and separate tracking code. No shipping address, payment method/config/evidence, private coupon code, supplier identity or other customer's data. The prices are stored order units, not current quote or proof of gateway success. No writes, cart mutation, cancellation, refunds, checkout or payment. customer.cart.read remains reserved for 09.

Revocation and current grants checked at discovery and before dispatch, best-effort recheck before release; no atomicity guarantee across two databases, in-flight data already sent cannot be recalled. No persistent cross-request caching. Existing lifecycle limitation from 07 (permanent grant revocation on account changes) remains. Do not log returned private payloads in operational environments.

## Evidence and gates

Extend existing CommerceOwnershipTests disposable PostgreSQL fixture: both owners, disabled/non-customer/missing accounts, inactive/deleted addresses, foreign IDs and legacy mismatched shipping address, positive projections, paging and invalid bounds, status including cancellation, no secrets. Extend CustomerOAuthTests actual OpenIddict/PostgreSQL + SDK TestServer with synthetic transport handlers: profile-only discovery, direct out-of-scope calls never dispatched, second customer with all implemented read scopes, all six tools, schema excludes actor inputs, nested forged actor rejection, owner revocation leaves second grant intact then revoke all. The wire fixture uses synthetic handler data; actual EF projections separately exercised in CommerceOwnershipTests. Existing regressions retained, path filters include new capability directory. No separate workflow or manual rerun. Local .NET/independent agent unavailable; exact-head CI and operational external-client/browser acceptance required before treating stage as production-ready. No merge/deploy, production credentials or payment operations.
