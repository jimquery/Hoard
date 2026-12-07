using Hoard.Core.Data;
using Hoard.Core.Domain;
using Hoard.Core.Import;

namespace Hoard.Core.Investments;

public enum InvestmentFileKind { Unknown, Holdings, Transactions }

public sealed record ParsedInvestmentTransaction(int Line, DateOnly Date, string Type, string? Subtype, string? Ticker, string Name, decimal Quantity, decimal? Price, decimal Amount, decimal? Fees);

public sealed class InvestmentFileParse
{
    public InvestmentFileKind Kind { get; set; }
    public List<HoldingEntry> Holdings { get; } = new();
    public List<ParsedInvestmentTransaction> Transactions { get; } = new();
    public List<string> Problems { get; } = new();
}

public sealed record InvestmentImportResult(int Holdings, int TransactionsAdded, int TransactionsAlreadyThere, IReadOnlyList<string> Problems);

/// <summary>
/// Reads a brokerage's positions or activity export (Fidelity, Schwab, Vanguard, Empower and most others share the
/// same columns) for history older than Plaid's 24 months, or for accounts Plaid cannot reach. The header row is found
/// among the first lines (exports often start with a title); columns are matched by name. Amount signs differ between
/// brokerages, so the action decides the direction: a buy always moves cash out and shares in.
/// </summary>
public static class InvestmentCsvParser
{
    private static readonly string[] TickerCols = ["symbol", "ticker", "ticker symbol", "symbol/cusip", "investment symbol"];
    private static readonly string[] NameCols = ["description", "security description", "name", "investment name", "security", "fund name", "investment"];
    private static readonly string[] QtyCols = ["quantity", "shares", "qty", "units", "share quantity"];
    private static readonly string[] PriceCols = ["price", "last price", "share price", "price ($)", "current price", "nav", "price per share"];
    private static readonly string[] ValueCols = ["current value", "market value", "value", "total value", "balance", "current balance", "mkt val (market value)"];
    private static readonly string[] CostCols = ["cost basis", "cost basis total", "total cost basis", "cost", "cost basis ($)"];
    private static readonly string[] DateCols = ["date", "trade date", "run date", "transaction date", "settlement date", "activity date"];
    private static readonly string[] ActionCols = ["action", "transaction type", "type", "activity", "transaction", "description of activity"];
    private static readonly string[] AmountCols = ["amount", "amount ($)", "net amount", "total amount", "principal amount", "transaction amount"];
    private static readonly string[] FeeCols = ["fees", "commission", "fees & comm", "commissions and fees", "fee", "fees ($)", "commission ($)"];

    public static InvestmentFileParse Parse(TextReader reader)
    {
        var result = new InvestmentFileParse();
        List<string>? header = null;
        var line = 0;
        for (var i = 0; i < 20; i++)
        {
            var rec = CsvTransactionParser.ReadRecord(reader, out var consumed);
            if (rec is null) break;
            line += consumed;
            var names = rec.Select(Norm).ToList();
            if (names.Any(n => TickerCols.Contains(n) || NameCols.Contains(n)) && names.Any(n => QtyCols.Contains(n) || AmountCols.Contains(n) || ValueCols.Contains(n)))
            {
                header = names;
                break;
            }
        }
        if (header is null)
        {
            result.Problems.Add("No header row found. Expected columns such as Symbol, Description, Quantity, Price and Value (holdings) or Date, Action, Symbol, Quantity, Amount (activity).");
            return result;
        }
        int Col(string[] names) => header.FindIndex(names.Contains);
        int ticker = Col(TickerCols), name = Col(NameCols), qty = Col(QtyCols), price = Col(PriceCols), value = Col(ValueCols), cost = Col(CostCols),
            date = Col(DateCols), action = Col(ActionCols), amount = Col(AmountCols), fee = Col(FeeCols);
        // "Description" doubles as the action column in some activity exports; prefer a real action column.
        if (action == name && name >= 0) action = header.FindIndex(h => h is "action" or "transaction type" or "activity");
        result.Kind = date >= 0 && (amount >= 0 || action >= 0) ? InvestmentFileKind.Transactions : InvestmentFileKind.Holdings;

        while (true)
        {
            var rec = CsvTransactionParser.ReadRecord(reader, out var consumed);
            if (rec is null) break;
            line += consumed;
            if (rec.All(string.IsNullOrWhiteSpace)) continue;
            string F(int i) => i >= 0 && i < rec.Count ? rec[i].Trim() : "";
            decimal? D(int i) => CsvTransactionParser.TryParseAmount(F(i).Replace("%", ""), out var v) ? v : null;
            var t = CleanTicker(F(ticker));
            var n = F(name);
            if (t is null && n.Length == 0) continue;
            // Totals and disclaimers at the end of a positions file.
            if ((t ?? n).StartsWith("total", StringComparison.OrdinalIgnoreCase) || n.StartsWith("the data and information", StringComparison.OrdinalIgnoreCase)) continue;

            if (result.Kind == InvestmentFileKind.Holdings)
            {
                var q = D(qty) ?? 0m;
                var v = D(value);
                if (q == 0 && v is null) continue;
                var isCash = t is "CASH" or "SPAXX**" or "CORE**" || n.Contains("money market", StringComparison.OrdinalIgnoreCase) && q == 0
                             || n.Equals("cash", StringComparison.OrdinalIgnoreCase);
                result.Holdings.Add(new HoldingEntry(isCash && t is "CASH" ? null : t, n.Length == 0 ? t ?? "" : n, q, D(price), v, D(cost), isCash ? "cash" : null));
            }
            else
            {
                if (!CsvTransactionParser.TryParseDate(F(date), out var d)) { result.Problems.Add($"Line {line}: unreadable date \"{F(date)}\"."); continue; }
                var act = action >= 0 ? F(action) : n;
                var (type, subtype) = MapAction(act + " " + (action >= 0 ? "" : n));
                if (type is null) { result.Problems.Add($"Line {line}: unrecognized action \"{act}\"; skipped."); continue; }
                var q = Math.Abs(D(qty) ?? 0m);
                var amt = Math.Abs(D(amount) ?? (q * (D(price) ?? 0m)));
                // Plaid's conventions: cash out (buy, fee, withdrawal) positive, cash in negative; shares in positive.
                var (signedAmount, signedQty) = type switch
                {
                    "buy" => (amt, q),
                    "sell" => (-amt, -q),
                    "fee" => (amt, 0m),
                    "transfer" => (subtype == "withdrawal" ? amt : -amt, subtype == "withdrawal" ? -q : q),
                    _ => (subtype is "withdrawal" ? amt : -amt, 0m),
                };
                if (subtype == "dividend reinvestment") { type = "buy"; signedAmount = amt; signedQty = q; }
                result.Transactions.Add(new ParsedInvestmentTransaction(line, d, type, subtype, t, n.Length == 0 ? act : n, signedQty, D(price), signedAmount, D(fee)));
            }
        }
        return result;
    }

    private static string Norm(string s) => s.Trim().Trim('﻿').ToLowerInvariant();

    private static string? CleanTicker(string s)
    {
        var t = s.Trim().TrimEnd('*').ToUpperInvariant();
        return t.Length == 0 || t is "--" or "N/A" || t.Contains(' ') && t.Length > 12 ? null : t;
    }

    /// <summary>A brokerage's action text → Plaid's type and subtype. Null when it is not an investment event.</summary>
    public static (string? Type, string? Subtype) MapAction(string text)
    {
        var a = " " + text.ToLowerInvariant() + " ";
        bool Has(params string[] words) => words.Any(w => a.Contains(w, StringComparison.Ordinal));
        if (Has("reinvest")) return ("buy", "dividend reinvestment");
        if (Has(" you bought", " bought ", " buy ", "purchase", " buy\t")) return ("buy", "buy");
        if (Has(" you sold", " sold ", " sell ", " redemption", " redeem")) return ("sell", "sell");
        if (Has("dividend", " div ")) return ("cash", "dividend");
        if (Has("capital gain", " cap gain", " lt cap", " st cap")) return ("cash", Has("short") ? "short-term capital gain" : "long-term capital gain");
        if (Has("interest")) return ("cash", "interest");
        if (Has("contribution", "deposit", "electronic funds transfer received", " eft received", "payroll")) return ("cash", "contribution");
        if (Has("withdrawal", "distribution", "disbursement", "funds transfer sent")) return ("cash", "withdrawal");
        if (Has(" fee", "commission", " adv fee", "management fee")) return ("fee", "account fee");
        if (Has("transfer in", "journaled in", "shares in")) return ("transfer", "transfer");
        if (Has("transfer out", "journaled out", "shares out")) return ("transfer", "withdrawal");
        if (Has(" buy")) return ("buy", "buy");
        if (Has(" sell")) return ("sell", "sell");
        return (null, null);
    }
}

/// <summary>Stores a parsed investment file in one account.</summary>
public sealed class InvestmentImportService
{
    private readonly IInvestmentRepository _investments;
    private readonly ManualInvestmentService _manual;

    public InvestmentImportService(IInvestmentRepository investments, ManualInvestmentService manual)
    {
        _investments = investments;
        _manual = manual;
    }

    public async Task<InvestmentImportResult> ImportAsync(long accountId, InvestmentFileParse file, CancellationToken ct = default)
    {
        if (file.Kind == InvestmentFileKind.Holdings)
        {
            var n = await _manual.SetHoldingsAsync(accountId, file.Holdings, InvestmentSource.Imported, ct);
            return new InvestmentImportResult(n, 0, 0, file.Problems);
        }
        var securities = await _investments.ListSecuritiesAsync(ct);
        var cache = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        int added = 0, existing = 0;
        foreach (var t in file.Transactions)
        {
            long? securityId = null;
            if (t.Ticker is not null || (t.Type is "buy" or "sell" or "transfer" && t.Name.Length > 0))
            {
                var key = t.Ticker ?? t.Name;
                if (!cache.TryGetValue(key, out var id))
                    cache[key] = id = await _manual.FindOrCreateSecurityAsync(t.Ticker, t.Name, null, securities, ct);
                securityId = id;
            }
            var date = t.Date.ToDateTime(TimeOnly.MinValue);
            var outcome = await _investments.UpsertTransactionAsync(new InvestmentTransaction
            {
                AccountId = accountId, ExternalId = null, SecurityId = securityId, TradeDate = date, Type = t.Type, Subtype = t.Subtype, Name = t.Name,
                Quantity = t.Quantity, Price = t.Price, Amount = t.Amount, Fees = t.Fees, Source = InvestmentSource.Imported,
                Fingerprint = InvestmentSyncService.Fingerprint(accountId, date, t.Amount, t.Quantity, t.Type, t.Name),
            }, ct);
            if (outcome == UpsertOutcome.Inserted) added++; else existing++;
        }
        return new InvestmentImportResult(0, added, existing, file.Problems);
    }
}
