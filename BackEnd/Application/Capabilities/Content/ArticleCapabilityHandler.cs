using Application.Common.IndexNow;
using Application.Common.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using OnlineShop.Domain.Entities;
using static Application.Capabilities.Content.ArticleValidation;

namespace Application.Capabilities.Content;

public sealed class ArticleCapabilityHandler(IArticleIntegrationStore store, IBlogContentQualityService quality, IConfiguration config,
    IArticleMediaCodec? mediaCodec = null, IIndexNowNotifier? indexNow = null) :
    IRequestHandler<CreateArticleDraft, ArticleOutcome>, IRequestHandler<PublishArticleDraft, ArticleOutcome>,
    IRequestHandler<ApproveArticleDraft, ArticleOutcome>, IRequestHandler<GetArticleOperation, ArticleOutcome>,
    IRequestHandler<GetArticleIntegrationHealth, ArticleOutcome>, IRequestHandler<PreviewArticleDraft, ArticleOutcome>,
    IRequestHandler<GetOwnedArticleStatus, ArticleOutcome>, IRequestHandler<DiscoverOwnedArticles, ArticleOutcome>,
    IRequestHandler<GetOwnedArticleDetails, ArticleOutcome>, IRequestHandler<CreateOwnedArticleRevision, ArticleOutcome>,
    IRequestHandler<PreviewOwnedArticlePublication, ArticleOutcome>, IRequestHandler<PublishOwnedArticleRevision, ArticleOutcome>,
    IRequestHandler<ListAllowedArticleTags, ArticleOutcome>, IRequestHandler<GetOwnedArticleAssets, ArticleOutcome>,
    IRequestHandler<GetPublicArticleThumbnail, byte[]?>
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
    private IQueryable<ArticleTagSnapshot> TagsFor(int id) => store.BlogTags.AsNoTracking()
        .Where(x => x.BlogId == id && !x.IsDeleted).OrderBy(x => x.TagId)
        .Select(x => new ArticleTagSnapshot(x.TagId, x.Tag.Name, x.Tag.Slug, x.Tag.IsActive, x.Tag.IsDeleted, x.IsActive));
    private Task<List<ArticleTagSnapshot>> ReadTags(int id, CancellationToken ct) =>
        TagsFor(id).Take(ArticleAssetLimits.MaxTags + 1).ToListAsync(ct);
    private static bool ValidTagSnapshot(IReadOnlyCollection<ArticleTagSnapshot> tags) =>
        tags.Count <= ArticleAssetLimits.MaxTags && tags.All(t => t.IsActive && !t.IsDeleted && t.LinkActive);

    private int[] AllowedTagIds(string client) => config.GetSection($"ContentIntegration:AllowedArticleTagIds:{client}")
        .GetChildren().Where(x => bool.TryParse(x.Value, out var enabled) && enabled)
        .Select(x => int.TryParse(x.Key, out var id) ? id : 0).Where(x => x > 0).Distinct()
        .Take(ArticleAssetLimits.MaxAllowedTags + 1).Order().ToArray();
    private async Task<List<ArticleTagSnapshot>?> ResolveTags(string client, int[] ids, CancellationToken ct)
    {
        var allowed = AllowedTagIds(client);
        if (allowed.Length > ArticleAssetLimits.MaxAllowedTags || ids.Any(id => !allowed.Contains(id))) return null;
        if (ids.Length == 0) return [];
        var tags = await store.Tags.AsNoTracking().Where(x => ids.Contains(x.Id) && x.IsActive && !x.IsDeleted)
            .OrderBy(x => x.Id).Select(x => new ArticleTagSnapshot(x.Id, x.Name, x.Slug, x.IsActive, x.IsDeleted, true))
            .ToListAsync(ct);
        return tags.Count == ids.Length ? tags : null;
    }
    private async Task<bool> AssetsMatch(ArticleIntegrationLink link, CancellationToken ct)
    {
        if (link.AssetTagHash is null)
            return link.AssetMediaHash is null &&
                !await store.BlogTags.AnyAsync(t => t.BlogId == link.BlogId && !t.IsDeleted, ct);
        var tags = await ReadTags(link.BlogId, ct);
        if (!ValidTagSnapshot(tags) || Digest(tags) != link.AssetTagHash) return false;
        var media = store.Media.AsNoTracking().Where(x => x.BlogId == link.BlogId);
        if (link.AssetMediaHash is null)
            return string.IsNullOrEmpty(link.Blog.ThumbnailFile) && !await media.AnyAsync(ct);
        if (link.Blog.ThumbnailFile != ArticleAssetLimits.Path(link.BlogId, link.AssetMediaHash)) return false;
        var bytes = await media.Where(x => x.Sha256 == link.AssetMediaHash &&
            x.Bytes.Length <= ArticleAssetLimits.MaxImageBytes).Select(x => x.Bytes).SingleOrDefaultAsync(ct);
        return bytes is { Length: > 0 and <= ArticleAssetLimits.MaxImageBytes } && MediaHash(bytes) == link.AssetMediaHash;
    }
    private async Task<bool> Unchanged(ArticleIntegrationLink link, CancellationToken ct) =>
        !link.Blog.IsDeleted && SnapshotMatches(link) && await AssetsMatch(link, ct);
    private string? Url(Blog b) => ArticleApprovalAuthority.PublicUrl(config, b);
    private static string Status(ArticleIntegrationLink link, bool unchanged) =>
        !unchanged || link.SupersededByArticleId.HasValue || link.Blog.IsActive != link.PublishedAt.HasValue ? "changed" :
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
        var assets = request.Assets;
        if (assets is not null && !ArticleApprovalAuthority.AssetsEnabled(config, request.ClientId))
            return ArticleOutcome.Error(403, "article_assets_disabled");
        if (assets is not null && !ArticleAssetLimits.Valid(assets)) return Invalid("invalid_article_assets");
        var tagIds = assets?.TagIds?.Order().ToArray();
        byte[]? raw = null;
        if (assets?.ThumbnailBase64 is { } encoded)
        {
            try { raw = Convert.FromBase64String(encoded); }
            catch (FormatException) { return Invalid("invalid_thumbnail"); }
            if (raw.Length is 0 or > ArticleAssetLimits.MaxImageBytes || Convert.ToBase64String(raw) != encoded)
                return Invalid("invalid_thumbnail");
        }
        // Keep the existing request hash for revision-only clients and replays.
        var requestHash = assets is null
            ? Digest(new { request.BaseArticleId, request.BaseRevision, request.BaseSnapshotHash, input })
            : Digest(new { request.BaseArticleId, request.BaseRevision, request.BaseSnapshotHash, input,
                tag_ids = tagIds, thumbnail_input_hash = raw is null ? null : MediaHash(raw) });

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
            if (source.AssetTagHash is not null && assets is null)
                return Conflict("explicit_article_assets_required");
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
            List<ArticleTagSnapshot>? tags = null;
            PreparedArticleThumbnail? thumbnail = null;
            if (assets is not null)
            {
                tags = await ResolveTags(request.ClientId, tagIds!, ct);
                if (tags is null) return ArticleOutcome.Error(403, "article_tag_not_allowed");
                if (raw is not null)
                {
                    if (mediaCodec is null) return ArticleOutcome.Error(503, "article_media_unavailable");
                    if (await store.Links.CountAsync(x => x.ClientId == request.ClientId && x.AssetMediaHash != null, ct)
                        >= ArticleAssetLimits.MaxImagesPerClient) return Conflict("article_media_quota");
                    thumbnail = await mediaCodec.PrepareAsync(raw, ct);
                    if (thumbnail is null || thumbnail.Bytes.Length is 0 or > ArticleAssetLimits.MaxImageBytes ||
                        thumbnail.Width is <= 0 or > ArticleAssetLimits.MaxDimension ||
                        thumbnail.Height is <= 0 or > ArticleAssetLimits.MaxDimension ||
                        (long)thumbnail.Width * thumbnail.Height > ArticleAssetLimits.MaxPixels)
                        return Invalid("invalid_thumbnail");
                }
            }
            if (!Enabled || !ArticleApprovalAuthority.RevisionManagementEnabled(config, request.ClientId))
                return ArticleOutcome.Error(403, "revision_management_disabled");
            if (assets is not null && (!ArticleApprovalAuthority.AssetsEnabled(config, request.ClientId) ||
                tagIds!.Any(id => !AllowedTagIds(request.ClientId).Contains(id))))
                return ArticleOutcome.Error(403, "article_assets_disabled");
            store.Add(blog);
            await store.SaveAsync(ct);
            var tagHash = tags is null ? null : Digest(tags);
            var mediaHash = thumbnail is null ? null : MediaHash(thumbnail.Bytes);
            if (thumbnail is not null)
            {
                blog.UpdateFile(0, ArticleAssetLimits.Path(blog.Id, mediaHash!));
                store.Add(ArticleIntegrationMedia.Create(blog.Id, mediaHash!, thumbnail.Bytes, thumbnail.Width, thumbnail.Height));
            }
            if (tags is not null)
                foreach (var tag in tags) store.Add(BlogTag.Create(blog.Id, tag.Id, 0));
            var link = ArticleIntegrationLink.Create(request.ClientId, source.ExternalId, input.Revision,
                input.IntentId!, input.ContentHash!, tagHash is null ? Snapshot(blog) : AssetSnapshot(blog, tagHash, mediaHash),
                requestHash, request.Key, blog.Id, DateTime.UtcNow, ArticleApprovalAuthority.BlogVersion(blog));
            if (tagHash is not null) link.RecordAssets(tagHash, mediaHash);
            store.Add(link);
            await store.SaveAsync(ct);
            return new ArticleOutcome(201, (await Receipt(link, ct)).Payload);
        }, ct);
    }

    private sealed record LifecyclePlan(ArticleIntegrationLink Target, ArticleIntegrationLink? Live, string Destination);
    private async Task<(ArticleOutcome? Error, LifecyclePlan? Plan)> PlanPublication(string client, int id, bool tracked, CancellationToken ct)
    {
        if (!Publishing || !ArticleApprovalAuthority.LifecycleEnabled(config, client))
            return (ArticleOutcome.Error(403, "revision_lifecycle_disabled"), null);
        var owned = store.Links.Where(x => x.ClientId == client && x.BlogId == id);
        if (!tracked) owned = owned.AsNoTracking();
        var target = await BoundedBodies(owned).Include(x => x.Blog).SingleOrDefaultAsync(ct);
        if (target is null)
            return (await owned.AnyAsync(ct) ? Conflict("revision_changed") : NotFound(), null);
        if (!Key(target.DraftKey, RevisionKeyPrefix) || target.PublishedAt.HasValue || target.Blog.IsActive ||
            target.SupersededByArticleId.HasValue || !await Unchanged(target, ct) ||
            target.ImportedBlogVersion != ArticleApprovalAuthority.BlogVersion(target.Blog))
            return (Conflict("revision_changed"), null);
        if (target.AssetTagHash is not null)
        {
            if (!ArticleApprovalAuthority.AssetsEnabled(config, client))
                return (ArticleOutcome.Error(403, "article_assets_disabled"), null);
            var tags = await ReadTags(target.BlogId, ct);
            if (await ResolveTags(client, tags.Select(t => t.Id).ToArray(), ct) is null)
                return (ArticleOutcome.Error(403, "article_tag_not_allowed"), null);
        }
        var series = Series(client, target.ExternalId);
        if (await series.AnyAsync(x => x.Revision > target.Revision, ct))
            return (Conflict("revision_not_latest"), null);
        var activeIds = await series.Where(x => x.Blog.IsActive).Select(x => x.BlogId).Take(2).ToListAsync(ct);
        if (activeIds.Count > 1) return (Conflict("multiple_live_revisions"), null);
        ArticleIntegrationLink? live = null;
        if (activeIds.Count == 1)
        {
            var active = series.Where(x => x.BlogId == activeIds[0]);
            if (!tracked) active = active.AsNoTracking();
            live = await BoundedBodies(active).Include(x => x.Blog).SingleOrDefaultAsync(ct);
            if (live is null || live.Revision >= target.Revision || Status(live, await Unchanged(live, ct)) != "published")
                return (Conflict("live_revision_changed"), null);
        }
        else if (await series.AnyAsync(x => x.PublishedAt.HasValue, ct))
            return (Conflict("previously_unpublished_requires_review"), null);
        var author = Author(client);
        if (author <= 0 || target.Blog.AuthorId != author ||
            (live is not null && live.Blog.AuthorId != author) || !await IsAuthor(author, ct))
            return (ArticleOutcome.Error(403, "author_not_configured"), null);
        var destination = Url(live?.Blog ?? target.Blog);
        return destination is null ? (ArticleOutcome.Error(503, "public_url_not_configured"), null) :
            (null, new LifecyclePlan(target, live, destination));
    }

    private static string LiveVersion(ArticleIntegrationLink link) =>
        ArticleApprovalAuthority.BlogVersion(link.Blog).ToString(System.Globalization.CultureInfo.InvariantCulture);

    public async Task<ArticleOutcome> Handle(PreviewOwnedArticlePublication request, CancellationToken ct)
    {
        if (!Identifier(request.ClientId) || request.BlogId <= 0) return Invalid("invalid_lifecycle_input");
        var (error, plan) = await PlanPublication(request.ClientId, request.BlogId, false, ct);
        if (error is not null) return error;
        var target = plan!.Target;
        var live = plan.Live;
        return ArticleOutcome.Ok(new
        {
            receipt = (await Receipt(target, ct)).Payload,
            destination = plan.Destination, replaced_article_id = live?.BlogId,
            live_revision = live?.Revision, live_snapshot_hash = live?.SnapshotHash,
            live_version = live is null ? null : LiveVersion(live),
            approval_protocol = ArticleApprovalAuthority.LifecycleApprovalProtocol
        });
    }

    public async Task<ArticleOutcome> Handle(PublishOwnedArticleRevision request, CancellationToken ct)
    {
        if (!Publishing || !ArticleApprovalAuthority.LifecycleEnabled(config, request.ClientId))
            return ArticleOutcome.Error(403, "revision_lifecycle_disabled");
        if (!Identifier(request.ClientId) || !Key(request.Key, LifecycleKeyPrefix) || request.BlogId <= 0 ||
            request.Input is null || request.Input.ClientId != request.ClientId ||
            (request.ReplacedArticleId.HasValue
                ? request.ReplacedArticleId <= 0 || !Hash(request.LiveSnapshotHash) ||
                    request.LiveVersion is null || request.LiveVersion.Length > 20 ||
                    !long.TryParse(request.LiveVersion, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out _)
                : request.LiveSnapshotHash is not null || request.LiveVersion is not null))
            return Invalid("invalid_lifecycle_input");
        if (request.Input.Approval is null)
            return ArticleOutcome.Error(403, "signed_approval_required");
        var requestHash = Digest(request);
        var outcome = await store.WriteAsync(async () =>
        {
            var prior = await ByKey(request.ClientId, request.Key, ct);
            if (prior is not null)
                return prior.BlogId == request.BlogId && prior.PublishKey == request.Key &&
                    prior.LifecycleRequestHash == requestHash
                    ? await Receipt(prior, ct) : Conflict("idempotency_key_reused");
            var (error, plan) = await PlanPublication(request.ClientId, request.BlogId, true, ct);
            if (error is not null) return error;
            var target = plan!.Target;
            var live = plan.Live;
            if (!Matches(target, request.Input) || request.ReplacedArticleId != live?.BlogId ||
                request.LiveSnapshotHash != live?.SnapshotHash ||
                request.LiveVersion != (live is null ? null : LiveVersion(live)))
                return Conflict("publication_plan_changed");
            if (!ArticleApprovalAuthority.VerifyLifecycle(config, target, request.Key, request.Input.Approval,
                DateTime.UtcNow, plan.Destination, live, out _))
                return ArticleOutcome.Error(403, "invalid_signed_approval");
            if (await store.Links.AnyAsync(x => x.ClientId == request.ClientId &&
                x.ExternalApprovalId == request.Input.Approval.ApprovalId, ct))
                return Conflict("approval_already_used");
            var verdict = await quality.ValidateAsync(Quality(target.Blog, target.BlogId), ct);
            if (!verdict.IsValid) return new ArticleOutcome(422, new { error = "content_quality", errors = verdict.Errors });
            var archiveSlug = live is null ? null : "retired-" + Guid.NewGuid().ToString("N");
            if (archiveSlug is not null && await store.Blogs.AnyAsync(x => x.Slug == archiveSlug, ct))
                return Conflict("archive_slug_conflict");
            var now = DateTime.UtcNow;
            if (target.AssetTagHash is not null)
            {
                if (!ArticleApprovalAuthority.AssetsEnabled(config, request.ClientId))
                    return ArticleOutcome.Error(403, "article_assets_disabled");
                var tags = await ReadTags(target.BlogId, ct);
                if (await ResolveTags(request.ClientId, tags.Select(t => t.Id).ToArray(), ct) is null)
                    return ArticleOutcome.Error(403, "article_tag_not_allowed");
            }
            if (!Publishing || !ArticleApprovalAuthority.VerifyLifecycle(config, target, request.Key, request.Input.Approval,
                now, plan.Destination, live, out var digest))
                return ArticleOutcome.Error(403, "invalid_signed_approval");

            var publicSlug = live?.Blog.Slug;
            target.RecordReplacement(live?.BlogId, requestHash, publicSlug);
            var approval = request.Input.Approval;
            target.PublishDelegated(request.Key, now, DateTimeOffset.FromUnixTimeSeconds(approval.ExpiresAt).UtcDateTime,
                approval.ApprovalId!, approval.ApproverId!, approval.KeyId!, approval.PolicyRevision, digest);
            if (live is not null)
            {
                // Unique slug constraint: release the old slug first, then assign it
                // to the successor. Both saves are inside the same serializable transaction.
                live.RecordSupersession(target.BlogId, archiveSlug!);
                live.Blog.Update(0, slug: archiveSlug);
                live.Blog.SetActive(false, 0);
                await store.SaveAsync(ct);
                target.Blog.Update(0, slug: publicSlug);
            }
            target.Blog.SetActive(true, 0);
            await store.SaveAsync(ct);
            return await Receipt(target, ct);
        }, ct);
        await NotifyPublishedArticleAsync(request.BlogId, outcome, ct);
        return outcome;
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

    public async Task<ArticleOutcome> Handle(PublishArticleDraft request, CancellationToken ct)
    {
        if (!Publishing) return ArticleOutcome.Error(403, "publication_disabled");
        if (!Identifier(request.ClientId) || !Key(request.Key, "publish-"))
            return Invalid("invalid_client_or_key");
        var outcome = await store.WriteAsync(async () =>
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
        await NotifyPublishedArticleAsync(request.BlogId, outcome, ct);
        return outcome;
    }

    private async Task NotifyPublishedArticleAsync(int blogId, ArticleOutcome outcome, CancellationToken ct)
    {
        if (indexNow is null || outcome.StatusCode is < 200 or >= 300)
            return;

        var blog = await store.Blogs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == blogId, ct);
        if (blog is null || !blog.IsActive || blog.IsDeleted)
            return;

        await IndexNowPaths.NotifyAsync(indexNow, ct, IndexNowPaths.Blog(blog.Slug));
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
                status = Status(link, !link.Blog.IsDeleted && SnapshotMatches(link) &&
                    (link.AssetTagHash is null ? !tagged.Contains(row.BlogId) && link.AssetMediaHash is null :
                        await AssetsMatch(link, ct)));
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

    public async Task<ArticleOutcome> Handle(ListAllowedArticleTags request, CancellationToken ct)
    {
        if (!Enabled || !ArticleApprovalAuthority.AssetsEnabled(config, request.ClientId))
            return ArticleOutcome.Error(403, "article_assets_disabled");
        if (!Identifier(request.ClientId)) return Invalid("invalid_client");
        var allowed = AllowedTagIds(request.ClientId);
        if (allowed.Length > ArticleAssetLimits.MaxAllowedTags) return Invalid("article_tag_configuration_limit");
        var tags = allowed.Length == 0 ? new List<ArticleTagSnapshot>() :
            await store.Tags.AsNoTracking().Where(x => allowed.Contains(x.Id) && x.IsActive && !x.IsDeleted)
                .OrderBy(x => x.Id).Select(x => new ArticleTagSnapshot(x.Id, x.Name, x.Slug, x.IsActive, x.IsDeleted, true))
                .ToListAsync(ct);
        return ArticleOutcome.Ok(new { tags = tags.Select(t => new { tag_id = t.Id, t.Name, t.Slug }), max_tags = ArticleAssetLimits.MaxTags });
    }

    public async Task<ArticleOutcome> Handle(GetOwnedArticleAssets request, CancellationToken ct)
    {
        if (!Enabled || !ArticleApprovalAuthority.AssetsEnabled(config, request.ClientId))
            return ArticleOutcome.Error(403, "article_assets_disabled");
        if (!Identifier(request.ClientId) || request.BlogId <= 0) return Invalid("invalid_client_or_article");
        var owned = store.Links.AsNoTracking().Where(x => x.ClientId == request.ClientId && x.BlogId == request.BlogId);
        var link = await BoundedBodies(owned).Include(x => x.Blog).SingleOrDefaultAsync(ct);
        if (link is null) return await owned.AnyAsync(ct) ? Conflict("revision_changed") : NotFound();
        if (!await Unchanged(link, ct)) return Conflict("revision_changed");
        var tags = await ReadTags(link.BlogId, ct);
        var media = await store.Media.AsNoTracking().Where(x => x.BlogId == link.BlogId)
            .Select(x => new { x.Sha256, x.Width, x.Height }).SingleOrDefaultAsync(ct);
        string? thumbnailBase64 = null;
        if (request.IncludeThumbnail && media is not null)
        {
            var bytes = await store.Media.AsNoTracking().Where(x => x.BlogId == link.BlogId)
                .Select(x => x.Bytes).SingleAsync(ct);
            if (bytes.Length is 0 or > ArticleAssetLimits.MaxImageBytes || MediaHash(bytes) != media.Sha256)
                return Conflict("revision_changed");
            thumbnailBase64 = Convert.ToBase64String(bytes);
        }
        return ArticleOutcome.Ok(new { article_id = link.BlogId, tags = tags.Select(t => new { tag_id = t.Id, t.Name, t.Slug }),
            thumbnail = media is null ? null : new { sha256 = media.Sha256, width = media.Width, height = media.Height,
                content_type = "image/webp", data_base64 = thumbnailBase64,
                public_path = Status(link, true) == "published" ? link.Blog.ThumbnailFile : null } });
    }

    public async Task<byte[]?> Handle(GetPublicArticleThumbnail request, CancellationToken ct)
    {
        // Public delivery is visibility-gated independently of the workload opt-in.
        // No caller-supplied path, no static files, and no anonymous draft access.
        if (request.BlogId <= 0 || !Hash(request.Hash)) return null;
        var path = ArticleAssetLimits.Path(request.BlogId, request.Hash);
        var bytes = await (from media in store.Media.AsNoTracking()
                           join link in store.Links.AsNoTracking() on media.BlogId equals link.BlogId
                           where media.BlogId == request.BlogId && media.Sha256 == request.Hash &&
                               media.Bytes.Length <= ArticleAssetLimits.MaxImageBytes &&
                               link.AssetMediaHash == request.Hash && link.AssetTagHash != null &&
                               link.PublishedAt.HasValue && !link.SupersededByArticleId.HasValue &&
                               link.Blog.IsActive && !link.Blog.IsDeleted && link.Blog.ThumbnailFile == path
                           select media.Bytes).SingleOrDefaultAsync(ct);
        return bytes is { Length: > 0 and <= ArticleAssetLimits.MaxImageBytes } && MediaHash(bytes) == request.Hash ? bytes : null;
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
