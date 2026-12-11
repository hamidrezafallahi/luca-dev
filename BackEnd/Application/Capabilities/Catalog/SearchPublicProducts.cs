using MediatR;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;

namespace Application.Capabilities.Catalog;

// No caller-selected entity, fields, SQL, prices or private supplier data.
public sealed record SearchPublicProducts(string? Query, int Limit = 10) : IRequest<PublicCatalogResult>;
public sealed record PublicProduct(int Id, string Name, string Slug, string CategoryFa, string CategoryEn, string? Brand);
public sealed record PublicCatalogResult(bool Ok, string? Error, IReadOnlyList<PublicProduct> Products);

public static class PublicCatalogRules
{
    public static bool IsValid(string? query, int limit) =>
        query is not null && query.Trim().Length is >= 2 and <= 100 &&
        !query.Any(char.IsControl) && limit is >= 1 and <= 20;

    public static IQueryable<Product> Visible(IQueryable<Product> products) =>
        products.Where(p => p.IsActive && !p.IsDeleted &&
            p.Category.IsActive && !p.Category.IsDeleted &&
            (p.Brand == null || (p.Brand.IsActive && !p.Brand.IsDeleted)));
}

public sealed class SearchPublicProductsHandler(IProductRepository repository)
    : IRequestHandler<SearchPublicProducts, PublicCatalogResult>
{
    public async Task<PublicCatalogResult> Handle(SearchPublicProducts request, CancellationToken ct)
    {
        if (!PublicCatalogRules.IsValid(request.Query, request.Limit))
            return new(false, "query_must_be_2_to_100_chars_and_limit_1_to_20", []);
        var term = request.Query!.Trim();
        var rows = await PublicCatalogRules.Visible(repository.Query())
            .AsNoTracking()
            .Where(p => p.Name.Contains(term) || p.Slug.Contains(term) ||
                p.Category.PersianName.Contains(term) || p.Category.EnglishName.Contains(term) ||
                (p.Brand != null && p.Brand.Name.Contains(term)))
            .OrderBy(p => p.Id).Take(request.Limit)
            .Select(p => new PublicProduct(p.Id, p.Name, p.Slug, p.Category.PersianName,
                p.Category.EnglishName, p.Brand == null ? null : p.Brand.Name))
            .ToListAsync(ct);
        return new(true, null, rows);
    }
}
