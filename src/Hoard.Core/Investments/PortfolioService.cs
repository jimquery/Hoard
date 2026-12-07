using Hoard.Core.Configuration;
using Hoard.Core.Data;
using Hoard.Core.Domain;
using Hoard.Core.Reporting;

namespace Hoard.Core.Investments;

/// <summary>
/// Loads the investment data once and hands it to <see cref="PortfolioAnalytics"/>: the investment accounts (every
/// account with holdings, plus untyped-holdings accounts of the Investment, Retirement and College Savings types,
/// valued by balance), securities, holdings, snapshots, transactions, prices and targets.
/// </summary>
public sealed class PortfolioService
{
    public const string BenchmarkKey = "benchmark:SPY";
    public const string BenchmarkTicker = "SPY";
    public const string BenchmarkName = "S&P 500 (SPY)";
    private static readonly string[] InvestmentTypes = ["Investment", "Retirement", "College Savings"];

    private readonly IInvestmentRepository _repo;
    private readonly IAccountRepository _accounts;
    private readonly IInstitutionRepository _institutions;
    private readonly IReportRepository _reports;
    private readonly HoardSettings _settings;

    public PortfolioService(IInvestmentRepository repo, IAccountRepository accounts, IInstitutionRepository institutions, IReportRepository reports, HoardSettings settings)
    {
        _repo = repo;
        _accounts = accounts;
        _institutions = institutions;
        _reports = reports;
        _settings = settings;
    }

    public async Task<PortfolioData> LoadAsync(CancellationToken ct = default)
    {
        var holdings = await _repo.ListHoldingsAsync(ct);
        var withHoldings = holdings.Select(h => h.AccountId).ToHashSet();
        var summaries = await _accounts.ListSummariesAsync(includeHidden: false, ct);
        var all = (await _accounts.ListAllAsync(ct)).ToDictionary(a => a.Id);
        var institutions = (await _institutions.ListAsync(ct)).ToDictionary(i => i.Id);
        var accounts = summaries
            .Where(a => withHoldings.Contains(a.Id) || (a.CategoryName is { } c && InvestmentTypes.Contains(c, StringComparer.OrdinalIgnoreCase)))
            .Where(a => !(institutions.TryGetValue(a.InstitutionId, out var i) && i.Provider == ProviderKind.RealEstate))
            .Select(a =>
            {
                var acc = all.GetValueOrDefault(a.Id);
                var subtype = acc?.AccountSubtype;
                var treatment = acc?.TaxTreatment ?? (subtype is null ? GuessTreatment(a.Name, a.CategoryName) : TaxTreatments.FromSubtype(subtype));
                return new PortfolioAccount(a.Id, a.Name, a.InstitutionName, a.OwnerName, a.CategoryName, subtype, treatment, a.Balance,
                    institutions.TryGetValue(a.InstitutionId, out var inst) && inst.Provider == ProviderKind.Manual);
            }).ToList();
        var ids = accounts.Select(a => a.Id).ToHashSet();
        var balanceOnly = accounts.Where(a => !withHoldings.Contains(a.Id)).Select(a => a.Id).ToHashSet();
        var securities = await _repo.ListSecuritiesAsync(ct);
        var prices = await _repo.ListPricesAsync(null, ct);
        var benchmark = securities.FirstOrDefault(s => s.SourceKey == BenchmarkKey);
        var snapshots = balanceOnly.Count == 0 ? [] : (await _reports.ListSnapshotsAsync(ct)).Where(s => balanceOnly.Contains(s.AccountId))
            .Select(s => new BalanceSnapshot { AccountId = s.AccountId, AsOf = DateOnly.FromDateTime(s.AsOf), Balance = s.Balance }).ToList();
        return new PortfolioData
        {
            Accounts = accounts,
            Securities = securities.Where(s => s.SourceKey != BenchmarkKey).ToList(),
            Holdings = holdings.Where(h => ids.Contains(h.AccountId)).ToList(),
            Snapshots = (await _repo.ListSnapshotsAsync(null, ct)).Where(s => ids.Contains(s.AccountId)).ToList(),
            Transactions = (await _repo.ListTransactionsAsync(null, null, ct)).Where(t => ids.Contains(t.AccountId)).ToList(),
            Prices = prices.Where(p => benchmark is null || p.SecurityId != benchmark.Id).ToList(),
            BenchmarkPrices = benchmark is null ? [] : prices.Where(p => p.SecurityId == benchmark.Id).ToList(),
            BenchmarkName = BenchmarkName,
            Targets = await _repo.ListTargetsAsync(ct),
            BalanceSnapshots = snapshots,
            Today = DateOnly.FromDateTime(DateTime.Today),
        };
    }

    public async Task<PortfolioReport> BuildAsync(DateOnly? from, CancellationToken ct = default)
    {
        var data = await LoadAsync(ct);
        var threshold = _settings.Investments.DriftAlertThreshold <= 0 ? 5m : _settings.Investments.DriftAlertThreshold;
        return PortfolioAnalytics.Build(data, from, data.Today, threshold);
    }

    /// <summary>Accounts typed by hand with no provider subtype: "Roth" or "IRA"/"401k" in the name says enough.</summary>
    public static TaxTreatment GuessTreatment(string name, string? category)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("roth") || n.Contains("hsa") || n.Contains("529") || category == "College Savings") return TaxTreatment.TaxFree;
        if (n.Contains("401") || n.Contains("403") || n.Contains("457") || n.Contains("ira") || n.Contains("pension") || n.Contains("tsp")
            || category == "Retirement") return TaxTreatment.TaxDeferred;
        return TaxTreatment.Taxable;
    }
}
