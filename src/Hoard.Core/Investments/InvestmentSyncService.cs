using System.Globalization;
using Hoard.Core.Data;
using Hoard.Core.Domain;
using Hoard.Core.Providers.Plaid;
using Hoard.Core.Sync;
using Microsoft.Extensions.Logging;

namespace Hoard.Core.Investments;

/// <summary>What one investment download did, for the sync log and the status line.</summary>
public sealed record InvestmentSyncResult(int Accounts, int Holdings, int TransactionsAdded, int TransactionsUpdated, string? Warning);

/// <summary>
/// Downloads a Plaid institution's investment data after its regular sync: holdings with their securities (replacing
/// each account's positions and writing today's snapshot) and the investment transactions since the last download,
/// or Plaid's full 24 months the first time. Investment transactions live in their own table, so buys and sells never
/// reach budgets or spending reports.
///
/// Problems that only the user can solve (consent, no investment accounts) set the institution's
/// <see cref="InvestmentsStatus"/> and are reported as a warning; they never fail the institution's sync.
/// </summary>
public sealed class InvestmentSyncService
{
    /// <summary>Plaid keeps 24 months of investment transactions; the first download asks for all of it.</summary>
    public const int FullHistoryDays = 730;
    /// <summary>Later downloads re-read this many days before the latest stored trade, to pick up late corrections.</summary>
    public const int OverlapDays = 14;

    private readonly IInstitutionRepository _institutions;
    private readonly IAccountRepository _accounts;
    private readonly IInvestmentRepository _investments;
    private readonly PlaidClient _plaid;
    private readonly ILogger<InvestmentSyncService> _log;

    public InvestmentSyncService(IInstitutionRepository institutions, IAccountRepository accounts, IInvestmentRepository investments,
        PlaidClient plaid, ILogger<InvestmentSyncService> log)
    {
        _institutions = institutions;
        _accounts = accounts;
        _investments = investments;
        _plaid = plaid;
        _log = log;
    }

    /// <summary>Downloads the institution's investment data when it is switched on; null when it is off.</summary>
    public async Task<InvestmentSyncResult?> SyncPlaidAsync(Institution inst, string credentialJson, CancellationToken ct = default)
    {
        if (inst.Provider != ProviderKind.Plaid || inst.InvestmentsStatus != InvestmentsStatus.On) return null;
        var cred = PlaidCredential.FromJson(credentialJson);

        var latest = await _investments.GetLatestTradeDateAsync(inst.Id, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var start = latest is { } l && inst.InvestmentsSyncedAtUtc is not null
            ? DateOnly.FromDateTime(l).AddDays(-OverlapDays)
            : today.AddDays(-FullHistoryDays);

        PlaidInvestmentData data;
        try
        {
            data = await _plaid.GetInvestmentsAsync(cred, start, today, ct);
        }
        catch (PlaidInvestmentsException ex)
        {
            var status = ex.Problem switch
            {
                PlaidInvestmentsProblem.NeedsConsent => InvestmentsStatus.NeedsConsent,
                PlaidInvestmentsProblem.NotAvailable => InvestmentsStatus.NotAvailable,
                _ => InvestmentsStatus.On, // not ready yet: stay on and try again next time
            };
            await _institutions.SetInvestmentsStatusAsync(inst.Id, status, ex.Message, null, ct);
            _log.LogInformation("Investment data of {Institution} not downloaded: {Reason}", inst.Name, ex.Message);
            return new InvestmentSyncResult(0, 0, 0, 0, ex.Message);
        }

        var result = await StoreAsync(inst, data, today, ct);
        await _institutions.SetInvestmentsStatusAsync(inst.Id, InvestmentsStatus.On, null, DateTime.UtcNow, ct);
        _log.LogInformation("Investments synced for {Institution}: {Accounts} accounts, {Holdings} holdings, +{Added}/~{Updated} transactions",
            inst.Name, result.Accounts, result.Holdings, result.TransactionsAdded, result.TransactionsUpdated);
        return result;
    }

    /// <summary>Stores a download. Public for tests (a recorded Plaid response goes in, rows come out).</summary>
    public async Task<InvestmentSyncResult> StoreAsync(Institution inst, PlaidInvestmentData data, DateOnly today, CancellationToken ct = default)
    {
        // Securities first: holdings and transactions refer to them.
        var securityIds = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var s in data.Securities)
            securityIds[s.SecurityId] = await _investments.UpsertSecurityAsync(ToSecurity(s), ct);

        // Plaid account id → Hoard account. Investment accounts normally exist already (the regular sync saw them);
        // one that does not is created here so its holdings have somewhere to live.
        var accounts = (await _accounts.ListByInstitutionAsync(inst.Id, ct)).ToDictionary(a => a.ExternalId, StringComparer.Ordinal);
        var categories = await _accounts.ListCategoriesAsync(ct);
        var investmentAccounts = data.Accounts.Where(a => a.Type == "investment" || data.Holdings.Any(h => h.AccountId == a.AccountId)).ToList();
        var accountIds = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var pa in investmentAccounts)
        {
            if (!accounts.TryGetValue(pa.AccountId, out var account))
            {
                account = new Account
                {
                    InstitutionId = inst.Id, ExternalId = pa.AccountId, Name = PlaidClient.DisplayName(pa), OrgName = inst.Name,
                    Currency = pa.Currency, Balance = pa.Balance ?? 0m, BalanceDateUtc = DateTime.UtcNow,
                };
                account.Id = await _accounts.UpsertAsync(account, ct);
            }
            accountIds[pa.AccountId] = account.Id;
            await _investments.SetAccountSubtypeAsync(account.Id, pa.Subtype, ct);
            // A type for accounts the user has not typed yet: Retirement, College Savings or Investment.
            if (account.CategoryId is null && CategoryFor(pa.Subtype, categories) is { } categoryId)
                await _accounts.SetCategoryAsync(account.Id, categoryId, ct);
        }

        var holdingCount = 0;
        foreach (var (plaidAccountId, accountId) in accountIds)
        {
            var holdings = data.Holdings.Where(h => h.AccountId == plaidAccountId && securityIds.ContainsKey(h.SecurityId))
                .Select(h => new Holding
                {
                    AccountId = accountId, SecurityId = securityIds[h.SecurityId], Quantity = h.Quantity, Price = h.Price, PriceAsOf = h.PriceAsOf,
                    Value = h.Value, CostBasis = h.CostBasis, Currency = h.Currency, Source = InvestmentSource.Plaid,
                }).ToList();
            await _investments.ReplaceHoldingsAsync(accountId, holdings, ct);
            await _investments.WriteSnapshotAsync(accountId, today, holdings, ct);
            holdingCount += holdings.Count;
        }

        int added = 0, updated = 0;
        var cancelled = data.Transactions.Where(t => t.CancelTransactionId is not null).ToLookup(t => t.AccountId, t => t.CancelTransactionId!);
        foreach (var t in data.Transactions)
        {
            ct.ThrowIfCancellationRequested();
            if (!accountIds.TryGetValue(t.AccountId, out var accountId))
            {
                // A transaction of an account Plaid did not list with the holdings (closed since): store it under the
                // account if Hoard has one.
                if (!accounts.TryGetValue(t.AccountId, out var known)) continue;
                accountId = known.Id;
            }
            long? securityId = t.SecurityId is not null && securityIds.TryGetValue(t.SecurityId, out var sid) ? sid : null;
            var outcome = await _investments.UpsertTransactionAsync(new InvestmentTransaction
            {
                AccountId = accountId, ExternalId = t.TransactionId, SecurityId = securityId, TradeDate = t.Date, Type = t.Type, Subtype = t.Subtype,
                Name = t.Name, Quantity = t.Quantity, Price = t.Price, Amount = t.Amount, Fees = t.Fees, Currency = t.Currency,
                Source = InvestmentSource.Plaid, Fingerprint = Fingerprint(accountId, t.Date, t.Amount, t.Quantity, t.Type, t.Name),
            }, ct);
            if (outcome == UpsertOutcome.Inserted) added++;
            else if (outcome == UpsertOutcome.Updated) updated++;
        }
        // A "cancel" transaction names the one it reverses: drop both, as Plaid's own activity view does.
        foreach (var g in cancelled)
            if (accountIds.TryGetValue(g.Key, out var accountId))
            {
                var ids = g.Concat(data.Transactions.Where(t => t.AccountId == g.Key && t.CancelTransactionId is not null).Select(t => t.TransactionId)).ToList();
                await _investments.DeleteTransactionsByExternalIdAsync(accountId, ids, ct);
            }

        return new InvestmentSyncResult(accountIds.Count, holdingCount, added, updated,
            data.ActivityError is null ? null : $"Holdings were downloaded but the investment activity was not; the next sync tries again. {data.ActivityError}");
    }

    public static InvestmentSecurity ToSecurity(PlaidSecurity s) => new()
    {
        SourceKey = "plaid:" + s.SecurityId,
        Ticker = string.IsNullOrWhiteSpace(s.Ticker) ? null : s.Ticker.Trim(),
        Name = s.Name,
        SecurityType = s.Type,
        SecuritySubtype = s.Subtype,
        Cusip = s.Cusip,
        Isin = s.Isin,
        Sector = s.Sector,
        Industry = s.Industry,
        IsCashEquivalent = s.IsCashEquivalent,
        ClosePrice = s.ClosePrice,
        ClosePriceAsOf = s.ClosePriceAsOf,
        Currency = s.Currency,
    };

    /// <summary>Content identity of an investment transaction without a provider id (CSV imports).</summary>
    public static string Fingerprint(long accountId, DateTime date, decimal amount, decimal quantity, string type, string name) =>
        TransactionFingerprint.Compute(accountId, date, amount,
            $"{type} {quantity.ToString("0.########", CultureInfo.InvariantCulture)} {name}");

    /// <summary>The account type to give an untyped investment account, by Plaid subtype.</summary>
    public static long? CategoryFor(string? subtype, IReadOnlyList<AccountCategory> categories)
    {
        var treatment = TaxTreatments.FromSubtype(subtype);
        var s = (subtype ?? "").ToLowerInvariant();
        var name = s is "529" or "education savings account" ? "College Savings"
            : treatment == TaxTreatment.TaxDeferred || s.Contains("roth") ? "Retirement"
            : "Investment";
        return categories.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))?.Id;
    }
}
