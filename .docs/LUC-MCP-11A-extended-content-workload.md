# LUC-MCP-11A — Extended Content Workload (first increment)

Baseline `d385d7490a278aa494858db804ea213d8f9802e7`: 09 application CI accepted; 10 deferred. No payment, deployment or master changes.

## Compatibility discovery

Studio PR #4 exact inspected HEAD c17b2a5894c0a8f2fc78e916a3bff00acf45ccf3, packages/connectors/cms/src/mcp-sdk.ts: rejects unexpected tool names and lists longer than four. Therefore do not add tools to the default frozen content-article-mcp-v1 discovery inventory. Same /mcp/service host and current resource/identity policies, no new host. Existing Studio credentials must not opt in until its typed connector has a separately accepted extension contract. Studio repository unchanged.

## Increment 11A.1 — owner-bound read

New optional tool get_owned_article_status with request {article_id: positive integer}, requires current articles.read plus explicit ContentIntegration:ExtendedMcpReadClients:<client>=true operator configuration. Absent/false by default; checked during discovery, invocation and before response. No scope/permission inheritance to writes. Caller identity derived from authenticated subject. The application uses existing ArticleIntegrationLink owner predicate and existing receipt logic (draft/published/changed), returns 404 for unowned, unknown and ordinary unlinked articles, 422 invalid ID. No body, unrelated CMS articles, extra sensitive data, mutation, approval or new schema. Existing four-tool list and envelope unchanged for unconfigured clients. No actual config enabled. This is an additive opt-in extension, not a new Studio profile acceptance.

Tests: existing SDK/OAuth wire test adds default compatibility, opt-in/read-only discovery, forged identity/invalid input and removal of flag; PostgreSQL test adds actual ownership and draft/published/changed status. Existing CI filters cover both. Pending exact-head CI.

## Remaining 11A work and gates

Define bounded owned-content listing and approved content revision/lifecycle workflows before implementing writes. Preserve immutable imported snapshot, signed approval, idempotency, exact destination and legacy activation denial; never silently edit/reuse an approved or published revision. Media/tags and unpublish require separate explicit contracts, capability/approval policies and tests; no generic CRUD or arbitrary dispatch. Do not treat this increment as full 11A completion. Keep administrative/SEO in 11B and legacy transport retirement in 12. Studio compatibility is static evidence only, actual cross-runtime acceptance remains pending. No new dependencies/migrations. No independent specialist runtime or local .NET verification in chat.
