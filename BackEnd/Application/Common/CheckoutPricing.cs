using OnlineShop.Domain.Entities;

namespace Application.Common;

public sealed record CheckoutQuote(decimal Items, decimal Shipping, decimal Discount, decimal Final);

public static class CheckoutPricing
{
    // Match persisted decimal(18,2) precision. The gateway requires a positive amount.
    private const decimal Maximum = 9_999_999_999_999_999.99m;
    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    public static bool IsGatewayAmountValid(decimal amount) =>
        amount > 0 && amount <= int.MaxValue && amount == decimal.Truncate(amount);

    public static CheckoutQuote? Calculate(IEnumerable<CartItem> items, decimal shipping,
        DiscountCode? coupon, int actorId, DateTime now)
    {
        var quote = CalculatePreview(items, shipping, coupon, actorId, now);
        return quote != null && IsGatewayAmountValid(quote.Final) ? quote : null;
    }

    // Observational basket quote, deliberately independent of gateway constraints.
    public static CheckoutQuote? CalculatePreview(IEnumerable<CartItem> items, decimal shipping,
        DiscountCode? coupon, int actorId, DateTime now)
    {
        if (shipping < 0 || shipping > Maximum || shipping != Round(shipping)) return null;
        var rows = items.Where(i => !i.IsDeleted && i.IsActive).ToList();
        if (rows.Count == 0 || rows.Any(i => i.Quantity <= 0)) return null;
        decimal total = 0, productDiscount = 0;
        foreach (var group in rows.GroupBy(i => i.ProductOfferId))
        {
            var offer = group.First().ProductOffer;
            if (offer == null || offer.Product == null || offer.Supplier == null ||
                offer.Product.Category == null || offer.IsDeleted || !offer.IsActive ||
                offer.Product.IsDeleted || !offer.Product.IsActive ||
                offer.Supplier.IsDeleted || !offer.Supplier.IsActive ||
                offer.Product.Category.IsDeleted || !offer.Product.Category.IsActive ||
                (offer.Product.Brand != null && (offer.Product.Brand.IsDeleted || !offer.Product.Brand.IsActive)) ||
                (offer.Product.BrandId.HasValue && offer.Product.Brand == null) ||
                offer.BasePrice <= 0 || offer.BasePrice > Maximum || offer.BasePrice != Round(offer.BasePrice) ||
                group.Any(i => i.ProductId != offer.ProductId || i.ProductOfferId != offer.Id))
                return null;
            var quantity = group.Sum(i => (long)i.Quantity);
            if (quantity > offer.Inventory || quantity > int.MaxValue) return null;
            var line = offer.BasePrice * quantity;
            if (line > Maximum || total > Maximum - line) return null;
            total += line;
            var best = offer.Discounts.Where(link => link.IsActive && !link.IsDeleted &&
                    link.Discount != null && link.Discount.IsActive && !link.Discount.IsDeleted &&
                    link.Discount.StartDate <= now && link.Discount.EndDate >= now)
                .OrderByDescending(link => link.Discount.Priority).ThenBy(link => link.DiscountId).FirstOrDefault()?.Discount;
            if (best != null)
            {
                if (best.Amount <= 0 || best.Amount > Maximum || (best.IsPercent && best.Amount > 100)) return null;
                var unitDiscount = best.IsPercent ? offer.BasePrice * best.Amount / 100m : best.Amount;
                productDiscount += Round(Math.Min(offer.BasePrice, unitDiscount) * quantity);
            }
        }
        var net = total - productDiscount;
        decimal codeDiscount = 0;
        if (coupon != null)
        {
            if (coupon.IsDeleted || !coupon.IsActive || coupon.StartDate > now || coupon.EndDate < now ||
                (coupon.UserId.HasValue && coupon.UserId != actorId) ||
                (coupon.UsageLimit.HasValue && coupon.UsedCount >= coupon.UsageLimit.Value) ||
                coupon.Amount <= 0 || coupon.Amount > Maximum || (coupon.IsPercent && coupon.Amount > 100))
                return null;
            codeDiscount = Round(Math.Min(net, coupon.IsPercent ? net * coupon.Amount / 100m : coupon.Amount));
        }
        var discount = productDiscount + codeDiscount;
        var final = total - discount + shipping;
        return final < 0 || final > Maximum ? null : new(total, shipping, discount, final);
    }
}
