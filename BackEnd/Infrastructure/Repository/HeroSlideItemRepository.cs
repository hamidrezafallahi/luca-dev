using Domain.Interfaces;
using OnlineShop.Domain.Entities;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.Infrastructure.Repositories;

public class HeroSlideItemRepository : Repository<HeroSlideItem>, IHeroSlideItemRepository
{
    public HeroSlideItemRepository(AppDbContext context) : base(context) { }
}
