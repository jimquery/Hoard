namespace Hoard.Core.Domain;

/// <summary>Whether Hoard downloads an institution's investment data (Plaid's Investments product).</summary>
public enum InvestmentsStatus
{
    /// <summary>Not requested: the connection was made before v5, or the user has not added investment data.</summary>
    Off = 0,
    /// <summary>Holdings and investment transactions are downloaded with every sync.</summary>
    On = 1,
    /// <summary>The institution asked for the user's consent first: Settings › Investments › Add investment data.</summary>
    NeedsConsent = 2,
    /// <summary>The institution has no investment accounts, or does not offer investment data through Plaid.</summary>
    NotAvailable = 3,
}

/// <summary>How an investment account is taxed, for the allocation-by-tax-treatment report and the advisor.</summary>
public enum TaxTreatment
{
    Taxable = 1,
    TaxDeferred = 2,
    /// <summary>Roth accounts, HSAs and 529 plans: growth is not taxed when used as intended.</summary>
    TaxFree = 3,
}

public static class TaxTreatments
{
    public static string Label(TaxTreatment t) => t switch
    {
        TaxTreatment.TaxDeferred => "Tax-deferred",
        TaxTreatment.TaxFree => "Roth / tax-free",
        _ => "Taxable",
    };

    /// <summary>The usual treatment of a Plaid investment subtype (https://plaid.com/docs/api/accounts/#account-type-schema).</summary>
    public static TaxTreatment FromSubtype(string? subtype)
    {
        var s = (subtype ?? "").Trim().ToLowerInvariant();
        if (s.Contains("roth") || s is "hsa" or "health savings account" or "529" or "education savings account" or "tfsa") return TaxTreatment.TaxFree;
        if (s is "401k" or "401a" or "403b" or "457b" or "ira" or "sep ira" or "simple ira" or "sarsep" or "keogh" or "pension" or "profit sharing plan"
            or "thrift savings plan" or "retirement" or "rrsp" or "rrif" or "lira" or "lrsp" or "sipp" or "fixed annuity" or "variable annuity" or "other annuity")
            return TaxTreatment.TaxDeferred;
        return TaxTreatment.Taxable;
    }
}

/// <summary>Where a holding or investment transaction came from.</summary>
public enum InvestmentSource
{
    Plaid = 1,
    Manual = 2,
    Imported = 3,
}

/// <summary>
/// The broad classes Hoard groups holdings into for allocation, targets and advice. Plaid's security types do not say
/// what a fund holds, so <see cref="Investments.AssetClassifier"/> also reads the name; the user can override any security.
/// </summary>
public enum AssetClass
{
    UsStocks = 1,
    InternationalStocks = 2,
    Bonds = 3,
    Cash = 4,
    RealEstate = 5,
    Balanced = 6,
    Crypto = 7,
    Other = 8,
}

public static class AssetClasses
{
    public static IReadOnlyList<AssetClass> All { get; } = Enum.GetValues<AssetClass>();

    public static string Label(AssetClass c) => c switch
    {
        AssetClass.UsStocks => "US stocks",
        AssetClass.InternationalStocks => "International stocks",
        AssetClass.Bonds => "Bonds",
        AssetClass.Cash => "Cash",
        AssetClass.RealEstate => "Real estate",
        AssetClass.Balanced => "Balanced / target-date",
        AssetClass.Crypto => "Crypto",
        _ => "Other",
    };

    /// <summary>The share of each class that is stocks, for a stock/bond split of balanced funds (target-date funds vary).</summary>
    public static decimal EquityShare(AssetClass c) => c switch
    {
        AssetClass.UsStocks or AssetClass.InternationalStocks or AssetClass.RealEstate => 1m,
        AssetClass.Balanced => 0.6m,
        _ => 0m,
    };
}

public sealed class InvestmentSecurity
{
    public long Id { get; set; }
    /// <summary>"plaid:&lt;security_id&gt;", "ticker:VTI" or "name:&lt;name&gt;": how syncs and imports find the row again.</summary>
    public string SourceKey { get; set; } = "";
    public string? Ticker { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Plaid's type: equity, etf, mutual fund, fixed income, cash, cryptocurrency, derivative, loan, other.</summary>
    public string? SecurityType { get; set; }
    public string? SecuritySubtype { get; set; }
    public string? Cusip { get; set; }
    public string? Isin { get; set; }
    public string? Sector { get; set; }
    public string? Industry { get; set; }
    public bool IsCashEquivalent { get; set; }
    public decimal? ClosePrice { get; set; }
    public DateTime? ClosePriceAsOf { get; set; }
    public string Currency { get; set; } = "USD";
    /// <summary>The user's choice of class; null means the classifier's.</summary>
    public AssetClass? AssetClassOverride { get; set; }
    /// <summary>Annual expense ratio as a fraction (0.0003 = 0.03%), entered by the user; Plaid does not supply it.</summary>
    public decimal? ExpenseRatio { get; set; }
    public DateTime? PriceLookupFailedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public AssetClass AssetClass => AssetClassOverride ?? Investments.AssetClassifier.Classify(this);
    public string DisplayTicker => string.IsNullOrWhiteSpace(Ticker) ? "—" : Ticker!;
}

public sealed class Holding
{
    public long AccountId { get; set; }
    public long SecurityId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? Price { get; set; }
    public DateTime? PriceAsOf { get; set; }
    public decimal? Value { get; set; }
    public decimal? CostBasis { get; set; }
    public string Currency { get; set; } = "USD";
    public InvestmentSource Source { get; set; } = InvestmentSource.Plaid;
    public DateTime UpdatedAtUtc { get; set; }

    /// <summary>The value, or quantity × price when the institution did not report one.</summary>
    public decimal EffectiveValue => Value ?? (Price is { } p ? Quantity * p : 0m);
}

public sealed class HoldingSnapshot
{
    public long AccountId { get; set; }
    public long SecurityId { get; set; }
    public DateTime AsOf { get; set; }
    public decimal Quantity { get; set; }
    public decimal? Price { get; set; }
    public decimal? Value { get; set; }
    public decimal? CostBasis { get; set; }
}

/// <summary>
/// One investment transaction in Plaid's conventions: <see cref="Amount"/> &gt; 0 is cash leaving the account (a buy, a
/// fee, a withdrawal), &lt; 0 cash arriving (a sale, a dividend, a contribution); <see cref="Quantity"/> &gt; 0 adds shares.
/// </summary>
public sealed class InvestmentTransaction
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public string? ExternalId { get; set; }
    public long? SecurityId { get; set; }
    public DateTime TradeDate { get; set; }
    /// <summary>buy, sell, cash, fee, transfer, cancel.</summary>
    public string Type { get; set; } = "";
    /// <summary>Plaid's subtype: dividend, contribution, interest, account fee, …</summary>
    public string? Subtype { get; set; }
    public string Name { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal? Price { get; set; }
    public decimal Amount { get; set; }
    public decimal? Fees { get; set; }
    public string Currency { get; set; } = "USD";
    public InvestmentSource Source { get; set; } = InvestmentSource.Plaid;
    public string Fingerprint { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class SecurityPrice
{
    public long SecurityId { get; set; }
    public DateTime AsOf { get; set; }
    public decimal Close { get; set; }
    public decimal? AdjClose { get; set; }
}

public sealed class InvestmentTarget
{
    public AssetClass AssetClass { get; set; }
    /// <summary>Percent of the portfolio, 0–100.</summary>
    public decimal TargetPct { get; set; }
}

public sealed class InvestmentPlan
{
    public long Id { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string Title { get; set; } = "";
    public string AnswersJson { get; set; } = "{}";
    public string PlanMarkdown { get; set; } = "";
    public string? TargetsJson { get; set; }
}
