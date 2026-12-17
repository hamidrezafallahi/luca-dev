# Current local operations — 2026-12-17

## Final local closeout — this execution (2026-12-17)

`Application.Tests` now pins EF Core Relational 10.0.16, removing a test-project-only MSB3277;
Api/Infrastructure and all runtime projects were unchanged. Offline restore, targeted build and
the same 32 focused tests passed; details are in the final handoff. ImageSharp 3.1.11 /
GHSA-v76p-62qx-wwq2 remains unresolved: no locally verifiable patched build exists and patched
Release needs a Six Labors licence key; no suppression or waiver was added. One-time probe:
Docker Engine pipe absent, nginx absent, bash.exe functional, `T05_TEST_CONNECTION` unset and
no 5432 listener, so protected PostgreSQL-backed tests, `nginx -t` and
`scripts/test-mcp-proxy.sh` were not run (the fixture also needs Docker and writes a temporary
`.env`). The retired admin preview/approval handlers still have no HTTP adapter and no local
consumer evidence, so external cutover inventory is still required. No Git, deploy, provider,
payment or real environment change was performed.

The current source contract and single operator checklist are in
[final handoff](LUC-MCP-FINAL-HANDOFF.md). Older status statements below are historical.
The six `/api/content/v2` integration endpoints have been removed locally. Keep
`ContentIntegration__Enabled` for Service MCP; it no longer maps a REST adapter.
No frontend route depended on that adapter. External consumer cutover and pending-operation
reconciliation must be confirmed before deployment; never resend an ambiguous publication.

Public connection guides are `/fa/developers/mcp` and `/en/developers/mcp`; `/llms.txt`
links them. Register the resource URL in a compatible non-browser Streamable HTTP host,
initialize, discover authorized schemas with `tools/list`, invoke with `tools/call`.
There is no LUCA-specific plugin requirement, open dynamic registration or custom tool registry.
The current explicit inventory is 14 public + 20 customer + 21 service tools.
Service provisioning scopes are `articles.read`, `articles.draft.write`, `articles.publish`.
Customer payment/checkout scopes and prerequisites are documented in
[payment MCP compatibility](LUC-PAY-05-mcp-payment-compatibility.md).

Local production infrastructure remains as completed on 2026-12-17 in `C:\fallahi\luca-prod`:
optional backend-only `.env.payments`, persistent writable checkout key mount,
matching disabled/safe templates, API/frontend proxy cache bypass and query-safe access logging.
OAuth certificate mount remains read-only. Real env, keys and host were not changed.
A later same-day continuation only deleted the confirmed local plugin cache
`C:\fallahi\luca-dev\.codex\plugins\cache` after a reparse-point check; it did not change
application or production source. Docker Engine, disposable identity PostgreSQL and local
nginx were still unavailable, so proxy/`ServiceIdentityMcpTests` acceptance was not rerun.
See that repository's `docs/LUC-MCP-PROD-HANDOFF.md`, `LUC-MCP-PROD-01.md` and
`LUC-MCP-SERVER-MIGRATION.md` for coordinated rollout, ownership, encrypted recovery and
pending payment rollback. Local validation is in [final handoff](LUC-MCP-FINAL-HANDOFF.md).
Former REST integration admin approval has no active HTTP adapter: ordinary Blogs CRUD is
not equivalent. Before cutover migrate any actual dependent workflow to signed delegated
approval, or explicitly scope a necessary site-admin flow; never bypass authorization.

## Historical operational notes

# Luca MCP operational configuration (release candidate)

This is a development-branch configuration guide, not authorization to release. No production services, secrets, database or proxy have been changed. Keep PR #4 draft until the owner approves release. The application gate is now implemented; external operational acceptance is still required.

## Endpoints and flags

One ASP.NET application, three MCP resources. Replace the illustrative HTTPS origin below with the canonical deployed origin (no www redirect or alternate host). All tools retain existing scope/ownership controls.

| Resource | URL | Authentication |
| --- | --- | --- |
| Public | https://shop.example.test/mcp | anonymous |
| Workload | https://shop.example.test/mcp/service | OAuth client credentials, exact resource |
| Customer | https://shop.example.test/mcp/customer | OAuth authorization code + S256 PKCE, consent |

Production has a separate startup opt-in. The opt-in alone registers no resource. Set only the resource switches needed. This example is intentionally disabled:

```dotenv
ASPNETCORE_ENVIRONMENT=Production
AgentInterface__ProductionEnabled=false
AgentInterface__Enabled=false
AgentInterface__ServiceEnabled=false
AgentInterface__CustomerEnabled=false
AgentInterface__PublicOrigin=https://shop.example.test/
ServiceIdentity__Enabled=false
ServiceIdentity__Issuer=https://shop.example.test/api/service-identity/
ContentIntegration__Enabled=false
ContentIntegration__PublishEnabled=false
ContentIntegration__DelegatedApprovalEnabled=false
ContentIntegration__PublicBaseUrl=https://shop.example.test/
ServiceIdentity__SigningCertificatePath=/run/luca-identity/signing.pfx
ServiceIdentity__EncryptionCertificatePath=/run/luca-identity/encryption.pfx
CustomerOAuth__ConsentOrigin=https://shop.example.test/
```

Supply ConnectionStrings__ServiceIdentity (distinct database from DefaultConnection), ServiceIdentity__SigningCertificatePassword and ServiceIdentity__EncryptionCertificatePassword via protected operator configuration, not this file. Certificates are separate, current RSA private keys of at least 2048 bits, persisted outside the container and mounted read-only, readable by its nonroot app user. The in-memory key storage flag does not regenerate the certificate; do not generate keys on every startup. For key/certificate replacement coordinate token lifetime, client rollout and rollback; signing/encryption are separate from TLS and the Studio approval key. Staging uses the same persistent certificate validation; only Development uses ephemeral keys. Never disable HTTPS enforcement. Unknown environments remain denied.

## Workload client

Token URL /api/service-identity/token, resource metadata /.well-known/oauth-protected-resource/mcp/service, authorization-server metadata /.well-known/oauth-authorization-server/api/service-identity/ (issuer metadata also under /api/service-identity/). Enable ServiceIdentity, AgentInterface:ServiceEnabled and ContentIntegration only after the release gate. Provision using the existing operator-only API entry point:

- `--t05-service-client=create`, ServiceIdentity__Provision__ClientId, ServiceIdentity__Provision__Scopes__0 etc. (articles.read, articles.draft, articles.publish only as required), ServiceIdentity__Provision__ClientSecret supplied via protected environment.
- Set ServiceIdentity__WorkloadMcpClients__studio_mcp=true and ContentIntegration__Authors__studio_mcp to the active authorized author ID; use the same client ID for provisioning and Studio connection. Select profile content-article-mcp-v1, canonical base URL, client ID and secret through Studio.
- For signed publishing configure ContentIntegration__ApprovalAuthorities__studio_mcp__KeyId, __PublicKeyPem, ContentIntegration__RequiredDelegatedApprovalClients__studio_mcp=true and enable delegated approval and publishing; private signing key stays exclusively with the Studio trusted approval worker. No private key in Luca or tool input. Reconcile ambiguous writes through get_operation_status before retry.
- Rotate or revoke using `--t05-service-client=rotate` or `--t05-service-client=revoke` with the exact ID and required operator inputs. Never widen scopes implicitly.
- Leave every extension disabled on the frozen Studio client. Use a separate compatible client for explicit read/revision/lifecycle/asset and administrative extensions; consult the handoff inventory for exact flags and scopes.

## Delegated customer client

Enable CustomerEnabled and ServiceIdentity only after configuring the exact HTTPS consent origin. Backend CustomerOAuth__Clients__customer-client-example=true; run `--luca-customer-client=create` with CustomerOAuth__Provision__ClientId, __RedirectUri and __Scopes__0 etc. Registered exact HTTPS callback, no dynamic registration or refresh; choose only required customer scopes. Revoke with `--luca-customer-client=revoke`. Authorization endpoint /api/service-identity/authorize, token endpoint as above; metadata /.well-known/oauth-protected-resource/mcp/customer. The frontend server (not browser bundle) needs CUSTOMER_OAUTH_ISSUER, CUSTOMER_OAUTH_CONSENT_ORIGIN, and a protected random CUSTOMER_OAUTH_CONSENT_SECRET (32+ bytes). The browser route /auth/agent-consent remains on the frontend. Follow the existing consent and grant revocation flow; do not put ordinary website JWTs into agent clients.

## Docker / reverse proxy (owner-controlled, not applied)

Read-only reference inspected: luca-prod/docker-compose.prod.yml and docker/nginx/conf.d/production.conf. The backend runs on HTTP 8080 inside Docker with a loopback-only host binding; Nginx terminates HTTPS. Existing /api/ is routed to backend; /mcp and OAuth discovery are not currently routed there. The catch-all goes to Next.js and a dot-file regex may reject discovery. Before enabling flags, the authorized infrastructure owner must add exact MCP and metadata locations to the canonical TLS server. Example of a single narrowly scoped regex location, placed before the generic dot-file regex:

```nginx
location ~ ^/(mcp(/(service|customer))?|\.well-known/oauth-protected-resource/mcp/(service|customer)|\.well-known/oauth-authorization-server/api/service-identity/)$ {
    proxy_pass http://backend;
    proxy_http_version 1.1;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-Host $host;
    proxy_set_header X-Forwarded-Proto $scheme;
    proxy_set_header X-Forwarded-For $remote_addr;
    proxy_set_header X-Real-IP $remote_addr;
    proxy_set_header Connection "";
    proxy_buffering off;
    proxy_cache off;
    proxy_read_timeout 60s;
    client_max_body_size 1m;
    limit_req zone=api burst=20 nodelay;
}
```

Validate nginx -t and actual metadata/SDK requests in an isolated replica before release. Preserve TLS and original Origin/Authorization headers; don't strip Origin or disable transport checks to make browser clients work. Keep backend private and restrict membership of the trusted Docker network; the existing forwarded-header trust uses internal ranges, so no untrusted container may directly reach the backend. Do not expose PostgreSQL. Mount persistent certificates into backend via a read-only volume; provision passwords/connection strings through the existing protected env mechanism. Existing /api/service-identity/ routes must remain uncached and forward the correct host/proto; verify consent frontend routes and public uploads. Do not change luca-prod as part of this PR.

## Databases and release/rollback

Before startup/provisioning review and apply the existing committed AppDbContext and ServiceIdentityDbContext migrations separately to their respective databases; use the existing CI EF commands with --context and --project/--startup-project (see .github/workflows/t05-content-api.yml and t05-service-identity.yml). Use isolated synthetic DBs first; no new migration in this change. Preserve migration gates and back up both databases and retained media; confirm restorability. The identity database must already be migrated before provisioning. Review the existing shop startup migration behavior before any authorized deployment.

Release gate: green exact-head CI, Studio cross-runtime + Docker checks on the final Luca code SHA, public and delegated customer consent/cart checks, published article/thumbnail readback, consumer inventory and reconciliation, advisory disposition and operator approval. Do not merge master merely to test: it auto-deploys. Record previous backend/frontend image tags or digests, config and DB backups; use the existing authorized deployment process only after approval. On trouble disable feature flags (and restart backend under operator control), revert the authorized proxy changes if needed, restore known-good image/config, and coordinate DB compatibility/restore only where necessary. Never blindly down-migrate or resend uncertain operations. Keep legacy REST until consumer migration and drain are proven.

## Studio coordination / exact-head acceptance

The Studio PR #4 at c17b2a5894c0a8f2fc78e916a3bff00acf45ccf3 still pins 954bdc79f9a82420df64babbb9ec9d76dc887c9b in .github/workflows/t05-mcp-cross-runtime.yml and .github/workflows/t05-docker-staging.yml. The Studio agent must replace every fetch and SHA assertion in those two workflows with the final Luca code SHA and run the existing workflows against isolated synthetic data. Preserve frozen four-tool discovery and strict schemas, OAuth, draft, signed publish, receipt/reconciliation, one publication and no REST fallback. No Studio connector changes are indicated by static profile inspection; fix only actual runtime mismatches. Neither workflow has been rerun by this Luca-only change. Actual deployed consumer inventory and legacy pending operations remain external blockers: retire only after verified migration. No production deploy, payment or Docker Hub push authorized.

## Remaining package blocker

GHSA-v76p-62qx-wwq2 (CVE-2026-106118) is fixed in ImageSharp 3.2.0 / 4.1.1 for that advisory. The repository currently pins 3.1.11 and documents that patched Release builds require a Six Labors license key. The current warning remains unsuppressed. Obtain a valid license/build setup and validate a patched package (including all existing advisories), or implement and verify an appropriate supported replacement before production release. The limited JPEG/PNG/WebP decode path is not a package-wide fix or risk acceptance. Reference: https://github.com/advisories/GHSA-v76p-62qx-wwq2 .

## LUC-MCP-16 — Studio production onboarding checkpoint (2026-12-13)

Status: **PREPARED / BLOCKED ON STUDIO RELEASE AND OPERATOR ACCEPTANCE**. Do not equate this preparation with production integration. The [reference baseline](LUCA-MCP-REFERENCE-BASELINE.md) is merged (Luca PR #12). Current source inspected: Luca `df9fe446f46827e60b8b6be03f492a6ffd955bf2`, Studio `acca2e546cdae3c4d9c3a4c854fd51e38eb0fefa`, infrastructure `945d5c850c5790738c7a857b489aee576de311eb`. The [Studio product roadmap](https://github.com/hamidrezafallahi/Studio/blob/acca2e546cdae3c4d9c3a4c854fd51e38eb0fefa/docs/implementation/PROGRESS.md) explicitly defers Linux deployment and registry publication to the final phase. Keep that decision; do not deploy early merely to close a Luca milestone.

The [Luca operational checkpoint](https://github.com/hamidrezafallahi/luca-prod/blob/945d5c850c5790738c7a857b489aee576de311eb/docs/LUC-MCP-PROD-HANDOFF.md) records public and reader MCP acceptance, writer provisioning and approval public key preparation. It does not record writer discovery, Studio production runtime or signed publication. This is historical evidence, not a fresh production probe. No actual host access or credentials were used for this milestone.

### 16A — cross-repository readiness (static preparation)

The existing Studio connector supports the frozen four-tool profile; no new Luca tool or connector implementation is indicated. Inspected Studio `packages/connectors/cms/src/deployment-destination.ts`, `approval.ts`, `deployment-key.ts`, `infra/docker/compose.yml` and the existing cross-runtime and Docker workflow definitions. The current Compose is explicitly staging-only; its API and worker have internal networks and no production destination/approval mount configuration. Do not attach real credentials to that fixture.

Existing successful cross-runtime/Docker CI used the exact Luca MCP PR head `0dc5e84db4134216e356b795d4a941e95d485611` and Studio PR head `f4a3164e0733af7b28664d1803f40f95b4867035`. Studio master still pins that Luca SHA; both integration jobs also require closed PR #4 and its old feature branch. At the final Studio release gate, the Studio owner must explicitly retarget the existing two jobs to the authorized integration PR/branch and pin the selected deployed Luca application SHA (not a moving master); preserve same-repository checks, disposable databases, synthetic credentials, no external side effects, and exact SHA assertions. Run once at the relevant release gate; do not weaken the original guard or dispatch old PR checks as evidence for the current source.

### 16B — operator binding contract (template only)

Canonical origin `https://lucaloupe.ir`, issuer `https://lucaloupe.ir/api/service-identity/`, resource `https://lucaloupe.ir/mcp/service`, profile `content-article-mcp-v1`. Use the existing dedicated writer identity `studio_mcp` if still valid and approved; do not rotate/reprovision automatically. Keep the existing separate reader identity. Required writer scopes: `articles.read articles.draft.write articles.publish`. The exact connection/workspace/brand UUIDs must be allocated by the actual Studio owner connection workflow, never invented or reused across brands.

Supply operator-owned settings to API and worker only through protected deployment configuration. Example values below are placeholders; the UUID placeholders must be replaced with actual immutable IDs before use. Merge connection entries into existing maps; do not overwrite other site bindings.

```text
STUDIO_CONTENT_MCP_ORIGINS=https://lucaloupe.ir
STUDIO_CONTENT_MCP_DESTINATIONS={"<connection-uuid>":{"workspace_id":"<workspace-uuid>","brand_id":"<brand-uuid>","origin":"https://lucaloupe.ir","client_id":"studio_mcp","resource":"https://lucaloupe.ir/mcp/service","route":"public"}}
STUDIO_CONTENT_APPROVAL_AUTHORITIES={"<connection-uuid>":{"origin":"https://lucaloupe.ir","resource":"https://lucaloupe.ir/mcp/service","public_origin":"https://lucaloupe.ir","client_id":"studio_mcp","key_id":"<verified-current-key-id>","private_key_path":"/run/secrets/studio_approval_<connection-uuid>.pem"}}
```

Use the existing tenant-bound Vault workflow for the OAuth secret. The private approval key is never placed in these maps, in the Vault, in the API container, or in Git. Mount the existing matching private PEM **only in the worker**, read-only; verify actual worker effective UID ownership, mode 0400, regular single-link file, no symlink, size <=16384 bytes. Check matching public SPKI fingerprint and key ID through the protected operator channel without logging PEM or credentials. Verify the API has no key mount. Maintain exact HTTPS/TLS, application destination pinning and independently enforced network egress. Do not enable a generic private-network route or bypass TLS. Review the [Studio key custody guide](https://github.com/hamidrezafallahi/Studio/blob/acca2e546cdae3c4d9c3a4c854fd51e38eb0fefa/docs/implementation/T05-KEY-EGRESS.md) for private routing/rotation requirements if applicable.

### 16C — operational acceptance sequence (not executed)

1. Final Studio release approval: exact-head isolated CI, reviewed release images, migration/backup/restore gates, stable Vault key, worker isolation and single active scheduler; no existing data or credentials in synthetic staging.
2. On the Luca host, confirm actual application image tag and service health against approved release evidence; verify protected flags without printing the operator environment. On the documented Compose host, non-secret checks include `docker inspect --format '{{.Config.Image}} {{.State.Health.Status}}' shop-backend-prod shop-frontend-prod` and `docker compose -p shop -f docker-compose.prod.yml config --quiet`. Do not restart or migrate merely to collect evidence.
3. Register the Studio connection through its authorized owner workflow, install the destination binding, and verify exact issuer/resource discovery and writer token grant from the real Studio client. Use SDK initialize/list and content_health only; expect the exact four known tools for the fully scoped writer, matching structured envelope profile, client/resource and current scopes. Keep publish/delegated approval flags disabled; discovery may advertise write tools even while dispatch is not enabled. The writer may already have draft authority; do not dispatch a draft during this preflight. Unknown or extra inventory fails closed.
4. Verify Vault-to-worker route, public-key fingerprint and worker-only custody in the approved runtime. Record sanitized statuses, exact image digests, commit SHAs and CI links. Keep existing reader available and legacy REST frozen. Any mismatch blocks activation, not a reason to bypass policy.
5. Obtain explicit owner authorization for enabling publish/delegated flags together and for a specific real article. Verify health reports the expected signed approval mode/key ID and readiness. Execute one genuine draft, human approval, signed publish, original-key ledger reconciliation and public readback. Do not publish synthetic test content on the real website. Do not automatically retry uncertain dispatch. Only record PASS after receipt/identity/destination verification and no duplicate publication.
6. On failure stop the affected schedule/brand, preserve original intent/keys and unknown operations, keep or restore publication disabled under operator control, and reconcile before any reattempt. Legacy REST retirement and customer/payment activation remain separate decisions.

**Exit criterion:** real deployed Studio writer connection, verified key custody, authorized signed publication and receipt/public readback. Steps 16B/16C remain dependent on the final Studio release and owner authorization. No code change, credential transfer, CI rerun, production flag change, deployment or write has been performed by this checkpoint. The known ImageSharp advisory remains subject to the existing limited text-workload disposition, not a general waiver.
