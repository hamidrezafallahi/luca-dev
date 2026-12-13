# LUC-MCP-11B — Administrative & SEO Capabilities

Status: implementation pending exact-head Application CI. Prerequisite 11A accepted at Application CI/source review level at `1f6354914a2c1c75a209fa2230e547e727c61400`. No repeated independent audit in this increment.

## Contract

Reuse the existing workload MCP host and existing Application/Infrastructure services, not a second MCP server or arbitrary REST/command dispatch. All tools are read-only reports, not a general administrator impersonation grant.

| Tool | Input (nested request unless none) | Result |
| --- | --- | --- |
| get_admin_seo_inventory | stale_days 7–730, take 1–20 | Site-wide inventory counts and active refresh candidates; no individual inactive draft data |
| audit_article_metadata | take 1–30 | Active article metadata issues |
| list_article_refresh_candidates | stale_days 7–730, take 1–20 | Active stale articles |
| suggest_article_internal_links | article_id, take 1–20 | Existing SEO link suggestions for an active article only; suggestions are heuristic, not verified links |
| list_admin_seo_settings | page 1–1000, page_size 1–20 | SEO settings and pagination; no admin notes, UI configuration or edits |
| check_admin_seo_health | none | Existing server-configured endpoint probes; statuses and timings only, no raw URLs/errors/body |
| get_admin_analytics_summary | from, to_exclusive (ISO local reporting dates, 1–90 days) | Aggregate current/previous totals and daily series, no segment labels or raw event data |

Existing articles.read grant and exact workload resource required in addition to the explicit, operator-controlled per-client AgentInterface:AdministrativeSeoClients:<client>=true setting. Health and analytics further require AgentInterface:AdministrativeSeoProbeClients:<client>=true and AgentInterface:AdministrativeAnalyticsClients:<client>=true respectively. All default off; do not enable on frozen Studio credentials. Only the operator can grant site-wide report access. No caller-supplied identity, URL or dynamic handler name. Recheck permission before returning; 400 KiB payload cap. No new OAuth scope, host, schema migration or dependency. Existing four-tool Studio discovery remains unchanged when extension flags are absent.

The existing human administrative endpoints remain authoritative for settings changes, global taxonomy, and emergency operations. Article updates use the existing revision/approval lifecycle. No privileged write capability, user/role administration, payment, raw analytics or broad generic CRUD introduced. SEO health reuses configured HTTP targets; enable only with reviewed destinations/egress. CI probes use a fake HTTP handler and never call external endpoints. Existing SEO service heuristics and inventory scan cost are retained.

## Verification

Targeted real SDK/OAuth fixture: default inventory, explicit report grants, isolation between clients, malformed input, no forged identity, extra grants and revocation. Relational fixture uses existing SEO services, settings handler and analytics repository on disposable PostgreSQL; fake HTTP transport covers the seven fixed probes. No redundant independent review or unrelated new test suite. Existing gates and workflows retained; actual execution pending CI. No local build or operational/runtime signoff claimed.

Next: LUC-MCP-12 consumer cutover/legacy transport disposition, followed by consolidated final architecture and operational acceptance (13/14). Legacy deletion conditional on actual cutover. No merge/deploy/production/payment work.


## Application CI acceptance — 2026-12-12

Initial implementation 988f3deab588881a9e8507822d269923b8638308 failed both backend builds with CS1061 (missing OpenIddict.Abstractions import for GetClaim in AdministrativeSeoTools.cs); frontend passed. Corrected in `fb02b887bab6be901670a07aa75e00783fae350a`, one using directive, no behavioral change or weakened gate. Exact corrected HEAD verified: PR checks 48981937537 (job 150656593313 Next typegen/tsc); T05 Content API 48981937571 (job 150656593377, 102 passed, zero failed/skipped); T05 Service Identity 48981937899 (job 150656594638, 16 passed, zero failed/skipped). All builds, model drift, migration SQL scope gates, disposable PostgreSQL migrations succeeded. 118 tests total. APPLICATION_CI_ACCEPTED. Final closeout in LUC-MCP-FINAL-HANDOFF.md; no production/merge/deployment authorization.
