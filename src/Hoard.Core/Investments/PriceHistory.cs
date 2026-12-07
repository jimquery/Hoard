using System.Text.Json;
using System.Text.Json.Nodes;
using Hoard.Core.Configuration;
using Hoard.Core.Data;
using Hoard.Core.Domain;
using Microsoft.Extensions.Logging;

namespace Hoard.Core.Investments;

public sealed record PriceBar(DateOnly Date, decimal Close, decimal? AdjClose);

/// <summary>A source of daily closing prices. Only the ticker symbol is sent: never amounts, quantities or accounts.</summary>
public interface IPriceHistoryProvider
{
    string Name { get; }
    /// <summary>Daily closes from <paramref name="from"/> to today; empty when the symbol is unknown.</summary>
    Task<IReadOnlyList<PriceBar>> GetDailyAsync(string symbol, DateOnly from, CancellationToken ct = default);
}

/// <summary>
/// Yahoo Finance's public chart endpoint: no key or account, covers US stocks, ETFs, mutual funds and the main
/// cryptocurrencies, with dividend-adjusted closes. It is unofficial, so failures are expected and harmless: a
/// security without prices is valued from its holdings and snapshots instead.
/// </summary>
public sealed class YahooChartPriceProvider : IPriceHistoryProvider
{
    private readonly HttpClient _http;
    public YahooChartPriceProvider(HttpClient http) => _http = http;

    public string Name => "Yahoo Finance";

    public async Task<IReadOnlyList<PriceBar>> GetDailyAsync(string symbol, DateOnly from, CancellationToken ct = default)
    {
        var p1 = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();
        var p2 = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds();
        var url = $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(symbol)}?period1={p1}&period2={p2}&interval=1d&includeAdjustedClose=true&events=div%2Csplits";
        using var resp = await _http.GetAsync(url, ct);
        if ((int)resp.StatusCode == 404) return [];
        resp.EnsureSuccessStatusCode();
        return Parse(JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct)));
    }

    /// <summary>Reads a chart response. Public for tests.</summary>
    public static IReadOnlyList<PriceBar> Parse(JsonNode? json)
    {
        var result = json?["chart"]?["result"]?[0];
        if (result?["timestamp"] is not JsonArray stamps) return [];
        var offset = result["meta"]?["gmtoffset"]?.GetValue<long>() ?? 0;
        var closes = result["indicators"]?["quote"]?[0]?["close"] as JsonArray;
        var adj = result["indicators"]?["adjclose"]?[0]?["adjclose"] as JsonArray;
        var bars = new Dictionary<DateOnly, PriceBar>();
        for (var i = 0; i < stamps.Count; i++)
        {
            if (stamps[i] is not JsonValue sv || closes is null || i >= closes.Count || closes[i] is not JsonValue cv || cv.GetValueKind() != JsonValueKind.Number) continue;
            var day = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(sv.GetValue<long>() + offset).UtcDateTime);
            var close = Math.Round((decimal)cv.GetValue<double>(), 6);
            decimal? a = adj is not null && i < adj.Count && adj[i] is JsonValue av && av.GetValueKind() == JsonValueKind.Number ? Math.Round((decimal)av.GetValue<double>(), 6) : null;
            if (close > 0) bars[day] = new PriceBar(day, close, a); // the last bar of a day wins (intraday "today" bar)
        }
        return bars.Values.OrderBy(b => b.Date).ToList();
    }
}

/// <summary>
/// Keeps daily prices for every security that has a usable ticker: the full window once (from the earliest
/// investment transaction, at most ten years), then just the days since. Turned off in Settings › Investments, Hoard
/// sends nothing and values history from holdings, snapshots and trade prices alone.
/// </summary>
public sealed class PriceHistoryService
{
    /// <summary>A symbol that failed is not asked for again for this long.</summary>
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromDays(7);
    private const int MaxYears = 10;

    private readonly IInvestmentRepository _repo;
    private readonly IPriceHistoryProvider _provider;
    private readonly HoardSettings _settings;
    private readonly ILogger<PriceHistoryService> _log;

    public PriceHistoryService(IInvestmentRepository repo, IPriceHistoryProvider provider, HoardSettings settings, ILogger<PriceHistoryService> log)
    {
        _repo = repo;
        _provider = provider;
        _settings = settings;
        _log = log;
    }

    public bool Enabled => _settings.Investments.PriceHistoryEnabled;
    public string ProviderName => _provider.Name;

    /// <summary>The symbol to ask the provider for, or null when the security has no public daily price (cash, options, bonds by CUSIP…).</summary>
    public static string? LookupSymbol(InvestmentSecurity s)
    {
        var t = s.Ticker?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(t) || t.StartsWith("CUR:", StringComparison.Ordinal) || t.Contains(' ')) return null;
        var type = (s.SecurityType ?? "").ToLowerInvariant();
        if (type is "cash" or "derivative" or "fixed income" or "loan") return null;
        if (type is "cryptocurrency") return t.Contains('-') ? t : t + "-USD";
        // Options and other long symbols (NFLX180201C00355000) and house funds without a public ticker.
        if (t.Length > 6 || !t.All(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-')) return null;
        return t.Replace('.', '-'); // BRK.B → BRK-B
    }

    /// <summary>Fetches what is missing. Returns how many securities got new prices.</summary>
    public async Task<int> RefreshAsync(bool force = false, CancellationToken ct = default)
    {
        if (!Enabled) return 0;
        var holdings = await _repo.ListHoldingsAsync(ct);
        if (holdings.Count == 0) return 0;
        // The comparison index for the growth chart; held by nobody.
        var benchmarkId = await _repo.UpsertSecurityAsync(new InvestmentSecurity
        {
            SourceKey = PortfolioService.BenchmarkKey, Ticker = PortfolioService.BenchmarkTicker, Name = PortfolioService.BenchmarkName, SecurityType = "etf",
        }, ct);
        var securities = await _repo.ListSecuritiesAsync(ct);
        var transactions = await _repo.ListTransactionsAsync(null, null, ct);
        var latest = await _repo.GetLatestPriceDatesAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var earliest = transactions.Count == 0 ? today.AddYears(-2) : DateOnly.FromDateTime(transactions.Min(t => t.TradeDate)).AddDays(-7);
        var floor = today.AddYears(-MaxYears);
        if (earliest < floor) earliest = floor;
        var inUse = holdings.Select(h => h.SecurityId).Concat(transactions.Where(t => t.SecurityId is not null).Select(t => t.SecurityId!.Value)).ToHashSet();
        inUse.Add(benchmarkId);

        var updated = 0;
        var newCloses = new Dictionary<long, (decimal, DateTime)>();
        foreach (var s in securities.Where(s => inUse.Contains(s.Id)))
        {
            ct.ThrowIfCancellationRequested();
            if (LookupSymbol(s) is not { } symbol) continue;
            if (!force && s.PriceLookupFailedAtUtc is { } failed && DateTime.UtcNow - failed < RetryAfterFailure) continue;
            var from = latest.TryGetValue(s.Id, out var last) ? DateOnly.FromDateTime(last).AddDays(-3) : earliest;
            if (!force && latest.ContainsKey(s.Id) && DateOnly.FromDateTime(last) >= today.AddDays(-1) && DateTime.UtcNow.Hour < 22) continue;
            try
            {
                var bars = await _provider.GetDailyAsync(symbol, from, ct);
                if (bars.Count == 0)
                {
                    if (!latest.ContainsKey(s.Id)) await _repo.MarkPriceLookupAsync(s.Id, failed: true, ct);
                    continue;
                }
                await _repo.UpsertPricesAsync(s.Id, bars.Select(b => new SecurityPrice
                {
                    SecurityId = s.Id, AsOf = b.Date.ToDateTime(TimeOnly.MinValue), Close = b.Close, AdjClose = b.AdjClose,
                }).ToList(), ct);
                if (s.PriceLookupFailedAtUtc is not null) await _repo.MarkPriceLookupAsync(s.Id, failed: false, ct);
                var lastBar = bars[^1];
                newCloses[s.Id] = (lastBar.Close, lastBar.Date.ToDateTime(TimeOnly.MinValue));
                updated++;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException && !ct.IsCancellationRequested)
            {
                _log.LogInformation("No prices for {Symbol} from {Provider}: {Message}", symbol, _provider.Name, ex.Message);
                await _repo.MarkPriceLookupAsync(s.Id, failed: true, ct);
            }
            await Task.Delay(250, ct); // be gentle with a free service
        }

        // Manual and imported holdings take their value from the latest close (Plaid's come priced from the institution).
        await _repo.RepriceHoldingsAsync(newCloses, ct);
        _settings.Investments.LastPriceRefreshUtc = DateTime.UtcNow;
        return updated;
    }
}
