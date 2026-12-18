# Article discovery for authorized MCP clients

Connect a compatible non-browser Streamable HTTP client to the configured HTTPS
`/mcp/service` resource. Obtain an operator-provisioned OAuth client and request
`articles.read articles.draft.write articles.publish` for that exact resource.
Only granted tools appear in `tools/list`; registration and discovery do not grant
publication authority. No proprietary plugin is needed.

## Start without repository knowledge

1. Initialize MCP and call `tools/list`. Read the descriptions and input schemas
   of `content_health`, `create_article_draft`, `publish_article` and
   `get_operation_status`.
2. Call `content_health` before writing. Confirm the authenticated client/resource,
   draft author configuration, publication readiness and independent approval key.
3. Use the draft schema's `examples` entry as a complete **arguments object**
   (`{"request": ...}`) for `create_article_draft`. The example satisfies content
   validation in an empty test store; it is not permission to publish that sample.
   For a real article choose a unique slug, content/intent identifiers and stable
   `draft-` key, use the actual approved source hash and replace the sample copy.
   Slug availability and client configuration are checked at execution time.
4. Inspect `structuredContent`, including `profile`, `status_code`, identity,
   resource and payload. A draft receipt is an inactive article, not publication.
5. To publish, use the receipt's article ID, revision, source/snapshot hashes,
   intent and draft version. Obtain a fresh independent signed human approval
   through the configured trusted signer. The publish schema explains the exact
   binding; an LLM must not invent approval, keys or signatures. Use one stable,
   distinct `publish-` operation key and the unchanged draft.
6. Confirm the matching publication receipt and destination. After a timeout or
   ambiguous response, reconcile with `get_operation_status` and the original key.
   Never create a new key or automatically resend a potentially dispatched write.

The structural constraints, localized HTML/quality rules and draft example are
served in the existing tool discovery response. Tool inventory, wire profile,
OAuth checks and handler-side validation remain unchanged. JSON Schema cannot
establish slug uniqueness, HTML safety, semantic quality or a valid signature;
the existing application handlers remain authoritative for those checks.

The server's draft payload protocol is `content-article-v2`; the MCP envelope
profile is `content-article-mcp-v1`. These names refer to different layers.
Production activation, real credentials and a real publication are separate
operator actions. See [operations](LUC-MCP-OPERATIONS.md) for deployment settings.

## Verification

With `T05_TEST_CONNECTION` and `T05_CONTENT_TEST_CONNECTION` pointing only to
migrated disposable loopback databases (`service_identity_ci` and
`studio_content_ci` respectively), run:

```powershell
dotnet test BackEnd/Application.Tests/Application.Tests.csproj --no-restore --filter 'FullyQualifiedName~ArticleIntegrationTests|FullyQualifiedName~ArticleIntegrationPostgresTests|FullyQualifiedName~AgentInterfaceTests|FullyQualifiedName~ServiceIdentityTests|FullyQualifiedName~ServiceIdentityMcpTests'
```

The discovery tests check required/optional locales, approval constraints and
the example through the real article handler, quality validator and PostgreSQL
store, including inactive creation and idempotent replay. The existing real
OAuth/SDK test discovers the example and invokes the draft tool using it (that
transport test keeps its fake application boundary). Existing PostgreSQL article
tests separately exercise real signed publication and rejection paths. Tests
without the disposable connection variables visibly skip database-dependent
checks; a skipped check is not a successful runtime validation.
