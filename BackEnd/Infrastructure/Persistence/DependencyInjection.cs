using Application.Common.Interfaces;
using Application.Interfaces;
using Application.Analytics;
using Domain.Entities;
using Domain.Interfaces;
using Hangfire;
using Hangfire.PostgreSql;
using Infrastructure.Jobs;
using Infrastructure.Repository;
using Infrastructure.Services;
using Infrastructure.Services.payment;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OnlineShop.Application.Interfaces;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;
using OnlineShop.Infrastructure.Jobs;
using OnlineShop.Infrastructure.Analytics;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.Infrastructure.Persistence.Repositories;
using OnlineShop.Infrastructure.Repositories;
using OnlineShop.Infrastructure.Security;
using OnlineShop.Infrastructure.Services;
using Services.Services.Uploader;

namespace OnlineShop.Infrastructure
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
        {
            AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
            var connectionString = configuration.GetConnectionString("DefaultConnection");
            services.AddDbContext<AppDbContext>(options =>
            {
                options.UseNpgsql(connectionString);
                // EntityConfig HasData uses JsonSerializer.Serialize; output can differ across OS/runtime
                // vs the Windows-generated snapshot and falsely trip PendingModelChangesWarning.
                options.ConfigureWarnings(w =>
                    w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
            });
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                services.AddHangfire(options => options.UsePostgreSqlStorage(connectionString));
                services.AddHangfireServer();
                services.AddScoped<IDataInitializer, AnalyticsRetentionInitializer>();
                services.AddScoped<IDataInitializer, PaymentReconciliationInitializer>();
            }
            services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
            services.AddScoped<IJwtService, JwtService>();
            services.AddScoped<IBlogRepository, BlogRepository>();
            services.AddScoped<global::Application.Capabilities.Content.IArticleIntegrationStore, global::OnlineShop.Infrastructure.Persistence.ArticleIntegrationStore>();
            services.AddScoped<global::Application.Capabilities.Content.IArticleMediaCodec, global::OnlineShop.Infrastructure.Services.ArticleMediaCodec>();
            services.AddScoped<IBrandRepository, BrandRepository>();
            services.AddScoped<ICartItemRepository, CartItemRepository>();
            services.AddScoped<ICartRepository, CartRepository>();
            services.AddScoped<ICategoryRepository, CategoryRepository>();
            services.AddScoped<IDiscountRepository, DiscountRepository>();
            services.AddScoped<IOrderItemRepository, OrderItemRepository>();
            services.AddScoped<IOrderRepository, OrderRepository>();
            services.AddScoped<IProductImageRepository, ProductImageRepository>();
            services.AddScoped<IProductRepository, ProductRepository>();
            services.AddScoped<IUserAddressRepository, UserAddressRepository>();
            services.AddScoped<IUserRepository, UserRepository>();
            services.AddScoped<IRoleRepository, RoleRepository>();
            services.AddScoped<IProductOfferDiscountRepository, ProductOfferDiscountRepository>();
            services.AddScoped<IProductOfferRepository, ProductOfferRepository>();
            services.AddScoped<IUnitOfWork, EfUnitOfWork>();
            services.AddScoped<IBulkOperationSession, EfBulkOperationSession>();
            services.AddSingleton<IExcelWorkbookService, OnlineShop.Infrastructure.Services.Excel.ClosedXmlWorkbookService>();
            services.AddScoped<IProductOfferTagRepository, ProductOfferTagRepository>();
            services.AddScoped<ITagRepository, TagRepository>();
            services.AddScoped<IPaymentRepository, PaymentRepository>();
            services.AddScoped<IEntityConfigRepository, EntityConfigRepository>();
            services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
            services.AddScoped<ISlideRepository, SlideRepository>();
            services.AddScoped<IHeroSlideItemRepository, HeroSlideItemRepository>();
            services.AddScoped<IHeroPresetMediaRepository, HeroPresetMediaRepository>();
            services.AddScoped<ISpecialOfferRepository, SpecialOfferRepository>();
            services.AddScoped<IDiscountCodeRepository, DiscountCodeRepository>();
            services.AddScoped<IShippingMethodRepository, ShippingMethodRepository>();
            services.AddScoped<IPaymentMethodRepository, PaymentMethodRepository>();
            services.AddScoped<ICommentRepository, CommentRepository>();
            services.AddScoped<IRateRepository, RateRepository>();
            services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
            services.AddScoped<ISecurityService, SecurityService>();
            services.AddScoped<IOrderJobService, OrderJobService>();
            services.AddScoped<HangfireOrderJob>();
            services.AddScoped<IBackgroundJobService, HangfireBackgroundJobService>();
            services.AddScoped<IUploaderService, UploaderService>();
            // Singleton: backup/restore/schedule share one lock and the scheduler runs outside any request scope.
            services.AddSingleton<IBackupService, PostgresBackupService>();
            services.AddHostedService<AutoBackupHostedService>();
            services.AddScoped<ISampleSeedService, SampleSeedService>();
            services.AddHttpClient<ZarinpalPaymentGateway>();
            services.AddScoped<IPaymentGateway>(sp => sp.GetRequiredService<ZarinpalPaymentGateway>());
            services.AddHttpClient<KartikPaymentGateway>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(20);
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
            services.AddScoped<IPaymentGateway>(sp => sp.GetRequiredService<KartikPaymentGateway>());
            services.AddScoped<PaymentProviderResolver>();
            services.AddScoped<PaymentWebhookInbox>();
            services.AddScoped<global::Application.Handler.CommandHandler.BoundPaymentLifecycle>();
            services.AddScoped<PaymentReconciliationJob>();
            services.AddScoped<IProductSpecificationRepository, ProductSpecificationRepository>();
            services.AddScoped<IBlogTagRepository, BlogTagRepository>();
            services.AddScoped<IUserTagRepository, UserTagRepository>();
            services.AddScoped<ISeoSettingRepository, SeoSettingRepository>();
            services.AddScoped<IFaqRepository, FaqRepository>();
            services.AddScoped<IThemeSettingRepository, ThemeSettingRepository>();
            services.AddScoped<IAnnouncementBarRepository, AnnouncementBarRepository>();
            services.AddScoped<IHomeSlideRepository, HomeSlideRepository>();
            services.AddScoped<IAboutSectionRepository, AboutSectionRepository>();
            services.AddScoped<ILandingFeatureRepository, LandingFeatureRepository>();
            services.AddScoped<ILandingExperienceRepository, LandingExperienceRepository>();
            services.AddScoped<ILandingPageComponentRepository, LandingPageComponentRepository>();
            services.AddScoped<ICustomFontRepository, CustomFontRepository>();
            services.AddScoped<IContactRequestRepository, ContactRequestRepository>();
            services.AddScoped<IAnalyticsRepository, AnalyticsRepository>();
            services.AddScoped<IAnalyticsConversions, AnalyticsConversions>();
            services.AddScoped<IAnalyticsReportRepository, AnalyticsReportRepository>();
            services.AddScoped<AnalyticsRetentionJob>();
            services.AddScoped<IBlogContentQualityService, BlogContentQualityService>();
            services.AddHttpClient("SeoOpsProbe", client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("OnlineShop-SeoOps/1.0");
            });
            services.AddScoped<ISeoOpsService, SeoOpsService>();
            services.AddMemoryCache();
            services.AddHttpClient(IndexNowService.HttpClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Luca-IndexNow/1.0");
            });
            services.AddScoped<IndexNowService>();
            services.AddScoped<IIndexNowHistory, IndexNowHistory>();
            services.AddScoped<IIndexNowNotifier, IndexNowNotifier>();
            services.AddScoped<IndexNowNotificationJob>();
            services.AddHttpContextAccessor();
            services.AddScoped<IDataInitializer, EntityConfigApiUrlNormalizer>();
            services.AddScoped<IDataInitializer, AdminUserInitializer>();
            services.AddScoped<IDataInitializer, ContentEditorUserInitializer>();
            return services;
        }
    }
}
