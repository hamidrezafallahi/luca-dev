using Application.Common.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using OnlineShop.Domain.Entities;
using static Application.Capabilities.Content.ArticleValidation;

namespace Application.Capabilities.Content;

public sealed class ArticleCapabilityHandler(IArticleIntegrationStore store, IBlogContentQualityService quality, IConfiguration config) :
    IRequestHandler<CreateArticleDraft, ArticleOutcome>, IRequestHandler<PublishArticleDraft, ArticleOutcome>,
    IRequestHandler<ApproveArticleDraft, ArticleOutcome>, IRequestHandler<GetArticleOperation, ArticleOutcome>,
    IRequestHandler<GetArticleIntegrationHealth, ArticleOutcome>, IRequestHandler<PreviewArticleDraft, ArticleOutcome>,
    IRequestHandler<GetOwnedArticleStatus, ArticleOutcome>
{
    private bool Enabled => config.GetValue<bool>("ContentIntegration:Enabled");
    private bool Publishing => Enabled && config.GetValue<bool>("ContentIntegration:PublishEnabled");
    private static ArticleOutcome NotFound() => ArticleOutcome.Error(404, "not_found");
    private static ArticleOutcome Conflict(string code) => ArticleOutcome.Error(409, code);
    private static ArticleOutcome Invalid(string code) => ArticleOutcome.Error(422, code);

    private int Author(string client) => config.GetValue<int>($"ContentIntegration:Authors:{client}");
    private Task<bool> IsAuthor(int id, CancellationToken ct) => store.Users.AnyAsync(u =>
        u.Id == id && u.IsActive && !u.IsDeleted &&
        (u.Role.RoleName == "ContentEditor" || u.Role.RoleName == "Admin" || u.Role.RoleName == "SuperAdmin"), ct);
    private Task<bool> IsAdmin(int id, CancellationToken ct) => store.Users.AnyAsync(u =>
        u.Id == id && u.IsActive && !u.IsDeleted &&
        (u.Role.RoleName == "Admin" || u.Role.RoleName == "SuperAdmin"), ct);
    private Task<ArticleIntegrationLink?> Owned(string client, int id, CancellationToken ct) =>
        store.Links.Include(x => x.Blog).SingleOrDefaultAsync(x => x.ClientId == client && x.BlogId == id, ct);
    private Task<ArticleIntegrationLink?> ByKey(string client, string key, CancellationToken ct) =>
        store.Links.Include(x => x.Blog).SingleOrDefaultAsync(x => x.ClientId == client &&
            (x.DraftKey == key || x.PublishKey == key), ct);
    private async Task<bool> Unchanged(ArticleIntegrationLink link, CancellationToken ct) =>
        !link.Blog.IsDeleted && Snapshot(link.Blog) == link.SnapshotHash &&
        !await store.BlogTags.AnyAsync(t => t.BlogId == link.BlogId && !t.IsDeleted, ct);
    private string? Url(Blog b) => ArticleApprovalAuthority.PublicUrl(config, b);
    private async Task<ArticleOutcome> Receipt(ArticleIntegrationLink link, CancellationToken ct)
    {
        var unchanged = await Unchanged(link, ct);
        var published = unchanged && link.Blog.IsActive && link.PublishedAt.HasValue;
        var status = !unchanged || link.Blog.IsActive != link.PublishedAt.HasValue ? "changed" :
            published ? "published" : "draft";
        return ArticleOutcome.Ok(new
        {
            id = link.BlogId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            protocol = Protocol, status, url = published ? Url(link.Blog) : null,
            client_id = link.ClientId, content_id = link.ExternalId, revision = link.Revision,
            intent_id = link.IntentId, content_hash = link.ContentHash,
            snapshot_hash = link.SnapshotHash,
            draft_version = link.ImportedBlogVersion?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            external_approval_id = link.ExternalApprovalId,
            draft_key = link.DraftKey, publish_key = link.PublishKey,
            approved_until = link.ApprovalExpiresAt, published_at = link.PublishedAt
        });
    }

    public async Task<ArticleOutcome> Handle(CreateArticleDraft request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!Identifier(request.ClientId) || !Key(request.Key, "draft-")) return Invalid("invalid_client_or_key");
        ArticleDraftInput input;
        try { input = NormalizeDraft(request.Input); }
        catch (ArgumentException) { return Invalid("invalid_article_contract_or_html"); }
        var requestHash = Digest(input);
        return await store.WriteAsync(async () =>
        {
            var prior = await ByKey(request.ClientId, request.Key, ct);
            if (prior is not null)
                return prior.DraftKey == request.Key && prior.RequestHash == requestHash
                    ? await Receipt(prior, ct) : Conflict("idempotency_key_reused");
            if (await store.Links.AnyAsync(x => x.ClientId == request.ClientId && x.ExternalId == input.ContentId &&
                x.Revision == input.Revision, ct)) return Conflict("revision_already_exists");
            var author = Author(request.ClientId);
            if (author <= 0 || !await IsAuthor(author, ct)) return ArticleOutcome.Error(403, "author_not_configured");
            var blog = ToBlog(input, author);
            if (await store.Blogs.AnyAsync(b => b.Slug == blog.Slug, ct)) return Conflict("slug_exists");
            var verdict = await quality.ValidateAsync(Quality(blog), ct);
            if (!verdict.IsValid) return new ArticleOutcome(422, new { error = "content_quality", errors = verdict.Errors });
            store.Add(blog);
            await store.SaveAsync(ct);
            var link = ArticleIntegrationLink.Create(request.ClientId, input.ContentId!, input.Revision,
                input.IntentId!, input.ContentHash!, Snapshot(blog), requestHash, request.Key, blog.Id, DateTime.UtcNow,
                ArticleApprovalAuthority.BlogVersion(blog));
            store.Add(link);
            await store.SaveAsync(ct);
            return new ArticleOutcome(201, (await Receipt(link, ct)).Payload);
        }, ct);
    }

    public Task<ArticleOutcome> Handle(ApproveArticleDraft request, CancellationToken ct)
    {
        if (!Publishing) return Task.FromResult(ArticleOutcome.Error(403, "publication_disabled"));
        return store.WriteAsync(async () =>
        {
            if (!await IsAdmin(request.AdminId, ct)) return ArticleOutcome.Error(403, "admin_required");
            var link = await store.Links.Include(x => x.Blog).SingleOrDefaultAsync(x => x.BlogId == request.BlogId, ct);
            if (link is null) return NotFound();
            if (request.Input.Approval is not null || ArticleApprovalAuthority.IsConfigured(config, link.ClientId))
                return ArticleOutcome.Error(403, "delegated_approval_required");
            if (!Matches(link, request.Input) || link.Blog.IsActive || link.PublishedAt.HasValue ||
                !await Unchanged(link, ct)) return Conflict("revision_changed");
            link.Approve(request.AdminId, DateTime.UtcNow, link.Blog.UpdatedAt);
            await store.SaveAsync(ct);
            return await Receipt(link, ct);
        }, ct);
    }

    public Task<ArticleOutcome> Handle(PublishArticleDraft request, CancellationToken ct)
    {
        if (!Publishing) return Task.FromResult(ArticleOutcome.Error(403, "publication_disabled"));
        if (!Identifier(request.ClientId) || !Key(request.Key, "publish-"))
            return Task.FromResult(Invalid("invalid_client_or_key"));
        return store.WriteAsync(async () =>
        {
            var link = await Owned(request.ClientId, request.BlogId, ct);
            if (link is null) return NotFound();
            if (!Matches(link, request.Input)) return Conflict("revision_changed");
            var prior = await ByKey(request.ClientId, request.Key, ct);
            if (prior is not null)
                return prior.Id == link.Id && prior.PublishKey == request.Key
                    ? await Receipt(link, ct) : Conflict("idempotency_key_reused");
            if (link.Blog.IsActive || link.PublishedAt.HasValue || !await Unchanged(link, ct))
                return Conflict("revision_changed");
            var delegated = ArticleApprovalAuthority.IsConfigured(config, request.ClientId);
            if (delegated)
            {
                if (!ArticleApprovalAuthority.Verify(config, link, request.Key, request.Input.Approval,
                    DateTime.UtcNow, out _)) return ArticleOutcome.Error(403, "invalid_signed_approval");
                if (await store.Links.AnyAsync(x => x.ClientId == request.ClientId &&
                    x.ExternalApprovalId == request.Input.Approval!.ApprovalId, ct))
                    return Conflict("approval_already_used");
            }
            else
            {
                if (request.Input.Approval is not null || !link.CanPublish(DateTime.UtcNow) ||
                    !await IsAdmin(link.ApprovedBy!.Value, ct))
                    return ArticleOutcome.Error(403, "approval_required");
                if (link.ApprovedBlogUpdatedAt != link.Blog.UpdatedAt)
                    return Conflict("approval_stale");
            }
            if (Author(request.ClientId) != link.Blog.AuthorId || !await IsAuthor(link.Blog.AuthorId, ct))
                return ArticleOutcome.Error(403, "author_not_configured");
            if (Url(link.Blog) is null) return ArticleOutcome.Error(503, "public_url_not_configured");
            var verdict = await quality.ValidateAsync(Quality(link.Blog, link.BlogId), ct);
            if (!verdict.IsValid) return new ArticleOutcome(422, new { error = "content_quality", errors = verdict.Errors });
            var now = DateTime.UtcNow;
            if (delegated)
            {
                if (!ArticleApprovalAuthority.Verify(config, link, request.Key, request.Input.Approval, now, out var digest))
                    return ArticleOutcome.Error(403, "invalid_signed_approval");
                var approval = request.Input.Approval!;
                link.PublishDelegated(request.Key, now, DateTimeOffset.FromUnixTimeSeconds(approval.ExpiresAt).UtcDateTime,
                    approval.ApprovalId!, approval.ApproverId!, approval.KeyId!, approval.PolicyRevision, digest);
            }
            else
            {
                if (!link.CanPublish(now)) return ArticleOutcome.Error(403, "approval_expired");
                link.Publish(request.Key, now);
            }
            link.Blog.SetActive(true, 0);
            await store.SaveAsync(ct);
            return await Receipt(link, ct);
        }, ct);
    }

    public async Task<ArticleOutcome> Handle(GetArticleIntegrationHealth request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        // Confirm that the ledger exists and is queryable. No write verification is implied.
        _ = await store.Links.AsNoTracking().AnyAsync(ct);
        var author = Author(request.ClientId);
        return ArticleOutcome.Ok(new
        {
            ok = true, protocol = Protocol, site_label = "Luca", scopes = request.Scopes,
            draft_configured = author > 0 && await IsAuthor(author, ct),
            publish_enabled = Publishing,
            approval_mode = ArticleApprovalAuthority.IsConfigured(config, request.ClientId) ? "signed_v1" : "site_admin",
            approval_key_id = ArticleApprovalAuthority.KeyId(config, request.ClientId), media_supported = false
        });
    }

    public async Task<ArticleOutcome> Handle(PreviewArticleDraft request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!await IsAdmin(request.AdminId, ct)) return ArticleOutcome.Error(403, "admin_required");
        var link = await store.Links.AsNoTracking().Include(x => x.Blog)
            .SingleOrDefaultAsync(x => x.BlogId == request.BlogId, ct);
        if (link is null) return NotFound();
        var b = link.Blog;
        return ArticleOutcome.Ok(new
        {
            receipt = (await Receipt(link, ct)).Payload,
            current_snapshot_hash = Snapshot(b), slug = b.Slug, author_id = b.AuthorId,
            translations = new ArticleTranslations(
                new ArticleLocalized(b.TitleFa, b.IntroFa, b.ContentFa, b.ConclusionFa,
                    b.ExcerptFa, b.MetaDescriptionFa, b.MetaKeywordsFa),
                new ArticleLocalized(b.TitleEn, b.IntroEn, b.ContentEn, b.ConclusionEn,
                    b.ExcerptEn, b.MetaDescriptionEn, b.MetaKeywordsEn))
        });
    }

    public async Task<ArticleOutcome> Handle(GetOwnedArticleStatus request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!Identifier(request.ClientId) || request.BlogId <= 0) return Invalid("invalid_client_or_article");
        var link = await store.Links.AsNoTracking().Include(x => x.Blog)
            .SingleOrDefaultAsync(x => x.ClientId == request.ClientId && x.BlogId == request.BlogId, ct);
        return link is null ? NotFound() : await Receipt(link, ct);
    }

    public async Task<ArticleOutcome> Handle(GetArticleOperation request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!Identifier(request.ClientId) || !(Key(request.Key, "draft-") || Key(request.Key, "publish-")))
            return Invalid("invalid_client_or_key");
        var link = await ByKey(request.ClientId, request.Key, ct);
        return link is null ? NotFound() : await Receipt(link, ct);
    }
}
