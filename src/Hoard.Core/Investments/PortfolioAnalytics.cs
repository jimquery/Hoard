using Hoard.Core.Domain;

namespace Hoard.Core.Investments;

/// <summary>An investment account as the analytics see it.</summary>
public sealed record PortfolioAccount(
    long Id,
    string Name,
    string Institution,
    string? Owner,
    string? Category,
    string? Subtype,
    TaxTreatment TaxTreatment,
    decimal Balance,
    bool IsManual);

/// <summary>Everything the analytics read, loaded once by <see cref="PortfolioService"/>.</summary>
public sealed class PortfolioData
{
    public IReadOnlyList<PortfolioAccount> Accounts { get; init; } = [];
    public IReadOnlyList<InvestmentSecurity> Securities { get; init; } = [];
    public IReadOnlyList<Holding> Holdings { get; init; } = [];
    public IReadOnlyList<HoldingSnapshot> Snapshots { get; init; } = [];
    public IReadOnlyList<InvestmentTransaction> Transactions { get; init; } = [];
    public IReadOnlyList<SecurityPrice> Prices { get; init; } = [];
    public IReadOnlyList<InvestmentTarget> Targets { get; init; } = [];
    /// <summary>Balance history of investment accounts that have no holdings (valued by balance alone).</summary>
    public IReadOnlyList<BalanceSnapshot> BalanceSnapshots { get; init; } = [];
    /// <summary>Daily prices of the comparison index (S&amp;P 500 ETF), when price history is on.</summary>
    public IReadOnlyList<SecurityPrice> BenchmarkPrices { get; init; } = [];
    public string? BenchmarkName { get; init; }
    public DateOnly Today { get; init; } = DateOnly.FromDateTime(DateTime.Today);
}

public sealed record HoldingRow(
    long AccountId, string Account, string Institution, string? Owner, TaxTreatment TaxTreatment,
    long SecurityId, string? Ticker, string Name, string? Type, AssetClass AssetClass, bool ClassOverridden,
    decimal Quantity, decimal? Price, DateTime? PriceAsOf, decimal Value, decimal? CostBasis, decimal? Gain, decimal? GainPct,
    decimal Weight, decimal? ExpenseRatio, string? Sector, InvestmentSource Source);

public sealed record Slice(string Name, decimal Value, decimal Weight);

public sealed record ValuePoint(DateOnly Date, decimal Value, decimal NetContributions, bool Estimated);

public sealed record AccountPerformance(long AccountId, string Account, decimal StartValue, decimal EndValue, decimal NetContributions,
    decimal Growth, decimal Income, decimal Fees, decimal? CumulativeReturn, decimal? AnnualizedReturn);

public sealed record IncomeMonth(DateOnly Month, decimal Dividends, decimal Interest, decimal CapitalGains);

public sealed record SecurityIncome(string Name, string? Ticker, decimal Amount);

public sealed record FeeMonth(DateOnly Month, decimal Fees);

public sealed record RealizedGain(int Year, decimal Proceeds, decimal CostBasis, decimal Gain);

public sealed record DriftRow(AssetClass AssetClass, string Name, decimal CurrentPct, decimal TargetPct, decimal DriftPct, decimal ValueToTarget, bool Alert);

public sealed record ConcentrationFlag(string Name, string? Ticker, decimal Weight, string Reason);

public sealed record IndexPoint(DateOnly Date, decimal Portfolio, decimal? Benchmark);

/// <summary>The investment reports' figures for one range.</summary>
public sealed class PortfolioReport
{
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public decimal TotalValue { get; init; }
    public decimal? TotalCostBasis { get; init; }
    public decimal? UnrealizedGain { get; init; }
    public decimal CashValue { get; init; }
    public IReadOnlyList<HoldingRow> Holdings { get; init; } = [];
    public IReadOnlyList<Slice> ByAssetClass { get; init; } = [];
    public IReadOnlyList<Slice> ByAccount { get; init; } = [];
    public IReadOnlyList<Slice> ByTaxTreatment { get; init; } = [];
    public IReadOnlyList<Slice> ByOwner { get; init; } = [];
    public IReadOnlyList<Slice> BySector { get; init; } = [];
    public IReadOnlyList<Slice> TopHoldings { get; init; } = [];
    public decimal EquityShare { get; init; }
    public IReadOnlyList<ValuePoint> History { get; init; } = [];
    public int EstimatedDays { get; init; }
    public IReadOnlyList<IndexPoint> GrowthIndex { get; init; } = [];
    public string? BenchmarkName { get; init; }
    public AccountPerformance Total { get; init; } = new(0, "All accounts", 0, 0, 0, 0, 0, 0, null, null);
    public IReadOnlyList<AccountPerformance> ByAccountPerformance { get; init; } = [];
    public IReadOnlyList<IncomeMonth> Income { get; init; } = [];
    public IReadOnlyList<SecurityIncome> IncomeBySecurity { get; init; } = [];
    public decimal TrailingYearIncome { get; init; }
    public IReadOnlyList<FeeMonth> Fees { get; init; } = [];
    public decimal TradingAndAccountFees { get; init; }
    /// <summary>Σ value × expense ratio, for the holdings whose ratio the user entered.</summary>
    public decimal EstimatedFundExpenses { get; init; }
    public decimal WeightedExpenseRatio { get; init; }
    public decimal ExpenseRatioCoverage { get; init; }
    public IReadOnlyList<RealizedGain> RealizedGains { get; init; } = [];
    public IReadOnlyList<DriftRow> Drift { get; init; } = [];
    public IReadOnlyList<ConcentrationFlag> Concentration { get; init; } = [];
    public decimal Top10Weight { get; init; }
    public decimal ChangeDay { get; init; }
    public decimal ChangeMonth { get; init; }
    public decimal ChangeYear { get; init; }
    public bool IsEmpty => Holdings.Count == 0 && TotalValue == 0;
}

/// <summary>
/// The investment analysis: pure functions over <see cref="PortfolioData"/>.
///
/// Value history: Plaid only ever reports today's positions, so each day before the first snapshot is rebuilt by
/// walking the transactions backwards from the current holdings (a buy after that day was not yet owned; a sale had
/// not happened). A day with a stored snapshot uses it as recorded. Prices come from the price history, else the
/// nearest snapshot or trade price, else today's. Days rebuilt this way are counted as estimated.
///
/// Returns: money-weighted (the annualized rate that turns the starting value and every contribution and withdrawal
/// into the ending value, XIRR) per account and overall, and a time-weighted growth index (daily returns net of flows)
/// for comparison with the S&amp;P 500. Contributions are external cash movements: Plaid's contribution, deposit and
/// withdrawal subtypes and transfers.
/// </summary>
public static class PortfolioAnalytics
{
    private static readonly HashSet<string> ContributionSubtypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "contribution", "deposit", "withdrawal", "transfer", "send", "request", "rollover", "distribution", "loan payment", "adjustment",
    };
    private static readonly HashSet<string> DividendSubtypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "dividend", "qualified dividend", "non-qualified dividend", "dividend reinvestment", "return of principal", "tax-exempt dividend",
    };
    private static readonly HashSet<string> CapGainSubtypes = new(StringComparer.OrdinalIgnoreCase) { "long-term capital gain", "short-term capital gain", "capital gain" };
    private static readonly HashSet<string> InterestSubtypes = new(StringComparer.OrdinalIgnoreCase) { "interest", "interest receivable", "interest reinvestment" };

    public static bool IsExternalFlow(InvestmentTransaction t) =>
        t.Type.Equals("transfer", StringComparison.OrdinalIgnoreCase) && t.SecurityId is null
        || (t.Type.Equals("cash", StringComparison.OrdinalIgnoreCase) && t.Subtype is not null && ContributionSubtypes.Contains(t.Subtype));

    public static bool IsDividend(InvestmentTransaction t) => t.Subtype is not null && DividendSubtypes.Contains(t.Subtype) && !t.Type.Equals("buy", StringComparison.OrdinalIgnoreCase);
    public static bool IsInterest(InvestmentTransaction t) => t.Subtype is not null && InterestSubtypes.Contains(t.Subtype);
    public static bool IsCapitalGainDistribution(InvestmentTransaction t) => t.Subtype is not null && CapGainSubtypes.Contains(t.Subtype);
    public static bool IsIncome(InvestmentTransaction t) => IsDividend(t) || IsInterest(t) || IsCapitalGainDistribution(t);

    /// <summary>Money the investor put in (+) or took out (−), from the account's point of view.</summary>
    public static decimal InvestorFlow(InvestmentTransaction t) => IsExternalFlow(t) ? -t.Amount : 0m;

    public static decimal FeeOf(InvestmentTransaction t) =>
        (t.Type.Equals("fee", StringComparison.OrdinalIgnoreCase) ? Math.Max(0m, t.Amount) : 0m) + Math.Max(0m, t.Fees ?? 0m);

    public static bool IsCash(InvestmentSecurity s) =>
        (s.Ticker ?? "").StartsWith("CUR:", StringComparison.OrdinalIgnoreCase) || string.Equals(s.SecurityType, "cash", StringComparison.OrdinalIgnoreCase);

    public static PortfolioReport Build(PortfolioData d, DateOnly? from, DateOnly to, decimal driftThreshold = 5m)
    {
        var secs = d.Securities.ToDictionary(s => s.Id);
        var accts = d.Accounts.ToDictionary(a => a.Id);
        var holdings = d.Holdings.Where(h => accts.ContainsKey(h.AccountId) && secs.ContainsKey(h.SecurityId)).ToList();
        var txs = d.Transactions.Where(t => accts.ContainsKey(t.AccountId)).OrderBy(t => t.TradeDate).ThenBy(t => t.Id).ToList();
        var withHoldings = holdings.Select(h => h.AccountId).ToHashSet();
        var balanceOnly = d.Accounts.Where(a => !withHoldings.Contains(a.Id)).ToList();

        // ---- holdings table and allocations (today)
        var total = holdings.Sum(h => h.EffectiveValue) + balanceOnly.Sum(a => a.Balance);
        var rows = holdings.Select(h =>
        {
            var s = secs[h.SecurityId];
            var a = accts[h.AccountId];
            var value = h.EffectiveValue;
            decimal? gain = h.CostBasis is { } cb && cb != 0 && !IsCash(s) ? value - cb : null;
            return new HoldingRow(a.Id, a.Name, a.Institution, a.Owner, a.TaxTreatment, s.Id, s.Ticker, s.Name, s.SecurityType, s.AssetClass,
                s.AssetClassOverride is not null, h.Quantity, h.Price, h.PriceAsOf, value, h.CostBasis, gain,
                gain is { } g && h.CostBasis is { } c && c != 0 ? g / Math.Abs(c) : null, total == 0 ? 0 : value / total, s.ExpenseRatio, s.Sector, h.Source);
        }).OrderByDescending(r => r.Value).ToList();

        var classValues = rows.GroupBy(r => r.AssetClass).ToDictionary(g => g.Key, g => g.Sum(r => r.Value));
        if (balanceOnly.Count > 0) classValues[AssetClass.Other] = classValues.GetValueOrDefault(AssetClass.Other) + balanceOnly.Sum(a => a.Balance);
        var byClass = classValues.Where(kv => kv.Value != 0).OrderByDescending(kv => kv.Value)
            .Select(kv => new Slice(AssetClasses.Label(kv.Key), kv.Value, Share(kv.Value, total))).ToList();
        var accountValues = d.Accounts.Select(a => (a, v: withHoldings.Contains(a.Id) ? rows.Where(r => r.AccountId == a.Id).Sum(r => r.Value) : a.Balance)).ToList();
        var byAccount = accountValues.Where(x => x.v != 0).OrderByDescending(x => x.v).Select(x => new Slice(x.a.Name, x.v, Share(x.v, total))).ToList();
        var byTax = accountValues.GroupBy(x => x.a.TaxTreatment).Select(g => new Slice(TaxTreatments.Label(g.Key), g.Sum(x => x.v), Share(g.Sum(x => x.v), total)))
            .Where(s => s.Value != 0).OrderByDescending(s => s.Value).ToList();
        var byOwner = accountValues.GroupBy(x => x.a.Owner ?? "Unassigned").Select(g => new Slice(g.Key, g.Sum(x => x.v), Share(g.Sum(x => x.v), total)))
            .Where(s => s.Value != 0).OrderByDescending(s => s.Value).ToList();
        var bySector = rows.Where(r => r.AssetClass is AssetClass.UsStocks or AssetClass.InternationalStocks or AssetClass.RealEstate)
            .GroupBy(r => !string.IsNullOrWhiteSpace(r.Sector) ? r.Sector! : r.Type is "etf" or "mutual fund" ? "Funds" : "Unknown sector")
            .Select(g => new Slice(g.Key, g.Sum(r => r.Value), Share(g.Sum(r => r.Value), total))).OrderByDescending(s => s.Value).ToList();
        var bySecurity = rows.GroupBy(r => r.SecurityId).Select(g => (row: g.First(), v: g.Sum(r => r.Value))).OrderByDescending(x => x.v).ToList();
        var top = bySecurity.Take(10).Select(x => new Slice(x.row.Ticker is { Length: > 0 } t && !t.StartsWith("CUR:") ? t : x.row.Name, x.v, Share(x.v, total))).ToList();
        var equity = total == 0 ? 0 : classValues.Sum(kv => kv.Value * AssetClasses.EquityShare(kv.Key)) / total;
        var costRows = rows.Where(r => r.CostBasis is not null && !IsCash(secs[r.SecurityId])).ToList();
        decimal? costBasis = costRows.Count == 0 ? null : costRows.Sum(r => r.CostBasis!.Value);
        decimal? unrealized = costRows.Count == 0 ? null : costRows.Sum(r => r.Value) - costBasis;

        // ---- history and performance
        var first = txs.Count > 0 ? DateOnly.FromDateTime(txs[0].TradeDate) : (DateOnly?)null;
        var firstSnap = d.Snapshots.Count > 0 ? DateOnly.FromDateTime(d.Snapshots.Min(s => s.AsOf)) : (DateOnly?)null;
        var earliest = new[] { first, firstSnap, d.BalanceSnapshots.Count > 0 ? DateOnly.FromDateTime(d.BalanceSnapshots.Min(b => b.AsOf.ToDateTime(TimeOnly.MinValue))) : null }
            .Where(x => x is not null).Select(x => x!.Value).DefaultIfEmpty(to).Min();
        // The day before the first activity, so the range opens empty and its first contribution counts as a flow.
        var start = from is { } f && f > earliest ? f : earliest.AddDays(-1);
        if (start > to) start = to;
        var series = ValueHistory(d, holdings, txs, secs, balanceOnly, start, to);
        var window = txs.Where(t => DateOnly.FromDateTime(t.TradeDate) > start && DateOnly.FromDateTime(t.TradeDate) <= to).ToList();

        var perAccount = d.Accounts.Select(a =>
        {
            var pts = series.ByAccount.GetValueOrDefault(a.Id);
            var startV = pts?.FirstOrDefault() ?? 0m;
            var endV = pts?.LastOrDefault() ?? 0m;
            var flows = window.Where(t => t.AccountId == a.Id && IsExternalFlow(t)).ToList();
            return Performance(a.Id, a.Name, start, to, startV, endV, flows, window.Where(t => t.AccountId == a.Id).ToList());
        }).Where(p => p.StartValue != 0 || p.EndValue != 0).OrderByDescending(p => p.EndValue).ToList();
        var totalPerf = Performance(0, "All accounts", start, to, series.Points.FirstOrDefault()?.Value ?? 0, series.Points.LastOrDefault()?.Value ?? 0,
            window.Where(IsExternalFlow).ToList(), window);

        // ---- income, fees, realized gains
        var income = window.Where(IsIncome).GroupBy(t => new DateOnly(t.TradeDate.Year, t.TradeDate.Month, 1)).OrderBy(g => g.Key)
            .Select(g => new IncomeMonth(g.Key, g.Where(IsDividend).Sum(t => -t.Amount), g.Where(IsInterest).Sum(t => -t.Amount), g.Where(IsCapitalGainDistribution).Sum(t => -t.Amount)))
            .ToList();
        var incomeBySec = window.Where(IsIncome).GroupBy(t => t.SecurityId)
            .Select(g => g.Key is { } id && secs.TryGetValue(id, out var s) ? new SecurityIncome(s.Name, s.Ticker, g.Sum(t => -t.Amount)) : new SecurityIncome("Cash / unspecified", null, g.Sum(t => -t.Amount)))
            .Where(x => x.Amount != 0).OrderByDescending(x => x.Amount).ToList();
        var yearAgo = d.Today.AddYears(-1);
        var trailingIncome = txs.Where(t => IsIncome(t) && DateOnly.FromDateTime(t.TradeDate) > yearAgo).Sum(t => -t.Amount);
        var fees = window.Where(t => FeeOf(t) > 0).GroupBy(t => new DateOnly(t.TradeDate.Year, t.TradeDate.Month, 1)).OrderBy(g => g.Key)
            .Select(g => new FeeMonth(g.Key, g.Sum(FeeOf))).ToList();
        var withRatio = rows.Where(r => r.ExpenseRatio is not null).ToList();
        var fundValue = rows.Where(r => r.Type is "etf" or "mutual fund").Sum(r => r.Value);
        var estExpenses = withRatio.Sum(r => r.Value * r.ExpenseRatio!.Value);
        var withRatioValue = withRatio.Sum(r => r.Value);

        // ---- drift and concentration
        var drift = Drift(classValues, total, d.Targets, driftThreshold);
        var concentration = new List<ConcentrationFlag>();
        foreach (var (row, v) in bySecurity)
        {
            var w = Share(v, total);
            var cls = row.AssetClass;
            if (cls == AssetClass.Cash || total == 0) continue;
            var isFund = row.Type is "etf" or "mutual fund";
            if (!isFund && cls is AssetClass.UsStocks or AssetClass.InternationalStocks && w >= 0.10m)
                concentration.Add(new(row.Name, row.Ticker, w, $"A single company is {w:P0} of the portfolio; above 10% one stock can move the whole portfolio."));
            else if (cls == AssetClass.Crypto && w >= 0.05m)
                concentration.Add(new(row.Name, row.Ticker, w, $"Crypto is {w:P0} of the portfolio and can swing 50% or more in a year."));
            else if (isFund && cls is not AssetClass.Balanced && w >= 0.40m && cls is not AssetClass.Bonds)
                concentration.Add(new(row.Name, row.Ticker, w, $"One fund is {w:P0} of the portfolio. Fine for a broad index fund; worth checking for a narrow or sector fund."));
        }

        var pts2 = series.Points;
        decimal ChangeSince(DateOnly day)
        {
            if (pts2.Count == 0) return 0;
            var before = pts2.LastOrDefault(p => p.Date <= day) ?? pts2[0];
            return pts2[^1].Value - before.Value;
        }

        return new PortfolioReport
        {
            From = start, To = to, TotalValue = total, TotalCostBasis = costBasis, UnrealizedGain = unrealized,
            CashValue = classValues.GetValueOrDefault(AssetClass.Cash),
            Holdings = rows, ByAssetClass = byClass, ByAccount = byAccount, ByTaxTreatment = byTax, ByOwner = byOwner, BySector = bySector, TopHoldings = top,
            EquityShare = equity, History = pts2, EstimatedDays = pts2.Count(p => p.Estimated),
            GrowthIndex = GrowthIndex(pts2, window, d.BenchmarkPrices), BenchmarkName = d.BenchmarkPrices.Count > 0 ? d.BenchmarkName : null,
            Total = totalPerf, ByAccountPerformance = perAccount,
            Income = income, IncomeBySecurity = incomeBySec, TrailingYearIncome = trailingIncome,
            Fees = fees, TradingAndAccountFees = window.Sum(FeeOf), EstimatedFundExpenses = estExpenses,
            WeightedExpenseRatio = withRatioValue == 0 ? 0 : estExpenses / withRatioValue,
            ExpenseRatioCoverage = fundValue == 0 ? 0 : Math.Min(1m, withRatio.Where(r => r.Type is "etf" or "mutual fund").Sum(r => r.Value) / fundValue),
            RealizedGains = RealizedGains(d, holdings, txs, secs, start, to),
            Drift = drift, Concentration = concentration, Top10Weight = top.Sum(t => t.Weight),
            ChangeDay = ChangeSince(to.AddDays(-1)), ChangeMonth = ChangeSince(to.AddMonths(-1)), ChangeYear = ChangeSince(to.AddYears(-1)),
        };
    }

    private static decimal Share(decimal v, decimal total) => total == 0 ? 0 : v / total;

    public static IReadOnlyList<DriftRow> Drift(IReadOnlyDictionary<AssetClass, decimal> classValues, decimal total, IReadOnlyList<InvestmentTarget> targets, decimal threshold)
    {
        if (targets.Count == 0 || total <= 0) return [];
        var targetMap = targets.ToDictionary(t => t.AssetClass, t => t.TargetPct);
        return AssetClasses.All.Where(c => targetMap.ContainsKey(c) || classValues.GetValueOrDefault(c) != 0).Select(c =>
        {
            var cur = classValues.GetValueOrDefault(c) / total * 100m;
            var tgt = targetMap.GetValueOrDefault(c);
            var drift = cur - tgt;
            return new DriftRow(c, AssetClasses.Label(c), Math.Round(cur, 2), tgt, Math.Round(drift, 2), Math.Round(total * tgt / 100m - classValues.GetValueOrDefault(c), 2),
                Math.Abs(drift) >= threshold);
        }).ToList();
    }

    // ---------------------------------------------------------------- value history

    private sealed record Series(List<ValuePoint> Points, Dictionary<long, List<decimal>> ByAccount);

    private static Series ValueHistory(PortfolioData d, List<Holding> holdings, List<InvestmentTransaction> txs, Dictionary<long, InvestmentSecurity> secs,
        List<PortfolioAccount> balanceOnly, DateOnly start, DateOnly to)
    {
        var days = new List<DateOnly>();
        for (var day = start; day <= to; day = day.AddDays(1)) days.Add(day);
        var dayIndex = days.Select((x, i) => (x, i)).ToDictionary(p => p.x, p => p.i);
        var values = new decimal[days.Count];
        var estimated = new bool[days.Count];
        var byAccount = new Dictionary<long, List<decimal>>();

        var priceBook = new PriceBook(d.Prices, d.Snapshots, txs, holdings);
        var snapsByAccount = d.Snapshots.GroupBy(s => s.AccountId).ToDictionary(g => g.Key, g => g.GroupBy(s => DateOnly.FromDateTime(s.AsOf)).ToDictionary(x => x.Key, x => x.ToList()));

        foreach (var accountHoldings in holdings.GroupBy(h => h.AccountId))
        {
            var accountId = accountHoldings.Key;
            var accountTx = txs.Where(t => t.AccountId == accountId).ToList();
            var acctValues = new decimal[days.Count];
            var snaps = snapsByAccount.GetValueOrDefault(accountId) ?? new Dictionary<DateOnly, List<HoldingSnapshot>>();

            // Positions today, then walked backwards day by day.
            var qty = accountHoldings.GroupBy(h => h.SecurityId).ToDictionary(g => g.Key, g => g.Sum(h => h.Quantity));
            var cashSecurity = qty.Keys.FirstOrDefault(id => IsCash(secs[id]));
            var hasCash = cashSecurity != 0;
            var txByDay = accountTx.GroupBy(t => DateOnly.FromDateTime(t.TradeDate)).ToDictionary(g => g.Key, g => g.ToList());
            // Transactions after "to" are undone first, so a past "to" starts from the right positions.
            foreach (var t in accountTx.Where(t => DateOnly.FromDateTime(t.TradeDate) > to)) Undo(t, qty, secs, hasCash ? cashSecurity : 0);

            for (var i = days.Count - 1; i >= 0; i--)
            {
                var day = days[i];
                decimal v;
                if (snaps.TryGetValue(day, out var snap))
                {
                    v = snap.Sum(s => s.Value ?? s.Quantity * (s.Price ?? 0m));
                    // Re-anchor the walk on what was recorded that day.
                    qty = snap.GroupBy(s => s.SecurityId).ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));
                }
                else
                {
                    v = 0m;
                    foreach (var (sid, q) in qty)
                    {
                        if (q <= 0) continue;
                        var price = IsCash(secs[sid]) ? 1m : priceBook.PriceOn(sid, day);
                        v += q * price;
                    }
                    if (!(day == d.Today && i == days.Count - 1)) estimated[i] = true;
                    if (day == d.Today) v = accountHoldings.Sum(h => h.EffectiveValue);
                }
                acctValues[i] = Math.Round(v, 2);
                if (txByDay.TryGetValue(day, out var dayTx))
                    foreach (var t in dayTx) Undo(t, qty, secs, hasCash ? cashSecurity : 0);
            }
            for (var i = 0; i < days.Count; i++) values[i] += acctValues[i];
            byAccount[accountId] = acctValues.ToList();
        }

        // Accounts known only by balance: their balance history, carried forward.
        foreach (var a in balanceOnly)
        {
            var hist = d.BalanceSnapshots.Where(b => b.AccountId == a.Id).OrderBy(b => b.AsOf).ToList();
            var acctValues = new decimal[days.Count];
            decimal? lastSeen = hist.LastOrDefault(b => b.AsOf <= start)?.Balance;
            var j = 0;
            for (var i = 0; i < days.Count; i++)
            {
                while (j < hist.Count && hist[j].AsOf <= days[i]) { lastSeen = hist[j].Balance; j++; }
                acctValues[i] = lastSeen ?? (hist.Count == 0 ? a.Balance : 0m);
                values[i] += acctValues[i];
            }
            byAccount[a.Id] = acctValues.ToList();
        }

        // Cumulative net contributions inside the range.
        var flowsByDay = txs.Where(IsExternalFlow).GroupBy(t => DateOnly.FromDateTime(t.TradeDate)).ToDictionary(g => g.Key, g => g.Sum(InvestorFlow));
        var points = new List<ValuePoint>(days.Count);
        decimal cum = 0;
        for (var i = 0; i < days.Count; i++)
        {
            if (i > 0 && flowsByDay.TryGetValue(days[i], out var f)) cum += f;
            points.Add(new ValuePoint(days[i], values[i], cum, estimated[i] && holdings.Count > 0));
        }
        return new Series(points, byAccount);
    }

    /// <summary>Reverses one transaction on the positions: afterwards they are as they were the day before it.</summary>
    private static void Undo(InvestmentTransaction t, Dictionary<long, decimal> qty, Dictionary<long, InvestmentSecurity> secs, long cashSecurity)
    {
        var onCash = t.SecurityId is { } sid && secs.TryGetValue(sid, out var s) && IsCash(s);
        if (t.SecurityId is { } id && !onCash && t.Quantity != 0 && !t.Type.Equals("cash", StringComparison.OrdinalIgnoreCase) && !t.Type.Equals("fee", StringComparison.OrdinalIgnoreCase))
            qty[id] = qty.GetValueOrDefault(id) - t.Quantity;
        // The cash position moves by the amount (positive = cash left the account).
        if (cashSecurity != 0)
            qty[cashSecurity] = qty.GetValueOrDefault(cashSecurity) + t.Amount;
    }

    /// <summary>Price of a security on a day: price history, else the nearest earlier snapshot or trade price, else today's.</summary>
    private sealed class PriceBook
    {
        private readonly Dictionary<long, (DateOnly[] Days, decimal[] Prices)> _series = new();
        private readonly Dictionary<long, decimal> _fallback = new();

        public PriceBook(IReadOnlyList<SecurityPrice> prices, IReadOnlyList<HoldingSnapshot> snaps, IReadOnlyList<InvestmentTransaction> txs, IReadOnlyList<Holding> holdings)
        {
            var points = new Dictionary<long, SortedDictionary<DateOnly, decimal>>();
            void Add(long id, DateOnly day, decimal price, bool overwrite)
            {
                if (price <= 0) return;
                if (!points.TryGetValue(id, out var m)) points[id] = m = new SortedDictionary<DateOnly, decimal>();
                if (overwrite || !m.ContainsKey(day)) m[day] = price;
            }
            foreach (var t in txs) if (t.SecurityId is { } id && t.Price is { } p && t.Quantity != 0) Add(id, DateOnly.FromDateTime(t.TradeDate), p, false);
            foreach (var s in snaps) if (s.Price is { } p) Add(s.SecurityId, DateOnly.FromDateTime(s.AsOf), p, true);
            foreach (var p in prices) Add(p.SecurityId, DateOnly.FromDateTime(p.AsOf), p.Close, true);
            foreach (var (id, m) in points) _series[id] = (m.Keys.ToArray(), m.Values.ToArray());
            foreach (var h in holdings) if (h.Price is { } p && p > 0) _fallback[h.SecurityId] = p;
            foreach (var h in holdings) if (!_fallback.ContainsKey(h.SecurityId) && h.Quantity != 0 && h.Value is { } v) _fallback[h.SecurityId] = v / h.Quantity;
        }

        public decimal PriceOn(long securityId, DateOnly day)
        {
            if (_series.TryGetValue(securityId, out var s))
            {
                var i = Array.BinarySearch(s.Days, day);
                if (i < 0) i = ~i - 1;
                if (i >= 0) return s.Prices[i];
                return s.Prices[0]; // before the first known price: the earliest one
            }
            return _fallback.GetValueOrDefault(securityId);
        }
    }

    // ---------------------------------------------------------------- returns

    private static AccountPerformance Performance(long id, string name, DateOnly start, DateOnly end, decimal startValue, decimal endValue,
        IReadOnlyList<InvestmentTransaction> flows, IReadOnlyList<InvestmentTransaction> all)
    {
        var net = flows.Sum(InvestorFlow);
        var growth = endValue - startValue - net;
        var income = all.Where(IsIncome).Sum(t => -t.Amount);
        var fees = all.Sum(FeeOf);
        var span = end.DayNumber - start.DayNumber;
        // Modified Dietz for the cumulative return: flows weighted by the share of the period they were invested.
        decimal weighted = startValue;
        if (span > 0) foreach (var f in flows) weighted += InvestorFlow(f) * (end.DayNumber - DateOnly.FromDateTime(f.TradeDate).DayNumber) / (decimal)span;
        decimal? cumulative = weighted > 0 ? growth / weighted : null;

        decimal? annual = null;
        if (span >= 30 && (startValue > 0 || flows.Count > 0) && endValue > 0)
        {
            var cash = new List<(double T, double Amount)>();
            if (startValue != 0) cash.Add((0, -(double)startValue));
            foreach (var f in flows) cash.Add(((DateOnly.FromDateTime(f.TradeDate).DayNumber - start.DayNumber) / 365.25, -(double)InvestorFlow(f)));
            cash.Add((span / 365.25, (double)endValue));
            annual = Xirr(cash) is { } r ? (decimal)r : null;
            if (span < 365 && cumulative is not null) annual = null; // annualizing a few months exaggerates; show the cumulative figure instead
        }
        return new AccountPerformance(id, name, startValue, endValue, net, growth, income, fees, cumulative, annual);
    }

    /// <summary>The annual rate r at which Σ amount / (1 + r)^t = 0; null when it does not converge.</summary>
    public static double? Xirr(IReadOnlyList<(double T, double Amount)> flows)
    {
        if (flows.Count < 2 || !flows.Any(f => f.Amount > 0) || !flows.Any(f => f.Amount < 0)) return null;
        double Npv(double r) => flows.Sum(f => f.Amount / Math.Pow(1 + r, f.T));
        // Bisection on (-0.99, 10): slower than Newton but never wanders off.
        double lo = -0.99, hi = 10;
        double flo = Npv(lo), fhi = Npv(hi);
        if (double.IsNaN(flo) || double.IsNaN(fhi) || Math.Sign(flo) == Math.Sign(fhi)) return null;
        for (var i = 0; i < 200; i++)
        {
            var mid = (lo + hi) / 2;
            var fm = Npv(mid);
            if (Math.Abs(fm) < 1e-7) return mid;
            if (Math.Sign(fm) == Math.Sign(flo)) { lo = mid; flo = fm; } else { hi = mid; }
        }
        return (lo + hi) / 2;
    }

    /// <summary>Time-weighted growth of 100 for the portfolio (daily returns net of contributions) and, when known, the benchmark.</summary>
    private static IReadOnlyList<IndexPoint> GrowthIndex(IReadOnlyList<ValuePoint> pts, IReadOnlyList<InvestmentTransaction> window, IReadOnlyList<SecurityPrice> bench)
    {
        if (pts.Count < 2) return [];
        var flows = window.Where(IsExternalFlow).GroupBy(t => DateOnly.FromDateTime(t.TradeDate)).ToDictionary(g => g.Key, g => g.Sum(InvestorFlow));
        var benchDays = bench.Select(b => (Day: DateOnly.FromDateTime(b.AsOf), P: b.AdjClose ?? b.Close)).OrderBy(b => b.Day).ToArray();
        decimal? BenchOn(DateOnly day)
        {
            if (benchDays.Length == 0) return null;
            var i = Array.BinarySearch(benchDays.Select(b => b.Day).ToArray(), day);
            if (i < 0) i = ~i - 1;
            return i >= 0 ? benchDays[i].P : null;
        }
        var benchStart = BenchOn(pts[0].Date);
        var list = new List<IndexPoint>(pts.Count) { new(pts[0].Date, 100m, benchStart is null ? null : 100m) };
        decimal idx = 100m;
        // Weekly steps keep the chart light; the index compounds daily returns either way.
        for (var i = 1; i < pts.Count; i++)
        {
            var prev = pts[i - 1].Value;
            var flow = flows.GetValueOrDefault(pts[i].Date);
            if (prev > 0)
            {
                var r = (pts[i].Value - flow) / prev - 1m;
                if (r > -0.9m && r < 1.5m) idx *= 1 + r; // a jump this size is a data gap (an account appearing), not a return
            }
            if (i % 7 == 0 || i == pts.Count - 1)
            {
                var b = BenchOn(pts[i].Date);
                list.Add(new IndexPoint(pts[i].Date, Math.Round(idx, 2), benchStart is { } bs && b is { } bv && bs > 0 ? Math.Round(bv / bs * 100m, 2) : null));
            }
        }
        return list;
    }

    // ---------------------------------------------------------------- realized gains (average cost)

    private static IReadOnlyList<RealizedGain> RealizedGains(PortfolioData d, List<Holding> holdings, List<InvestmentTransaction> txs,
        Dictionary<long, InvestmentSecurity> secs, DateOnly start, DateOnly to)
    {
        var result = new Dictionary<int, (decimal Proceeds, decimal Cost)>();
        var priceBook = new PriceBook(d.Prices, d.Snapshots, txs, holdings);
        foreach (var g in txs.Where(t => t.SecurityId is { } sid && secs.ContainsKey(sid) && !IsCash(secs[sid])).GroupBy(t => (t.AccountId, SecurityId: t.SecurityId!.Value)))
        {
            var list = g.OrderBy(t => t.TradeDate).ThenBy(t => t.Id).ToList();
            // Starting position: today's quantity with every later trade undone.
            var qty = holdings.Where(h => h.AccountId == g.Key.AccountId && h.SecurityId == g.Key.SecurityId).Sum(h => h.Quantity);
            foreach (var t in list) if (IsTrade(t)) qty -= t.Quantity;
            if (qty < 0) qty = 0;
            var firstDay = list.Count > 0 ? DateOnly.FromDateTime(list[0].TradeDate) : start;
            var cost = qty * priceBook.PriceOn(g.Key.SecurityId, firstDay); // unknown original cost: valued at the first price seen
            foreach (var t in list)
            {
                if (!IsTrade(t)) continue;
                if (t.Quantity > 0)
                {
                    cost += t.Amount > 0 ? t.Amount : t.Quantity * (t.Price ?? 0m);
                    qty += t.Quantity;
                }
                else if (t.Quantity < 0 && qty > 0)
                {
                    var sold = Math.Min(qty, -t.Quantity);
                    var avg = cost / qty;
                    var proceeds = t.Amount < 0 ? -t.Amount : sold * (t.Price ?? 0m);
                    var day = DateOnly.FromDateTime(t.TradeDate);
                    if (day > start && day <= to)
                    {
                        var cur = result.GetValueOrDefault(day.Year);
                        result[day.Year] = (cur.Proceeds + proceeds, cur.Cost + avg * sold);
                    }
                    cost -= avg * sold;
                    qty -= sold;
                }
            }
        }
        return result.OrderBy(kv => kv.Key).Select(kv => new RealizedGain(kv.Key, Math.Round(kv.Value.Proceeds, 2), Math.Round(kv.Value.Cost, 2),
            Math.Round(kv.Value.Proceeds - kv.Value.Cost, 2))).ToList();
    }

    private static bool IsTrade(InvestmentTransaction t) =>
        t.Quantity != 0 && (t.Type.Equals("buy", StringComparison.OrdinalIgnoreCase) || t.Type.Equals("sell", StringComparison.OrdinalIgnoreCase)
                            || t.Type.Equals("transfer", StringComparison.OrdinalIgnoreCase));
}
