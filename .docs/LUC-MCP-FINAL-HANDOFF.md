# Luca final local implementation — 2026-12-17

## Final local closeout — this execution (2026-12-17)

Only one source change was made in this execution: an explicit
`Microsoft.EntityFrameworkCore.Relational 10.0.16` PackageReference in
`BackEnd/Application.Tests/Application.Tests.csproj`. Cause: `OpenIddict.EntityFrameworkCore
7.10.1` requires Relational >=10.0.15 on net10.0; Api/Infrastructure also reference EF Design
10.0.16 and resolve 10.0.16, but the test project (no Design reference) resolved 10.0.15 and
produced MSB3277. No SDK/framework upgrade, no suppression and no runtime project change.

Executed locally (all exit 0):

```powershell
dotnet restore BackEnd/Application.Tests/Application.Tests.csproj --ignore-failed-sources -p:NuGetAudit=false --verbosity minimal
dotnet build BackEnd/Application.Tests/Application.Tests.csproj --no-restore -m:1 -nodeReuse:false -p:UseSharedCompilation=false --verbosity minimal
dotnet test BackEnd/Application.Tests/Application.Tests.csproj --no-build --no-restore --filter 'FullyQualifiedName~Application.Tests.AgentInterfaceTests|FullyQualifiedName~Application.Tests.ServiceIdentityTests' --verbosity minimal
```

Build: 0 errors, 556 warnings (pre-existing nullable/xUnit analyzer warnings in unchanged code);
Application.Tests now resolves Relational 10.0.16 and a warning-code scan found no MSB3277,
NU1608, NU1605 or NU1900. Focused tests: 32 passed, 0 failed, 0 skipped. NU1903 was not emitted
because the offline restore used `NuGetAudit=false` for that command only; this is not a fix.

ImageSharp blocker remains precise and unresolved: the local NuGet cache contains only 3.1.11,
the fixed 3.2.0/4.1.x builds are not available for a verifiable offline restore, and patched
Release builds require a Six Labors licence key. GHSA-v76p-62qx-wwq2 is still open. No
`NuGetAuditSuppress` was added for it; the five existing suppressions for unreachable advisories
were left unchanged. No risk acceptance is claimed.

Narrow dependency check: `ApproveArticleDraft` and `PreviewArticleDraft` exist only in
Application contracts/handler and tests, with no HTTP adapter in the local source.
`/api/content/v2` appears only in documentation in both repositories, with no API or frontend
source reference. No local evidence of the six retired routes' consumers or of pending/ambiguous
operations is available; external consumer inventory and original-key reconciliation remain a
cutover blocker. No REST route was restored and no authorization was weakened.

One-time availability probe: dotnet 10.0.301; Docker CLI present but the
`dockerDesktopLinuxEngine` named pipe is absent (no Engine); `nginx` not on PATH;
`C:\WINDOWS\system32\bash.exe` is present and functional (`BASH_OK`), which supersedes earlier
"bash not on PATH" notes but does not provide nginx or a daemon; `T05_TEST_CONNECTION` unset
(value not printed); no TCP 5432 listener. Therefore `ServiceIdentityMcpTests`, other
PostgreSQL-backed identity/content acceptance, `nginx -t` and `scripts/test-mcp-proxy.sh`
were not run. That proxy fixture requires Docker Engine and temporarily writes `.env` in
luca-prod, which is outside this execution's authorization.

No Git command, branch/commit/push/PR, deploy, remote CI, VPS, provider call, payment, real
env/credential/certificate change or live host access. 16 project TOML agent definitions exist;
no project specialist or independent reviewer was spawned; the main agent worked directly.
Local build/test evidence is separate from the GitHub workflow and historical live evidence
below. Source readiness remains unchanged; cutover and live activation remain unproven and no
full production-ready claim is made.

## Latest continuation — local revalidation and cache cleanup

This continuation did not reimplement completed MCP, payment or production-infrastructure
source work. Application business/frontend/schema code was unchanged. Production Compose,
Nginx, env templates and mount layout were left as previously applied.

Local tooling on 2026-12-17 (this session):

- Docker Engine still unavailable: `dockerDesktopLinuxEngine` named pipe absent; `docker version`
  failed with that named-pipe error. Docker Compose CLI is present (`v5.1.4`) but cannot talk
  to a daemon. No containers, `nginx -t`, or `scripts/test-mcp-proxy.sh` were run. No local
  `nginx` executable. No listener on TCP 5432. `T05_TEST_CONNECTION` unset. `bash` not on PATH.
- Previously green incremental `dotnet build` / focused 32 AgentInterface+ServiceIdentity tests
  and `docker compose ... config --quiet` were not repeated (no related source change).
- Static recheck: retired adapter/file and `/api/content/v2` references remain absent from
  API and frontend source. `Program.cs` has no ContentIntegration mapping. Explicit tool names
  remain 14 public + 20 customer + 21 service = 55 unique. Origin-reject transport guard remains.
  Approve/Preview article handlers remain without an HTTP adapter.
- Plugin cache: `C:\fallahi\luca-dev\.codex\plugins\cache` was a normal directory (no reparse
  point on C:\, `C:\fallahi`, luca-dev, `.codex`, `plugins`, `cache`, or cache subtree). Contents
  were marketplace caches (`docker`, `dotnet-agent-skills`, `openai-bundled`, `openai-curated-remote`,
  `openai-primary-runtime`). That directory was deleted. `.codex\agents`, root `AGENTS.md` and
  `.docs` remain. No credentials, backups or agent definitions were removed.

No Git, deploy, remote CI, VPS, provider or payment operation. Historical branch/SHA baselines
were not re-queried. Main agent only; 16 project TOML definitions exist on disk and are not
runtime-registered in this Cursor session. No subagent or independent reviewer. luca-prod has
no root AGENTS.md or `.docs`. Nested BackEnd/FrontEnd AGENTS.md are absent.

Source readiness is unchanged: REST storefront/admin + one in-process MCP host with three
resources; backend-only payment env and checkout-key mount exist in luca-prod source. Cutover
still needs external `/api/content/v2` consumer inventory, original-key reconciliation, and
confirmation of any former admin preview/approval dependency. Operator activation (images,
secrets, certificates, client provisioning, publication flags, Kartik/TOMAN/webhook, human
checkout) remains separate and unexecuted. ImageSharp GHSA-v76p-62qx-wwq2 remains unresolved.

## Previous continuation — local infrastructure applied

### Validation of that continuation

Executed locally on 2026-12-17, after final implementation (not historical CI):

```powershell
dotnet build BackEnd/OnlineShop.sln --no-restore -m:1 -nodeReuse:false -p:UseSharedCompilation=false --verbosity minimal
dotnet test BackEnd/Application.Tests/Application.Tests.csproj --no-build --no-restore --filter 'FullyQualifiedName~Application.Tests.AgentInterfaceTests|FullyQualifiedName~Application.Tests.ServiceIdentityTests' --verbosity minimal
# From C:/fallahi/luca-prod:
docker compose -f docker-compose.prod.yml config --quiet
```

- Build exit 0: 0 errors, 4 warnings (incremental build). NU1903 ImageSharp and MSB3277
  EF Relational 10.0.15 vs 10.0.16 remain; no restore/package changes or risk waiver.
- Focused xUnit/VSTest run exit 0: 32 passed, 0 failed, 0 skipped. The public SDK test
  initializes Streamable HTTP, lists 14 read-only tools, calls shared catalog handlers,
  rejects unexpected Origin/host and checks hidden-product behavior. ServiceIdentityTests
  cover configuration/scope contracts, not actual PostgreSQL-backed protected-resource OAuth.
- Compose final file exit 0. Static final check confirms one backend-only payment env entry,
  checkout mount, and zero nonempty secret slots in `.env.example`. The real `.env` was
  neither printed nor modified. Static source inventory is 14 public/20 customer/21 service,
  55 unique names; no retired adapter or route/registration references in API/frontend.
- Docker engine probe fails: `dockerDesktopLinuxEngine` named pipe is absent. No containers,
  nginx runtime test or proxy runtime smoke were run. `nginx` executable is not installed locally.
- `T05_TEST_CONNECTION` is not configured. ServiceIdentityMcpTests and other PostgreSQL-backed
  scope/ownership/permission-refresh acceptance were not run; schema/output/pagination/server
  metadata across all protected tools are not fully established by the public focused test.
  Existing output schema declarations and request-local permission-filtered tool collections
  were inspected; no custom registry was added. No end-to-end live discovery claim.
- Frontend/business payment code did not change: previous TypeScript evidence was not rerun,
  and no new payment test, frontend build or browser rendering check was performed.
  No schema change, database migration/check, script change/syntax check or Docker build.
- Direct review checked the actual final snippets and unchanged routing/authorization guards;
  no independent reviewer or Git diff was used. Source infrastructure gaps are addressed,
  but protected-resource/database/proxy runtime acceptance and cutover prerequisites remain.

That infrastructure continuation changed only two app documents (`LUC-MCP-FINAL-HANDOFF.md` and
`LUC-MCP-OPERATIONS.md`). The earlier application modified/deleted inventory below belongs
to the prior session and was preserved. Production changed eight files and added one:
Compose, Nginx production config, `.env.example`, `.env.mcp.example`, `.gitignore`, the three
existing production MCP docs, and new `.env.payments.example`. No physical deletion completed
in that continuation.

This update supersedes earlier statements that luca-prod was unwritable or its candidate patch
was unapplied. Work was performed directly in the two confirmed local roots, with no Git commands,
remote CI, VPS, deployment, provider requests or payment. Historical branch/SHA baselines remain
`master` / `2009c81901842582bda8fe71f9e8751c3ff37c1e` (app) and `master` /
`abff7cda347e83ff83158c14c82bd1a8f8b7bd6d` (infra); current metadata was not verified.

Application business code and frontend were preserved. One MCP host still registers three resources;
the 55 explicit tools and payment provider architecture remain. The retired adapter/registration
remain absent. No replacement content API, schema, migration or package upgrade was introduced.

Actual infrastructure edits:
- `docker-compose.prod.yml`: optional backend `.env.payments` after `.env.mcp`; backend-only
  persistent writable `./.mcp-secrets/checkout-keys:/run/luca-checkout-keys`. Existing services,
  volumes, health checks and read-only OAuth certificate mount retained.
- `.env.payments.example` added with test/unapproved defaults and optional bank adapter slots;
  `.env.mcp.example` sets `CustomerOAuth__DataProtectionKeyDirectory`; `.gitignore` permits
  the new template while real operator files remain ignored.
- `.env.example`: blank secret slots, explicit database/image placeholders and canonical `.ir`
  origin replace unsafe example values. Real environment files were not edited.
- `docker/nginx/conf.d/production.conf`: API/frontend/backup proxy locations use cache bypass
  and existing `mcp_safe` logs. Existing resource, metadata, consent, webhook and storefront
  routing retained, including default Authorization/Origin/signature/raw-body forwarding.
- Existing three production MCP docs updated with current source vs historical evidence,
  coordinated versions, key UID/GID/modes, encrypted backup/restore, merchant activation,
  client provisioning, publication and payment-compatible rollback. `deploy.sh` retained:
  backend recreation already consumes Compose; nginx-only rollout cannot apply backend settings.

No source file was deleted during that continuation. Plugin-cache cleanup was then blocked by
execution policy before the command ran; that session claimed no deletion. Existing
agent definitions/instructions were retained. Main agent worked directly; 16 definitions were
inventoried, but project-specialist runtime registration was not verified. No subagent or
independent reviewer ran. Some combined historical/definition reads were truncated; decisions
use current source, focused document reads and existing conventions, not a claim of full reads.
Production has no root AGENTS.md or .docs directory. Applicable app AGENTS.md and engineering
standards, current MCP handoff/operations/reference/contracts, payment records and actual infra
configuration/deployment script were consulted. Prior session evidence below remains historical.

Cutover remains blocked on external consumer inventory and original-key reconciliation, and on
confirming any former admin preview/approval dependency. The handlers remain but have no active
HTTP adapter. Signed delegated approval is the existing alternative; ordinary Blogs CRUD does
not approve integration links. Required live workflow acceptance cannot be inferred locally.
Merchant secrets, actual image UID/GID and key-storage encryption, exact customer callbacks,
consent/certificates, TOMAN currency, webhook/connectivity and real publication/payment acceptance
remain authorized operator activation work. ImageSharp advisory remains unresolved.

## Current source contract

This section supersedes the historical snapshots below. The local application started at
2009c81901842582bda8fe71f9e8751c3ff37c1e. No live server was inspected or changed.

- Exactly two business transports: existing storefront/admin REST and one in-process MCP server.
  MCP resources are `/mcp`, `/mcp/customer`, `/mcp/service`; both transports reuse Application/Domain via MediatR.
- Removed `Api/Integrations/ContentIntegrationEndpoints.cs` and its Program registration.
  All six `/api/content/v2` routes are retired, including temporary admin preview/approval.
  No frontend consumer was found locally. Ordinary Blogs APIs remain.
- Removed unused REST draft/publish policies and their two synthetic test probes.
  Kept the read policy used by the operational service-identity probe and all MCP policies.
  Scope escalation, audience isolation, token revocation and MCP authorization tests remain.
- Shared ContentIntegration activation, handlers, approval, validation, receipts, ledger,
  audit and migrations remain. No schema change, new API or replacement publishing engine.
- Actual explicit tool inventory: public 14, customer 20, service 21 (55 total).
  The five payment-related customer tools are already implemented; historical 50-tool
  inventories below predate them. Optional extensions remain per-client opt-in.
- Standard SDK stateless Streamable HTTP initialization, `tools/list` and `tools/call`
  remain authoritative. Input schemas and annotations come from existing SDK tool definitions.
  Discovery and calls check current grants. Reconnect/relist after permission changes.
- Public guides: `/fa/developers/mcp` and `/en/developers/mcp`, linked from the footer;
  `/llms.txt` supplements them. No proprietary plugin is required by MCP. Host compatibility
  varies; this server rejects Origin headers and currently supports non-browser clients.
- Registration is operator-controlled using existing service/customer provisioning commands;
  no unrestricted dynamic registration. Service: client credentials, exact resource/scopes.
  Customer: authorization code + S256 PKCE, exact registered HTTPS callback and human consent.
- Existing dynamic payment resolver, Kartik and bank adapters, immutable binding, webhook inbox,
  reconciliation, verification and human checkout confirmation remain unchanged. Kartik needs
  backend-only credentials, matching live store, stable namespace, release approval and an
  active method. No transactions or provider calls were made.

## Cutover and operator acceptance

Local removal is authorized; deployment must first inventory external REST consumers and
reconcile outstanding operations by their original keys. The historical Studio REST profile
cannot be checked from these repositories. Confirm every actual consumer uses MCP and no
temporary admin approval workflow is still needed. Do not deploy this cutover over an active
REST integration without migrating it. Studio is optional; another compatible authorized
client can exercise publication independently.

1. Review and publish matching application/infrastructure versions through the owner's process;
   verify actual deployed image versions. This local task does not deploy or run remote CI.
2. Back up shop/identity DBs, media, OAuth certificates/passwords, consent secret and persistent
   checkout keys; restore-test in isolation. Keep existing keys during server migration.
3. Configure MCP flags, exact issuer/resource, protected identity connection and stable RSA
   certificates. Provision permitted service/customer clients using existing CLIs; configure
   exact customer redirect and frontend server-only consent settings.
4. Configure backend-only Kartik environment/key/webhook secret/store/namespace/callback/fee payer;
   confirm stored shop currency matches the adapter's TOMAN contract. Verify connectivity,
   webhook signatures and reconciliation before approving and enabling the method.
5. Enable only accepted MCP resources. For publication configure author, public approval key,
   required approval marker and publish/delegated flags; verify one authorized article and receipt.
6. Verify one customer consent, shopping and human-confirmed payment scenario. No automatic transfer.

ImageSharp 3.1.11 advisory GHSA-v76p-62qx-wwq2 remains an existing documented release issue;
transport/cache cleanup does not fix it. No package upgrade or risk acceptance is claimed.

## Local validation and execution limitations

### Follow-up validation - 2026-12-17

After the owner's successful dependency restore, the following commands were run locally:

```powershell
dotnet build BackEnd/OnlineShop.sln --no-restore -m:1 -nodeReuse:false -p:UseSharedCompilation=false --verbosity minimal
dotnet test BackEnd/Application.Tests/Application.Tests.csproj --no-build --no-restore --filter 'FullyQualifiedName~Application.Tests.AgentInterfaceTests|FullyQualifiedName~Application.Tests.ServiceIdentityTests' --verbosity minimal
```

- Solution build: exit 0, 0 errors, 560 warnings. The previous `UseOpenIddict` compile
  failure is resolved with restored assets; no source workaround or package upgrade was needed.
- Focused tests: exit 0, 32 passed, 0 failed, 0 skipped. These are local results,
  not remote CI or PostgreSQL-backed service/content acceptance.
- Build warnings include NU1903 for ImageSharp and MSB3277 selecting EF Core Relational
  10.0.15 over a referenced 10.0.16. Compilation and these focused tests do not establish
  PostgreSQL runtime compatibility; database-backed acceptance remains unexecuted.
- Source recheck: 55 explicit tool declarations, 55 distinct names; the retired adapter
  is absent, with no `/api/content/v2` reference or registration in API/frontend source.
- Docker engine probe failed because `dockerDesktopLinuxEngine` named pipe is absent.
  No containers, Nginx runtime check or PostgreSQL-backed tests were started.
- Production source still lacks the optional backend `.env.payments` file and checkout
  key mount. No production files were modified: `C:/fallahi/luca-prod` is outside the
  current writable roots. The existing candidate patch remains unapplied.
- Protected `.codex` resources are read-only under current permissions; plugin-cache
  deletion was not retried. No permission bypass, Git mutation or remote operation occurred.
- This follow-up was performed directly by the primary agent; no project specialist or
  independent reviewer ran. Root AGENTS.md, project standards, feature/design guidance,
  MCP current-contract sections, payment implementation records and relevant source were read.
  Some combined historical-document/agent-definition reads were truncated; no delegation
  or implementation decision relies on claiming those reads were complete.

Approval cutover limitation: `ApproveArticleDraft` and `PreviewArticleDraft` remain in
Application, but no HTTP adapter currently dispatches them after retirement of the six
routes. Ordinary Blogs CRUD is not an equivalent integration approval: non-delegated
`PublishArticleDraft` still requires a valid admin approval on the integration link.
Signed delegated publication keeps its separate existing verification path. Before
deployment, confirm no active client requires the removed admin-approval flow; migrate
such a client to the existing signed approval flow or explicitly scope a required admin
workflow. Do not silently relax publication authorization or restore a dedicated content API.

### Earlier session evidence (superseded where updated above)

- Frontend: `node node_modules/typescript/bin/tsc --noEmit --incremental false` passed.
- Source inventory check passed: 55 unique explicit tool names; both locale guide keys and
  footer keys exist; the legacy adapter and Program registration are absent.
- `dotnet build BackEnd/OnlineShop.sln --no-restore` did not pass. A diagnostic serial build
  identified CS1061 on UseOpenIddict: the local assets omit the OpenIddict dependency already
  declared in Infrastructure.csproj. No package or source workaround was introduced.
- Targeted `dotnet test` for AgentInterfaceTests and ServiceIdentityTests was blocked at
  compilation by the same missing local dependency; no runtime test pass is claimed.
- Restoring the declared dependencies failed with NU1301 because api.nuget.org cannot resolve
  in this environment. Complete restore, backend build and focused protocol regressions remain.
- Production candidate Compose passed `docker compose --project-directory C:/fallahi/luca-prod
  -f - config --quiet` using the proposed configuration through stdin; no services were started.
  The candidate is an unapplied patch because production source is outside the writable roots.
- Docker engine is unavailable; Nginx runtime and PostgreSQL-backed MCP tests were not run.
- Downloaded plugin cache removal stopped on Access denied under .codex/plugins/cache.
  Its contents remain protected; ignore rules prevent future untracked cache additions.
- Per the owner's subsequent instruction, no Git mutation, commit, branch cleanup, push,
  remote metadata query or CI dispatch was performed. Both initial local branches were master.
- Primary agent worked directly. All 16 project agent definitions were discovered; runtime
  registration could not be verified, so no specialist or independent reviewer was executed.
  A direct review pass checked changed source and retained authorization boundaries.
- Read project AGENTS.md, .codex/config.toml, the eight engineering
  standards under .docs, feature-implementation.md, frontend-design-system.md, MCP handoff,
  operations/reference/contract documents and PAY-01 through PAY-06 implementation records.
  luca-prod has no root AGENTS.md or .docs inventory; existing docs and configuration were used.
  The combined read of .codex/agents/*.toml and some long historical documents was truncated;
  the inventory was enumerated but a complete read of every agent definition is not claimed.
  No delegation relied on that truncated output.

## Changed-file inventory

- Backend: Api/Program.cs, Api/Security/ServiceIdentityPolicies.cs,
  Api/Security/ServiceIdentityHosting.cs; deleted Api/Integrations/ContentIntegrationEndpoints.cs.
- Tests: Application.Tests/ServiceIdentityPostgresTests.cs removes only the retired
  draft/publish policy probes. Actual MCP scope enforcement tests remain unchanged.
- Frontend: app/[locale]/developers/mcp/page.tsx (new), public/llms.txt (new),
  layout/footer/index.tsx, messages/fa.json and messages/en.json.
- Cleanup: root .gitignore and .github/workflows/t05-content-api.yml (removed obsolete
  Integrations directory trigger; no new workflow or execution).
- Documentation: this handoff, LUC-MCP-OPERATIONS.md, LUCA-MCP-REFERENCE-BASELINE.md,
  T05-MCP-FIRST.md, T05-MCP-WORKLOAD-CONTRACT.md and T05-content-integration.md under .docs.
- Production: no source files changed. The unapplied candidate covers compose, Nginx,
  .env.payments.example, .env.mcp.example, .gitignore and the three existing MCP operator docs.

## Historical implementation evidence (superseded status)

# Luca MCP Server - final development handoff

Date: 2026-12-12. Repository: https://github.com/hamidrezafallahi/luca-dev ; PR #4 https://github.com/hamidrezafallahi/luca-dev/pull/4 ; branch feature/t05-delegated-content-approval. Last code HEAD (tested): fb02b887bab6be901670a07aa75e00783fae350a. This handoff is a documentation-only descendant. Studio companion: https://github.com/hamidrezafallahi/Studio/pull/4, inspected HEAD c17b2a5894c0a8f2fc78e916a3bff00acf45ccf3. Both PRs are open/draft/unmerged at inspection. No production authorization. Do not merge, push master, dispatch the main deployment workflow, change luca-prod, publish Docker images, use real credentials/transactions, or extend payments as part of this handoff. No modifications to Studio were made here.

## Executive status / stage disposition

Development of the agreed 50-tool non-payment inventory is complete and Application CI accepted. This is a staged release candidate, not operationally accepted or production-ready. 14/17 non-payment milestones fully Application-accepted (00, 01, 02, 03, 04A, 05A, 05B, 05C.1, 06, 07, 08, 09, 11A, 11B; earlier cross-runtime and Docker acceptance are scoped historical results). 12 disposition documented, physical retirement gated; 13 consolidated reference architecture/closeout documented, independent release security disposition outstanding; 14 operational preparation documented, exact-head staging and production authorization outstanding. Do not mark the three outstanding milestones as fully accepted. 05C.2 payment lifecycle reconciliation and 10 payment MCP are deferred separately; existing payment/checkout perimeter remains untouched. Percentages count milestones, not time or effort. No broad repeat audit requested by owner; reuse the CI already obtained, do only the missing cross-runtime/operational work.

## Exact code CI (2026-12-12)

| Run | Result | Job / evidence |
| --- | --- | --- |
| [PR checks 48981937537](https://github.com/hamidrezafallahi/luca-dev/actions/runs/48981937537) | success | 150656593313, frontend typegen and tsc |
| [T05 Content API 48981937571](https://github.com/hamidrezafallahi/luca-dev/actions/runs/48981937571) | success | 150656593377, 102 passed, 0 failed/skipped |
| [T05 Service Identity 48981937899](https://github.com/hamidrezafallahi/luca-dev/actions/runs/48981937899) | success | 150656594638, 16 passed, 0 failed/skipped |

Both backend builds, model drift and migration gates passed on disposable PostgreSQL. Content gate includes original content/delegated approval, payment evidence (historical), lifecycle and asset migration SQL review. No new migration in 11B/closeout. Earlier 11B commit 988f3deab588881a9e8507822d269923b8638308 failed both backend builds (missing OpenIddict.Abstractions import); fixed in exact code HEAD above. No further build requested for documentation-only final signoff. No local .NET or independent subagent runtime claimed. Existing ImageSharp high advisory GHSA-v76p-62qx-wwq2 (NU1903) unresolved; bounded new image decoder excludes TIFF, not a package-wide risk acceptance. Existing warnings and known limits are not suppressed.

## LUC-MCP-12 — legacy transport disposition: RETAIN / FREEZE

Studio source at inspected HEAD: packages/connectors/cms/src/content-v2.ts branches on explicit MCP profile/resource; non-MCP profile still calls /api/content/v2/health, /articles, /articles/{id}/publish and /operations/{key}. MCP branch has no REST fallback. packages/connectors/cms/src/mcp-profile.ts and mcp-sdk.ts freeze exactly four tools. Both PRs remain draft; no evidence of deployed consumer inventory or drained REST intents. Studio current CI success: cross-runtime 48876765567, content v2 48876765458, isolated Docker 48876765353, backup 48876765547, security baseline 48876765469. Both cross-runtime and Docker workflows at this Studio HEAD explicitly pin Luca **954bdc79f9a82420df64babbb9ec9d76dc887c9b**, NOT current Luca code. This is useful historical evidence, not current interoperability. Studio docs/implementation/T05-MCP-FIRST.md, T05-MCP-CROSS-RUNTIME.md, T05-DOCKER-STAGING.md support this conclusion.

Luca BackEnd/Api/Integrations/ContentIntegrationEndpoints.cs maps the four machine endpoints and /admin/articles/{id} and /admin/articles/{id}/approve (human Bearer Admin/SuperAdmin). Program.cs maps these when service identity and content integration enabled. Retain all six and shared MediatR capabilities/ledger/migrations. Dedicated MCP clients cannot downgrade to legacy REST (audience/resource and persisted grant checks). Do not build new REST consumers; MCP is the selected transport for new integrations. Ordinary storefront/admin REST APIs and OAuth are not retirement targets.

Retirement gate, to be done with Studio owner: (1) inventory actual connections using REST v2 for Luca and outstanding intents/operation commitments, without exposing secrets; (2) reconcile all uncertain legacy operations by original key before explicit profile conversion; (3) provision exact MCP resource client, preserve content identities and receipt commitments, verify no fallback; (4) pin current Luca code and rerun existing Studio cross-runtime and Docker acceptance, including owner-approved isolated worker publication if authorized; (5) preserve any required site-admin preview/approval equivalent, verify no other REST consumer; (6) only then remove the legacy machine adapter and temporary admin routes after explicit approval and targeted regression. No speculative deletion, no schema cleanup, no blind resend. Disposition complete, physical deletion blocked pending external dependency.

## LUC-MCP-13 — reference architecture and capability inventory

Single ASP.NET Core/.NET 10 application, Clean Architecture, MediatR, EF Core PostgreSQL, Next.js/TypeScript storefront. Official ModelContextProtocol.AspNetCore 2.4.1 stateless Streamable HTTP host; OpenIddict 7.10.1 issuer/identity DB distinct from shop DB. All routes have explicit inventory, no generic CRUD/command dispatch. HTTP adapter -> typed Application request -> existing domain/repository/services; no direct DB access in MCP adapters. Three resources, not three servers.

### Public /mcp (14)
Anonymous, active/nondeleted catalog only, configured HTTPS public origin, no write tools. Tool names:
- search_products
- get_product_details
- list_categories
- list_brands
- get_product_specifications
- get_product_availability
- list_public_offers
- compare_products
- search_articles
- get_article
- list_shipping_methods
- get_faq
- get_store_info
- get_page_metadata

### Customer /mcp/customer (15)
OAuth authorization code + S256 PKCE, explicit human consent, exact resource/registered redirect, short-lived token; no refresh or dynamic registration. Current customer role and ownership, current persisted grants, revocation. Scope names customer.profile.read, customer.addresses.read, customer.orders.read, customer.cart.read, customer.cart.write.
- customer_health
- get_my_profile
- list_my_addresses
- get_my_address
- list_my_orders
- get_my_order
- get_my_order_status
- get_my_cart
- validate_cart
- preview_cart_total
- validate_discount_code
- add_cart_item
- update_cart_item
- remove_cart_item
- clear_my_cart (returns human confirmation URL; no automatic clear)

Cart compare-and-set expected_revision; shared lock with REST/checkout; server price/stock/coupon preview, no reservation/order creation/payment. On stale revision re-read, never blindly retry. Full clear requires human JWT/browser confirmation. See .docs/LUC-MCP-07-delegated-customer-oauth.md, 08-customer-capabilities.md and 09-shopping-capabilities.md.

### Workload /mcp/service (21)
Client credentials, exact HTTPS issuer/resource, current persisted grant and per-client operator flags. articles.read required at endpoint; draft and publish require appropriate grants; all extensions default off.

Frozen Studio profile content-article-mcp-v1 (domain content-article-v2):
- content_health
- create_article_draft
- publish_article
- get_operation_status

Read extension ContentIntegration:ExtendedMcpReadClients:<client>=true:
- get_owned_article_status
- list_owned_articles
- search_owned_articles
- get_owned_article_details

Revision extension ContentIntegration:ExtendedMcpRevisionClients:<client>=true (read + draft):
- create_owned_article_revision

Lifecycle extension ContentIntegration:ExtendedMcpLifecycleClients:<client>=true (read + publish):
- preview_owned_article_publication
- publish_owned_article_revision

Assets extension ContentIntegration:ExtendedMcpAssetClients:<client>=true (read; write also revision opt-in/draft):
- list_allowed_article_tags
- get_owned_article_assets
- create_owned_article_revision_with_assets

Administrative extension AgentInterface:AdministrativeSeoClients:<client>=true (read; site-wide reports explicitly operator granted):
- get_admin_seo_inventory
- audit_article_metadata
- list_article_refresh_candidates
- suggest_article_internal_links
- list_admin_seo_settings
- check_admin_seo_health (additional AdministrativeSeoProbeClients:<client>)
- get_admin_analytics_summary (additional AdministrativeAnalyticsClients:<client>)

The 17 extended tools must NOT be enabled on frozen Studio credentials. Use separate explicitly configured compatible client. Workload result envelope profile/status_code/payload/client_id/resource, strict request types, exact client derived from token. Stable draft-/publish-/revision-/replace- operation keys; reconcile ambiguous writes before retry. Signed approval content-approval-v2 binds exact revision/snapshot/audience/destination; lifecycle content-lifecycle-approval-v1 additionally binds expected live revision and version. Keep keys out of tool args except defined signed assertion; private signing key remains with trusted approval worker, Luca receives public key only. Old versions inactive, same public slug atomically transferred, no mutation of immutable original hash. Asset version binds tag and WebP hashes; explicit tag allowlist; one bounded JPEG/PNG input 256 KiB, 1600px, 2M pixels, max 200 retained images/client; private DB bytes until publication; no remote file URLs. Admin SEO reports are read-only, no raw analytics or private draft bodies; site settings/roles/global taxonomy changes are human-admin operations. No checkout/payment MCP, no automated unpublish/restore, inline images/gallery/video, or generalized admin CRUD. Details: .docs/LUC-MCP-11A-extended-content-workload.md and .docs/LUC-MCP-11B-administrative-seo.md.

## LUC-MCP-14 — operational preparation / release checklist

State: PREPARED_NOT_OPERATIONALLY_ACCEPTED. Historically the code restricted startup to Development/Staging. The finalization update below introduces explicit default-disabled Production activation; actual deployment/activation remains separately owner-authorized. master push or manual main.yml workflow can build/push Docker images and deploy to VPS; do not use to test.

Staging only, isolated and explicitly approved. Use separate shop/identity PostgreSQL databases, reviewed committed EF migrations, synthetic users/clients/keys and isolated TLS origin. Configure minimum necessary flags (configuration keys below, not real secrets):
- AgentInterface:Enabled, AgentInterface:PublicOrigin (exact HTTPS origin) for public.
- ServiceIdentity:Enabled, ServiceIdentity:Issuer (HTTPS /api/service-identity/ issuer), ConnectionStrings:ServiceIdentity separate from DefaultConnection.
- AgentInterface:ServiceEnabled, ContentIntegration:Enabled, ServiceIdentity:WorkloadMcpClients:<client>, ContentIntegration:Authors:<client> (active authorized content author).
- For signed publishing only when authorized: ContentIntegration:PublishEnabled, ContentIntegration:DelegatedApprovalEnabled, ContentIntegration:PublicBaseUrl (HTTPS), ContentIntegration:ApprovalAuthorities:<client>:KeyId/PublicKeyPem. Staging identity signing/encryption certificate paths/passwords from mounted secrets (ServiceIdentity:SigningCertificatePath/EncryptionCertificatePath and respective passwords), distinct keys. No real secret values committed.
- Provision through operator-only --t05-service-client=create, ServiceIdentity:Provision:ClientId/Scopes and environment secret ServiceIdentity__Provision__ClientSecret; rotate/revoke via existing provisioning commands. Exact resource derived from issuer. Metadata /.well-known/oauth-protected-resource/mcp/service; token /api/service-identity/token. Use underscore-safe synthetic env client IDs. No implicit grant expansion.
- Customer: AgentInterface:CustomerEnabled, CustomerOAuth:ConsentOrigin, CustomerOAuth:Clients:<customer-client-id>; --luca-customer-client=create, CustomerOAuth:Provision:ClientId/RedirectUri/Scopes. Metadata /.well-known/oauth-protected-resource/mcp/customer; authorization /api/service-identity/authorize, consent bridge /auth/agent-consent. Use actual configured HTTPS origin/callback; see stage 07 doc. No payment scope.
- Optional per-client extension flags above only for tested compatible clients. AllowedArticleTagIds:<client>:<positive-id>=true under ContentIntegration. For SEO probe ensure only operator-reviewed SeoOps:SitePublicUrl/ApiPublicUrl and controlled egress. Never add flags to old Studio client unless connector has changed.

Minimal final verification, reuse existing Studio CI (no new full suite or duplicated audit): repin two Studio workflows to exact tested Luca code (or docs-only descendant), run existing cross-runtime and isolated Docker; confirm migrations/health/TLS, frozen four-tool discovery and synthetic signed publication/reconciliation, no REST fallback. Verify delegated customer consent and cart confirmation in real staging browser/client when authorized, public URL and image visibility/cache, and extension interoperability only for clients actually using them. Existing Studio extended signing/client support is not implemented. Record actual results, resolve blocking failures only. Review existing release issues once: ImageSharp advisory disposition, independent review/controlled egress/key custody if not already satisfied, exact-head staging, consumer cutover. No need to redo green Application CI unless code changes. Before any authorized merge/deploy: owner approval, review startup production guard and isolated release configuration, migration/backup/rollback plan with separate DBs and previous image SHA. Do not mark release ready for live traffic before these gates.

## Finalization update — explicit Production activation candidate

The previous sections preserve historical evidence; they do not describe the new candidate's CI status. Current development branch now implements a separate default-false AgentInterface:ProductionEnabled startup gate, preserving individual resource flags and denial of custom environments. Non-development service identity loads stable, distinct, current RSA PFX credentials at host registration, and still requires the dedicated DB and HTTPS issuer. Existing resource, authorization, publication and payment contracts unchanged. Added focused regression tests in AgentInterfaceTests and ServiceIdentityTests. No new migration. See [operational configuration and release guide](LUC-MCP-OPERATIONS.md).

Studio PR #4 source inspected at c17b2a5894c0a8f2fc78e916a3bff00acf45ccf3: explicit REST mode still exists, no MCP fallback, frozen four-tool profile. Both existing integration workflows still pin 954bdc79f9a82420df64babbb9ec9d76dc887c9b. Studio changes are outside Luca-only authorization; Studio agent must repin both workflows and run exact-head acceptance. Legacy REST stays retained/deprecated pending actual consumer inventory, drain and compatibility. Read-only luca-prod inspection confirms missing MCP/discovery routes and certificate mounts; guide provides an unapplied candidate ingress/configuration and owner steps. ImageSharp advisory independently confirmed still affects 3.1.11, with patched Release licensing prerequisite recorded. No production authorization or operational signoff. New candidate CI and Docker acceptance are not implied by historical 118-test evidence. Initial candidate CI 48985374726 failed at test compilation (CS0182: nonconstant Environments.Production in three InlineData attributes); corrected to literal Production without removing tests. PR checks 48985374732 passed. Follow-up CI required.

## Handoff for next agent

Read this document plus AGENTS.md and applicable .docs standards. Keep existing PR #4 branch; verify current head and green exact-code CI. Do NOT rebuild Luca MCP or add more tools: 50 implemented, application development scope done. Next action after green finalization CI is coordinated Studio cutover/isolated acceptance pinned to the current finalization code HEAD, not another Luca feature sprint. Studio PR #4 remains the companion integration project. If tasked with Rooshak or Tobe, use this architecture and typed contract as reference, inspect their actual domains; do not copy commerce/payment/identity schemas blindly. Preserve a site's own MCP server and shared application use cases, not a central privileged gateway. Payment and production changes require new explicit instructions. Do not claim a complete production release, successful legacy removal, or universal client compatibility. No merge/deploy/payment work in this handoff.
