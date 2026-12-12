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
    IRequestHandler<GetOwnedArticleStatus, ArticleOutcome>, IRequestHandler<DiscoverOwnedArticles, ArticleOutcome>,
    IRequestHandler<GetOwnedArticleDetails, ArticleOutcome>, IRequestHandler<CreateOwnedArticleRevision, ArticleOutcome>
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
    private static string Status(ArticleIntegrationLink link, bool unchanged) =>
        !unchanged || link.Blog.IsActive != link.PublishedAt.HasValue ? "changed" :
        link.Blog.IsActive ? "published" : "draft";

    private async Task<ArticleOutcome> Receipt(ArticleIntegrationLink link, CancellationToken ct) =>
        BuildReceipt(link, await Unchanged(link, ct));

    private ArticleOutcome BuildReceipt(ArticleIntegrationLink link, bool unchanged)
    {
        var status = Status(link, unchanged);
        var published = status == "published";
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

    private IQueryable<ArticleIntegrationLink> Series(string client, string externalId) =>
        store.Links.Where(x => x.ClientId == client && x.ExternalId == externalId);

    private async Task<bool> LifecycleBlocked(ArticleIntegrationLink link, CancellationToken ct) =>
        Key(link.DraftKey, RevisionKeyPrefix) ||
        await Series(link.ClientId, link.ExternalId).AnyAsync(x => x.Revision > link.Revision &&
            x.DraftKey.StartsWith(RevisionKeyPrefix), ct);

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
            var series = Series(request.ClientId, input.ContentId!);
            if (await series.AnyAsync(x => x.Revision == input.Revision, ct)) return Conflict("revision_already_exists");
            // Preserve ordinary v1 clients and existing idempotent replays. Once a series
            // enters managed revision mode, disabling the opt-in must not reopen this bypass.
            if (await series.AnyAsync(x => x.DraftKey.StartsWith(RevisionKeyPrefix), ct) ||
                (ArticleApprovalAuthority.RevisionManagementEnabled(config, request.ClientId) && await series.AnyAsync(ct)))
                return Conflict("managed_revision_required");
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

    public async Task<ArticleOutcome> Handle(CreateOwnedArticleRevision request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!Identifier(request.ClientId) || !Key(request.Key, RevisionKeyPrefix) ||
            request.BaseArticleId <= 0 || request.BaseRevision <= 0 || request.BaseRevision == int.MaxValue ||
            !Hash(request.BaseSnapshotHash) || request.Input is null)
            return Invalid("invalid_revision_contract");
        if (!ArticleApprovalAuthority.RevisionManagementEnabled(config, request.ClientId))
            return ArticleOutcome.Error(403, "revision_management_disabled");

        ArticleDraftInput input;
        try { input = NormalizeDraft(request.Input); }
        catch (ArgumentException) { return Invalid("invalid_article_contract_or_html"); }
        if (input.Revision != request.BaseRevision + 1) return Invalid("invalid_revision_sequence");
        var requestHash = Digest(new { request.BaseArticleId, request.BaseRevision, request.BaseSnapshotHash, input });

        return await store.WriteAsync(async () =>
        {
            var prior = await ByKey(request.ClientId, request.Key, ct);
            if (prior is not null)
                return prior.DraftKey == request.Key && prior.RequestHash == requestHash
                    ? await Receipt(prior, ct) : Conflict("idempotency_key_reused");

            var baseQuery = store.Links.AsNoTracking().Where(x => x.ClientId == request.ClientId &&
                x.BlogId == request.BaseArticleId);
            var source = await BoundedBodies(baseQuery).Include(x => x.Blog).SingleOrDefaultAsync(ct);
            if (source is null)
                return await baseQuery.AnyAsync(ct) ? Conflict("base_revision_changed") : NotFound();
            if (source.Revision != request.BaseRevision || source.SnapshotHash != request.BaseSnapshotHash ||
                source.ExternalId != input.ContentId || Status(source, await Unchanged(source, ct)) == "changed" ||
                (!source.PublishedAt.HasValue && source.ImportedBlogVersion != ArticleApprovalAuthority.BlogVersion(source.Blog)))
                return Conflict("base_revision_changed");
            var series = Series(request.ClientId, source.ExternalId);
            if (await series.AnyAsync(x => x.Revision > source.Revision, ct))
                return Conflict("base_revision_not_latest");
            if (await series.AnyAsync(x => x.IntentId == input.IntentId, ct))
                return Conflict("revision_intent_reused");

            var author = Author(request.ClientId);
            if (author <= 0 || author != source.Blog.AuthorId || !await IsAuthor(author, ct))
                return ArticleOutcome.Error(403, "author_not_configured");
            // The one-Blog-per-revision model has a unique slug. Do not edit the live
            // Blog, transfer an approval, or change its public URL in this increment.
            var blog = ToBlog(input, author);
            if (await store.Blogs.AnyAsync(b => b.Slug == blog.Slug, ct)) return Conflict("slug_exists");
            var verdict = await quality.ValidateAsync(Quality(blog), ct);
            if (!verdict.IsValid) return new ArticleOutcome(422, new { error = "content_quality", errors = verdict.Errors });
            if (!Enabled || !ArticleApprovalAuthority.RevisionManagementEnabled(config, request.ClientId))
                return ArticleOutcome.Error(403, "revision_management_disabled");
            store.Add(blog);
            await store.SaveAsync(ct);
            var link = ArticleIntegrationLink.Create(request.ClientId, source.ExternalId, input.Revision,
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
            if (await LifecycleBlocked(link, ct)) return Conflict("revision_lifecycle_required");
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
            if (await LifecycleBlocked(link, ct)) return Conflict("revision_lifecycle_required");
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

    // Do not load an unbounded legacy text column merely to calculate discovery status.
    // Imported bodies were limited to 60,000 UTF-16 code units; a SQL character
    // length above that cannot match a valid imported snapshot.
    private static IQueryable<ArticleIntegrationLink> BoundedBodies(IQueryable<ArticleIntegrationLink> query) =>
        query.Where(x => x.Blog.ContentFa.Length <= OwnedArticleDiscovery.MaxBodyLength &&
            (x.Blog.ContentEn == null || x.Blog.ContentEn.Length <= OwnedArticleDiscovery.MaxBodyLength));

    public async Task<ArticleOutcome> Handle(DiscoverOwnedArticles request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!Identifier(request.ClientId) ||
            !OwnedArticleDiscovery.ValidPage(request.Status, request.AfterArticleId, request.PageSize) ||
            (request.Query is not null && !OwnedArticleDiscovery.ValidQuery(request.Query)))
            return Invalid("invalid_discovery_query");

        var size = request.PageSize ?? OwnedArticleDiscovery.DefaultPageSize;
        var owned = store.Links.AsNoTracking().Where(x => x.ClientId == request.ClientId);
        var query = owned.Where(x => x.BlogId > (request.AfterArticleId ?? 0));
        if (request.Query is not null)
        {
            // Literal substring only; EF parameterizes Contains, not caller-supplied LIKE patterns.
            var term = request.Query.Trim().ToUpperInvariant();
            query = query.Where(x => x.ExternalId.ToUpper().Contains(term) || (!x.Blog.IsDeleted &&
                (x.Blog.Slug.ToUpper().Contains(term) || x.Blog.TitleFa.ToUpper().Contains(term) ||
                    (x.Blog.TitleEn != null && x.Blog.TitleEn.ToUpper().Contains(term)))));
        }
        // Filter exact snapshot status after a bounded scan. Empty filtered pages can
        // still have a continuation; the cursor is the last scanned, not last matched ID.
        var candidates = await query.OrderBy(x => x.BlogId).Select(x => new
        {
            x.BlogId, x.ExternalId, x.Revision, x.CreatedAt,
            deleted = x.Blog.IsDeleted, slug = x.Blog.Slug,
            titleFa = x.Blog.TitleFa, titleEn = x.Blog.TitleEn
        }).Take(size + 1).ToListAsync(ct);
        var page = candidates.Take(size).ToArray();
        if (page.Length == 0)
            return ArticleOutcome.Ok(new { items = Array.Empty<object>(), page_size = size, scanned = 0,
                has_more = false, next_after_article_id = (int?)null });
        var ids = page.Select(x => x.BlogId).ToArray();
        var links = await BoundedBodies(owned.Where(x => ids.Contains(x.BlogId) && !x.Blog.IsDeleted))
            .Include(x => x.Blog).ToDictionaryAsync(x => x.BlogId, ct);
        var tagged = (await store.BlogTags.AsNoTracking()
            .Where(x => ids.Contains(x.BlogId) && !x.IsDeleted)
            .Select(x => x.BlogId).Distinct().ToListAsync(ct)).ToHashSet();
        var items = new List<object>(size);
        foreach (var row in page)
        {
            var status = "changed";
            if (links.TryGetValue(row.BlogId, out var link))
                status = Status(link, !link.Blog.IsDeleted && !tagged.Contains(row.BlogId) &&
                    Snapshot(link.Blog) == link.SnapshotHash);
            if (request.Status is not (null or "all") && request.Status != status) continue;
            items.Add(new
            {
                article_id = row.BlogId, content_id = row.ExternalId, revision = row.Revision, status,
                slug = row.deleted ? null : row.slug,
                title_fa = row.deleted ? null : row.titleFa, title_en = row.deleted ? null : row.titleEn,
                created_at = row.CreatedAt
            });
        }
        var hasMore = candidates.Count > size;
        return ArticleOutcome.Ok(new
        {
            items, page_size = size, scanned = page.Length, has_more = hasMore,
            next_after_article_id = hasMore ? (int?)page[^1].BlogId : null
        });
    }

    public async Task<ArticleOutcome> Handle(GetOwnedArticleDetails request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!Identifier(request.ClientId) || request.BlogId <= 0 || !OwnedArticleDiscovery.ValidLocale(request.Locale))
            return Invalid("invalid_client_article_or_locale");
        var owned = store.Links.AsNoTracking().Where(x => x.ClientId == request.ClientId && x.BlogId == request.BlogId);
        var link = await BoundedBodies(owned).Include(x => x.Blog).SingleOrDefaultAsync(ct);
        if (link is null)
            return await owned.AnyAsync(ct) ? Invalid("article_content_limit") : NotFound();

        var unchanged = await Unchanged(link, ct);
        var b = link.Blog;
        var locale = request.Locale ?? "fa";
        // Return only the exact imported snapshot, not mutable human-edited or deleted content.
        // Status may be changed after an unpublish even when the imported text remains identical.
        ArticleLocalized? content = null;
        if (unchanged)
            content = locale == "fa" ?
                new(b.TitleFa, b.IntroFa, b.ContentFa, b.ConclusionFa, b.ExcerptFa, b.MetaDescriptionFa, b.MetaKeywordsFa) :
                string.IsNullOrEmpty(b.TitleEn) ? null :
                new(b.TitleEn, b.IntroEn, b.ContentEn, b.ConclusionEn, b.ExcerptEn, b.MetaDescriptionEn, b.MetaKeywordsEn);
        if (content is not null && ((content.Title?.Length ?? 0) > 200 ||
            (content.Intro?.Length ?? 0) > 1000 || (content.Body?.Length ?? 0) > OwnedArticleDiscovery.MaxBodyLength ||
            (content.Conclusion?.Length ?? 0) > 2000 || (content.Excerpt?.Length ?? 0) > 160 ||
            (content.MetaDescription?.Length ?? 0) > 160 || (content.MetaKeywords?.Length ?? 0) > 250))
            return Invalid("article_content_limit");
        return ArticleOutcome.Ok(new
        {
            receipt = BuildReceipt(link, unchanged).Payload,
            locale, content_available = content is not null,
            content_reason = content is not null ? null : unchanged ? "locale_unavailable" : "snapshot_changed",
            slug = unchanged ? b.Slug : null,
            content
        });
    }

    public async Task<ArticleOutcome> Handle(GetArticleOperation request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!Identifier(request.ClientId) || !OperationKey(request.Key))
            return Invalid("invalid_client_or_key");
        var link = await ByKey(request.ClientId, request.Key, ct);
        return link is null ? NotFound() : await Receipt(link, ct);
    }
}
