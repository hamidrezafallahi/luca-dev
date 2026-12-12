using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using OnlineShop.Domain.Entities;
using static Application.Capabilities.Content.ArticleValidation;

namespace Application.Capabilities.Content;

/// <summary>Operator-provisioned per-client RSA public key, separate from OAuth credentials.
/// Fixed newline-delimited signed message; every variable field is validated and newline-free.
/// No remote key lookup, algorithm negotiation or trust of caller-selected key material.</summary>
public static class ArticleApprovalAuthority
{
    public const string Protocol = "content-approval-v1";
    public static long BlogVersion(Blog blog) => (blog.UpdatedAt?.Ticks ?? 0L) / 10L;
    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Prefix(string client) => $"ContentIntegration:ApprovalAuthorities:{client}:";

    // Keep an independent requirement even when operators remove/rotate the public key.
    // Key loss must not silently downgrade a delegated client to site-admin approval.
    public static bool IsConfigured(IConfiguration config, string client) =>
        IsMcpClient(config, client) ||
        config.GetValue<bool>($"ContentIntegration:RequiredDelegatedApprovalClients:{client}") ||
        config.GetSection(Prefix(client).TrimEnd(':')).Exists();

    public const string McpPath = "/mcp/service";
    public static bool IsMcpClient(IConfiguration config, string client) =>
        Identifier(client) && config.GetValue<bool>($"ServiceIdentity:WorkloadMcpClients:{client}");

    public static bool RevisionManagementEnabled(IConfiguration config, string client) =>
        IsMcpClient(config, client) && config.GetValue<bool>($"ContentIntegration:ExtendedMcpRevisionClients:{client}");

    public static bool LifecycleEnabled(IConfiguration config, string client) =>
        IsMcpClient(config, client) && config.GetValue<bool>($"ContentIntegration:ExtendedMcpLifecycleClients:{client}");

    public static bool AssetsEnabled(IConfiguration config, string client) =>
        IsMcpClient(config, client) && config.GetValue<bool>($"ContentIntegration:ExtendedMcpAssetClients:{client}");

    public static string? McpResource(IConfiguration config) =>
        Audience(config) is { } origin ? origin + McpPath : null;

    public static string? Audience(IConfiguration config, string? client = null)
    {
        if (!Uri.TryCreate(config["ServiceIdentity:Issuer"], UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || uri.AbsolutePath != "/api/service-identity/" ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0) return null;
        var origin = uri.GetLeftPart(UriPartial.Authority);
        return client is not null && IsMcpClient(config, client) ? origin + McpPath : origin;
    }

    public static string? KeyId(IConfiguration config, string client)
    {
        if (!config.GetValue<bool>("ContentIntegration:DelegatedApprovalEnabled") || Audience(config, client) is null)
            return null;
        var id = config[Prefix(client) + "KeyId"];
        if (!Identifier(id) || id!.Length > 64) return null;
        using var key = RSA.Create();
        return LoadPublicKey(config, client, key) ? id : null;
    }

    private static bool LoadPublicKey(IConfiguration config, string client, RSA key)
    {
        var pem = config[Prefix(client) + "PublicKeyPem"];
        if (string.IsNullOrWhiteSpace(pem) || pem.Length > 8192 ||
            !pem.TrimStart().StartsWith("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal) ||
            pem.Contains("PRIVATE KEY", StringComparison.Ordinal)) return false;
        try { key.ImportFromPem(pem); return key.KeySize is >= 2048 and <= 4096; }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException) { return false; }
    }

    // The receipt and signature verifier must derive the same public destination.
    public static string? PublicUrl(IConfiguration config, Blog blog)
    {
        if (!Uri.TryCreate(config["ContentIntegration:PublicBaseUrl"], UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || uri.AbsolutePath != "/" || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0) return null;
        return new Uri(uri, "fa/blog/" + blog.Slug).AbsoluteUri;
    }

    public const string McpApprovalProtocol = "content-approval-v2";
    public static byte[] Message(string audience, ArticleIntegrationLink link, string publishKey,
        SignedArticleApproval approval, string? publicUrl = null)
    {
        var mcp = audience.EndsWith(McpPath, StringComparison.Ordinal);
        // No v1 fallback for the dedicated MCP audience.
        if (mcp && (string.IsNullOrEmpty(publicUrl) || publicUrl.Contains('\r') || publicUrl.Contains('\n')))
            throw new ArgumentException("Missing MCP public destination.");
        var fields = new[] {
            mcp ? McpApprovalProtocol : Protocol, audience, link.ClientId, N(link.BlogId), link.ExternalId, N(link.Revision),
            link.IntentId, link.ContentHash, link.SnapshotHash, link.DraftKey, publishKey,
            approval.DraftVersion, approval.ApprovalId, approval.ApproverId, N(approval.PolicyRevision),
            N(approval.IssuedAt), N(approval.ExpiresAt), approval.KeyId
        };
        return Encoding.UTF8.GetBytes(string.Join("\n", mcp ? fields.Append(publicUrl) : fields));
    }

    public const string LifecycleApprovalProtocol = "content-lifecycle-approval-v1";
    public static byte[] LifecycleMessage(string audience, ArticleIntegrationLink target, string operationKey,
        SignedArticleApproval approval, string destination, ArticleIntegrationLink? live)
    {
        if (!audience.EndsWith(McpPath, StringComparison.Ordinal))
            throw new ArgumentException("Lifecycle requires the MCP audience.");
        var baseMessage = Encoding.UTF8.GetString(Message(audience, target, operationKey, approval, destination));
        return Encoding.UTF8.GetBytes(string.Join("\n", LifecycleApprovalProtocol, baseMessage,
            live is null ? "none" : N(live.BlogId), live is null ? "none" : N(live.Revision),
            live?.SnapshotHash ?? "none", live is null ? "none" : N(BlogVersion(live.Blog))));
    }

    public static bool VerifyLifecycle(IConfiguration config, ArticleIntegrationLink target, string operationKey,
        SignedArticleApproval? approval, DateTime now, string destination, ArticleIntegrationLink? live, out string signatureHash)
    {
        signatureHash = "";
        var audience = Audience(config, target.ClientId);
        if (!LifecycleEnabled(config, target.ClientId) || audience is null ||
            destination != PublicUrl(config, live?.Blog ?? target.Blog)) return false;
        return VerifyCore(config, target, operationKey, LifecycleKeyPrefix, approval, now, audience, destination,
            a => LifecycleMessage(audience, target, operationKey, a, destination, live), out signatureHash);
    }

    public static bool Verify(IConfiguration config, ArticleIntegrationLink link, string publishKey,
        SignedArticleApproval? approval, DateTime now, out string signatureHash)
    {
        var audience = Audience(config, link.ClientId);
        var publicUrl = IsMcpClient(config, link.ClientId) ? PublicUrl(config, link.Blog) : null;
        return VerifyCore(config, link, publishKey, "publish-", approval, now, audience, publicUrl,
            a => Message(audience!, link, publishKey, a, publicUrl), out signatureHash);
    }

    private static bool VerifyCore(IConfiguration config, ArticleIntegrationLink link, string keyValue, string keyPrefix,
        SignedArticleApproval? approval, DateTime now, string? audience, string? publicUrl,
        Func<SignedArticleApproval, byte[]> message, out string signatureHash)
    {
        signatureHash = "";
        var keyId = KeyId(config, link.ClientId);
        var mcp = IsMcpClient(config, link.ClientId);
        if ((mcp && publicUrl is null) || approval is null || keyId is null || audience is null || approval.KeyId != keyId ||
            !Identifier(approval.ApprovalId) || !Identifier(approval.ApproverId) ||
            approval.PolicyRevision <= 0 || link.ImportedBlogVersion is null ||
            approval.DraftVersion != N(link.ImportedBlogVersion.Value) ||
            link.ImportedBlogVersion != BlogVersion(link.Blog) ||
            !Key(keyValue, keyPrefix) || approval.Signature is null ||
            approval.Signature.Length is < 344 or > 684) return false;
        var seconds = new DateTimeOffset(now, TimeSpan.Zero).ToUnixTimeSeconds();
        // Five seconds clock skew; assertion expires within 120s, no stale/future approval.
        if (approval.IssuedAt < seconds - 120 || approval.IssuedAt > seconds + 5 ||
            approval.ExpiresAt <= seconds || approval.ExpiresAt <= approval.IssuedAt ||
            approval.ExpiresAt > approval.IssuedAt + 120) return false;
        using var key = RSA.Create();
        if (!LoadPublicKey(config, link.ClientId, key)) return false;
        try
        {
            var signature = Convert.FromBase64String(approval.Signature);
            if (Convert.ToBase64String(signature) != approval.Signature ||
                !key.VerifyData(message(approval), signature,
                    HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) return false;
            signatureHash = Convert.ToHexString(SHA256.HashData(signature)).ToLowerInvariant();
            return true;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { return false; }
    }
}
