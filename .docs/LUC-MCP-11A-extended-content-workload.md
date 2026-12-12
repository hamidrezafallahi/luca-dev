# LUC-MCP-11A — Extended Content Workload (incremental implementation)

Baseline `d385d7490a278aa494858db804ea213d8f9802e7`: 09 application CI accepted; 10 deferred. No payment, deployment or master changes.

## Compatibility discovery

Studio PR #4 exact inspected HEAD c17b2a5894c0a8f2fc78e916a3bff00acf45ccf3, packages/connectors/cms/src/mcp-sdk.ts: rejects unexpected tool names and lists longer than four. Therefore do not add tools to the default frozen content-article-mcp-v1 discovery inventory. Same /mcp/service host and current resource/identity policies, no new host. Existing Studio credentials must not opt in until its typed connector has a separately accepted extension contract. Studio repository unchanged.

## Increment 11A.1 — owner-bound read

New optional tool get_owned_article_status with request {article_id: positive integer}, requires current articles.read plus explicit ContentIntegration:ExtendedMcpReadClients:<client>=true operator configuration. Absent/false by default; checked during discovery, invocation and before response. No scope/permission inheritance to writes. Caller identity derived from authenticated subject. The application uses existing ArticleIntegrationLink owner predicate and existing receipt logic (draft/published/changed), returns 404 for unowned, unknown and ordinary unlinked articles, 422 invalid ID. No body, unrelated CMS articles, extra sensitive data, mutation, approval or new schema. Existing four-tool list and envelope unchanged for unconfigured clients. No actual config enabled. This is an additive opt-in extension, not a new Studio profile acceptance.

Tests: existing SDK/OAuth wire test adds default compatibility, opt-in/read-only discovery, forged identity/invalid input and removal of flag; PostgreSQL test adds actual ownership and draft/published/changed status. Existing CI filters cover both. Pending exact-head CI.

## Remaining 11A work and gates

Bounded owned-content listing is implemented in 11A.2 below, pending CI. Define approved content revision/lifecycle workflows before implementing writes. Preserve immutable imported snapshot, signed approval, idempotency, exact destination and legacy activation denial; never silently edit/reuse an approved or published revision. Media/tags and unpublish require separate explicit contracts, capability/approval policies and tests; no generic CRUD or arbitrary dispatch. Do not treat this increment as full 11A completion. Keep administrative/SEO in 11B and legacy transport retirement in 12. Studio compatibility is static evidence only, actual cross-runtime acceptance remains pending. No new dependencies/migrations. No independent specialist runtime or local .NET verification in chat.


## 11A.1 Application CI acceptance — 2026-12-12

Accepted exact HEAD `23e3d68e972ad51bc46b1b76a6094ff864105ebf`. PR checks 48973568141, T05 Service Identity 48973568153 (16 passed, 0 failed/skipped), T05 Content API 48973568114 (98 passed, 0 failed/skipped). Build, typecheck, migration gates and model drift passed. No production or cross-runtime signoff implied.

## 11A.2 — Owned Content Discovery

Three optional read-only tools: list_owned_articles (status, after_article_id, page_size), search_owned_articles (query plus same paging), get_owned_article_details (article_id, locale fa/en, default fa). Single typed request object, no caller-selected client ID. Current articles.read, dedicated resource/identity grant and per-client ExtendedMcpReadClients flag required during discovery and call; recheck before returning. Existing default four-tool Studio profile and 11A.1 receipt unchanged. Do not opt in existing frozen Studio credentials. No actual config activated.

Search: literal trimmed substring, max 128 characters, no control characters, case-insensitive via database uppercasing (database locale semantics), matches external content ID, current nondeleted title/slug; no full-text or wildcard language. Only caller-owned ledger rows, never unlinked ordinary articles or another workload's articles even with same author. Page size 1–20 (default 10), ascending article ID, exclusive cursor. SQL materializes at most one candidate window of page size + 1; exact draft/published/changed filter after bounded snapshot verification. Filtered pages may be empty while has_more=true; continue from next_after_article_id, the last scanned candidate, with same filters. No total count or cross-client cursor lookup. Reads are not a transactional snapshot across pages or concurrent site edits. Only bounded metadata in lists; no bodies. Batch tag lookup; oversized legacy bodies are not materialized and classify as changed. Deleted rows retain ledger metadata without titles/slug. Search and paging are not authorization.

Details: current receipt, one locale of the unchanged imported snapshot only, no historical reconstruction after human mutation, no deleted content, no author identity or internal approval signature. Locale unavailable or changed snapshot explicitly distinguished; oversized owned legacy body returns 422, foreign/unknown/unlinked ID returns 404. Import field limits enforced plus 400 KiB serialized payload cap before MCP envelope (structured and text copies); no media or tag content. Changed status after unpublish may retain unchanged imported text; this does not prove publication or approval. No writes, schema migration, dependency or legacy API change.

Tests extend actual SDK/OAuth and PostgreSQL fixtures: discovery inventory isolation, scope/opt-in, forged identity, invalid paging/search/locale, oversized payload, owner isolation with shared author, literal matching, cursor and sparse filtered pages, draft/published/changed, oversized legacy body, soft-deleted metadata-only tombstone, bilingual detail, exact snapshot detail, and in-flight opt-in removal before response. Existing CI filters; pending new exact-head CI. Independent review, Studio extension client and end-to-end staging remain open. Next after acceptance: approved content revision/lifecycle contracts; no payment development.
