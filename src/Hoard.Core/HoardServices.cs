using Hoard.Core.Advisor;
using Hoard.Core.Budgeting;
using Hoard.Core.Categorization;
using Hoard.Core.Configuration;
using Hoard.Core.Data;
using Hoard.Core.Providers;
using Hoard.Core.Providers.Plaid;
using Hoard.Core.Providers.RealEstate;
using Hoard.Core.Providers.SimpleFin;
using Hoard.Core.Reporting;
using Hoard.Core.Security;
using Hoard.Core.Sync;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hoard.Core;

/// <summary>Registers everything in Hoard.Core. Used by both Hoard.Desktop and Hoard.Service.</summary>
public static class HoardServices
{
    public static IServiceCollection AddHoardCore(this IServiceCollection services, HoardSettings settings)
    {
        services.AddSingleton(settings);
        services.AddSingleton(settings.Sync);

        services.TryAddSingleton<ISecretProtector>(_ =>
            OperatingSystem.IsWindows()
                ? DpapiSecretProtector.FromScopeName(settings.Security.ProtectionScope)
                : new InMemorySecretProtector());

        services.AddSingleton<IDbConnectionFactory>(sp =>
            new MySqlConnectionFactory(SettingsStore.BuildConnectionString(settings.Database, sp.GetRequiredService<ISecretProtector>())));

        services.AddSingleton<SchemaMigrator>();
        services.AddSingleton<IDataKeyStore, DataKeyStore>();
        services.AddSingleton<IInstitutionRepository, InstitutionRepository>();
        services.AddSingleton<IAccountRepository, AccountRepository>();
        services.AddSingleton<ITransactionRepository, TransactionRepository>();
        services.AddSingleton<ISyncRunRepository, SyncRunRepository>();
        services.AddSingleton<IAccountHandoverRepository, AccountHandoverRepository>();
        services.AddSingleton<ICategoryRepository, CategoryRepository>();
        services.AddSingleton<IHouseholdRepository, HouseholdRepository>();
        services.AddSingleton<IImportRepository, ImportRepository>();
        services.AddSingleton<Import.TransactionImportService>();
        services.AddSingleton<CategorizationService>();
        services.AddSingleton<AiCategorizer>();
        services.AddSingleton<IReportRepository, ReportRepository>();
        services.AddSingleton<ReportingService>();
        services.AddSingleton<CredentialVault>();
        services.AddSingleton<ISecretSettingsStore, SecretSettingsStore>();
        services.AddSingleton<SecretSettings>();
        services.AddSingleton<IBudgetRepository, BudgetRepository>();
        services.AddSingleton<BudgetService>();
        services.AddSingleton<Duplicates.IDuplicateRepository, Duplicates.DuplicateRepository>();
        services.AddSingleton<Duplicates.DuplicateService>();
        services.AddSingleton(sp => new FinancialToolbox(
            sp.GetRequiredService<ReportingService>(), sp.GetRequiredService<IReportRepository>(), sp.GetRequiredService<BudgetService>(),
            sp.GetRequiredService<ITransactionRepository>(), sp.GetRequiredService<ICategoryRepository>(), sp.GetRequiredService<IHouseholdRepository>(),
            portfolio: sp.GetRequiredService<Investments.PortfolioService>(), settings: settings));
        services.AddSingleton<AdvisorService>();
        services.AddSingleton<Email.SmtpEmailSender>();
        services.AddSingleton<Email.IEmailSender>(sp => sp.GetRequiredService<Email.SmtpEmailSender>());
        services.AddSingleton<Reporting.Weekly.WeeklyReportService>();
        services.AddSingleton(sp =>
        {
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"Hoard/{Updates.UpdateService.CurrentVersion.ToString(3)} (+personal finance aggregator)");
            return new Updates.UpdateService(http, sp.GetRequiredService<HoardSettings>());
        });

        services.AddSingleton(sp =>
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Hoard/0.1 (+personal finance aggregator)");
            return new SimpleFinClient(http);
        });
        services.AddSingleton<IFinancialProvider, SimpleFinProvider>();

        services.AddSingleton(_ =>
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Hoard/2.1 (+personal finance aggregator)");
            return new PlaidClient(http);
        });
        services.AddSingleton<IFinancialProvider, PlaidProvider>();

        services.AddSingleton<IPropertyRepository, PropertyRepository>();
        services.AddSingleton<IPropertyValueProvider>(_ =>
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Hoard/0.6 (+personal finance aggregator)");
            return new RentCastClient(http);
        });
        services.AddSingleton<RealEstateProvider>();
        services.AddSingleton<IFinancialProvider>(sp => sp.GetRequiredService<RealEstateProvider>());
        services.AddSingleton<PropertyService>();

        services.AddSingleton<IInvestmentRepository, InvestmentRepository>();
        services.AddSingleton<Investments.InvestmentSyncService>();
        services.AddSingleton<Investments.PortfolioService>();
        services.AddSingleton<Investments.ManualInvestmentService>();
        services.AddSingleton<Investments.InvestmentImportService>();
        services.AddSingleton<Investments.IPriceHistoryProvider>(_ =>
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            // A browser-like agent: the public chart endpoint refuses unknown clients. Nothing identifies the user.
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Hoard");
            return new Investments.YahooChartPriceProvider(http);
        });
        services.AddSingleton<Investments.PriceHistoryService>();
        services.AddSingleton<InstitutionService>();
        services.AddSingleton<AccountMergeService>();
        services.AddSingleton<SyncService>();
        return services;
    }
}
