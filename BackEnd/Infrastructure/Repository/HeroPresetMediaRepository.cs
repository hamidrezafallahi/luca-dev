using Domain.Interfaces;
using OnlineShop.Domain.Entities;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.Infrastructure.Repositories;

public sealed class HeroPresetMediaRepository(AppDbContext context)
    : Repository<HeroPresetMedia>(context), IHeroPresetMediaRepository;