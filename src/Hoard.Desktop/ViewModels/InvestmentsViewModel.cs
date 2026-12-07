using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hoard.Core.Advisor;
using Hoard.Core.Configuration;
using Hoard.Core.Data;
using Hoard.Core.Domain;
using Hoard.Core.Investments;
using Hoard.Desktop.Reports;
using Hoard.Desktop.Services;

namespace Hoard.Desktop.ViewModels;

/// <summary>
/// Backs the Investments page (v5): the "investments" ECharts dashboard (Reports/Web) with its tabs (overview,
/// holdings, performance, income and fees, allocation and targets, retirement, plans), and the native toolbar above it
/// (Investment advisor, manual accounts, file import, price refresh). The page asks for data and sends edits as JSON
/// messages; this view model answers from <see cref="PortfolioService"/>.
/// </summary>
public sealed partial class InvestmentsViewModel : ObservableObject, IWebDashboardBridge
{
    public const string Page = "investments";

    private readonly PortfolioService _portfolio;
    private readonly IInvestmentRepository _repo;
    private readonly IAccountRepository _accounts;
    private readonly IInstitutionRepository _institutions;
    private readonly IHouseholdRepository _household;
    private readonly PriceHistoryService _prices;
    private readonly ManualInvestmentService _manual;
    private readonly HoardSettings _settings;
    private readonly ThemeService _theme;

    public InvestmentsViewModel(PortfolioService portfolio, IInvestmentRepository repo, IAccountRepository accounts, IInstitutionRepository institutions,
        IHouseholdRepository household, PriceHistoryService prices, ManualInvestmentService manual, HoardSettings settings, ThemeService theme)
    {
        _portfolio = portfolio;
        _repo = repo;
        _accounts = accounts;
        _institutions = institutions;
        _household = household;
        _prices = prices;
        _manual = manual;
        _settings = settings;
        _theme = theme;
        theme.Changed += () => Post(WebDashboard.ThemeMessage(theme));
    }

    public event Action<string>? PostToWeb;
    /// <summary>Raised after an edit that changes balances or targets, so other pages refresh.</summary>
    public event Action? DataChanged;

    /// <summary>Set by the view: dialogs the toolbar and the page open.</summary>
    public Func<Task>? OpenAdvisor { get; set; }
    public Func<Task>? OpenManualAccount { get; set; }
    public Func<Task>? OpenEditHoldings { get; set; }
    public Func<Task>? OpenImport { get; set; }
    public Action? OpenSettings { get; set; }

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "";

    public void NotifyDataChanged() => DataChanged?.Invoke();

    /// <summary>Data changed elsewhere (a sync, an import): the page reloads on view.</summary>
    public Task LoadAsync()
    {
        Post(new { type = "refresh" });
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task RefreshPricesAsync()
    {
        if (!_prices.Enabled) { Status = "Price history is turned off (Settings › Investments)."; return; }
        IsBusy = true;
        Status = $"Downloading prices from {_prices.ProviderName}…";
        try
        {
            var n = await _prices.RefreshAsync(force: true);
            await _manual.RefreshBalancesAsync();
            SettingsStore.Save(_settings);
            Status = n == 0 ? "Prices are up to date." : $"Updated prices for {n} securit{(n == 1 ? "y" : "ies")}.";
            await LoadAsync();
            DataChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Status = "Prices could not be downloaded: " + ex.Message;
            ErrorLog.Write(ex, "Price history");
        }
        finally { IsBusy = false; }
    }

    [RelayCommand] private Task AdvisorAsync() => OpenAdvisor?.Invoke() ?? Task.CompletedTask;
    [RelayCommand] private Task ManualAccountAsync() => OpenManualAccount?.Invoke() ?? Task.CompletedTask;
    [RelayCommand] private Task EditHoldingsAsync() => OpenEditHoldings?.Invoke() ?? Task.CompletedTask;
    [RelayCommand] private Task ImportAsync() => OpenImport?.Invoke() ?? Task.CompletedTask;

    public async Task HandleWebMessageAsync(string json)
    {
        long? id = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("id", out var idEl) && idEl.TryGetInt64(out var i)) id = i;
            var kind = root.TryGetProperty("kind", out var k) ? k.GetString() : null;
            var args = root.TryGetProperty("args", out var a) ? a.Clone() : default;
            switch (kind)
            {
                case "ready":
                    Post(WebDashboard.InitMessage(Page, _theme));
                    break;
                case "get":
                    IsBusy = true;
                    try { Reply(id, await BuildAsync(Months(args))); }
                    finally { IsBusy = false; }
                    break;
                case "setSecurity":
                    await _repo.SetSecurityDetailsAsync(args.GetProperty("securityId").GetInt64(),
                        Str(args, "assetClass") is { } cls && Enum.TryParse<AssetClass>(cls, out var c) ? c : null,
                        Num(args, "expenseRatioPercent") is { } er ? Math.Round(er / 100m, 6) : null);
                    Reply(id, null);
                    break;
                case "setTaxTreatment":
                    await _repo.SetTaxTreatmentAsync(args.GetProperty("accountId").GetInt64(),
                        Str(args, "treatment") is { } t && Enum.TryParse<TaxTreatment>(t, out var tt) ? tt : null);
                    Reply(id, null);
                    break;
                case "saveTargets":
                    var targets = new List<InvestmentTarget>();
                    if (args.TryGetProperty("targets", out var tg) && tg.ValueKind == JsonValueKind.Object)
                        foreach (var p in tg.EnumerateObject())
                            if (Enum.TryParse<AssetClass>(p.Name, out var cl) && p.Value.TryGetDecimal(out var pct) && pct > 0) targets.Add(new() { AssetClass = cl, TargetPct = pct });
                    if (targets.Count > 0 && Math.Abs(targets.Sum(x => x.TargetPct) - 100m) > 0.5m)
                        throw new InvalidOperationException($"The targets add up to {targets.Sum(x => x.TargetPct):0.#}%; they must add up to 100%.");
                    await _repo.SaveTargetsAsync(targets);
                    if (Num(args, "threshold") is { } th && th > 0) { _settings.Investments.DriftAlertThreshold = th; SettingsStore.Save(_settings); }
                    Reply(id, null);
                    DataChanged?.Invoke();
                    break;
                case "retirement":
                    Reply(id, await RetirementAsync(args));
                    break;
                case "plan":
                    var plan = (await _repo.ListPlansAsync()).FirstOrDefault(x => x.Id == args.GetProperty("id").GetInt64());
                    Reply(id, plan is null ? null : new { plan.Id, plan.Title, created = plan.CreatedAtUtc.ToLocalTime(), markdown = plan.PlanMarkdown, targets = InvestmentWizard.TargetsOf(plan).ToDictionary(t => t.AssetClass.ToString(), t => t.TargetPct) });
                    break;
                case "deletePlan":
                    await _repo.DeletePlanAsync(args.GetProperty("id").GetInt64());
                    Reply(id, null);
                    break;
                case "applyPlanTargets":
                    var source = (await _repo.ListPlansAsync()).FirstOrDefault(x => x.Id == args.GetProperty("id").GetInt64())
                        ?? throw new InvalidOperationException("That plan no longer exists.");
                    var planTargets = InvestmentWizard.TargetsOf(source);
                    if (planTargets.Count == 0) throw new InvalidOperationException("That plan has no target allocation.");
                    await _repo.SaveTargetsAsync(planTargets);
                    Reply(id, null);
                    DataChanged?.Invoke();
                    break;
                case "action":
                    Reply(id, null);
                    switch (Str(args, "name"))
                    {
                        case "advisor": await AdvisorAsync(); break;
                        case "manual": await ManualAccountAsync(); break;
                        case "holdings": await EditHoldingsAsync(); break;
                        case "import": await ImportAsync(); break;
                        case "prices": await RefreshPricesAsync(); break;
                        case "settings": OpenSettings?.Invoke(); break;
                    }
                    break;
                case "error":
                    ErrorLog.Write(new InvalidOperationException(args.ToString()), "Investments dashboard script");
                    break;
                default:
                    throw new InvalidOperationException($"Unknown message \"{kind}\".");
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Investments");
            if (id is not null) Post(new { id, ok = false, error = ex.Message });
            else Status = ex.Message;
        }
    }

    private static int? Months(JsonElement args) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty("months", out var m) && m.ValueKind == JsonValueKind.Number && m.GetInt32() > 0 ? m.GetInt32() : null;
    private static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static decimal? Num(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;

    private async Task<int> DefaultAgeAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var adults = (await _household.ListAsync()).Select(m => m.AgeOn(today)).Where(a => a is >= 18).Select(a => a!.Value).ToList();
        return adults.Count == 0 ? 40 : adults.Max();
    }

    private async Task<object> RetirementAsync(JsonElement args)
    {
        var report = await _portfolio.BuildAsync(null);
        var s = _settings.Investments;
        var age = (int)(Num(args, "currentAge") ?? await DefaultAgeAsync());
        var retire = (int)(Num(args, "retirementAge") ?? s.RetirementAge ?? 65);
        var end = (int)(Num(args, "endAge") ?? 95);
        var monthly = Num(args, "monthly") ?? s.MonthlyContribution ?? 0m;
        var spending = Num(args, "spending") ?? s.AnnualSpendingInRetirement ?? Math.Round(report.TotalValue * 0.04m, -3);
        var equity = Num(args, "stockPercent") is { } sp ? sp / 100m : report.EquityShare;
        if (Num(args, "retirementAge") is not null) { s.RetirementAge = retire; s.MonthlyContribution = monthly; s.AnnualSpendingInRetirement = spending; SettingsStore.Save(_settings); }
        var cash = report.TotalValue == 0 ? 0 : report.CashValue / report.TotalValue;
        var r = RetirementProjection.Run(new RetirementInputs(report.TotalValue, monthly, Math.Clamp(age, 18, 100), Math.Clamp(retire, age, 100), Math.Clamp(end, age + 1, 110),
            spending, Math.Min(equity, 1m - cash), cash));
        return new
        {
            inputs = new { currentAge = age, retirementAge = retire, endAge = end, monthly, spending, stockPercent = Math.Round(equity * 100m, 0), value = report.TotalValue },
            years = r.Years.Select(y => new { age = y.Age, year = y.Year, p10 = y.P10, p50 = y.P50, p90 = y.P90 }),
            success = r.SuccessRate, median = r.MedianAtRetirement, p10 = r.P10AtRetirement, p90 = r.P90AtRetirement,
            expected = r.ExpectedRealReturn, vol = r.Volatility, withdrawal = r.WithdrawalRate,
        };
    }

    private async Task<object> BuildAsync(int? months)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var r = await _portfolio.BuildAsync(months is { } m ? today.AddMonths(-m) : null);
        var accounts = (await _accounts.ListAllAsync()).ToDictionary(a => a.Id);
        var institutions = await _institutions.ListAsync();
        var manualInst = institutions.FirstOrDefault(i => i.Provider == ProviderKind.Manual)?.Id;
        var data = await _portfolio.LoadAsync();
        var plans = await _repo.ListPlansAsync();
        static object Slices(IEnumerable<Slice> s) => s.Select(x => new { name = x.Name, value = x.Value, weight = x.Weight });

        // Daily points thinned to at most ~420 for the charts (weekly over long ranges), keeping the last day.
        var hist = r.History;
        var step = Math.Max(1, (int)Math.Ceiling(hist.Count / 420.0));
        var thin = hist.Where((_, idx) => idx % step == 0 || idx == hist.Count - 1).ToList();

        return new
        {
            empty = r.IsEmpty,
            asOf = r.To, from = r.From,
            total = r.TotalValue, cost = r.TotalCostBasis, gain = r.UnrealizedGain, cash = r.CashValue, equity = r.EquityShare,
            changeDay = r.ChangeDay, changeMonth = r.ChangeMonth, changeYear = r.ChangeYear,
            holdings = r.Holdings.Select(h => new
            {
                accountId = h.AccountId, account = h.Account, institution = h.Institution, owner = h.Owner ?? "Unassigned", tax = TaxTreatments.Label(h.TaxTreatment),
                securityId = h.SecurityId, ticker = h.Ticker, name = h.Name, type = h.Type, cls = AssetClasses.Label(h.AssetClass), clsKey = h.AssetClass.ToString(),
                overridden = h.ClassOverridden, qty = h.Quantity, price = h.Price, priceAsOf = h.PriceAsOf, value = h.Value, cost = h.CostBasis, gain = h.Gain,
                gainPct = h.GainPct, weight = h.Weight, er = h.ExpenseRatio is { } e ? e * 100m : (decimal?)null, source = h.Source.ToString(),
            }),
            byClass = Slices(r.ByAssetClass), byAccount = Slices(r.ByAccount), byTax = Slices(r.ByTaxTreatment), byOwner = Slices(r.ByOwner),
            bySector = Slices(r.BySector), top = Slices(r.TopHoldings), top10 = r.Top10Weight,
            history = new { dates = thin.Select(p => p.Date), values = thin.Select(p => p.Value), contributions = thin.Select(p => p.NetContributions), estimatedDays = r.EstimatedDays, days = hist.Count },
            growth = new { dates = r.GrowthIndex.Select(p => p.Date), portfolio = r.GrowthIndex.Select(p => p.Portfolio), benchmark = r.GrowthIndex.Select(p => p.Benchmark), name = r.BenchmarkName },
            perf = new
            {
                total = Perf(r.Total),
                accounts = r.ByAccountPerformance.Select(Perf),
            },
            income = r.Income.Select(x => new { m = x.Month, div = x.Dividends, intr = x.Interest, cg = x.CapitalGains }),
            incomeBySec = r.IncomeBySecurity.Select(x => new { name = x.Name, ticker = x.Ticker, amt = x.Amount }),
            trailingIncome = r.TrailingYearIncome,
            fees = r.Fees.Select(x => new { m = x.Month, fees = x.Fees }),
            tradingFees = r.TradingAndAccountFees, fundExpenses = r.EstimatedFundExpenses, weightedEr = r.WeightedExpenseRatio * 100m, erCoverage = r.ExpenseRatioCoverage,
            realized = r.RealizedGains.Select(g => new { year = g.Year, proceeds = g.Proceeds, cost = g.CostBasis, gain = g.Gain }),
            drift = r.Drift.Select(d => new { clsKey = d.AssetClass.ToString(), name = d.Name, cur = d.CurrentPct, tgt = d.TargetPct, drift = d.DriftPct, toTarget = d.ValueToTarget, alert = d.Alert }),
            targets = data.Targets.ToDictionary(t => t.AssetClass.ToString(), t => t.TargetPct),
            driftThreshold = _settings.Investments.DriftAlertThreshold,
            concentration = r.Concentration.Select(c => new { name = c.Name, ticker = c.Ticker, weight = c.Weight, reason = c.Reason }),
            classes = AssetClasses.All.Select(c => new { key = c.ToString(), name = AssetClasses.Label(c) }),
            taxOptions = Enum.GetValues<TaxTreatment>().Select(t => new { key = t.ToString(), name = TaxTreatments.Label(t) }),
            accounts = data.Accounts.Select(a => new
            {
                id = a.Id, name = a.Name, institution = a.Institution, tax = a.TaxTreatment.ToString(), taxName = TaxTreatments.Label(a.TaxTreatment),
                taxOverridden = accounts.GetValueOrDefault(a.Id)?.TaxTreatment is not null, manual = accounts.GetValueOrDefault(a.Id)?.InstitutionId == manualInst,
                subtype = a.Subtype, value = a.Balance,
            }),
            plans = plans.Select(p => new { id = p.Id, title = p.Title, created = p.CreatedAtUtc.ToLocalTime(), hasTargets = !string.IsNullOrEmpty(p.TargetsJson) }),
            needsConsent = institutions.Count(i => i.Provider == ProviderKind.Plaid && i.InvestmentsStatus is InvestmentsStatus.NeedsConsent or InvestmentsStatus.Off),
            prices = new { enabled = _prices.Enabled, provider = _prices.ProviderName, last = _settings.Investments.LastPriceRefreshUtc },
        };

        static object Perf(AccountPerformance p) => new
        {
            accountId = p.AccountId, account = p.Account, start = p.StartValue, end = p.EndValue, contributions = p.NetContributions, growth = p.Growth,
            income = p.Income, fees = p.Fees, cumulative = p.CumulativeReturn, annualized = p.AnnualizedReturn,
        };
    }

    private void Reply(long? id, object? data)
    {
        if (id is not null) Post(new { id, ok = true, data });
    }

    private void Post(object message) => PostToWeb?.Invoke(WebDashboard.Serialize(message));
}
