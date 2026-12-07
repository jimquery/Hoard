using Hoard.Core.Data;
using Hoard.Core.Domain;

namespace Hoard.Core.Investments;

/// <summary>A position typed in by the user or read from a holdings file.</summary>
public sealed record HoldingEntry(string? Ticker, string Name, decimal Quantity, decimal? Price, decimal? Value, decimal? CostBasis, string? Type = null);

/// <summary>
/// Investment accounts Plaid cannot reach (some 401(k)s, HSAs, old pensions), kept under the synthetic "Manual
/// investments" institution: the user enters the holdings (or imports a holdings file) and the price history keeps
/// their value current. The account's balance is the sum of its holdings, so it counts in net worth like any other.
/// Also used for CSV holdings imports into any account.
/// </summary>
public sealed class ManualInvestmentService
{
    public const string InstitutionName = "Manual investments";

    private readonly IInstitutionRepository _institutions;
    private readonly IAccountRepository _accounts;
    private readonly IInvestmentRepository _investments;

    public ManualInvestmentService(IInstitutionRepository institutions, IAccountRepository accounts, IInvestmentRepository investments)
    {
        _institutions = institutions;
        _accounts = accounts;
        _investments = investments;
    }

    public async Task<long> EnsureInstitutionAsync(CancellationToken ct = default)
    {
        var inst = (await _institutions.ListAsync(ct)).FirstOrDefault(i => i.Provider == ProviderKind.Manual);
        if (inst is not null) return inst.Id;
        return await _institutions.InsertAsync(new Institution
        {
            Name = InstitutionName, Provider = ProviderKind.Manual, IsEnabled = false, CreatedAtUtc = DateTime.UtcNow, LastSyncStatus = SyncStatus.Never,
        }, ct);
    }

    /// <summary>Creates a manual investment account. <paramref name="subtype"/> uses Plaid's names (401k, roth, brokerage, hsa, 529…).</summary>
    public async Task<long> AddAccountAsync(string name, string subtype, long? ownerId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Enter a name for the account.", nameof(name));
        var institutionId = await EnsureInstitutionAsync(ct);
        var account = new Account
        {
            InstitutionId = institutionId, ExternalId = "manual:" + Guid.NewGuid().ToString("N"), Name = name.Trim(), OrgName = InstitutionName,
            Currency = "USD", Balance = 0m, BalanceDateUtc = DateTime.UtcNow,
        };
        var id = await _accounts.UpsertAsync(account, ct);
        await _investments.SetAccountSubtypeAsync(id, subtype, ct);
        if (InvestmentSyncService.CategoryFor(subtype, await _accounts.ListCategoriesAsync(ct)) is { } categoryId)
            await _accounts.SetCategoryAsync(id, categoryId, ct);
        if (ownerId is not null) await _accounts.SetOwnerAsync(id, ownerId, ct);
        return id;
    }

    /// <summary>
    /// Replaces the account's holdings with <paramref name="entries"/>, finding or creating each security by ticker (or
    /// by name without one), and writes today's snapshot. A manual account's balance becomes the total.
    /// </summary>
    public async Task<int> SetHoldingsAsync(long accountId, IReadOnlyList<HoldingEntry> entries, InvestmentSource source, CancellationToken ct = default)
    {
        var securities = await _investments.ListSecuritiesAsync(ct);
        var today = DateTime.UtcNow.Date;
        var holdings = new List<Holding>();
        foreach (var e in entries.Where(e => e.Quantity != 0 || (e.Value ?? 0) != 0))
        {
            var securityId = await FindOrCreateSecurityAsync(e.Ticker, e.Name, e.Type, securities, ct);
            var known = securities.FirstOrDefault(s => s.Id == securityId);
            var cash = string.Equals(e.Type, "cash", StringComparison.OrdinalIgnoreCase) || (e.Ticker ?? "").StartsWith("CUR:", StringComparison.OrdinalIgnoreCase);
            var price = e.Price ?? (cash ? 1m : e.Value is { } v && e.Quantity != 0 ? v / e.Quantity : known?.ClosePrice);
            var quantity = e.Quantity == 0 && cash && e.Value is { } cv ? cv : e.Quantity;
            holdings.Add(new Holding
            {
                AccountId = accountId, SecurityId = securityId, Quantity = quantity, Price = price, PriceAsOf = today,
                Value = e.Value ?? (price is { } p ? Math.Round(quantity * p, 4) : null), CostBasis = e.CostBasis, Source = source,
            });
        }
        await _investments.ReplaceHoldingsAsync(accountId, holdings, ct);
        await _investments.WriteSnapshotAsync(accountId, DateOnly.FromDateTime(today), holdings, ct);
        await RefreshBalancesAsync([accountId], ct);
        return holdings.Count;
    }

    /// <summary>Sets manual accounts' balances to the value of their holdings (after an edit or a price refresh).</summary>
    public async Task RefreshBalancesAsync(IReadOnlyCollection<long>? accountIds = null, CancellationToken ct = default)
    {
        var manualInstitution = (await _institutions.ListAsync(ct)).FirstOrDefault(i => i.Provider == ProviderKind.Manual);
        if (manualInstitution is null) return;
        var holdings = await _investments.ListHoldingsAsync(ct);
        foreach (var account in await _accounts.ListByInstitutionAsync(manualInstitution.Id, ct))
        {
            if (accountIds is not null && !accountIds.Contains(account.Id)) continue;
            var value = holdings.Where(h => h.AccountId == account.Id).Sum(h => h.EffectiveValue);
            account.Balance = Math.Round(value, 2);
            account.BalanceDateUtc = DateTime.UtcNow;
            await _accounts.UpsertAsync(account, ct);
            await _accounts.UpsertSnapshotAsync(new BalanceSnapshot { AccountId = account.Id, AsOf = DateOnly.FromDateTime(DateTime.Today), Balance = account.Balance }, ct);
        }
    }

    /// <summary>The security with this ticker (any source) or, without a ticker, this name; created when there is none.</summary>
    public async Task<long> FindOrCreateSecurityAsync(string? ticker, string name, string? type, IReadOnlyList<InvestmentSecurity> known, CancellationToken ct = default)
    {
        var t = string.IsNullOrWhiteSpace(ticker) ? null : ticker.Trim().ToUpperInvariant();
        var match = t is null
            ? known.FirstOrDefault(s => string.Equals(s.Name, name.Trim(), StringComparison.OrdinalIgnoreCase) && s.SourceKey != PortfolioService.BenchmarkKey)
            : known.FirstOrDefault(s => string.Equals(s.Ticker, t, StringComparison.OrdinalIgnoreCase) && s.SourceKey != PortfolioService.BenchmarkKey);
        if (match is not null) return match.Id;
        var guessedType = type ?? (t is not null && t.Length == 5 && t.EndsWith('X') ? "mutual fund" : null);
        return await _investments.UpsertSecurityAsync(new InvestmentSecurity
        {
            SourceKey = t is null ? "name:" + Truncate(name.Trim().ToLowerInvariant(), 200) : "ticker:" + t,
            Ticker = t, Name = string.IsNullOrWhiteSpace(name) ? t ?? "Unknown" : name.Trim(), SecurityType = guessedType,
        }, ct);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
