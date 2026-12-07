using Dapper;
using Hoard.Core.Configuration;
using Hoard.Core.Data;
using Hoard.Core.Domain;
using Hoard.Core.Investments;
using Hoard.Core.Providers.Plaid;
using Hoard.Core.Reporting;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Xunit;

namespace Hoard.Core.Tests;

/// <summary>
/// End to end against a real MySQL and, optionally, Plaid's Sandbox. Skipped unless HOARD_TEST_MYSQL holds a connection
/// string to a throwaway database (it is emptied first). With HOARD_TEST_PLAID_CLIENT_ID and HOARD_TEST_PLAID_SECRET
/// (Sandbox keys) it creates a Sandbox Item with Investments and downloads it; otherwise it stores the recorded response.
/// </summary>
public class InvestmentIntegrationTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("HOARD_TEST_MYSQL");

    [Fact]
    public async Task Migrates_syncs_and_reports_investments()
    {
        if (string.IsNullOrEmpty(Conn)) return; // not configured: nothing to test against
        await ResetAsync(Conn);
        var factory = new MySqlConnectionFactory(Conn);
        var applied = await new SchemaMigrator(factory).MigrateAsync();
        Assert.Contains("0013_investments.sql", applied);

        var institutions = new InstitutionRepository(factory);
        var accounts = new AccountRepository(factory);
        var investments = new InvestmentRepository(factory);
        var inst = new Institution { Name = "Sandbox Brokerage", Provider = ProviderKind.Plaid, CreatedAtUtc = DateTime.UtcNow };
        inst.Id = await institutions.InsertAsync(inst);
        await institutions.SetInvestmentsStatusAsync(inst.Id, InvestmentsStatus.On, null);

        var plaid = new PlaidClient(new HttpClient());
        var sync = new InvestmentSyncService(institutions, accounts, investments, plaid, NullLogger<InvestmentSyncService>.Instance);
        PlaidInvestmentData data;
        var clientId = Environment.GetEnvironmentVariable("HOARD_TEST_PLAID_CLIENT_ID");
        var secret = Environment.GetEnvironmentVariable("HOARD_TEST_PLAID_SECRET");
        if (!string.IsNullOrEmpty(clientId) && !string.IsNullOrEmpty(secret))
        {
            var keys = new PlaidAppKeys(PlaidEnvironment.Sandbox, clientId, secret);
            var accessToken = await SandboxItemAsync(keys);
            var cred = new PlaidCredential(PlaidEnvironment.Sandbox, clientId, secret, accessToken, "item", "ins_109508", "First Platypus Bank");
            data = await plaid.GetInvestmentsAsync(cred, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-730), DateOnly.FromDateTime(DateTime.UtcNow));
            Assert.True(data.Transactions.Count > 500, "paging should fetch more than one page");
        }
        else
        {
            var h = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "plaid-sandbox-holdings.json")))!;
            var t = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "plaid-sandbox-investment-transactions.json")))!;
            data = new PlaidInvestmentData(PlaidClient.ParseAccounts(h), PlaidClient.ParseSecurities(h), PlaidClient.ParseHoldings(h),
                ((System.Text.Json.Nodes.JsonArray)t["investment_transactions"]!).Select(x => PlaidClient.ParseInvestmentTransaction(x!)!).ToList());
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var first = await sync.StoreAsync(inst, data, today);
        Assert.Equal(2, first.Accounts); // the IRA and the 401k
        Assert.Equal(13, first.Holdings);
        Assert.Equal(data.Transactions.Count(x => x.CancelTransactionId is null), first.TransactionsAdded);
        var again = await sync.StoreAsync(inst, data, today);
        Assert.Equal(0, again.TransactionsAdded); // idempotent

        // Investment accounts were typed: the 401k and the IRA are Retirement accounts.
        var all = await accounts.ListAllAsync();
        var cats = await accounts.ListCategoriesAsync();
        var retirement = cats.Single(c => c.Name == "Retirement").Id;
        Assert.All(all, a => Assert.Equal(retirement, a.CategoryId));
        Assert.Contains(all, a => a.AccountSubtype == "401k");

        var settings = new HoardSettings();
        var service = new PortfolioService(investments, accounts, institutions, new ReportRepository(factory), settings);
        var report = await service.BuildAsync(null);
        Assert.Equal(13, report.Holdings.Count);
        Assert.True(report.TotalValue > 20000m);
        Assert.Contains(report.ByAssetClass, s => s.Name == "Cash");
        Assert.NotEmpty(report.History);
        Assert.Equal(Math.Round(report.TotalValue, 2), report.History[^1].Value);
        Assert.Contains(report.ByTaxTreatment, s => s.Name == "Tax-deferred");

        // Manual account with holdings, then a targets round-trip.
        var manual = new ManualInvestmentService(institutions, accounts, investments);
        var hsa = await manual.AddAccountAsync("HSA (manual)", "hsa", null);
        await manual.SetHoldingsAsync(hsa, [new HoldingEntry("VTI", "Vanguard Total Stock Market ETF", 10, 250m, null, 2000m), new HoldingEntry(null, "Cash", 0, null, 500m, null, "cash")], InvestmentSource.Manual);
        Assert.Equal(3000m, (await accounts.ListAllAsync()).Single(a => a.Id == hsa).Balance);
        await investments.SaveTargetsAsync([new() { AssetClass = AssetClass.UsStocks, TargetPct = 60 }, new() { AssetClass = AssetClass.Bonds, TargetPct = 40 }]);
        var withManual = await service.BuildAsync(null);
        Assert.Equal(report.TotalValue + 3000m, withManual.TotalValue);
        Assert.Contains(withManual.Drift, d => d.AssetClass == AssetClass.Bonds && d.TargetPct == 40);
        Assert.Contains(withManual.ByTaxTreatment, s => s.Name == "Roth / tax-free" && s.Value == 3000m);
    }

    [Fact]
    public async Task Demo_database_gets_portfolios_that_add_up()
    {
        if (string.IsNullOrEmpty(Conn)) return;
        await ResetAsync(Conn);
        var factory = new MySqlConnectionFactory(Conn);
        await new SchemaMigrator(factory).MigrateAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var summary = await new Hoard.Core.Data.Demo.DemoDataSeeder(factory, new Hoard.Core.Security.InMemorySecretProtector(), today).SeedAsync();
        Assert.True(summary.InvestmentTransactions > 300);

        var accounts = new AccountRepository(factory);
        var service = new PortfolioService(new InvestmentRepository(factory), accounts, new InstitutionRepository(factory), new ReportRepository(factory), new HoardSettings());
        var report = await service.BuildAsync(today.AddMonths(-12));
        var investedBalances = (await accounts.ListAllAsync())
            .Where(a => a.Name is "Jordan 401(k)" or "Jordan Traditional IRA" or "Casey Roth IRA" or "Joint Brokerage" or "Health Savings Account" or "Riley 529 Plan" or "Avery 529 Plan")
            .Sum(a => a.Balance);
        Assert.Equal(Math.Round(investedBalances, 0), Math.Round(report.TotalValue, 0), 0);
        Assert.Equal(6, report.Drift.Count); // five targets, plus real estate (held, no target)
        Assert.Contains(report.Drift, d => d.AssetClass == AssetClass.RealEstate && d.TargetPct == 0);
        Assert.True(report.GrowthIndex.Count > 40, $"growth index has {report.GrowthIndex.Count} points");
        Assert.True(report.GrowthIndex[^1].Benchmark is not null, $"benchmark missing; {report.GrowthIndex.Count(p => p.Benchmark is not null)} points with a benchmark, last date {report.GrowthIndex[^1].Date}");
        Assert.True(report.Total.NetContributions > 40000m); // 12 months of contributions
        Assert.True(report.TrailingYearIncome > 1000m);
        Assert.InRange(report.History[0].Value, report.TotalValue * 0.5m, report.TotalValue * 1.2m);
        Assert.Equal(0, report.History.Count(p => p.Value < 0));
    }

    [Fact]
    public async Task Bank_categories_and_ai_rules_round_trip_through_mysql()
    {
        if (string.IsNullOrEmpty(Conn)) return;
        await ResetAsync(Conn);
        var factory = new MySqlConnectionFactory(Conn);
        Assert.Contains("0014_ai_categorization.sql", await new SchemaMigrator(factory).MigrateAsync());

        var institutions = new InstitutionRepository(factory);
        var accounts = new AccountRepository(factory);
        var transactions = new TransactionRepository(factory);
        var categories = new CategoryRepository(factory);
        var inst = new Institution { Name = "Sandbox Bank", Provider = ProviderKind.Plaid, CreatedAtUtc = DateTime.UtcNow };
        inst.Id = await institutions.InsertAsync(inst);
        var accountId = await accounts.UpsertAsync(new Account { InstitutionId = inst.Id, ExternalId = "acc", Name = "Card", Currency = "USD", BalanceDateUtc = DateTime.UtcNow });

        Transaction Tx(string id, string desc, string? bank) => new()
        {
            AccountId = accountId, ExternalId = id, PostedAtUtc = DateTime.UtcNow.Date, Amount = -4.5m, Description = desc,
            ProviderCategory = bank, Fingerprint = id,
        };
        Assert.Equal(UpsertOutcome.Inserted, await transactions.UpsertAsync(Tx("t1", "BLUE BOTTLE 0042", "FOOD_AND_DRINK_COFFEE")));
        Assert.Equal(UpsertOutcome.Inserted, await transactions.UpsertAsync(Tx("t2", "MYSTERY 77", null)));
        // A later download without a category keeps the one already stored.
        await transactions.UpsertAsync(Tx("t1", "BLUE BOTTLE 0042", null)); // checked below: provider_category survives

        var result = await new Categorization.CategorizationService(categories, transactions, NullLogger<Categorization.CategorizationService>.Instance).CategorizeNewAsync();
        Assert.Equal(1, result.FromProvider);

        var candidates = await transactions.ListForCategorizationAsync(includeRuleAssigned: true, includeImported: true, institutionId: null);
        var coffee = candidates.Single(c => c.Description.StartsWith("BLUE"));
        Assert.Equal((CategorySource.Provider, "FOOD_AND_DRINK_COFFEE"), (coffee.CategorySource, coffee.ProviderCategory));
        Assert.True(coffee.CreatedAtUtc > DateTime.UtcNow.AddMinutes(-5));
        // The post-sync pass does not return bank- or AI-categorized rows.
        Assert.Single(await transactions.ListForCategorizationAsync(includeRuleAssigned: false, includeImported: false, institutionId: null));

        var ruleId = await categories.InsertRuleAsync(new CategoryRule { Pattern = "MYSTERY", CategoryId = coffee.CategoryId!.Value, Priority = 500, Origin = RuleOrigin.Ai });
        Assert.Equal(RuleOrigin.Ai, (await categories.ListRulesAsync()).Single(r => r.Id == ruleId).Origin);
        Assert.Equal("AI", (await categories.ListRuleRowsAsync()).Single(r => r.Id == ruleId).OriginText);
    }

    internal static async Task ResetAsync(string conn)
    {
        var csb = new MySqlConnectionStringBuilder(conn);
        var db = csb.Database;
        csb.Database = "";
        using var c = new MySqlConnection(csb.ConnectionString);
        await c.OpenAsync();
        await c.ExecuteAsync($"DROP DATABASE IF EXISTS `{db}`");
        await c.ExecuteAsync($"CREATE DATABASE `{db}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci");
    }

    private static async Task<string> SandboxItemAsync(PlaidAppKeys keys)
    {
        using var http = new HttpClient { BaseAddress = keys.BaseUri };
        var create = await http.PostAsync("sandbox/public_token/create", new StringContent(
            $$"""{"client_id":"{{keys.ClientId}}","secret":"{{keys.Secret}}","institution_id":"ins_109508","initial_products":["transactions","investments"]}""",
            System.Text.Encoding.UTF8, "application/json"));
        var publicToken = System.Text.Json.Nodes.JsonNode.Parse(await create.Content.ReadAsStringAsync())!["public_token"]!.GetValue<string>();
        var (accessToken, _) = await new PlaidClient(new HttpClient()).ExchangePublicTokenAsync(keys, publicToken);
        return accessToken;
    }
}

/// <summary>Live check of the free price service; runs only when HOARD_TEST_PRICES=1 (it sends one ticker symbol).</summary>
public class PriceProviderLiveTests
{
    [Fact]
    public async Task Downloads_daily_closes_from_the_free_service()
    {
        if (Environment.GetEnvironmentVariable("HOARD_TEST_PRICES") != "1") return;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Hoard");
        var provider = new YahooChartPriceProvider(http);
        var bars = await provider.GetDailyAsync("VTI", DateOnly.FromDateTime(DateTime.Today).AddDays(-40));
        Assert.True(bars.Count > 15, $"{bars.Count} bars");
        Assert.All(bars, b => Assert.True(b.Close > 50m));
        Assert.True(bars[^1].Date >= DateOnly.FromDateTime(DateTime.Today).AddDays(-6));
        var fund = await provider.GetDailyAsync("FXAIX", DateOnly.FromDateTime(DateTime.Today).AddDays(-20)); // a mutual fund
        Assert.NotEmpty(fund);
    }
}
