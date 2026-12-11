using Application.Common.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using OnlineShop.Domain.Entities;
using static Application.StudioContent.StudioContentValidation;

namespace Application.StudioContent;

public sealed class StudioContentHandler(IStudioArticleStore store, IBlogContentQualityService quality, IConfiguration config) :
    IRequestHandler<CreateStudioDraft, StudioOutcome>, IRequestHandler<PublishStudioDraft, StudioOutcome>,
    IRequestHandler<ApproveStudioDraft, StudioOutcome>, IRequestHandler<GetStudioOperation, StudioOutcome>,
    IRequestHandler<GetStudioHealth, StudioOutcome>, IRequestHandler<PreviewStudioDraft, StudioOutcome>
{
    private bool Enabled => config.GetValue<bool>("StudioContent:Enabled");
    private bool Publishing => Enabled && config.GetValue<bool>("StudioContent:PublishEnabled");
    private static StudioOutcome NotFound() => StudioOutcome.Error(404, "not_found");
    private static StudioOutcome Conflict(string code) => StudioOutcome.Error(409, code);
    private static StudioOutcome Invalid(string code) => StudioOutcome.Error(422, code);

    private int Author(string client) => config.GetValue<int>($"StudioContent:Authors:{client}");
    private Task<bool> IsAuthor(int id, CancellationToken ct) => store.Users.AnyAsync(u =>
        u.Id == id && u.IsActive && !u.IsDeleted &&
        (u.Role.RoleName == "ContentEditor" || u.Role.RoleName == "Admin" || u.Role.RoleName == "SuperAdmin"), ct);
    private Task<bool> IsAdmin(int id, CancellationToken ct) => store.Users.AnyAsync(u =>
        u.Id == id && u.IsActive && !u.IsDeleted &&
        (u.Role.RoleName == "Admin" || u.Role.RoleName == "SuperAdmin"), ct);
    private Task<StudioArticleLink?> Owned(string client, int id, CancellationToken ct) =>
        store.Links.Include(x => x.Blog).SingleOrDefaultAsync(x => x.ClientId == client && x.BlogId == id, ct);
    private Task<StudioArticleLink?> ByKey(string client, string key, CancellationToken ct) =>
        store.Links.Include(x => x.Blog).SingleOrDefaultAsync(x => x.ClientId == client &&
            (x.DraftKey == key || x.PublishKey == key), ct);
    private async Task<bool> Unchanged(StudioArticleLink link, CancellationToken ct) =>
        !link.Blog.IsDeleted && Snapshot(link.Blog) == link.SnapshotHash &&
        !await store.BlogTags.AnyAsync(t => t.BlogId == link.BlogId && !t.IsDeleted, ct);
    private string? Url(Blog b)
    {
        if (!Uri.TryCreate(config["StudioContent:PublicBaseUrl"], UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || uri.AbsolutePath != "/" || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0) return null;
        return new Uri(uri, "fa/blog/" + b.Slug).AbsoluteUri;
    }
    private async Task<StudioOutcome> Receipt(StudioArticleLink link, CancellationToken ct)
    {
        var unchanged = await Unchanged(link, ct);
        var published = unchanged && link.Blog.IsActive && link.PublishedAt.HasValue;
        var status = !unchanged || link.Blog.IsActive != link.PublishedAt.HasValue ? "changed" :
            published ? "published" : "draft";
        return StudioOutcome.Ok(new
        {
            id = link.BlogId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            protocol = Protocol, status, url = published ? Url(link.Blog) : null,
            client_id = link.ClientId, content_id = link.ExternalId, revision = link.Revision,
            studio_intent_id = link.IntentId, content_hash = link.ContentHash,
            snapshot_hash = link.SnapshotHash, draft_key = link.DraftKey, publish_key = link.PublishKey,
            approved_until = link.ApprovalExpiresAt, published_at = link.PublishedAt
        });
    }

    public async Task<StudioOutcome> Handle(CreateStudioDraft request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!Identifier(request.ClientId) || !Key(request.Key, "draft-")) return Invalid("invalid_client_or_key");
        StudioDraftInput input;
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
            if (author <= 0 || !await IsAuthor(author, ct)) return StudioOutcome.Error(403, "author_not_configured");
            var blog = ToBlog(input, author);
            if (await store.Blogs.AnyAsync(b => b.Slug == blog.Slug, ct)) return Conflict("slug_exists");
            var verdict = await quality.ValidateAsync(Quality(blog), ct);
            if (!verdict.IsValid) return new StudioOutcome(422, new { error = "content_quality", errors = verdict.Errors });
            store.Add(blog);
            await store.SaveAsync(ct);
            var link = StudioArticleLink.Create(request.ClientId, input.ContentId!, input.Revision,
                input.IntentId!, input.ContentHash!, Snapshot(blog), requestHash, request.Key, blog.Id, DateTime.UtcNow);
            store.Add(link);
            await store.SaveAsync(ct);
            return new StudioOutcome(201, (await Receipt(link, ct)).Payload);
        }, ct);
    }

    public Task<StudioOutcome> Handle(ApproveStudioDraft request, CancellationToken ct)
    {
        if (!Publishing) return Task.FromResult(StudioOutcome.Error(403, "publication_disabled"));
        return store.WriteAsync(async () =>
        {
            if (!await IsAdmin(request.AdminId, ct)) return StudioOutcome.Error(403, "admin_required");
            var link = await store.Links.Include(x => x.Blog).SingleOrDefaultAsync(x => x.BlogId == request.BlogId, ct);
            if (link is null) return NotFound();
            if (!Matches(link, request.Input) || link.Blog.IsActive || link.PublishedAt.HasValue ||
                !await Unchanged(link, ct)) return Conflict("revision_changed");
            link.Approve(request.AdminId, DateTime.UtcNow, link.Blog.UpdatedAt);
            await store.SaveAsync(ct);
            return await Receipt(link, ct);
        }, ct);
    }

    public Task<StudioOutcome> Handle(PublishStudioDraft request, CancellationToken ct)
    {
        if (!Publishing) return Task.FromResult(StudioOutcome.Error(403, "publication_disabled"));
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
            if (!link.CanPublish(DateTime.UtcNow) || !await IsAdmin(link.ApprovedBy!.Value, ct))
                return StudioOutcome.Error(403, "approval_required");
            if (link.ApprovedBlogUpdatedAt != link.Blog.UpdatedAt)
                return Conflict("approval_stale");
            if (Author(request.ClientId) != link.Blog.AuthorId || !await IsAuthor(link.Blog.AuthorId, ct))
                return StudioOutcome.Error(403, "author_not_configured");
            if (Url(link.Blog) is null) return StudioOutcome.Error(503, "public_url_not_configured");
            var verdict = await quality.ValidateAsync(Quality(link.Blog, link.BlogId), ct);
            if (!verdict.IsValid) return new StudioOutcome(422, new { error = "content_quality", errors = verdict.Errors });
            var now = DateTime.UtcNow;
            if (!link.CanPublish(now)) return StudioOutcome.Error(403, "approval_expired");
            link.Blog.SetActive(true, 0);
            link.Publish(request.Key, now);
            await store.SaveAsync(ct);
            return await Receipt(link, ct);
        }, ct);
    }

    public async Task<StudioOutcome> Handle(GetStudioHealth request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        // Confirm that the ledger exists and is queryable. No write verification is implied.
        _ = await store.Links.AsNoTracking().AnyAsync(ct);
        var author = Author(request.ClientId);
        return StudioOutcome.Ok(new
        {
            ok = true, protocol = Protocol, site_label = "Luca", scopes = request.Scopes,
            draft_configured = author > 0 && await IsAuthor(author, ct),
            publish_enabled = Publishing, approval_mode = "site_admin", media_supported = false
        });
    }

    public async Task<StudioOutcome> Handle(PreviewStudioDraft request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!await IsAdmin(request.AdminId, ct)) return StudioOutcome.Error(403, "admin_required");
        var link = await store.Links.AsNoTracking().Include(x => x.Blog)
            .SingleOrDefaultAsync(x => x.BlogId == request.BlogId, ct);
        if (link is null) return NotFound();
        var b = link.Blog;
        return StudioOutcome.Ok(new
        {
            receipt = (await Receipt(link, ct)).Payload,
            current_snapshot_hash = Snapshot(b), slug = b.Slug, author_id = b.AuthorId,
            translations = new StudioTranslations(
                new StudioLocalized(b.TitleFa, b.IntroFa, b.ContentFa, b.ConclusionFa,
                    b.ExcerptFa, b.MetaDescriptionFa, b.MetaKeywordsFa),
                new StudioLocalized(b.TitleEn, b.IntroEn, b.ContentEn, b.ConclusionEn,
                    b.ExcerptEn, b.MetaDescriptionEn, b.MetaKeywordsEn))
        });
    }

    public async Task<StudioOutcome> Handle(GetStudioOperation request, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!Identifier(request.ClientId) || !(Key(request.Key, "draft-") || Key(request.Key, "publish-")))
            return Invalid("invalid_client_or_key");
        var link = await ByKey(request.ClientId, request.Key, ct);
        return link is null ? NotFound() : await Receipt(link, ct);
    }
}
