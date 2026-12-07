using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Hoard.Core.Providers.Plaid;

public sealed record PlaidSecurity(
    string SecurityId,
    string? Ticker,
    string Name,
    string? Type,
    string? Subtype,
    string? Cusip,
    string? Isin,
    string? Sector,
    string? Industry,
    bool IsCashEquivalent,
    decimal? ClosePrice,
    DateTime? ClosePriceAsOf,
    string Currency);

public sealed record PlaidHolding(
    string AccountId,
    string SecurityId,
    decimal Quantity,
    decimal? Price,
    DateTime? PriceAsOf,
    decimal? Value,
    decimal? CostBasis,
    string Currency);

/// <summary>Plaid's conventions are kept: amount &gt; 0 is cash out of the account, quantity &gt; 0 is shares in.</summary>
public sealed record PlaidInvestmentTransaction(
    string TransactionId,
    string AccountId,
    string? SecurityId,
    DateTime Date,
    string Type,
    string? Subtype,
    string Name,
    decimal Quantity,
    decimal? Price,
    decimal Amount,
    decimal? Fees,
    string Currency,
    string? CancelTransactionId);

public sealed record PlaidInvestmentData(
    IReadOnlyList<PlaidAccountInfo> Accounts,
    IReadOnlyList<PlaidSecurity> Securities,
    IReadOnlyList<PlaidHolding> Holdings,
    IReadOnlyList<PlaidInvestmentTransaction> Transactions,
    string? ActivityError = null);

/// <summary>Why an Item's investment data could not be read, in terms the sync can act on.</summary>
public enum PlaidInvestmentsProblem
{
    /// <summary>The user must consent to sharing investment data (Plaid Link update mode).</summary>
    NeedsConsent,
    /// <summary>No investment accounts, or the institution does not offer investments through Plaid.</summary>
    NotAvailable,
    /// <summary>Plaid is still preparing the data; the next sync tries again.</summary>
    NotReady,
}

public sealed class PlaidInvestmentsException : Exception
{
    public PlaidInvestmentsProblem Problem { get; }
    public PlaidInvestmentsException(PlaidInvestmentsProblem problem, string message, Exception? inner = null) : base(message, inner) => Problem = problem;

    /// <summary>Maps Plaid's error codes for the Investments product; null for anything else (a real failure).</summary>
    public static PlaidInvestmentsException? From(PlaidApiException ex) => ex.ErrorCode switch
    {
        "ADDITIONAL_CONSENT_REQUIRED" or "ACCESS_NOT_GRANTED" => new(PlaidInvestmentsProblem.NeedsConsent,
            "This institution needs your permission to share investment data. Use Settings › Investments › Add investment data.", ex),
        "PRODUCTS_NOT_SUPPORTED" or "NO_INVESTMENT_ACCOUNTS" or "NO_INVESTMENT_AUTH_ACCOUNTS" or "INVALID_PRODUCT" or "PRODUCT_NOT_ENABLED" => new(PlaidInvestmentsProblem.NotAvailable,
            ex.ErrorCode == "INVALID_PRODUCT" || ex.ErrorCode == "PRODUCT_NOT_ENABLED"
                ? "Investments is not enabled for this Plaid app. Enable it in the Plaid dashboard, then add investment data again."
                : "This institution has no investment accounts that Plaid can read.", ex),
        "PRODUCT_NOT_READY" => new(PlaidInvestmentsProblem.NotReady, "Plaid is still preparing this institution's investment data. It will be downloaded at the next sync.", ex),
        _ => null,
    };
}

public sealed partial class PlaidClient
{
    /// <summary>Plaid's page size limit for /investments/transactions/get.</summary>
    public const int InvestmentPageSize = 500;

    /// <summary>
    /// Holdings (with the securities they reference) and the investment transactions between the dates, all pages.
    /// Plaid keeps up to 24 months of investment transactions.
    /// </summary>
    public async Task<PlaidInvestmentData> GetInvestmentsAsync(PlaidCredential cred, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        var keys = cred.Keys;
        try
        {
            var holdingsResp = await PostAsync(keys, "investments/holdings/get", new JsonObject { ["access_token"] = cred.AccessToken }, ct);
            var accounts = ParseAccounts(holdingsResp);
            var securities = new Dictionary<string, PlaidSecurity>(StringComparer.Ordinal);
            foreach (var s in ParseSecurities(holdingsResp)) securities[s.SecurityId] = s;
            var holdings = ParseHoldings(holdingsResp);

            var transactions = new List<PlaidInvestmentTransaction>();
            string? activityError = null;
            var offset = 0;
            try
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var body = new JsonObject
                    {
                        ["access_token"] = cred.AccessToken,
                        ["start_date"] = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        ["end_date"] = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        ["options"] = new JsonObject { ["count"] = InvestmentPageSize, ["offset"] = offset },
                    };
                    var resp = await PostAsync(keys, "investments/transactions/get", body, ct);
                    foreach (var s in ParseSecurities(resp)) securities.TryAdd(s.SecurityId, s);
                    var page = resp["investment_transactions"] as JsonArray ?? [];
                    foreach (var t in page)
                        if (t is not null && ParseInvestmentTransaction(t) is { } parsed) transactions.Add(parsed);
                    offset += page.Count;
                    var total = resp["total_investment_transactions"]?.GetValue<int>() ?? offset;
                    if (page.Count == 0 || offset >= total) break;
                }
            }
            catch (PlaidApiException ex) when (PlaidInvestmentsException.From(ex) is null && !ex.IsAuthFailure)
            {
                // The holdings arrived; keep them. None of the activity is stored, so the next sync asks for the
                // same dates again.
                activityError = ex.Message;
                transactions.Clear();
            }

            // Offset paging can repeat a row when the data changes between pages; keep one copy of each.
            var unique = transactions.GroupBy(t => t.TransactionId, StringComparer.Ordinal).Select(g => g.Last()).ToList();
            return new PlaidInvestmentData(accounts, securities.Values.ToList(), holdings, unique, activityError);
        }
        catch (PlaidApiException ex) when (PlaidInvestmentsException.From(ex) is { } mapped)
        {
            throw mapped;
        }
    }

    public static IReadOnlyList<PlaidSecurity> ParseSecurities(JsonNode resp)
    {
        var list = new List<PlaidSecurity>();
        if (resp["securities"] is not JsonArray arr) return list;
        foreach (var s in arr)
        {
            if (s is null || Str(s, "security_id") is not { } id) continue;
            list.Add(new PlaidSecurity(
                SecurityId: id,
                Ticker: Str(s, "ticker_symbol"),
                Name: Str(s, "name") ?? Str(s, "ticker_symbol") ?? id,
                Type: Str(s, "type"),
                Subtype: Str(s, "subtype"),
                Cusip: Str(s, "cusip"),
                Isin: Str(s, "isin"),
                Sector: Str(s, "sector"),
                Industry: Str(s, "industry"),
                IsCashEquivalent: s["is_cash_equivalent"]?.GetValueKind() == JsonValueKind.True,
                ClosePrice: Dec(s, "close_price"),
                ClosePriceAsOf: Day(s, "close_price_as_of"),
                Currency: Str(s, "iso_currency_code") ?? Str(s, "unofficial_currency_code") ?? "USD"));
        }
        return list;
    }

    public static IReadOnlyList<PlaidHolding> ParseHoldings(JsonNode resp)
    {
        var list = new List<PlaidHolding>();
        if (resp["holdings"] is not JsonArray arr) return list;
        foreach (var h in arr)
        {
            if (h is null || Str(h, "account_id") is not { } account || Str(h, "security_id") is not { } security) continue;
            list.Add(new PlaidHolding(
                AccountId: account,
                SecurityId: security,
                Quantity: Dec(h, "quantity") ?? 0m,
                Price: Dec(h, "institution_price"),
                PriceAsOf: Day(h, "institution_price_as_of"),
                Value: Dec(h, "institution_value"),
                CostBasis: Dec(h, "cost_basis"),
                Currency: Str(h, "iso_currency_code") ?? Str(h, "unofficial_currency_code") ?? "USD"));
        }
        return list;
    }

    public static PlaidInvestmentTransaction? ParseInvestmentTransaction(JsonNode t)
    {
        if (Str(t, "investment_transaction_id") is not { } id || Str(t, "account_id") is not { } account || Day(t, "date") is not { } date) return null;
        return new PlaidInvestmentTransaction(
            TransactionId: id,
            AccountId: account,
            SecurityId: Str(t, "security_id"),
            Date: date,
            Type: Str(t, "type") ?? "other",
            Subtype: Str(t, "subtype"),
            Name: Str(t, "name") ?? "",
            Quantity: Dec(t, "quantity") ?? 0m,
            Price: Dec(t, "price"),
            Amount: Dec(t, "amount") ?? 0m,
            Fees: Dec(t, "fees"),
            Currency: Str(t, "iso_currency_code") ?? Str(t, "unofficial_currency_code") ?? "USD",
            CancelTransactionId: Str(t, "cancel_transaction_id"));
    }
}
