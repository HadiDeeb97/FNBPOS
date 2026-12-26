using UniPos.Data.OnlineReports;
using UniPos.Data.Seeding;
using UniPos.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace UniPos.Data;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPosData(this IServiceCollection services, string connectionString)
    {
        // Pooled: services open a short-lived context per call, so reusing context instances saves set-up work.
        services.AddPooledDbContextFactory<PosDbContext>(o => o.UseSqlServer(connectionString));

        // Services are stateless (each call opens its own short-lived DbContext) so singletons are safe.
        services.AddSingleton<DatabaseInitializer>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<FeatureService>();
        services.AddSingleton<UserService>();
        services.AddSingleton<CategoryService>();
        services.AddSingleton<SupplierService>();
        services.AddSingleton<ProductService>();
        services.AddSingleton<ProductPhotoService>();
        services.AddSingleton<ModifierService>();
        services.AddSingleton<TimeRuleService>();
        services.AddSingleton<IngredientService>();
        services.AddSingleton<RecipeService>();
        services.AddSingleton<WasteService>();
        services.AddSingleton<KitchenService>();
        services.AddSingleton<InventoryService>();
        services.AddSingleton<CustomerService>();
        services.AddSingleton<SalesService>();
        services.AddSingleton<OrderService>();
        services.AddSingleton<FloorPlanService>();
        services.AddSingleton<ReturnService>();
        services.AddSingleton<ShiftService>();
        services.AddSingleton<PurchaseOrderService>();
        services.AddSingleton<ReportService>();
        services.AddSingleton<BackupService>();
        services.AddSingleton<BrandingService>();
        services.AddSingleton<LicenseClockService>();
        services.AddSingleton<DeliveryService>();
        services.AddSingleton<QueryWarmUp>();
        services.AddSingleton<OnlineReportsBuilder>();
        services.AddSingleton(sp => new OnlineReportsService(
            sp.GetRequiredService<IDbContextFactory<PosDbContext>>(), sp.GetRequiredService<OnlineReportsBuilder>(),
            new HttpClient { Timeout = TimeSpan.FromSeconds(60) }));
        services.AddSingleton(_ => new CloudflareDeployer(new HttpClient { Timeout = TimeSpan.FromSeconds(120) }));
        return services;
    }
}
