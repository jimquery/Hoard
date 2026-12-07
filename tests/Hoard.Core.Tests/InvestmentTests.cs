using Xunit;
using Microsoft.Extensions.DependencyInjection;
using Hoard.Core;
using System.Text.Json.Nodes;
using Hoard.Core.Domain;
using Hoard.Core.Investments;
using Hoard.Core.Providers.Plaid;

namespace Hoard.Core.Tests;

public class AssetClassifierTests
{
    [Theory]
    [InlineData("equity", "Apple Inc.", "AAPL", AssetClass.UsStocks)]
    [InlineData("etf", "Vanguard Total Stock Market ETF", "VTI", AssetClass.UsStocks)]
    [InlineData("etf", "Vanguard Total International Stock ETF", "VXUS", AssetClass.InternationalStocks)]
    [InlineData("etf", "iShares Inc MSCI Brazil", "EWZ", AssetClass.InternationalStocks)]
    [InlineData("mutual fund", "Vanguard Total Bond Market Index Admiral", "VBTLX", AssetClass.Bonds)]
    [InlineData("mutual fund", "DoubleLine Total Return Bond Fund", "DBLTX", AssetClass.Bonds)]
    [InlineData("mutual fund", "T. Rowe Price Equity Income", "PRFDX", AssetClass.UsStocks)]
    [InlineData("mutual fund", "Vanguard Target Retirement 2045 Fund", "VTIVX", AssetClass.Balanced)]
    [InlineData("mutual fund", "Fidelity Freedom 2040 Fund", "FFFFX", AssetClass.Balanced)]
    [InlineData("etf", "Vanguard Real Estate ETF", "VNQ", AssetClass.RealEstate)]
    [InlineData("mutual fund", "Fidelity Government Money Market", "SPAXX", AssetClass.Cash)]
    [InlineData("cash", "U S Dollar", "CUR:USD", AssetClass.Cash)]
    [InlineData("cryptocurrency", "Bitcoin", "BTC", AssetClass.Crypto)]
    [InlineData("fixed income", "United States Treas Bills 0.000% 10/31/24", null, AssetClass.Bonds)]
    [InlineData("derivative", "Nflx Feb 01'18 $355 Call", "NFLX180201C00355000", AssetClass.Other)]
    [InlineData("mutual fund", "Matthews Pacific Tiger Fund Insti Class", "MIPTX", AssetClass.InternationalStocks)]
    public void Classifies_common_securities(string type, string name, string? ticker, AssetClass expected) =>
        Assert.Equal(expected, AssetClassifier.Classify(type, name, ticker));

    [Theory]
    [InlineData("401k", TaxTreatment.TaxDeferred)]
    [InlineData("ira", TaxTreatment.TaxDeferred)]
    [InlineData("roth", TaxTreatment.TaxFree)]
    [InlineData("roth 401k", TaxTreatment.TaxFree)]
    [InlineData("hsa", TaxTreatment.TaxFree)]
    [InlineData("529", TaxTreatment.TaxFree)]
    [InlineData("brokerage", TaxTreatment.Taxable)]
    [InlineData(null, TaxTreatment.Taxable)]
    public void Tax_treatment_follows_the_plaid_subtype(string? subtype, TaxTreatment expected) =>
        Assert.Equal(expected, TaxTreatments.FromSubtype(subtype));
}

public class PlaidInvestmentParsingTests
{
    private static JsonNode Load(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", name)))!;

    [Fact]
    public void Parses_the_sandbox_holdings_and_securities()
    {
        var resp = Load("plaid-sandbox-holdings.json");
        var holdings = PlaidClient.ParseHoldings(resp);
        var securities = PlaidClient.ParseSecurities(resp);
        Assert.Equal(13, holdings.Count);
        Assert.Equal(13, securities.Count);
        var sbsi = securities.Single(s => s.Ticker == "SBSI");
        Assert.Equal("equity", sbsi.Type);
        var h = holdings.Single(x => x.SecurityId == sbsi.SecurityId);
        Assert.Equal(213m, h.Quantity);
        Assert.Equal(7397.49m, h.Value);
        Assert.Equal(6390m, h.CostBasis);
        Assert.Contains(securities, s => s.Ticker == "CUR:USD" && s.IsCashEquivalent);
    }

    [Fact]
    public void Parses_investment_transactions_in_plaid_signs()
    {
        var resp = Load("plaid-sandbox-investment-transactions.json");
        var txs = (resp["investment_transactions"] as JsonArray)!.Select(t => PlaidClient.ParseInvestmentTransaction(t!)).Where(t => t is not null).ToList();
        Assert.Equal(120, txs.Count);
        var buy = txs.First(t => t!.Type == "buy")!;
        Assert.True(buy.Amount > 0 && buy.Quantity > 0);
        var sell = txs.First(t => t!.Type == "sell")!;
        Assert.True(sell.Amount < 0 && sell.Quantity < 0);
        Assert.Contains(txs, t => t!.Subtype == "dividend" && t.Amount < 0);
    }

    [Fact]
    public void Maps_investment_errors_to_problems()
    {
        static PlaidApiException Err(string code) => PlaidApiException.From(JsonNode.Parse($$"""{"error_type":"ITEM_ERROR","error_code":"{{code}}","error_message":"x"}"""), 400, "investments/holdings/get");
        Assert.Equal(PlaidInvestmentsProblem.NeedsConsent, PlaidInvestmentsException.From(Err("ADDITIONAL_CONSENT_REQUIRED"))!.Problem);
        Assert.Equal(PlaidInvestmentsProblem.NotAvailable, PlaidInvestmentsException.From(Err("NO_INVESTMENT_ACCOUNTS"))!.Problem);
        Assert.Equal(PlaidInvestmentsProblem.NotAvailable, PlaidInvestmentsException.From(Err("PRODUCTS_NOT_SUPPORTED"))!.Problem);
        Assert.Equal(PlaidInvestmentsProblem.NotReady, PlaidInvestmentsException.From(Err("PRODUCT_NOT_READY"))!.Problem);
        Assert.Null(PlaidInvestmentsException.From(Err("INTERNAL_SERVER_ERROR")));
    }
}

public class PortfolioAnalyticsTests
{
    private static readonly DateOnly Today = new(2026, 6, 30);

    private static InvestmentSecurity Sec(long id, string ticker, string name, string type) =>
        new() { Id = id, SourceKey = "ticker:" + ticker, Ticker = ticker, Name = name, SecurityType = type };

    private static InvestmentTransaction Tx(long id, long account, long? security, DateOnly day, string type, string? subtype, decimal qty, decimal? price, decimal amount) =>
        new() { Id = id, AccountId = account, SecurityId = security, TradeDate = day.ToDateTime(TimeOnly.MinValue), Type = type, Subtype = subtype, Name = type, Quantity = qty, Price = price, Amount = amount };

    /// <summary>One brokerage account: $10,000 contributed on Jan 2, 100 VTI bought at $100, now worth $120; 20 BND at $50, now $50.</summary>
    private static PortfolioData Sample(IReadOnlyList<InvestmentTarget>? targets = null)
    {
        var vti = Sec(1, "VTI", "Vanguard Total Stock Market ETF", "etf");
        var bnd = Sec(2, "BND", "Vanguard Total Bond Market ETF", "etf");
        var cash = Sec(3, "CUR:USD", "U S Dollar", "cash");
        var jan2 = new DateOnly(2026, 1, 2);
        return new PortfolioData
        {
            Accounts = [new PortfolioAccount(10, "Brokerage", "Summit", "Alex", "Investment", "brokerage", TaxTreatment.Taxable, 13000m, false)],
            Securities = [vti, bnd, cash],
            Holdings =
            [
                new Holding { AccountId = 10, SecurityId = 1, Quantity = 100, Price = 120, Value = 12000, CostBasis = 10000 },
                new Holding { AccountId = 10, SecurityId = 2, Quantity = 20, Price = 50, Value = 1000, CostBasis = 1000 },
                new Holding { AccountId = 10, SecurityId = 3, Quantity = 0, Price = 1, Value = 0 },
            ],
            Transactions =
            [
                Tx(1, 10, 3, jan2, "cash", "contribution", 0, 1, -11000m),
                Tx(2, 10, 1, jan2, "buy", "buy", 100, 100, 10000m),
                Tx(3, 10, 2, jan2, "buy", "buy", 20, 50, 1000m),
                Tx(4, 10, 1, new DateOnly(2026, 3, 15), "cash", "dividend", 0, null, -150m),
                Tx(5, 10, null, new DateOnly(2026, 3, 16), "fee", "account fee", 0, null, 150m),
            ],
            Prices =
            [
                new SecurityPrice { SecurityId = 1, AsOf = new DateTime(2026, 1, 2), Close = 100 },
                new SecurityPrice { SecurityId = 1, AsOf = new DateTime(2026, 4, 1), Close = 110 },
                new SecurityPrice { SecurityId = 1, AsOf = new DateTime(2026, 6, 30), Close = 120 },
            ],
            Targets = targets ?? [],
            Today = Today,
        };
    }

    [Fact]
    public void Totals_allocation_and_unrealized_gain()
    {
        var r = PortfolioAnalytics.Build(Sample(), null, Today);
        Assert.Equal(13000m, r.TotalValue);
        Assert.Equal(2000m, r.UnrealizedGain);
        Assert.Equal(11000m, r.TotalCostBasis);
        var stocks = r.ByAssetClass.Single(s => s.Name == "US stocks");
        Assert.Equal(12000m, stocks.Value);
        Assert.Equal(12m / 13m, stocks.Weight);
        Assert.Equal("Taxable", r.ByTaxTreatment.Single().Name);
    }

    [Fact]
    public void History_is_rebuilt_from_transactions_before_any_snapshot()
    {
        var r = PortfolioAnalytics.Build(Sample(), new DateOnly(2026, 1, 1), Today);
        // Jan 1: nothing owned yet (the contribution and buys happen on Jan 2).
        Assert.Equal(0m, r.History.First().Value);
        // Mid-February: 100 VTI at $100 (last price) + 20 BND at $50 + cash 0.
        var feb = r.History.Single(p => p.Date == new DateOnly(2026, 2, 15));
        Assert.Equal(11000m, feb.Value);
        Assert.True(feb.Estimated);
        // After April 1 the VTI price is $110.
        Assert.Equal(12000m, r.History.Single(p => p.Date == new DateOnly(2026, 4, 2)).Value);
        Assert.Equal(13000m, r.History.Last().Value);
        Assert.Equal(11000m, r.History.Last().NetContributions);
    }

    [Fact]
    public void Money_weighted_return_income_and_fees()
    {
        var r = PortfolioAnalytics.Build(Sample(), new DateOnly(2026, 1, 1), Today);
        Assert.Equal(11000m, r.Total.NetContributions);
        Assert.Equal(2000m, r.Total.Growth);
        Assert.Equal(150m, r.Total.Income);
        Assert.Equal(150m, r.Total.Fees);
        Assert.NotNull(r.Total.CumulativeReturn);
        Assert.InRange(r.Total.CumulativeReturn!.Value, 0.18m, 0.19m); // 2,000 on ~10,940 time-weighted capital
        Assert.Equal(150m, r.Income.Sum(m => m.Dividends));
        Assert.Single(r.IncomeBySecurity);
    }

    [Fact]
    public void Drift_against_targets_flags_beyond_threshold()
    {
        var r = PortfolioAnalytics.Build(Sample([new() { AssetClass = AssetClass.UsStocks, TargetPct = 60 }, new() { AssetClass = AssetClass.Bonds, TargetPct = 40 }]), null, Today, 5m);
        var stocks = r.Drift.Single(d => d.AssetClass == AssetClass.UsStocks);
        Assert.True(stocks.Alert);
        Assert.InRange(stocks.DriftPct, 32m, 33m); // 92.3% vs 60%
        Assert.Equal(13000m * 0.4m - 1000m, r.Drift.Single(d => d.AssetClass == AssetClass.Bonds).ValueToTarget);
    }

    [Fact]
    public void Concentration_flags_a_large_single_stock()
    {
        var d = Sample();
        var aapl = Sec(4, "AAPL", "Apple Inc.", "equity");
        var data = new PortfolioData
        {
            Accounts = d.Accounts, Securities = [.. d.Securities, aapl], Transactions = d.Transactions, Prices = d.Prices, Today = Today,
            Holdings = [.. d.Holdings, new Holding { AccountId = 10, SecurityId = 4, Quantity = 10, Price = 300, Value = 3000 }],
        };
        var r = PortfolioAnalytics.Build(data, null, Today);
        Assert.Contains(r.Concentration, c => c.Ticker == "AAPL");
    }

    [Fact]
    public void Realized_gain_uses_average_cost()
    {
        var d = Sample();
        // Sell 50 VTI at $115 on May 1: cost 50 × $100.
        var data = new PortfolioData
        {
            Accounts = d.Accounts, Securities = d.Securities, Prices = d.Prices, Today = Today,
            Holdings = [new Holding { AccountId = 10, SecurityId = 1, Quantity = 50, Price = 120, Value = 6000, CostBasis = 5000 }],
            Transactions = [.. d.Transactions, Tx(6, 10, 1, new DateOnly(2026, 5, 1), "sell", "sell", -50, 115, -5750m)],
        };
        var r = PortfolioAnalytics.Build(data, new DateOnly(2026, 1, 1), Today);
        var gain = Assert.Single(r.RealizedGains);
        Assert.Equal(2026, gain.Year);
        Assert.Equal(750m, gain.Gain);
    }

    [Fact]
    public void Xirr_matches_a_known_rate()
    {
        // −1000 now, +1100 in one year → 10%.
        var r = PortfolioAnalytics.Xirr([(0, -1000), (1, 1100)]);
        Assert.NotNull(r);
        Assert.InRange(r!.Value, 0.0999, 0.1001);
    }

    [Fact]
    public void Retirement_projection_is_deterministic_and_sensible()
    {
        var input = new RetirementInputs(500_000m, 1_500m, 45, 65, 95, 60_000m, 0.7m);
        var a = RetirementProjection.Run(input);
        var b = RetirementProjection.Run(input);
        Assert.Equal(a.SuccessRate, b.SuccessRate);
        Assert.InRange(a.SuccessRate, 0.3m, 1m);
        Assert.True(a.P90AtRetirement > a.MedianAtRetirement && a.MedianAtRetirement > a.P10AtRetirement);
        Assert.Equal(51, a.Years.Count);
        var poor = RetirementProjection.Run(input with { CurrentValue = 10_000m, MonthlyContribution = 0m });
        Assert.True(poor.SuccessRate < a.SuccessRate);
    }
}

public class InvestmentCsvTests
{
    [Fact]
    public void Reads_a_positions_export_with_a_title_and_totals()
    {
        var csv = """
            Positions for account Brokerage ...1234 as of 06/30/2026

            Symbol,Description,Quantity,Last Price,Current Value,Cost Basis Total
            VTI,VANGUARD TOTAL STOCK MARKET ETF,100,$250.00,"$25,000.00","$20,000.00"
            SPAXX**,FIDELITY GOVERNMENT MONEY MARKET,,,"$1,234.56",
            Total,,,,"$26,234.56",
            """;
        var p = InvestmentCsvParser.Parse(new StringReader(csv));
        Assert.Equal(InvestmentFileKind.Holdings, p.Kind);
        Assert.Equal(2, p.Holdings.Count);
        var vti = p.Holdings[0];
        Assert.Equal("VTI", vti.Ticker);
        Assert.Equal(100m, vti.Quantity);
        Assert.Equal(25000m, vti.Value);
        Assert.Equal(20000m, vti.CostBasis);
        Assert.Equal("cash", p.Holdings[1].Type);
    }

    [Fact]
    public void Reads_an_activity_export_into_plaid_signs()
    {
        var csv = """
            Run Date,Action,Symbol,Description,Quantity,Price,Amount
            01/02/2024,YOU BOUGHT VANGUARD TOTAL STOCK MKT,VTI,VANGUARD TOTAL STOCK MKT,10,220.00,-2200.00
            03/15/2024,DIVIDEND RECEIVED VANGUARD TOTAL STOCK MKT,VTI,VANGUARD TOTAL STOCK MKT,,,8.50
            04/01/2024,YOU SOLD VANGUARD TOTAL STOCK MKT,VTI,VANGUARD TOTAL STOCK MKT,-5,240.00,1200.00
            05/01/2024,Electronic Funds Transfer Received,,CASH,,,500.00
            06/01/2024,Something odd happened,,MISC,,,1.00
            """;
        var p = InvestmentCsvParser.Parse(new StringReader(csv));
        Assert.Equal(InvestmentFileKind.Transactions, p.Kind);
        Assert.Equal(4, p.Transactions.Count);
        Assert.Single(p.Problems);
        var buy = p.Transactions[0];
        Assert.Equal(("buy", 2200m, 10m), (buy.Type, buy.Amount, buy.Quantity));
        var div = p.Transactions[1];
        Assert.Equal(("cash", "dividend", -8.50m), (div.Type, div.Subtype, div.Amount));
        var sell = p.Transactions[2];
        Assert.Equal(("sell", -1200m, -5m), (sell.Type, sell.Amount, sell.Quantity));
        Assert.Equal("contribution", p.Transactions[3].Subtype);
        Assert.Equal(-500m, p.Transactions[3].Amount);
    }
}

public class PriceHistoryTests
{
    [Fact]
    public void Parses_a_chart_response()
    {
        var json = JsonNode.Parse("""
            {"chart":{"result":[{"meta":{"gmtoffset":-18000},"timestamp":[1767364200,1767623400,1767709800],
             "indicators":{"quote":[{"close":[100.5,null,102.25]}],"adjclose":[{"adjclose":[99.5,null,101.25]}]}}]}}
            """);
        var bars = YahooChartPriceProvider.Parse(json);
        Assert.Equal(2, bars.Count);
        Assert.Equal(100.5m, bars[0].Close);
        Assert.Equal(101.25m, bars[1].AdjClose);
        Assert.True(bars[0].Date < bars[1].Date);
    }

    [Theory]
    [InlineData("VTI", "etf", "VTI")]
    [InlineData("BRK.B", "equity", "BRK-B")]
    [InlineData("BTC", "cryptocurrency", "BTC-USD")]
    [InlineData("CUR:USD", "cash", null)]
    [InlineData("NFLX180201C00355000", "derivative", null)]
    [InlineData(null, "fixed income", null)]
    public void Chooses_what_to_look_up(string? ticker, string type, string? expected) =>
        Assert.Equal(expected, PriceHistoryService.LookupSymbol(new InvestmentSecurity { Ticker = ticker, SecurityType = type, Name = "x" }));
}

public class InvestmentWizardTests
{
    [Fact]
    public void Reads_the_targets_block_and_strips_it_from_the_plan()
    {
        var answer = "## Summary\nHold more bonds.\n\n```json\n{\"targets\": {\"UsStocks\": 50, \"InternationalStocks\": 20, \"Bonds\": 25, \"Cash\": 5}}\n```\n";
        var (md, targets) = Advisor.InvestmentWizard.ParsePlan(answer);
        Assert.Equal("## Summary\nHold more bonds.", md);
        Assert.Equal(4, targets.Count);
        Assert.Equal(25m, targets.Single(t => t.AssetClass == AssetClass.Bonds).TargetPct);
    }

    [Fact]
    public void Normalizes_targets_that_do_not_add_up_and_ignores_unknown_classes()
    {
        var (_, targets) = Advisor.InvestmentWizard.ParsePlan("x\n```json\n{\"UsStocks\": 60, \"Bonds\": 30, \"Gold\": 10}\n```");
        Assert.Equal(2, targets.Count);
        Assert.Equal(100m, Math.Round(targets.Sum(t => t.TargetPct), 0));
        Assert.Equal(66.67m, targets.Single(t => t.AssetClass == AssetClass.UsStocks).TargetPct);
    }

    [Fact]
    public void A_plan_without_a_block_has_no_targets()
    {
        var (md, targets) = Advisor.InvestmentWizard.ParsePlan("Just text.");
        Assert.Equal("Just text.", md);
        Assert.Empty(targets);
    }

    [Theory]
    [InlineData(1, "Conservative")]
    [InlineData(2, "Moderately conservative")]
    [InlineData(3, "Growth")]
    [InlineData(4, "Aggressive growth")]
    public void Scores_the_questionnaire(int answer, string profile)
    {
        var answers = Advisor.RiskQuestionnaire.Questions.ToDictionary(q => q.Key, _ => answer);
        Assert.Equal(profile, Advisor.RiskQuestionnaire.Profile(Advisor.RiskQuestionnaire.Score(answers)).Profile);
    }

    [Fact]
    public void The_request_carries_the_answers_and_the_plan_menu()
    {
        var req = Advisor.InvestmentWizard.BuildRequest(new Advisor.InvestmentProfile
        {
            Goals = ["Retirement"], Age = 41, RetirementAge = 62, MonthlyContribution = 1500m,
            RiskAnswers = Advisor.RiskQuestionnaire.Questions.ToDictionary(q => q.Key, _ => 3), PlanFundMenu = "FXAIX Fidelity 500 Index 0.015%",
        });
        Assert.Contains("My age: 41", req);
        Assert.Contains("Planned retirement age: 62", req);
        Assert.Contains("$1,500", req);
        Assert.Contains("score 15 of 20", req);
        Assert.Contains("FXAIX Fidelity 500 Index", req);
        Assert.Contains("suggest specific funds", req);
    }
}

public class InvestmentServiceWiringTests
{
    [Fact]
    public void Core_services_resolve_with_the_investment_parts_wired_in()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddSingleton<Hoard.Core.Security.ISecretProtector>(new Hoard.Core.Security.InMemorySecretProtector());
        services.AddLogging();
        services.AddHoardCore(new Hoard.Core.Configuration.HoardSettings());
        services.AddSingleton<Hoard.Core.Data.IDbConnectionFactory>(new Hoard.Core.Data.MySqlConnectionFactory("Server=127.0.0.1;Port=1;Database=none")); // never opened
        using var sp = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services,
            new Microsoft.Extensions.DependencyInjection.ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        Assert.NotNull(sp.GetRequiredService<Hoard.Core.Sync.SyncService>());
        Assert.NotNull(sp.GetRequiredService<Hoard.Core.Advisor.FinancialToolbox>());
        Assert.NotNull(sp.GetRequiredService<Hoard.Core.Reporting.Weekly.WeeklyReportService>());
        Assert.NotNull(sp.GetRequiredService<PriceHistoryService>());
        Assert.NotNull(sp.GetRequiredService<ManualInvestmentService>());
        Assert.NotNull(sp.GetRequiredService<InvestmentImportService>());
        Assert.Contains(Hoard.Core.Advisor.FinancialToolbox.Definitions, d => d.Name == "get_investment_portfolio");
    }
}
