# T05.1.1 — Service identity pilot (2026-12-11)

Status: **draft / validation blocked; do not merge yet**. First implementation slice on feature/t05-service-identity. No production, shared DB or existing user writes performed.

## Decisions and boundaries

- Existing JWT login, refresh, role policies and n8n CatalogWrite are not modified; the default Bearer scheme stays unchanged. New OpenIddict 7.10.1 uses dedicated EF Core stores with a separate PostgreSQL database and explicit validation scheme. No degraded mode, no hand-written OAuth, no admin impersonation. See [server guide](https://documentation.openiddict.com/guides/getting-started/creating-your-own-server-instance.html), [validation guide](https://documentation.openiddict.com/guides/getting-started/implementing-token-validation-in-your-apis.html), [token storage](https://documentation.openiddict.com/configuration/token-storage), [NuGet](https://www.nuget.org/packages/OpenIddict.AspNetCore/7.10.1).
- Default disabled. Pilot only Development/Staging; production enablement, persistent audit storage, and site author/actor mapping are later reviewed gates. No article writes, MCP, UI, Studio, Docker or luca-prod changes.
- HTTPS issuer must end /api/service-identity/. Five-minute audience-bound access tokens (OpenIddict-encrypted, opaque to Studio), no refresh tokens. scopes articles.read, articles.draft.write are the only registered capabilities; no publish. Read scope allows only identity probe, draft scope is reserved for T05.1.2. No role claims or numeric user id. Token entry and current client permissions checked on protected routes. Rotate and revoke from operator CLI; never expose to web. Revoked client record retained; new ID required for re-registration. Rotation/revocation must be performed with issuance drained in staging; review concurrency before production. Logging records client id and action but is not a durable business audit trail.
- Separate database avoids existing model snapshot and startup migrations. No automatic migrations for this new context. Migration and snapshot MUST be generated using EF tooling before merging; no claim that migration is already present. Dedicated database user with only identity-store permissions. For deployment, persistent signing/encryption certs (distinct from TLS and each other), mounted as secrets, configured issuer and proxy/TLS verification are required. Development uses ephemeral keys.
- Security caution: master push triggers production deployment; do not merge an unvalidated branch. Do not enable on production or reuse production connections/credentials in local tests.

## Local validation / handoff
Prerequisites: .NET 10 SDK, matching dotnet-ef 10.0.16, disposable dedicated PostgreSQL database, local development HTTPS configured. Existing shop DB config required for full host and must point to a disposable local shop DB. No secrets in command history, commits or chat. Run from repo root:

```powershell
dotnet restore BackEnd/OnlineShop.sln
dotnet build BackEnd/OnlineShop.sln --no-restore
dotnet test BackEnd/Application.Tests/Application.Tests.csproj --no-build --filter "FullyQualifiedName~ServiceIdentityTests|FullyQualifiedName~CatalogApiKeyTests"
```

Set ConnectionStrings__ServiceIdentity securely to a dedicated disposable database before running:
```powershell
dotnet ef migrations add InitialServiceIdentity --context ServiceIdentityDbContext --project BackEnd/Infrastructure/Infrastructure.csproj --startup-project BackEnd/Api/Api.csproj --output-dir Migrations/ServiceIdentity
dotnet ef migrations script --context ServiceIdentityDbContext --project BackEnd/Infrastructure/Infrastructure.csproj --startup-project BackEnd/Api/Api.csproj
```
Review generated migration and snapshot (only OpenIddict tables) and SQL; apply to disposable DB only after verifying target, commit generated files on the same feature branch. Then run dotnet ef database update with the same context/project/startup parameters. Never run on production.

Local runtime env: ASPNETCORE_ENVIRONMENT=Development; ServiceIdentity__Enabled=true; ServiceIdentity__Issuer=https://localhost:<actual HTTPS port>/api/service-identity/; ConnectionStrings__ServiceIdentity dedicated DB; existing required shop configuration. Configure ServiceIdentity__Provision__ClientId=studio-local, ServiceIdentity__Provision__Scopes__0=articles.read. Set ServiceIdentity__Provision__ClientSecret in process env from a securely generated random 32-byte+ secret; remove after use. Provision with:
```powershell
dotnet run --project BackEnd/Api/Api.csproj --no-launch-profile -- --t05-service-client=create
```
Use actual local HTTPS URL with valid certificate, form POST token endpoint with grant_type=client_credentials, client_id, client_secret and scope=articles.read (do not echo secrets). GET /api/service-identity/me with Bearer token; expect client_id, scopes, audience. Test wrong secret, unknown client, empty and ungranted scopes, expired token, invalid audience, legacy JWT against service endpoint, service token against human/admin endpoints, existing catalog key against service endpoint, service token against CatalogWrite. Check no refresh token. Verify feature disabled produces no service route, existing login and catalog regression. Test rotate and revoke (operator CLI same command with rotate/revoke, fresh secret for rotate); old secret and revoked access tokens must fail. Run with only disposable clients; ensure logs do not reveal tokens or credentials. Verify distinct DB and TLS. Capture redacted status codes, test counts, migration diff and commit, not tokens. Remove temporary environment variables.

## Evidence / work report
- Source baseline: master 60ae542e0b249659ea8404114b4e20e3e9930ef2. Read AGENTS.md, applicable .docs standards, project agent inventory, existing Program, JWT, CatalogApiKey, DbContext, DI, project and CI files.
- 16 Codex agent definitions discovered; none runtime-registered in this chat; primary agent direct implementation. No independent execution.
- Container has no dotnet executable and GitHub git clone DNS failed. GitHub connector can write a branch but cannot run .NET/EF. Existing PR workflow only typechecks frontend, so green PR status is not backend verification. No build, xUnit, migration generation or staging HTTP tests executed. Targeted unit tests and an opt-in TestServer/PostgreSQL integration test added; runtime checks remain pending. A dedicated PR workflow uses only a disposable PostgreSQL service, scaffolds a migration candidate if absent, uploads it and the reviewed SQL candidate for manual review/commit, and runs the scoped tests. CI artifacts are not committed migrations; merge gate remains open. TestServer validates isolated authentication wiring, not the entire deployed host. Do not mark this slice passed.
- Next: local build, fix compatibility if needed, generate and review migration/snapshot, disposable PostgreSQL token tests, review PR, then T05.1.2. Studio integration remains T05.2 after T03 coordination.

### Scoped CI / integration tests
Set T05_TEST_CONNECTION only for the disposable, already migrated loopback database named service_identity_ci (not a shop DB). The new test is visibly skipped otherwise. Run the same filtered tests with FullyQualifiedName~ServiceIdentityPostgresTests included. The dedicated T05 PR workflow does not use deployment secrets, publish or deploy. Download its migration artifact, review and add the generated migration files on the branch; verify the subsequent CI run uses the committed files. No tests were run in this chat runtime.

## CI follow-up (2026-12-11)
Initial backend job 149837808210 failed at restore (NU1605: OpenIddict EF requires Relational >=10.0.15; explicit EF Core 10.0.13). Align EF Core/Design across Api, Application, Infrastructure and dotnet-ef at 10.0.16. Pin Microsoft.Bcl.Cryptography 10.0.16 to address GHSA-jhxf-6qff-p2jg observed during restore. Existing ImageSharp advisory GHSA-v76p-62qx-wwq2 requires separate reachability/licensing remediation; not suppressed here. Frontend job 149837808490 failed before feature-specific testing: clean checkout lacks next-env.d.ts; add Next.js 15.5 next typegen before tsc. Five story PNGs are tracked; two legacy MainLanding images (backGrandMainLanding.jpg and Rectangle.png) are absent from the tree. Type generation fixes missing declarations, not missing binary assets; no invented assets or visual changes. Verify actual frontend build/reachability of legacy component separately. Both jobs also emitted existing checkout cleanup gitlink warning; not the failing step. No test passes claimed, migration still pending. Sources: https://www.nuget.org/packages/OpenIddict.EntityFrameworkCore/7.10.1 ; https://github.com/advisories/GHSA-jhxf-6qff-p2jg ; https://nextjs.org/blog/next-15-5 .
