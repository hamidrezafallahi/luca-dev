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
