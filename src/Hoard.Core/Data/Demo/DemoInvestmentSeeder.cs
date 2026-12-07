using Hoard.Core.Domain;
using Hoard.Core.Investments;

namespace Hoard.Core.Data.Demo;

/// <summary>
/// v5 demo portfolios: securities with two years of generated daily prices (and the S&amp;P 500 comparison), holdings that
/// add up to each investment account's balance, monthly contributions and quarterly reinvested dividends, account
/// types and tax treatments, and a target allocation. Prices are made up; nothing is downloaded.
/// </summary>
internal sealed class DemoInvestmentSeeder
{
    private sealed record Fund(string Ticker, string Name, string Type, AssetClass Class, decimal ExpenseRatio, decimal StartPrice, double Drift, double Vol, decimal Yield, string? Sector = null);
    private sealed record Mix(string Account, string Subtype, TaxTreatment Tax, decimal MonthlyContribution, (string Ticker, decimal Weight)[] Funds);

    private static readonly Fund[] Funds =
    [
        new("FXAIX", "Fidelity 500 Index Fund", "mutual fund", AssetClass.UsStocks, 0.00015m, 150m, 0.11, 0.16, 0.013m),
        new("FTIHX", "Fidelity Total International Index Fund", "mutual fund", AssetClass.InternationalStocks, 0.0006m, 12.5m, 0.06, 0.15, 0.028m),
        new("FXNAX", "Fidelity U.S. Bond Index Fund", "mutual fund", AssetClass.Bonds, 0.00025m, 10.6m, 0.01, 0.05, 0.034m),
        new("VTI", "Vanguard Total Stock Market ETF", "etf", AssetClass.UsStocks, 0.0003m, 225m, 0.105, 0.165, 0.013m),
        new("VXUS", "Vanguard Total International Stock ETF", "etf", AssetClass.InternationalStocks, 0.0005m, 56m, 0.06, 0.15, 0.03m),
        new("BND", "Vanguard Total Bond Market ETF", "etf", AssetClass.Bonds, 0.0003m, 72m, 0.01, 0.05, 0.035m),
        new("VNQ", "Vanguard Real Estate ETF", "etf", AssetClass.RealEstate, 0.0013m, 82m, 0.05, 0.2, 0.039m),
        new("QQQ", "Invesco QQQ Trust", "etf", AssetClass.UsStocks, 0.002m, 360m, 0.14, 0.22, 0.006m),
        new("VOO", "Vanguard S&P 500 ETF", "etf", AssetClass.UsStocks, 0.0003m, 400m, 0.11, 0.16, 0.013m),
        new("SCHD", "Schwab U.S. Dividend Equity ETF", "etf", AssetClass.UsStocks, 0.0006m, 25m, 0.07, 0.14, 0.035m),
        new("VTEB", "Vanguard Tax-Exempt Bond ETF", "etf", AssetClass.Bonds, 0.0005m, 49m, 0.01, 0.04, 0.03m),
        new("AAPL", "Apple Inc.", "equity", AssetClass.UsStocks, 0m, 170m, 0.15, 0.28, 0.005m, "Technology"),
        new("VFIAX", "Vanguard 500 Index Fund Admiral Shares", "mutual fund", AssetClass.UsStocks, 0.0004m, 380m, 0.11, 0.16, 0.013m),
        new("", "Bright Start Age-Based 2033 Portfolio", "mutual fund", AssetClass.Balanced, 0.0012m, 18m, 0.06, 0.09, 0.02m),
        new("", "Bright Start Age-Based 2036 Portfolio", "mutual fund", AssetClass.Balanced, 0.0012m, 19m, 0.07, 0.11, 0.018m),
    ];

    private static readonly Mix[] Mixes =
    [
        new("Jordan 401(k)", "401k", TaxTreatment.TaxDeferred, 2100m, [("FXAIX", 0.55m), ("FTIHX", 0.20m), ("FXNAX", 0.25m)]),
        new("Jordan Traditional IRA", "ira", TaxTreatment.TaxDeferred, 500m, [("VTI", 0.60m), ("BND", 0.30m), ("VXUS", 0.10m)]),
        new("Casey Roth IRA", "roth", TaxTreatment.TaxFree, 500m, [("VTI", 0.50m), ("VXUS", 0.30m), ("VNQ", 0.10m), ("QQQ", 0.10m)]),
        new("Joint Brokerage", "brokerage", TaxTreatment.Taxable, 400m, [("VOO", 0.45m), ("AAPL", 0.18m), ("SCHD", 0.20m), ("VTEB", 0.12m), ("CASH", 0.05m)]),
        new("Health Savings Account", "hsa", TaxTreatment.TaxFree, 150m, [("VFIAX", 0.80m), ("CASH", 0.20m)]),
        new("Riley 529 Plan", "529", TaxTreatment.TaxFree, 300m, [("Bright Start Age-Based 2033 Portfolio", 1m)]),
        new("Avery 529 Plan", "529", TaxTreatment.TaxFree, 250m, [("Bright Start Age-Based 2036 Portfolio", 1m)]),
    ];

    private readonly IInvestmentRepository _repo;
    private readonly DateOnly _today;
    private readonly Random _rng = new(5050);

    public DemoInvestmentSeeder(IInvestmentRepository repo, DateOnly today)
    {
        _repo = repo;
        _today = today;
    }

    /// <summary>Seeds the portfolios; <paramref name="accounts"/> maps account names to (id, current balance). Returns the number of investment transactions.</summary>
    public async Task<int> SeedAsync(IReadOnlyDictionary<string, (long Id, decimal Balance)> accounts, CancellationToken ct)
    {
        var start = _today.AddMonths(-24);
        var days = new List<DateOnly>();
        for (var d = start; d <= _today; d = d.AddDays(1))
            if (d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday) days.Add(d);

        // Securities and their price paths (one shared market factor, so the funds move together like real ones).
        var market = days.Select(_ => Normal()).ToArray();
        var ids = new Dictionary<string, long>();
        var paths = new Dictionary<string, decimal[]>();
        foreach (var f in Funds)
        {
            var key = f.Ticker.Length > 0 ? f.Ticker : f.Name;
            var path = Path(f.StartPrice, f.Drift, f.Vol, market, f.Class is AssetClass.Bonds ? 0.15 : 0.85);
            var id = await _repo.UpsertSecurityAsync(new InvestmentSecurity
            {
                SourceKey = "demo:" + key, Ticker = f.Ticker.Length > 0 ? f.Ticker : null, Name = f.Name, SecurityType = f.Type, Sector = f.Sector,
                ClosePrice = path[^1], ClosePriceAsOf = days[^1].ToDateTime(TimeOnly.MinValue),
            }, ct);
            await _repo.SetSecurityDetailsAsync(id, f.Class == AssetClass.Balanced ? AssetClass.Balanced : null, f.ExpenseRatio, ct);
            await _repo.UpsertPricesAsync(id, Prices(id, days, path), ct);
            ids[key] = id;
            paths[key] = path;
        }
        var cashId = await _repo.UpsertSecurityAsync(new InvestmentSecurity { SourceKey = "demo:cash", Ticker = "CUR:USD", Name = "Cash", SecurityType = "cash", IsCashEquivalent = true, ClosePrice = 1m }, ct);
        var spy = Path(410m, 0.11, 0.16, market, 0.95);
        var spyId = await _repo.UpsertSecurityAsync(new InvestmentSecurity
        {
            SourceKey = PortfolioService.BenchmarkKey, Ticker = PortfolioService.BenchmarkTicker, Name = PortfolioService.BenchmarkName, SecurityType = "etf",
        }, ct);
        await _repo.UpsertPricesAsync(spyId, Prices(spyId, days, spy), ct);

        var txCount = 0;
        foreach (var mix in Mixes)
        {
            if (!accounts.TryGetValue(mix.Account, out var acct) || acct.Balance <= 0) continue;
            await _repo.SetAccountSubtypeAsync(acct.Id, mix.Subtype, ct);
            await _repo.SetTaxTreatmentAsync(acct.Id, mix.Tax, ct);

            var holdings = new List<Holding>();
            var finalQty = new Dictionary<string, decimal>();
            foreach (var (ticker, weight) in mix.Funds)
            {
                var value = Math.Round(acct.Balance * weight, 2);
                if (ticker == "CASH")
                {
                    holdings.Add(new Holding { AccountId = acct.Id, SecurityId = cashId, Quantity = value, Price = 1m, Value = value, CostBasis = value, PriceAsOf = Utc(_today) });
                    continue;
                }
                var price = paths[ticker][^1];
                var qty = Math.Round(value / price, 4);
                finalQty[ticker] = qty;
                holdings.Add(new Holding
                {
                    AccountId = acct.Id, SecurityId = ids[ticker], Quantity = qty, Price = price, Value = Math.Round(qty * price, 2),
                    CostBasis = Math.Round(qty * price * (0.72m + (decimal)_rng.NextDouble() * 0.2m), 2), PriceAsOf = Utc(_today),
                });
            }
            await _repo.ReplaceHoldingsAsync(acct.Id, holdings, ct);
            await _repo.WriteSnapshotAsync(acct.Id, _today, holdings, ct);

            // Monthly contributions bought on the 16th (or the next trading day).
            var buys = new List<(DateOnly Date, string Ticker, decimal Qty)>();
            var txs = new List<InvestmentTransaction>();
            for (var m = 23; m >= 0; m--)
            {
                var target = _today.AddMonths(-m);
                var date = TradingDay(days, new DateOnly(target.Year, target.Month, Math.Min(16, DateTime.DaysInMonth(target.Year, target.Month))));
                if (date is null || date > _today) continue;
                txs.Add(Tx(acct.Id, null, date.Value, "cash", "contribution", "Contribution", 0, null, -mix.MonthlyContribution, $"c{m}"));
                foreach (var (ticker, weight) in mix.Funds.Where(f => f.Ticker != "CASH"))
                {
                    var price = PriceOn(days, paths[ticker], date.Value);
                    var amount = Math.Round(mix.MonthlyContribution * weight / mix.Funds.Where(f => f.Ticker != "CASH").Sum(f => f.Weight), 2);
                    var qty = Math.Round(amount / price, 4);
                    buys.Add((date.Value, ticker, qty));
                    txs.Add(Tx(acct.Id, ids[ticker], date.Value, "buy", "buy", $"Buy {Label(ticker)}", qty, price, amount, $"b{m}{ticker}"));
                }
            }
            // Quarterly dividends, reinvested; newest first so each one sees the shares bought after it.
            foreach (var (ticker, _) in mix.Funds.Where(f => f.Ticker != "CASH"))
            {
                var fund = Funds.First(f => (f.Ticker.Length > 0 ? f.Ticker : f.Name) == ticker);
                if (fund.Yield <= 0) continue;
                for (var q = 0; q < 8; q++)
                {
                    var quarterEnd = new DateOnly(_today.Year, ((_today.Month - 1) / 3) * 3 + 1, 1).AddMonths(-3 * q).AddDays(-6);
                    var date = TradingDay(days, quarterEnd);
                    if (date is null || date > _today || date < start) continue;
                    var qtyThen = finalQty[ticker] - buys.Where(b => b.Ticker == ticker && b.Date > date).Sum(b => b.Qty);
                    if (qtyThen <= 0) continue;
                    var price = PriceOn(days, paths[ticker], date.Value);
                    var dividend = Math.Round(qtyThen * price * fund.Yield / 4m, 2);
                    if (dividend < 0.01m) continue;
                    var qty = Math.Round(dividend / price, 4);
                    txs.Add(Tx(acct.Id, ids[ticker], date.Value, "cash", "dividend", $"Dividend {Label(ticker)}", 0, null, -dividend, $"d{q}{ticker}"));
                    txs.Add(Tx(acct.Id, ids[ticker], date.Value, "buy", "dividend reinvestment", $"Reinvest dividend {Label(ticker)}", qty, price, dividend, $"r{q}{ticker}"));
                    buys.Add((date.Value, ticker, qty));
                }
            }
            if (mix.Subtype == "brokerage")
                txs.Add(Tx(acct.Id, null, TradingDay(days, _today.AddMonths(-7)) ?? _today, "fee", "account fee", "Annual account fee", 0, null, 25m, "fee"));

            foreach (var tx in txs)
            {
                await _repo.UpsertTransactionAsync(tx, ct);
                txCount++;
            }
        }

        await _repo.SaveTargetsAsync(
        [
            new InvestmentTarget { AssetClass = AssetClass.UsStocks, TargetPct = 50m },
            new InvestmentTarget { AssetClass = AssetClass.InternationalStocks, TargetPct = 22m },
            new InvestmentTarget { AssetClass = AssetClass.Bonds, TargetPct = 18m },
            new InvestmentTarget { AssetClass = AssetClass.Balanced, TargetPct = 5m },
            new InvestmentTarget { AssetClass = AssetClass.Cash, TargetPct = 5m },
        ], ct);
        return txCount;
    }

    private static string Label(string key) => key.StartsWith("Bright Start", StringComparison.Ordinal) ? "Age-Based Portfolio" : key;

    private static InvestmentTransaction Tx(long accountId, long? securityId, DateOnly date, string type, string subtype, string name, decimal qty, decimal? price, decimal amount, string key) => new()
    {
        AccountId = accountId, SecurityId = securityId, TradeDate = date.ToDateTime(TimeOnly.MinValue), Type = type, Subtype = subtype, Name = name,
        Quantity = qty, Price = price, Amount = amount, ExternalId = $"demo:{accountId}:{date:yyyyMMdd}:{key}", Source = InvestmentSource.Imported,
        Fingerprint = InvestmentSyncService.Fingerprint(accountId, date.ToDateTime(TimeOnly.MinValue), amount, qty, type, name),
    };

    private decimal[] Path(decimal start, double drift, double vol, double[] market, double beta)
    {
        var dt = 1.0 / 252;
        var p = (double)start;
        var path = new decimal[market.Length];
        for (var i = 0; i < market.Length; i++)
        {
            var shock = beta * market[i] + Math.Sqrt(1 - beta * beta) * Normal();
            p *= Math.Exp((drift - vol * vol / 2) * dt + vol * Math.Sqrt(dt) * shock);
            path[i] = Math.Round((decimal)p, 4);
        }
        return path;
    }

    private static List<SecurityPrice> Prices(long id, List<DateOnly> days, decimal[] path) =>
        days.Select((d, i) => new SecurityPrice { SecurityId = id, AsOf = d.ToDateTime(TimeOnly.MinValue), Close = path[i], AdjClose = path[i] }).ToList();

    private static DateOnly? TradingDay(List<DateOnly> days, DateOnly onOrAfter)
    {
        foreach (var d in days) if (d >= onOrAfter) return d;
        return null;
    }

    private static decimal PriceOn(List<DateOnly> days, decimal[] path, DateOnly date)
    {
        var i = days.BinarySearch(date);
        if (i < 0) i = Math.Max(0, ~i - 1);
        return path[Math.Min(i, path.Length - 1)];
    }

    private double Normal()
    {
        var u1 = 1.0 - _rng.NextDouble();
        var u2 = _rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    private static DateTime Utc(DateOnly d) => d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
}
