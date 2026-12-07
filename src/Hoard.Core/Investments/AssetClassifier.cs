using System.Text.RegularExpressions;
using Hoard.Core.Domain;

namespace Hoard.Core.Investments;

/// <summary>
/// Puts a security in a broad <see cref="AssetClass"/>. Plaid's type settles stocks, cash and crypto; funds (ETFs and
/// mutual funds) say nothing about what they hold, so their names are read for the usual words ("bond", "treasury",
/// "international", "target 2045", "REIT"…). It is a heuristic: the user can override any security, and the override wins.
/// </summary>
public static partial class AssetClassifier
{
    public static AssetClass Classify(InvestmentSecurity s) => Classify(s.SecurityType, s.Name, s.Ticker, s.IsCashEquivalent, s.Sector);

    public static AssetClass Classify(string? type, string? name, string? ticker, bool isCashEquivalent = false, string? sector = null)
    {
        var t = (type ?? "").Trim().ToLowerInvariant();
        var n = " " + (name ?? "").ToLowerInvariant() + " ";
        if (t == "cash" || (ticker ?? "").StartsWith("CUR:", StringComparison.OrdinalIgnoreCase)) return AssetClass.Cash;
        if (t is "cryptocurrency" or "crypto") return AssetClass.Crypto;
        if (t is "derivative" or "loan") return AssetClass.Other;
        if (t == "fixed income") return AssetClass.Bonds;
        if (MoneyMarket().IsMatch(n)) return AssetClass.Cash;
        if (isCashEquivalent && t != "equity") return AssetClass.Cash;

        if (t == "equity")
        {
            if ((sector ?? "").Contains("real estate", StringComparison.OrdinalIgnoreCase) || Reit().IsMatch(n)) return AssetClass.RealEstate;
            return Adr().IsMatch(n) ? AssetClass.InternationalStocks : AssetClass.UsStocks;
        }

        // Funds, and anything else with only a name to go on (manual entries, CSV imports).
        if (TargetDate().IsMatch(n) || Balanced().IsMatch(n)) return AssetClass.Balanced;
        // "Equity Income" and "Dividend Income" funds hold stocks; "income" alone means bonds only without "equity".
        var equityFund = n.Contains(" equity", StringComparison.Ordinal) || n.Contains(" stock", StringComparison.Ordinal) || n.Contains("dividend", StringComparison.Ordinal);
        if (Bond().IsMatch(n) && !(equityFund && !n.Contains("bond", StringComparison.Ordinal))) return AssetClass.Bonds;
        if (Reit().IsMatch(n)) return AssetClass.RealEstate;
        if (International().IsMatch(n)) return AssetClass.InternationalStocks;
        if (t is "etf" or "mutual fund" or "" or "other" or "equity fund") return AssetClass.UsStocks;
        return AssetClass.Other;
    }

    [GeneratedRegex(@"\b(money market|govt? cash|treasury money|cash reserves?|federal money|prime money|mmf|sweep)\b")]
    private static partial Regex MoneyMarket();

    [GeneratedRegex(@"\b(target|retirement|lifecycle|freedom|lifepath|target ?date)\b.*\b20[2-7]\d\b|\b20[2-7]\d\b.*\b(fund|trust|target|retirement)\b|\btarget (retirement|date)\b")]
    private static partial Regex TargetDate();

    [GeneratedRegex(@"\b(balanced|wellington|wellesley|asset allocation|allocation fund|moderate|conservative growth|life ?strategy|60/40|multi-asset)\b")]
    private static partial Regex Balanced();

    [GeneratedRegex(@"\b(bonds?|treasury|treas|t-bills?|tips|income fund|fixed income|aggregate|agg|municipal|muni|govt|government|corporate|mortgage-backed|high yield|short-term inv|total return bond|core plus|stable value|cds?)\b")]
    private static partial Regex Bond();

    [GeneratedRegex(@"\b(reits?|real estate|realty|property)\b")]
    private static partial Regex Reit();

    [GeneratedRegex(@"\b(international|intl|int'l|global ex|ex[- ]us|ex[- ]u\.s\.|world ex|developed markets?|emerging|em markets?|europe|european|pacific|asia|japan|china|india|brazil|latin|eafe|ftse dev|foreign|overseas|msci (eafe|acwi ex|emerging|brazil|japan))\b")]
    private static partial Regex International();

    [GeneratedRegex(@"\b(adr|ads|plc|n\.?v\.?|s\.?a\.?|ag)\b")]
    private static partial Regex Adr();
}
