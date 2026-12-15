using Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;

namespace Application.Capabilities.Catalog;

// Public projections only. No account data, integration ledger, arbitrary fields or mutation.
public sealed record PublicPage<T>(bool Ok, string? Error, IReadOnlyList<T> Items, int? NextAfterId = null);
public sealed record PublicDetail<T>(bool Ok, string? Error, T? Item) where T : class;
public sealed record ProductDetails(int Id, string Name, string Slug, string? Description, string CategoryFa, string CategoryEn, string? Brand, string? MainImage);
public sealed record CategorySummary(int Id, string Slug, string NameFa, string NameEn, int? ParentId);
public sealed record BrandSummary(int Id, string Slug, string Name, string? Logo);
public sealed record ProductSpec(int Id, string Key, string Value);
public sealed record PublicOffer(int Id, int ProductId, string ProductName, string Slug, string? VariantName, string? VariantValue, decimal BasePrice, decimal? PublicUnitPrice, bool InStock, DateTime ObservedAtUtc);
public sealed record ArticleSummary(int Id, string Slug, string Title, string? Excerpt);
public sealed record ArticlePart(int Id, string Slug, string Title, string Content, int? NextOffset, string ContentFormat);
public sealed record ShippingSummary(int Id, string Title, string? Description, decimal StoredPrice, int EstimatedDeliveryTime);
public sealed record FaqSummary(int Id, string Question, string Answer);
public sealed record StoreSection(int Id, string Key, string Title, string Body);
public sealed record PageMetadata(string Path, string? Title, string? Description, string? CanonicalPath, bool RobotsIndex, bool RobotsFollow);

public sealed record GetPublicProduct(int ProductId) : IRequest<PublicDetail<ProductDetails>>;
public sealed record ListPublicCategories(int AfterId = 0, int Limit = 10) : IRequest<PublicPage<CategorySummary>>;
public sealed record ListPublicBrands(int AfterId = 0, int Limit = 10) : IRequest<PublicPage<BrandSummary>>;
public sealed record GetPublicSpecifications(int ProductId, int AfterId = 0, int Limit = 10) : IRequest<PublicPage<ProductSpec>>;
public sealed record GetPublicAvailability(int ProductId, int AfterId = 0, int Limit = 10) : IRequest<PublicPage<PublicOffer>>;
public sealed record ListPublicOffers(int AfterId = 0, int Limit = 10) : IRequest<PublicPage<PublicOffer>>;
public sealed record ComparePublicProducts(int[] ProductIds) : IRequest<PublicPage<ProductDetails>>;
public sealed record SearchPublicArticles(string Query, string Locale = "fa", int AfterId = 0, int Limit = 10) : IRequest<PublicPage<ArticleSummary>>;
public sealed record GetPublicArticle(int ArticleId, string Locale = "fa", int Offset = 0) : IRequest<PublicDetail<ArticlePart>>;
public sealed record ListPublicShipping(int AfterId = 0, int Limit = 10) : IRequest<PublicPage<ShippingSummary>>;
public sealed record ListPublicFaq(int AfterId = 0, int Limit = 10) : IRequest<PublicPage<FaqSummary>>;
public sealed record GetPublicStoreInfo(string Locale = "fa", int AfterId = 0, int Limit = 5) : IRequest<PublicPage<StoreSection>>;
public sealed record GetPublicMetadata(string Path, string Locale = "fa") : IRequest<PublicDetail<PageMetadata>>;

public static class PublicDiscoveryRules
{
    public static bool Page(int afterId, int limit) => afterId >= 0 && limit is >= 1 and <= 20;
    public static bool Locale(string? locale) => locale is "fa" or "en";
    public static bool Compare(int[]? ids) => ids is { Length: >= 2 and <= 5 } && ids.All(x => x > 0) && ids.Distinct().Count() == ids.Length;
    public static string? Clip(string? value, int max) => value == null || value.Length <= max ? value : value[..max];
    public static string? Media(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 300 || value.Contains('\\') || value.Any(char.IsControl)) return null;
        var path = value.TrimStart('/');
        return path.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase) &&
            !path.Split('/').Any(p => p is "." or ".." or "") &&
            !path.Contains('%') && !path.Contains('?') && !path.Contains('#') ? "/" + path : null;
    }
    public static bool Route(string? path) => path != null && path.Length <= 200 && !path.StartsWith("//", StringComparison.Ordinal) &&
        !path.Any(char.IsControl) && !path.Contains('\\') && !path.Contains('%') &&
        !path.Contains('?') && !path.Contains('#') && !path.Contains(':') &&
        path.Split('/').All(p => p is not "." and not "..");
    public static PublicPage<T> Invalid<T>(string error = "invalid_arguments") => new(false, error, []);
    public static PublicDetail<T> Missing<T>() where T : class => new(false, "not_found", null);
    public static PublicDetail<T> InvalidDetail<T>() where T : class => new(false, "invalid_arguments", null);
    public static PublicPage<T> Finish<T>(List<T> rows, int limit, Func<T, int> id)
    {
        var more = rows.Count > limit;
        if (more) rows.RemoveAt(rows.Count - 1);
        return new(true, null, rows, more ? id(rows[^1]) : null);
    }
}

public sealed class PublicProductDiscoveryHandler(IProductRepository products, IProductOfferRepository offers) :
    IRequestHandler<GetPublicProduct, PublicDetail<ProductDetails>>,
    IRequestHandler<ComparePublicProducts, PublicPage<ProductDetails>>,
    IRequestHandler<GetPublicSpecifications, PublicPage<ProductSpec>>,
    IRequestHandler<GetPublicAvailability, PublicPage<PublicOffer>>,
    IRequestHandler<ListPublicOffers, PublicPage<PublicOffer>>
{
    private IQueryable<Product> Visible => PublicCatalogRules.Visible(products.Query()).AsNoTracking();
    private IQueryable<ProductDetails> Details(IQueryable<Product> query) => query.Select(p =>
        new ProductDetails(p.Id, p.Name, p.Slug, p.Description, p.Category.PersianName, p.Category.EnglishName,
            p.Brand == null ? null : p.Brand.Name,
            p.Images.Where(i => i.IsActive && !i.IsDeleted).OrderByDescending(i => i.IsMain).ThenBy(i => i.Id)
                .Select(i => i.ImageUrl).FirstOrDefault()));
    private static ProductDetails Bound(ProductDetails p) => p with { Description = PublicDiscoveryRules.Clip(p.Description, 4000), MainImage = PublicDiscoveryRules.Media(p.MainImage) };

    public async Task<PublicDetail<ProductDetails>> Handle(GetPublicProduct request, CancellationToken ct)
    {
        if (request.ProductId <= 0) return PublicDiscoveryRules.InvalidDetail<ProductDetails>();
        var row = await Details(Visible.Where(p => p.Id == request.ProductId)).SingleOrDefaultAsync(ct);
        return row == null ? PublicDiscoveryRules.Missing<ProductDetails>() : new(true, null, Bound(row));
    }
    public async Task<PublicPage<ProductDetails>> Handle(ComparePublicProducts request, CancellationToken ct)
    {
        if (!PublicDiscoveryRules.Compare(request.ProductIds)) return PublicDiscoveryRules.Invalid<ProductDetails>();
        var rows = await Details(Visible.Where(p => request.ProductIds.Contains(p.Id)).OrderBy(p => p.Id)).ToListAsync(ct);
        if (rows.Count != request.ProductIds.Length) return PublicDiscoveryRules.Invalid<ProductDetails>("not_found");
        return new(true, null, rows.Select(Bound).ToList());
    }
    public async Task<PublicPage<ProductSpec>> Handle(GetPublicSpecifications request, CancellationToken ct)
    {
        if (request.ProductId <= 0 || !PublicDiscoveryRules.Page(request.AfterId, request.Limit)) return PublicDiscoveryRules.Invalid<ProductSpec>();
        if (!await Visible.AnyAsync(p => p.Id == request.ProductId, ct)) return PublicDiscoveryRules.Invalid<ProductSpec>("not_found");
        var rows = await Visible.Where(p => p.Id == request.ProductId).SelectMany(p => p.Specifications)
            .Where(s => s.IsActive && !s.IsDeleted && s.Id > request.AfterId).OrderBy(s => s.Id).Take(request.Limit + 1)
            .Select(s => new ProductSpec(s.Id, s.Key, s.Value)).ToListAsync(ct);
        return PublicDiscoveryRules.Finish(rows.Select(s => s with { Key = PublicDiscoveryRules.Clip(s.Key, 200)!, Value = PublicDiscoveryRules.Clip(s.Value, 1000)! }).ToList(), request.Limit, s => s.Id);
    }

    public async Task<PublicPage<PublicOffer>> Handle(GetPublicAvailability request, CancellationToken ct)
    {
        if (request.ProductId <= 0 || !PublicDiscoveryRules.Page(request.AfterId, request.Limit)) return PublicDiscoveryRules.Invalid<PublicOffer>();
        if (!await Visible.AnyAsync(p => p.Id == request.ProductId, ct)) return PublicDiscoveryRules.Invalid<PublicOffer>("not_found");
        return await OfferPage(request.ProductId, false, request.AfterId, request.Limit, ct);
    }
    public Task<PublicPage<PublicOffer>> Handle(ListPublicOffers request, CancellationToken ct) =>
        PublicDiscoveryRules.Page(request.AfterId, request.Limit)
            ? OfferPage(null, true, request.AfterId, request.Limit, ct)
            : Task.FromResult(PublicDiscoveryRules.Invalid<PublicOffer>());

    private async Task<PublicPage<PublicOffer>> OfferPage(int? productId, bool discountedOnly, int afterId, int limit, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var visibleIds = Visible.Select(p => p.Id);
        var query = offers.Query(o => o.IsActive && !o.IsDeleted && o.Supplier.IsActive && !o.Supplier.IsDeleted &&
            o.BasePrice > 0 && o.Inventory >= 0 && o.Id > afterId && (!productId.HasValue || o.ProductId == productId.Value))
            .AsNoTracking().Where(o => visibleIds.Contains(o.ProductId));
        // Use the same priority, activation and date predicates as CheckoutPricing.
        // Return stored unit prices only; final checkout amount is not a public quote.
        var projected = query.Select(o => new
        {
            o.Id, o.ProductId, o.Product.Name, o.Product.Slug, o.VariantName, o.VariantValue, o.BasePrice, o.Inventory,
            Discount = o.Discounts.Where(d => d.IsActive && !d.IsDeleted && d.Discount.IsActive && !d.Discount.IsDeleted &&
                d.Discount.StartDate <= now && d.Discount.EndDate >= now)
                .OrderByDescending(d => d.Discount.Priority).ThenBy(d => d.DiscountId)
                .Select(d => new { d.Discount.Amount, d.Discount.IsPercent }).FirstOrDefault()
        });
        if (discountedOnly) projected = projected.Where(o => o.Inventory > 0 && o.Discount != null &&
            o.Discount.Amount > 0 && (!o.Discount.IsPercent || o.Discount.Amount <= 100));
        var rows = await projected.OrderBy(o => o.Id).Take(limit + 1).ToListAsync(ct);
        var mapped = rows.Select(o =>
        {
            decimal? price = o.BasePrice;
            if (o.Discount != null)
                price = o.Discount.Amount <= 0 || (o.Discount.IsPercent && o.Discount.Amount > 100)
                    ? null : o.BasePrice - Math.Round(Math.Min(o.BasePrice, o.Discount.IsPercent ? o.BasePrice * o.Discount.Amount / 100m : o.Discount.Amount), 2, MidpointRounding.AwayFromZero);
            return new PublicOffer(o.Id, o.ProductId, o.Name, o.Slug, o.VariantName, o.VariantValue, o.BasePrice, price, o.Inventory > 0, now);
        }).ToList();
        return PublicDiscoveryRules.Finish(mapped, limit, o => o.Id);
    }
}

public sealed class PublicTaxonomyHandler(ICategoryRepository categories, IBrandRepository brands) :
    IRequestHandler<ListPublicCategories, PublicPage<CategorySummary>>,
    IRequestHandler<ListPublicBrands, PublicPage<BrandSummary>>
{
    public async Task<PublicPage<CategorySummary>> Handle(ListPublicCategories request, CancellationToken ct)
    {
        if (!PublicDiscoveryRules.Page(request.AfterId, request.Limit)) return PublicDiscoveryRules.Invalid<CategorySummary>();
        var rows = await categories.Query(c => c.IsActive && !c.IsDeleted && c.Id > request.AfterId &&
            (c.ParentCategoryId == null || (c.ParentCategory != null && c.ParentCategory.IsActive && !c.ParentCategory.IsDeleted)))
            .AsNoTracking().OrderBy(c => c.Id).Take(request.Limit + 1)
            .Select(c => new CategorySummary(c.Id, c.Slug, c.PersianName, c.EnglishName, c.ParentCategoryId)).ToListAsync(ct);
        return PublicDiscoveryRules.Finish(rows, request.Limit, c => c.Id);
    }
    public async Task<PublicPage<BrandSummary>> Handle(ListPublicBrands request, CancellationToken ct)
    {
        if (!PublicDiscoveryRules.Page(request.AfterId, request.Limit)) return PublicDiscoveryRules.Invalid<BrandSummary>();
        var rows = await brands.Query(b => b.IsActive && !b.IsDeleted && b.Id > request.AfterId)
            .AsNoTracking().OrderBy(b => b.Id).Take(request.Limit + 1)
            .Select(b => new BrandSummary(b.Id, b.Slug, b.Name, b.LogoUrl)).ToListAsync(ct);
        return PublicDiscoveryRules.Finish(rows.Select(b => b with { Logo = PublicDiscoveryRules.Media(b.Logo) }).ToList(), request.Limit, b => b.Id);
    }
}

public sealed class PublicArticleDiscoveryHandler(IBlogRepository blogs) :
    IRequestHandler<SearchPublicArticles, PublicPage<ArticleSummary>>,
    IRequestHandler<GetPublicArticle, PublicDetail<ArticlePart>>
{
    public async Task<PublicPage<ArticleSummary>> Handle(SearchPublicArticles request, CancellationToken ct)
    {
        if (!PublicCatalogRules.IsValid(request.Query, request.Limit) || !PublicDiscoveryRules.Page(request.AfterId, request.Limit) || !PublicDiscoveryRules.Locale(request.Locale))
            return PublicDiscoveryRules.Invalid<ArticleSummary>();
        var term = request.Query.Trim();
        var fa = request.Locale == "fa";
        var rows = await blogs.Query(b => b.IsActive && !b.IsDeleted && b.Id > request.AfterId &&
            (b.Slug.Contains(term) || b.TitleFa.Contains(term) || b.TitleEn.Contains(term)))
            .AsNoTracking().OrderBy(b => b.Id).Take(request.Limit + 1)
            .Select(b => new ArticleSummary(b.Id, b.Slug, fa ? b.TitleFa : b.TitleEn, fa ? b.ExcerptFa : b.ExcerptEn)).ToListAsync(ct);
        return PublicDiscoveryRules.Finish(rows.Select(b => b with { Excerpt = PublicDiscoveryRules.Clip(b.Excerpt, 1000) }).ToList(), request.Limit, b => b.Id);
    }
    public async Task<PublicDetail<ArticlePart>> Handle(GetPublicArticle request, CancellationToken ct)
    {
        if (request.ArticleId <= 0 || !PublicDiscoveryRules.Locale(request.Locale) || request.Offset is < 0 or > 1000000)
            return PublicDiscoveryRules.InvalidDetail<ArticlePart>();
        var fa = request.Locale == "fa";
        var row = await blogs.Query(b => b.IsActive && !b.IsDeleted && b.Id == request.ArticleId)
            .AsNoTracking().Select(b => new { b.Id, b.Slug, Title = fa ? b.TitleFa : b.TitleEn,
                Content = fa ? b.IntroFa + "\n" + b.ContentFa + "\n" + b.ConclusionFa : b.IntroEn + "\n" + b.ContentEn + "\n" + b.ConclusionEn })
            .SingleOrDefaultAsync(ct);
        if (row == null) return PublicDiscoveryRules.Missing<ArticlePart>();
        if (request.Offset > row.Content.Length) return PublicDiscoveryRules.InvalidDetail<ArticlePart>();
        var length = Math.Min(8000, row.Content.Length - request.Offset);
        var next = request.Offset + length;
        return new(true, null, new(row.Id, row.Slug, row.Title, row.Content.Substring(request.Offset, length),
            next < row.Content.Length && next <= 1000000 ? next : null, "untrusted_html_source"));
    }
}

public sealed class PublicStoreDiscoveryHandler(IShippingMethodRepository shipping, IFaqRepository faq, IAboutSectionRepository about) :
    IRequestHandler<ListPublicShipping, PublicPage<ShippingSummary>>,
    IRequestHandler<ListPublicFaq, PublicPage<FaqSummary>>,
    IRequestHandler<GetPublicStoreInfo, PublicPage<StoreSection>>
{
    public async Task<PublicPage<ShippingSummary>> Handle(ListPublicShipping request, CancellationToken ct)
    {
        if (!PublicDiscoveryRules.Page(request.AfterId, request.Limit)) return PublicDiscoveryRules.Invalid<ShippingSummary>();
        var rows = await shipping.Query(s => s.IsActive && !s.IsDeleted && s.Price >= 0 && s.Id > request.AfterId)
            .AsNoTracking().OrderBy(s => s.Id).Take(request.Limit + 1)
            .Select(s => new ShippingSummary(s.Id, s.Title, s.Description, s.Price, s.EstimatedDeliveryTime)).ToListAsync(ct);
        return PublicDiscoveryRules.Finish(rows.Select(s => s with { Description = PublicDiscoveryRules.Clip(s.Description, 1000) }).ToList(), request.Limit, s => s.Id);
    }
    public async Task<PublicPage<FaqSummary>> Handle(ListPublicFaq request, CancellationToken ct)
    {
        if (!PublicDiscoveryRules.Page(request.AfterId, request.Limit)) return PublicDiscoveryRules.Invalid<FaqSummary>();
        var rows = await faq.Query(f => f.IsActive && !f.IsDeleted && f.Id > request.AfterId).AsNoTracking()
            .OrderBy(f => f.Id).Take(request.Limit + 1).Select(f => new FaqSummary(f.Id, f.Question, f.Answer)).ToListAsync(ct);
        return PublicDiscoveryRules.Finish(rows.Select(f => f with { Question = PublicDiscoveryRules.Clip(f.Question, 500)!, Answer = PublicDiscoveryRules.Clip(f.Answer, 2000)! }).ToList(), request.Limit, f => f.Id);
    }
    public async Task<PublicPage<StoreSection>> Handle(GetPublicStoreInfo request, CancellationToken ct)
    {
        if (!PublicDiscoveryRules.Locale(request.Locale) || !PublicDiscoveryRules.Page(request.AfterId, request.Limit) || request.Limit > 5)
            return PublicDiscoveryRules.Invalid<StoreSection>();
        var fa = request.Locale == "fa";
        var rows = await about.Query(a => a.IsActive && !a.IsDeleted && a.Id > request.AfterId).AsNoTracking()
            .OrderBy(a => a.Id).Take(request.Limit + 1)
            .Select(a => new StoreSection(a.Id, a.SectionKey, fa ? a.TitleFa : a.TitleEn, fa ? a.BodyFa : a.BodyEn)).ToListAsync(ct);
        return PublicDiscoveryRules.Finish(rows, request.Limit, a => a.Id);
    }
}

public sealed class PublicMetadataHandler(ISeoSettingRepository seo, IProductRepository products, ICategoryRepository categories, IBrandRepository brands, IBlogRepository blogs)
    : IRequestHandler<GetPublicMetadata, PublicDetail<PageMetadata>>
{
    public async Task<PublicDetail<PageMetadata>> Handle(GetPublicMetadata request, CancellationToken ct)
    {
        if (!PublicDiscoveryRules.Route(request.Path) || !PublicDiscoveryRules.Locale(request.Locale)) return PublicDiscoveryRules.InvalidDetail<PageMetadata>();
        var path = request.Path.Trim('/');
        var parts = path.Split('/');
        var allowed = path is "" or "products" or "brands" or "categories" or "blog" or "faq" or "story" or "discounts" or "cooperation" or "sitemap";
        if (!allowed && parts.Length == 2 && parts[1].Length > 0)
        {
            var slug = parts[1];
            allowed = parts[0] switch
            {
                "products" => await PublicCatalogRules.Visible(products.Query()).AnyAsync(p => p.Slug == slug, ct),
                "categories" => await categories.Query(c => c.IsActive && !c.IsDeleted && c.Slug == slug).AnyAsync(ct),
                "brands" => await brands.Query(b => b.IsActive && !b.IsDeleted && b.Slug == slug).AnyAsync(ct),
                "blog" => await blogs.Query(b => b.IsActive && !b.IsDeleted && b.Slug == slug).AnyAsync(ct),
                _ => false
            };
        }
        if (!allowed) return PublicDiscoveryRules.Missing<PageMetadata>();
        var row = await seo.ResolveAsync(path);
        if (row == null || !row.IsActive || row.IsDeleted) return new(true, null, new(path, null, null, null, true, true));
        var fa = request.Locale == "fa";
        return new(true, null, new(path, PublicDiscoveryRules.Clip(fa ? row.TitleFa : row.TitleEn, 300),
            PublicDiscoveryRules.Clip(fa ? row.DescriptionFa : row.DescriptionEn, 1000),
            PublicDiscoveryRules.Route(row.CanonicalPath) && row.CanonicalPath!.Trim('/') == path ? row.CanonicalPath : null, row.RobotsIndex, row.RobotsFollow));
    }
}
