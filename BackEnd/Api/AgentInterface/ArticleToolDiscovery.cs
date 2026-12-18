using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;
using Application.Capabilities.Content;

namespace Api.AgentInterface;

public static partial class WorkloadContentTools
{
    public static McpServerTool CreateTool(string methodName, IServiceProvider services)
    {
        var tool = McpServerTool.Create(typeof(WorkloadContentTools).GetMethod(methodName)!,
            target: null, options: new() { Services = services, SerializerOptions = Json });
        var schema = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText())!.AsObject();
        InlineReferences(schema, schema);
        Enrich(schema);
        if (methodName == nameof(Draft))
        {
            schema["examples"] = JsonSerializer.SerializeToNode(new[] { DraftExample() }, Json);
            schema["description"] = DraftInstructions;
        }
        if (methodName == nameof(Publish)) schema["description"] = PublishInstructions;
        tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(schema);
        return tool;
    }

    public const string DraftInstructions = "Requires articles.read and articles.draft.write on /mcp/service. Call content_health first. Creates an inactive draft, never publishes. protocol must be content-article-v2 and status draft. Persian fa is required; en may be null. Persian intro needs >=80 text characters, body >=500, conclusion >=60, meta_description 70-160. Body must contain an h2/h3 heading FAQ or سوالات متداول and at least one local product/category/blog link. Use well-formed XML-compatible HTML: p,h2,h3,h4,ul,ol,li,strong,em,b,i,blockquote,br,a; only a href may have an attribute, using /[fa/|en/]products|categories|blog/<slug> paths; no scripts, media, styles, remote links, DTD, comments or CDATA. Plain fields forbid markup/control characters. Schema examples contain complete arguments valid for an unused slug; replace slug/content_id/intent_id and draft key with stable unique values for each new intent and use the real upstream source SHA256 as content_hash. Keep exact approved content. Never blindly retry an ambiguous write or change its key; reconcile original key using get_operation_status. Read structuredContent profile/status_code/payload; HTTP success alone does not prove a draft or publication.";
    public const string PublishInstructions = "Requires articles.read and articles.publish plus operator publication readiness. Sign UTF-8 bytes of these exact LF-separated ordered fields, no terminal LF and invariant decimal integers: content-approval-v2, exact MCP resource audience, client_id, article_id, content_id, revision, intent_id, content_hash, snapshot_hash, draft_key, publish_key, draft_version, approval_id, approver_id, policy_revision, issued_at, expires_at, key_id, exact public URL. Publish only the owned unchanged draft returned by create_article_draft. Copy receipt revision, content_hash, snapshot_hash, intent_id and numeric article_id; keep a stable publish- key. Omit client_id (server derives it) or supply exact token identity. Obtain approval from the independent trusted signing authority after human approval; never invent a signature or request private keys. Dedicated MCP uses content-approval-v2 RSA PKCS#1 v1.5 SHA256 binding exact MCP resource, public destination URL, client, article, snapshot, intent, revision, draft_version and publish key. Approval times are Unix seconds, lifetime <=120s, future skew <=5s, no expiry grace; key/policy/replay checks apply. Read content_health approval_mode/key/readiness first. On ambiguous result reconcile original key with get_operation_status; missing receipt never authorizes automatic resend. Verify structuredContent profile, status_code, identity/resource and published receipt URL before claiming publication.";

    public static object DraftExample()
    {
        const string sentence = "انتخاب ابزار مناسب به دقت و راحتی کار کمک می‌کند و بررسی ویژگی‌های محصول پیش از خرید اهمیت دارد. ";
        var fa = new ArticleLocalized("راهنمای انتخاب ابزار مناسب برای کار دقیق", string.Concat(Enumerable.Repeat(sentence, 2)),
            "<h2>راهنمای انتخاب</h2><p>" + string.Concat(Enumerable.Repeat(sentence, 7)) + "</p><h2>FAQ</h2><p>چگونه انتخاب کنیم؟ ویژگی‌ها را با نیاز کاری خود مقایسه کنید.</p><p><a href=\"/products/example\">مشاهده محصول</a></p>",
            sentence, "راهنمای بررسی ویژگی‌های ابزار و انتخاب آگاهانه", sentence.Trim(), "ابزار,انتخاب,دقت");
        return new { request = new { idempotency_key = "draft-guide-example-1", input = new ArticleDraftInput(
            ArticleValidation.Protocol, "draft", "tool-selection-guide-example", "article-example-1", 1,
            "intent-example-1", ArticleValidation.Digest(fa), new ArticleTranslations(fa, null)) } };
    }

    private static void InlineReferences(JsonNode node, JsonObject root)
    {
        if (node is JsonObject obj)
        {
            if (obj["$ref"]?.GetValue<string>() is { } reference && reference.StartsWith("#/"))
            {
                JsonNode? target = root;
                foreach (var part in reference[2..].Split('/')) target = target?[part.Replace("~1", "/").Replace("~0", "~")];
                if (target is JsonObject definition)
                {
                    obj.Remove("$ref");
                    foreach (var part in definition) if (!obj.ContainsKey(part.Key)) obj[part.Key] = part.Value?.DeepClone();
                }
            }
            foreach (var part in obj.ToArray()) if (part.Key != "$defs" && part.Value is not null) InlineReferences(part.Value, root);
        }
        else if (node is JsonArray array) foreach (var child in array) if (child is not null) InlineReferences(child, root);
    }

    private static void Enrich(JsonObject node)
    {
        if (node["properties"] is JsonObject properties)
        {
            node["additionalProperties"] = false;
            if (properties.ContainsKey("signature")) node["required"] = new JsonArray("key_id", "approval_id", "approver_id", "policy_revision", "draft_version", "issued_at", "expires_at", "signature");
            if (properties.ContainsKey("snapshot_hash") && properties.ContainsKey("approval"))
            {
                node["required"] = new JsonArray("revision", "content_hash", "snapshot_hash", "intent_id", "approval");
                properties["approval"]!["type"] = "object";
            }
            if (properties.ContainsKey("title")) node["required"] = new JsonArray("title", "body");
            if (properties.ContainsKey("fa"))
            {
                node["required"] = new JsonArray("fa");
                properties["fa"]!["type"] = "object";
            }
            if (properties.ContainsKey("protocol") && properties.ContainsKey("translations"))
            {
                node["required"] = new JsonArray("protocol", "status", "slug", "content_id", "revision", "intent_id", "content_hash", "translations");
                properties["translations"]!["type"] = "object";
            }
            foreach (var item in properties.ToArray())
            {
                if (item.Value is not JsonObject field) continue;
                field["description"] = item.Key switch
                {
                    "request" => "The tool's single named arguments object; do not send a raw article as the top-level arguments.",
                    "input" => "Immutable article or publication input. Follow this tool's schema and preserve the approved source and receipt bindings.",
                    "protocol" => "Exact article payload protocol content-article-v2, distinct from MCP envelope profile content-article-mcp-v1.",
                    "status" => "Must be draft. Creating a draft never publishes; use publish_article with independent approval.",
                    "slug" => "Globally unique lowercase ASCII hyphenated URL slug, at most 200 characters. Server checks availability.",
                    "content_id" => "Stable upstream article identifier; reuse across revisions of the same content, not across unrelated articles.",
                    "intent_id" => "Stable identifier of this immutable approved content intent; retain it during retries and publication.",
                    "revision" => "Positive integer revision of the upstream article. Copy the draft receipt's revision when publishing.",
                    "article_id" => "Positive numeric article ID parsed from the owned draft receipt's string id field.",
                    "translations" => "Localized article content: fa is mandatory; en is optional. No extra locale or field names.",
                    "content_hash" => "Lowercase SHA256 identifier of the immutable approved upstream source (64 hex characters); copy unchanged into publish.",
                    "snapshot_hash" => "Exact server snapshot_hash returned by draft receipt, not a caller-computed replacement.",
                    "idempotency_key" => "Stable unique operation key, max 128 ASCII identifier characters; reuse only the identical intent, reconcile ambiguous writes before retry.",
                    "operation_key" => "Original draft-, publish-, revision- or replace- operation key owned by authenticated client; never invent a new key after uncertainty.",
                    "fa" => "Required Persian content. intro >=80 text characters, body >=500 with FAQ h2/h3 and internal link, conclusion >=60, meta_description 70-160.",
                    "en" => "Optional English translation; omit or null. If supplied, nonempty title/body and same HTML safety and maximum field lengths apply.",
                    "approval" => "Required independent trusted signer assertion for content-approval-v2; use the current draft receipt, resource and intended public URL. Never fabricate signature.",
                    "key_id" => "Current independent approval authority key ID from content_health; at most 64 identifier characters.",
                    "approval_id" => "Unique single-use identifier allocated by the trusted approval authority for this approved action.",
                    "approver_id" => "Actual human approver identifier supplied by the trusted approval workflow, never invented by the model.",
                    "policy_revision" => "Positive current approval policy revision supplied by the trusted authority.",
                    "client_id" => "Optional: omit or null; otherwise must equal authenticated client identity.",
                    "draft_version" => "Exact decimal-string draft_version from server receipt.",
                    "issued_at" => "Signer issue time, integer Unix seconds; at most 5 seconds in future.",
                    "expires_at" => "Signer expiry, integer Unix seconds; after issued_at, at most 120 seconds later, no expiry grace.",
                    "signature" => "Trusted authority RSA PKCS#1 v1.5 SHA256 signature in standard canonical base64, not base64url.",
                    "intro" => "Safe XML-compatible HTML, <=1000 characters; Persian requires >=80 text characters.",
                    "body" => "Safe XML-compatible HTML, <=60000 characters; Persian requires >=500 text characters and FAQ heading plus local link.",
                    "conclusion" => "Safe XML-compatible HTML, <=2000 characters; Persian requires >=60 text characters.",
                    "meta_description" => "Plain text <=160 characters; Persian requires 70-160.",
                    "title" => "Nonempty plain-text title, at most 200 characters after trimming; no markup or control characters.",
                    "excerpt" => "Optional plain-text summary, at most 160 characters; no markup or control characters.",
                    "meta_keywords" => "Optional plain-text comma-separated keywords, at most 250 characters; 3-12 keywords recommended.",
                    _ => field["description"]?.GetValue<string>() ?? $"Article contract field {item.Key}; JSON names are case-sensitive."
                };
                switch (item.Key)
                {
                    case "protocol": field["const"] = ArticleValidation.Protocol; break;
                    case "status": field["const"] = "draft"; break;
                    case "content_hash": case "snapshot_hash": field["type"] = "string"; field["pattern"] = "^[0-9a-f]{64}$"; break;
                    case "slug": field["type"] = "string"; field["pattern"] = "^[a-z0-9]+(?:-[a-z0-9]+)*$"; field["maxLength"] = 200; break;
                    case "content_id": case "intent_id": field["type"] = "string"; field["pattern"] = "^[A-Za-z0-9._:-]{1,128}$"; break;
                    case "idempotency_key": field["type"] = "string"; field["maxLength"] = 128; field["pattern"] = properties.ContainsKey("article_id") ? "^publish-[A-Za-z0-9._:-]+$" : "^draft-[A-Za-z0-9._:-]+$"; break;
                    case "key_id": field["maxLength"] = 64; field["type"] = "string"; field["pattern"] = "^[A-Za-z0-9._:-]{1,64}$"; break;
                    case "approval_id": case "approver_id": field["type"] = "string"; field["pattern"] = "^[A-Za-z0-9._:-]{1,128}$"; break;
                    case "draft_version": field["type"] = "string"; field["pattern"] = "^[0-9]+$"; break;
                    case "signature": field["type"] = "string"; field["minLength"] = 344; field["maxLength"] = 684; field["pattern"] = "^(?:[A-Za-z0-9+/]{4})*(?:[A-Za-z0-9+/]{2}==|[A-Za-z0-9+/]{3}=)?$"; break;
                    case "policy_revision": case "revision": case "article_id": field["minimum"] = 1; break;
                    case "operation_key": field["type"] = "string"; field["maxLength"] = 128; field["pattern"] = "^(draft-|publish-|revision-|replace-)[A-Za-z0-9._:-]+$"; break;
                    case "title": field["maxLength"] = 200; break;
                    case "intro": field["maxLength"] = 1000; break;
                    case "body": field["maxLength"] = 60000; break;
                    case "conclusion": field["maxLength"] = 2000; break;
                    case "excerpt": case "meta_description": field["maxLength"] = 160; break;
                    case "meta_keywords": field["maxLength"] = 250; break;
                }
                Enrich(field);
                if (item.Key is "request" or "input") field["type"] = "object";
                if ((item.Key is "fa" or "en") && field["properties"] is JsonObject localized)
                {
                    var required = item.Key == "fa"
                        ? new[] { "title", "intro", "body", "conclusion", "meta_description" }
                        : new[] { "title", "body" };
                    field["required"] = JsonSerializer.SerializeToNode(required);
                    foreach (var name in required) localized[name]!["type"] = "string";
                    localized["title"]!["minLength"] = 1;
                    localized["body"]!["minLength"] = item.Key == "fa" ? 500 : 1;
                    if (item.Key == "fa")
                    {
                        localized["intro"]!["minLength"] = 80;
                        localized["conclusion"]!["minLength"] = 60;
                        localized["meta_description"]!["minLength"] = 70;
                    }
                }
            }
        }
        foreach (var item in node.ToArray())
            if (item.Key != "properties")
            {
                if (item.Value is JsonObject child) Enrich(child);
                else if (item.Value is JsonArray array)
                    foreach (var value in array.OfType<JsonObject>()) Enrich(value);
            }
    }
}
