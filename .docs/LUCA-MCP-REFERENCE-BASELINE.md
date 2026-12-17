# Luca MCP — Reference Architecture Baseline v1

Current-source update (2026-12-17): see [final handoff](LUC-MCP-FINAL-HANDOFF.md).
The inventory is now 55 tools (14 public, 20 customer, 21 service) including the five
customer payment/checkout tools from PAY-05. The legacy content REST adapter is removed
locally; external consumer cutover must be verified before deployment. The following
baseline preserves historical decisions and evidence, not the current release status.

**Milestone:** LUC-MCP-15  
**Baseline date:** 2026-12-13  
**Status:** Architecture baseline; not a new operational release or blanket security sign-off.

## 1. Immutable sources and evidence

- Application reference: [luca-dev at 9615127a8073b4c0e419deafae19afa34696916d](https://github.com/hamidrezafallahi/luca-dev/tree/9615127a8073b4c0e419deafae19afa34696916d), including the subsequent payment storefront/admin merge (#11).
- Original MCP merge: [PR #4](https://github.com/hamidrezafallahi/luca-dev/pull/4), merge SHA `43a4426de65e7af8c0730318c329ff1a38f15cee`; exact tested PR head `0dc5e84db4134216e356b795d4a941e95d485611`.
- Studio companion: [PR #4](https://github.com/hamidrezafallahi/Studio/pull/4), tested head `f4a3164e0733af7b28664d1803f40f95b4867035`, merge SHA `fcd3ed68ba2e6d7b3f45d236310198a3657c6b48`.
- Operations: [luca-prod operational handoff at 945d5c850c5790738c7a857b489aee576de311eb](https://github.com/hamidrezafallahi/luca-prod/blob/945d5c850c5790738c7a857b489aee576de311eb/docs/LUC-MCP-PROD-HANDOFF.md).
- Detailed local references: [final implementation handoff](LUC-MCP-FINAL-HANDOFF.md), [operations](LUC-MCP-OPERATIONS.md), [frozen workload contract](T05-MCP-WORKLOAD-CONTRACT.md), [MCP-first decision](T05-MCP-FIRST.md). Historical statuses in those documents are superseded by later evidence, not silently rewritten.

Verified at baseline: 50 distinct explicit McpServerTool names across the five API adapter files (1 + 13 public, 15 customer, 14 workload content, 7 workload administration). Git comparison from the original MCP merge to the baseline: 19 commits ahead, 60 changed files; no direct changes to AgentInterface, CustomerOAuth, ContentIntegration, ServiceIdentity, ArticleApproval or ArticleContracts paths. Shared commerce/payment behavior has changed; this is not proof of full regression equivalence.

Existing CI evidence (not rerun in this documentation milestone):

| Exact source | Workflow | Result |
| --- | --- | --- |
| Luca MCP PR head | [PR checks 48985545840](https://github.com/hamidrezafallahi/luca-dev/actions/runs/48985545840) | PASS |
| Luca MCP PR head | [Content API 48985545839](https://github.com/hamidrezafallahi/luca-dev/actions/runs/48985545839) | PASS |
| Luca MCP PR head | [Service Identity 48985545830](https://github.com/hamidrezafallahi/luca-dev/actions/runs/48985545830) | PASS |
| Studio PR head | [Cross-runtime 48986316989](https://github.com/hamidrezafallahi/Studio/actions/runs/48986316989) | PASS |
| Studio PR head | [Docker staging 48986316898](https://github.com/hamidrezafallahi/Studio/actions/runs/48986316898) | PASS |
| Studio PR head | [Content v2 48986316835](https://github.com/hamidrezafallahi/Studio/actions/runs/48986316835) | PASS |
| Studio PR head | [Security baseline 48986316863](https://github.com/hamidrezafallahi/Studio/actions/runs/48986316863) | PASS |
| Studio PR head | [Backup 48986317056](https://github.com/hamidrezafallahi/Studio/actions/runs/48986317056) | PASS |

Studio workflows pin the tested Luca PR head, not the later payment baseline. The live infrastructure checkpoint records the original MCP merge image, not proof of the current running tag. Verify deployment and scoped shared-domain regressions before relying on newer payment behavior.

## 2. Normative architecture for adopting sites

Each website owns its MCP server, application authorization, data, domain invariants, OAuth issuer and resource-specific contracts. Studio is a remote client/orchestrator, not a required runtime dependency or a privileged cross-site database gateway.

```mermaid
flowchart TD
    P[Public MCP client] --> A[Public resource]
    C[Delegated user client] --> B[Customer or domain-user resource]
    S[Studio or authorized workload] --> D[Workload resource]
    A --> E[Site-owned ASP.NET Core MCP host]
    B --> E
    D --> E
    E --> F[Transport guard and resource policies]
    F --> G[Typed application use cases / MediatR]
    G --> H[Domain and repository ports]
    H --> I[Infrastructure / site PostgreSQL]
    O[Site OAuth issuer and separate identity store] --> F
    K[Trusted approval worker and private signing key] --> S
```

Luca uses .NET 10, ModelContextProtocol.AspNetCore 2.4.1 and OpenIddict 7.10.1 (verified in Api.csproj). A site should retain its actual supported stack and domain; matching SDK versions is useful for compatibility, not a mandate to replace working technology. Use the SDK's stateless Streamable HTTP host and explicit request-local tool inventory; never assembly-scan arbitrary operations into agent access. REST and MCP adapters reuse authorized application use cases, not each other's HTTP endpoints. No direct database access by clients or MCP adapters.

### Resource and trust matrix

| Resource in Luca | Principal / grant | Authority |
| --- | --- | --- |
| /mcp | Anonymous | Published/active public data only; read-only |
| /mcp/customer | Human delegated OAuth authorization code + S256 PKCE | Current user consent, role, persisted grants, resource and ownership |
| /mcp/service | Dedicated confidential OAuth client credentials | Current per-client grants, exact resource, scopes and feature flags |

Separate grants and audiences; never treat an ordinary human JWT or legacy REST credential as a workload token. Enforce HTTPS, expected host/port, protected resource metadata and Bearer challenge, bounded requests, rate limits and no-store behavior. Current Luca non-browser MCP transport rejects Origin headers; do not weaken that restriction to accommodate a client. Browser consent is handled separately by the site's frontend. Production startup requires explicit AgentInterface:ProductionEnabled plus individual resource flags; disabled resources stay unavailable. Use persistent distinct OAuth signing/encryption credentials outside Development, separate identity and application databases, scoped database roles, protected secrets and explicit provisioning/rotation/revocation. Never commit secrets, copy another site's keys, or trust client-supplied identity/ownership.

## 3. Verified Luca capability inventory

The counts below describe implemented tool definitions, not unconditional visibility. See [AgentInterfaceHosting.cs](../BackEnd/Api/AgentInterface/AgentInterfaceHosting.cs), [PublicDiscoveryTools.cs](../BackEnd/Api/AgentInterface/PublicDiscoveryTools.cs), [CustomerMcpTools.cs](../BackEnd/Api/AgentInterface/CustomerMcpTools.cs), [WorkloadContentTools.cs](../BackEnd/Api/AgentInterface/WorkloadContentTools.cs) and [AdministrativeSeoTools.cs](../BackEnd/Api/AgentInterface/AdministrativeSeoTools.cs).

**Public (14):** search_products, get_product_details, list_categories, list_brands, get_product_specifications, get_product_availability, list_public_offers, compare_products, search_articles, get_article, list_shipping_methods, get_faq, get_store_info, get_page_metadata.

**Customer (15):** customer_health, get_my_profile, list_my_addresses, get_my_address, list_my_orders, get_my_order, get_my_order_status, get_my_cart, validate_cart, preview_cart_total, validate_discount_code, add_cart_item, update_cart_item, remove_cart_item, clear_my_cart.

Customer scopes: customer.profile.read, customer.addresses.read, customer.orders.read, customer.cart.read, customer.cart.write. Current ownership, consent and authorization are checked server-side. Cart writes use expected_revision compare-and-set and shared concurrency controls; stale revision requires a fresh read. Cart clear provides a human confirmation URL, not an automatic clear. Pricing, discounts, stock and order totals are server-authoritative; no order creation or payment tool in this baseline.

**Workload (21):**

| Group | Tool names | Additional operator control |
| --- | --- | --- |
| Frozen Studio profile (4) | content_health, create_article_draft, publish_article, get_operation_status | Read scope at resource; draft/publish scopes and write gates |
| Owned reads (4) | get_owned_article_status, list_owned_articles, search_owned_articles, get_owned_article_details | ExtendedMcpReadClients |
| Revision (1) | create_owned_article_revision | ExtendedMcpRevisionClients |
| Lifecycle (2) | preview_owned_article_publication, publish_owned_article_revision | ExtendedMcpLifecycleClients |
| Assets (3) | list_allowed_article_tags, get_owned_article_assets, create_owned_article_revision_with_assets | ExtendedMcpAssetClients; revision opt-in for asset write |
| Administration (7) | get_admin_seo_inventory, audit_article_metadata, list_article_refresh_candidates, suggest_article_internal_links, list_admin_seo_settings, check_admin_seo_health, get_admin_analytics_summary | AdministrativeSeoClients; separate probe/analytics flags |

Extensions remain opt-in for separately compatible clients, with required scopes and ownership. Do not enable all 21 on the frozen Studio client. Administration is narrowly scoped read-only reporting, not generic admin CRUD. Media is restricted to the implemented bounded asset path and is not part of the frozen Studio profile. See stage 11A/11B documents for exact flags and constraints.

## 4. Cross-site Studio interoperability contract

For compatible article integrations preserve profile `content-article-mcp-v1` and domain protocol `content-article-v2` unless a separately versioned, coordinated contract is required. Read actual DTOs, SDK schemas and the [workload contract](T05-MCP-WORKLOAD-CONTRACT.md), including its later approval-v2 update. Do not invent a parallel content pipeline.

| Tool | Arguments | Required scope |
| --- | --- | --- |
| content_health | {} | articles.read |
| create_article_draft | request: {idempotency_key, input} | articles.read + articles.draft.write |
| publish_article | request: {idempotency_key, article_id, input} | articles.read + articles.publish |
| get_operation_status | request: {operation_key} | articles.read |

Structured result: profile, status_code, payload, client_id, resource. Check MCP isError, envelope identity and domain receipt rather than assuming transport HTTP 200 means publication. Keep the durable intent, revision, content/snapshot hashes, operation keys and exact resource binding. Unknown writes must reconcile by original key; never blindly resend with a new key. The server verifies independently signed human approval and expected public destination for MCP using content-approval-v2; the lifecycle extension uses content-lifecycle-approval-v1. The private key belongs only to the trusted approval worker; the website holds the corresponding public key. Preserve the independent required-delegated marker and do not downgrade to REST when MCP auth or signing fails.

Use the site's canonical HTTPS origin, exact resource URI, issuer, registered grants and explicit connection profile; no untrusted URL/header override, redirect-based authority switch, or cross-brand credential reuse. Health/discovery are read-only and do not establish publication success. Keep legacy REST frozen until consumer inventory, pending/unknown operation reconciliation, exact compatible profile migration and replacement of required admin flows are verified; retain shared application handlers and ledger.

## 5. Adoption guide: Rooshak, TOBE and Studio

| Project | Reuse | Adapt rather than copy |
| --- | --- | --- |
| Rooshak | Site-owned host, public/store discovery, delegated customer authorization, ownership and cart rules, frozen article workload profile | Actual product/order/cart/discount/identity/payment schema, public fields, pricing and stock rules |
| TOBE | Site-owned host, public discovery, delegated human consent and workload isolation; article profile where compatible | Student/teacher/staff roles, enrollment/program/class/lesson/grammar domain, relationships and visibility; no artificial commerce tools |
| Studio | Explicit typed connector, OAuth discovery, destination binding, durable intents, approval and reconciliation, isolated CI | Per-site origins, credentials, capabilities and schemas; versioned domain-specific extensions; social publishing separate from website data |

These are adoption requirements, not a claim that those other repositories currently comply. Discover each target's actual branch, instructions, prior implementations and domain first. Preserve existing behavior; reuse shared patterns not copied database schemas. Document exceptions with reason and evidence. Do not force identical tool counts. Student, teacher and admin tools require their own current authorization and relationship checks, not just role labels. Public education data must be limited to intentionally published fields. Payments stay outside this baseline: use existing site payment services and explicit human authorization in a separate approved milestone. Never create an agent-controlled payment bypass.

### Minimum adoption acceptance checklist

- [ ] Pin actual target source and reference SHA; map existing use cases and identify intentional deviations.
- [ ] Verify explicit per-resource inventory, input/output schemas, read/write annotations and disabled-by-default optional features.
- [ ] Verify real SDK initialize/list/call, exact OAuth resource/issuer, invalid audience, missing scope, revocation, ownership and public/private isolation as applicable.
- [ ] Exercise domain invariants and concurrency for permitted writes; use disposable DBs and existing migration gates.
- [ ] For Studio-compatible publishing, run actual Node/.NET (or target-runtime) wire tests with synthetic identities, signed approval, destination mismatch/replay denial, durable reconciliation and public readback in isolated staging. No REST fallback.
- [ ] Record exact-head CI evidence and separate live activation evidence; establish operational configuration, backup/rollback and dependency risk disposition before authorized deployment.

Prefer targeted regressions and existing green evidence where scope and source SHA match. Do not repeat broad audits merely to reproduce the reference inventory.

## 6. Operational disposition and remaining roadmap

The production handoff records public MCP (14 tools) and a separately scoped read-only workload as live-verified on the original MCP merge image. The writer credentials/author/public approval key were prepared, but live writer discovery and publication were not verified; publishing/delegated approval flags were off. Customer MCP was disabled. Studio source was merged but its production runtime was not deployed. These are historical operational observations, not live verification by this milestone. Do not reveal or regenerate existing credentials.

| Follow-up | Disposition |
| --- | --- |
| LUC-MCP-15 | Architecture reference documentation; static inventory and scope verification, no runtime changes |
| LUC-MCP-16 | Studio production onboarding; coordinate with Studio owner, verify exact deployed version and controlled signed publication only with explicit authorization |
| LUC-MCP-17 | Customer activation; exact callback/consent settings, isolated verification and separate production approval |
| LUC-MCP-18 / original 12 | Legacy REST retirement only after consumer inventory, drain and compatibility evidence |
| LUC-MCP-19 / original 05C.2 and 10 | Separate payment MCP decision after actual Kartik lifecycle integration; no payment tools authorized by this baseline |

ImageSharp 3.1.11 advisory GHSA-v76p-62qx-wwq2 remains unresolved; prior limited text-workload risk disposition is not a package fix or general release waiver. Broader media use needs separate review. Independent release security sign-off, restore drill and remaining live checks are not claimed here. Do not merge or deploy this document as an implicit release authorization. No code, migration, workflow, runtime configuration or payment changes are required by this milestone.
