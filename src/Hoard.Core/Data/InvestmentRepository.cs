using Dapper;
using Hoard.Core.Domain;

namespace Hoard.Core.Data;

/// <summary>Securities, holdings, their daily snapshots, investment transactions, prices, targets and saved plans (v5).</summary>
public interface IInvestmentRepository
{
    /// <summary>Insert or update by <see cref="InvestmentSecurity.SourceKey"/>; the user's class override and expense ratio are kept. Returns the id.</summary>
    Task<long> UpsertSecurityAsync(InvestmentSecurity security, CancellationToken ct = default);
    Task<IReadOnlyList<InvestmentSecurity>> ListSecuritiesAsync(CancellationToken ct = default);
    /// <summary>The user's corrections: asset class (null = automatic) and expense ratio (a fraction; null = unknown).</summary>
    Task SetSecurityDetailsAsync(long securityId, AssetClass? assetClass, decimal? expenseRatio, CancellationToken ct = default);
    Task MarkPriceLookupAsync(long securityId, bool failed, CancellationToken ct = default);

    /// <summary>Replaces every holding of the account with <paramref name="holdings"/> (a position that disappeared was sold).</summary>
    Task ReplaceHoldingsAsync(long accountId, IReadOnlyList<Holding> holdings, CancellationToken ct = default);
    Task<IReadOnlyList<Holding>> ListHoldingsAsync(CancellationToken ct = default);
    /// <summary>Re-prices holdings from <see cref="InvestmentSecurity.ClosePrice"/> (manual and imported holdings only), returning accounts touched.</summary>
    Task<IReadOnlyList<long>> RepriceHoldingsAsync(IReadOnlyDictionary<long, (decimal Price, DateTime AsOf)> prices, CancellationToken ct = default);

    /// <summary>Replaces the account's snapshot for the day with its current holdings.</summary>
    Task WriteSnapshotAsync(long accountId, DateOnly asOf, IReadOnlyList<Holding> holdings, CancellationToken ct = default);
    Task<IReadOnlyList<HoldingSnapshot>> ListSnapshotsAsync(DateOnly? from = null, CancellationToken ct = default);

    Task<UpsertOutcome> UpsertTransactionAsync(InvestmentTransaction tx, CancellationToken ct = default);
    Task<IReadOnlyList<InvestmentTransaction>> ListTransactionsAsync(DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default);
    /// <summary>The latest trade date stored for the institution's accounts, for the incremental window.</summary>
    Task<DateTime?> GetLatestTradeDateAsync(long institutionId, CancellationToken ct = default);
    Task<int> DeleteTransactionsByExternalIdAsync(long accountId, IReadOnlyCollection<string> externalIds, CancellationToken ct = default);

    Task UpsertPricesAsync(long securityId, IReadOnlyList<SecurityPrice> prices, CancellationToken ct = default);
    Task<IReadOnlyList<SecurityPrice>> ListPricesAsync(DateOnly? from = null, CancellationToken ct = default);
    /// <summary>InvestmentSecurity id → the latest day with a stored price.</summary>
    Task<IReadOnlyDictionary<long, DateTime>> GetLatestPriceDatesAsync(CancellationToken ct = default);

    Task<IReadOnlyList<InvestmentTarget>> ListTargetsAsync(CancellationToken ct = default);
    /// <summary>Replaces the target allocation (an empty list clears it).</summary>
    Task SaveTargetsAsync(IReadOnlyList<InvestmentTarget> targets, CancellationToken ct = default);

    /// <summary>Records the provider's subtype of an investment account (sync) and, separately, the user's tax treatment.</summary>
    Task SetAccountSubtypeAsync(long accountId, string? subtype, CancellationToken ct = default);
    Task SetTaxTreatmentAsync(long accountId, TaxTreatment? treatment, CancellationToken ct = default);

    Task<IReadOnlyList<InvestmentPlan>> ListPlansAsync(CancellationToken ct = default);
    Task<long> InsertPlanAsync(InvestmentPlan plan, CancellationToken ct = default);
    Task DeletePlanAsync(long id, CancellationToken ct = default);
}

public sealed class InvestmentRepository : IInvestmentRepository
{
    private readonly IDbConnectionFactory _f;
    public InvestmentRepository(IDbConnectionFactory f) => _f = f;

    private const string SecurityCols = """
        id, source_key, ticker, name, security_type, security_subtype, cusip, isin, sector, industry, is_cash_equivalent,
        close_price, close_price_as_of, currency, asset_class_override, expense_ratio, price_lookup_failed_at_utc, created_at_utc, updated_at_utc
        """;

    public async Task<long> UpsertSecurityAsync(InvestmentSecurity s, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        var now = DateTime.UtcNow;
        // A null from the source never wipes a value already known (an import has no CUSIP, a later Plaid sync does).
        await c.ExecuteAsync("""
            INSERT INTO securities (source_key, ticker, name, security_type, security_subtype, cusip, isin, sector, industry,
                                    is_cash_equivalent, close_price, close_price_as_of, currency, created_at_utc, updated_at_utc)
            VALUES (@SourceKey, @Ticker, @Name, @SecurityType, @SecuritySubtype, @Cusip, @Isin, @Sector, @Industry,
                    @IsCashEquivalent, @ClosePrice, @ClosePriceAsOf, @Currency, @now, @now)
            ON DUPLICATE KEY UPDATE
                ticker = COALESCE(VALUES(ticker), ticker), name = VALUES(name),
                security_type = COALESCE(VALUES(security_type), security_type), security_subtype = COALESCE(VALUES(security_subtype), security_subtype),
                cusip = COALESCE(VALUES(cusip), cusip), isin = COALESCE(VALUES(isin), isin),
                sector = COALESCE(VALUES(sector), sector), industry = COALESCE(VALUES(industry), industry),
                is_cash_equivalent = VALUES(is_cash_equivalent),
                close_price = IF(VALUES(close_price_as_of) IS NOT NULL AND (close_price_as_of IS NULL OR VALUES(close_price_as_of) >= close_price_as_of), VALUES(close_price), close_price),
                close_price_as_of = IF(VALUES(close_price_as_of) IS NOT NULL AND (close_price_as_of IS NULL OR VALUES(close_price_as_of) >= close_price_as_of), VALUES(close_price_as_of), close_price_as_of),
                currency = VALUES(currency), updated_at_utc = VALUES(updated_at_utc)
            """, new
        {
            s.SourceKey, s.Ticker, s.Name, s.SecurityType, s.SecuritySubtype, s.Cusip, s.Isin, s.Sector, s.Industry,
            s.IsCashEquivalent, s.ClosePrice, ClosePriceAsOf = s.ClosePriceAsOf?.Date, s.Currency, now,
        });
        return await c.ExecuteScalarAsync<long>("SELECT id FROM securities WHERE source_key = @SourceKey", new { s.SourceKey });
    }

    public async Task<IReadOnlyList<InvestmentSecurity>> ListSecuritiesAsync(CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        return (await c.QueryAsync<InvestmentSecurity>($"SELECT {SecurityCols} FROM securities ORDER BY name")).ToList();
    }

    public async Task SetSecurityDetailsAsync(long securityId, AssetClass? assetClass, decimal? expenseRatio, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        await c.ExecuteAsync("UPDATE securities SET asset_class_override = @cls, expense_ratio = @expenseRatio, updated_at_utc = @now WHERE id = @securityId",
            new { securityId, cls = (int?)assetClass, expenseRatio, now = DateTime.UtcNow });
    }

    public async Task MarkPriceLookupAsync(long securityId, bool failed, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        await c.ExecuteAsync("UPDATE securities SET price_lookup_failed_at_utc = @at WHERE id = @securityId",
            new { securityId, at = failed ? DateTime.UtcNow : (DateTime?)null });
    }

    public async Task ReplaceHoldingsAsync(long accountId, IReadOnlyList<Holding> holdings, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync("DELETE FROM holdings WHERE account_id = @accountId", new { accountId }, tx);
        var now = DateTime.UtcNow;
        // Two lots of one security (Plaid reports some positions per lot) become one row.
        foreach (var g in holdings.GroupBy(h => h.SecurityId))
        {
            var list = g.ToList();
            var qty = list.Sum(h => h.Quantity);
            var value = list.All(h => h.Value is null) ? (decimal?)null : list.Sum(h => h.EffectiveValue);
            var cost = list.All(h => h.CostBasis is null) ? (decimal?)null : list.Sum(h => h.CostBasis ?? 0m);
            var first = list[0];
            await c.ExecuteAsync("""
                INSERT INTO holdings (account_id, security_id, quantity, price, price_as_of, value, cost_basis, currency, source, updated_at_utc)
                VALUES (@accountId, @SecurityId, @qty, @Price, @PriceAsOf, @value, @cost, @Currency, @Source, @now)
                """, new { accountId, first.SecurityId, qty, first.Price, PriceAsOf = first.PriceAsOf?.Date, value, cost, first.Currency, Source = (int)first.Source, now }, tx);
        }
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<Holding>> ListHoldingsAsync(CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        return (await c.QueryAsync<Holding>("SELECT * FROM holdings")).ToList();
    }

    public async Task<IReadOnlyList<long>> RepriceHoldingsAsync(IReadOnlyDictionary<long, (decimal Price, DateTime AsOf)> prices, CancellationToken ct = default)
    {
        if (prices.Count == 0) return [];
        using var c = await _f.OpenAsync(ct);
        var touched = new HashSet<long>();
        foreach (var (securityId, (price, asOf)) in prices)
        {
            var accounts = await c.QueryAsync<long>(
                "SELECT account_id FROM holdings WHERE security_id = @securityId AND source <> @plaid AND (price_as_of IS NULL OR price_as_of <= @asOf)",
                new { securityId, plaid = (int)InvestmentSource.Plaid, asOf = asOf.Date });
            var list = accounts.ToList();
            if (list.Count == 0) continue;
            await c.ExecuteAsync("""
                UPDATE holdings SET price = @price, price_as_of = @asOf, value = ROUND(quantity * @price, 4), updated_at_utc = @now
                 WHERE security_id = @securityId AND source <> @plaid AND (price_as_of IS NULL OR price_as_of <= @asOf)
                """, new { securityId, price, asOf = asOf.Date, plaid = (int)InvestmentSource.Plaid, now = DateTime.UtcNow });
            touched.UnionWith(list);
        }
        return touched.ToList();
    }

    public async Task WriteSnapshotAsync(long accountId, DateOnly asOf, IReadOnlyList<Holding> holdings, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        using var tx = await c.BeginTransactionAsync(ct);
        var day = asOf.ToDateTime(TimeOnly.MinValue);
        await c.ExecuteAsync("DELETE FROM holding_snapshots WHERE account_id = @accountId AND as_of = @day", new { accountId, day }, tx);
        foreach (var g in holdings.GroupBy(h => h.SecurityId))
        {
            var list = g.ToList();
            await c.ExecuteAsync("""
                INSERT INTO holding_snapshots (account_id, security_id, as_of, quantity, price, value, cost_basis)
                VALUES (@accountId, @securityId, @day, @qty, @price, @value, @cost)
                """, new
            {
                accountId, securityId = g.Key, day, qty = list.Sum(h => h.Quantity), price = list[0].Price,
                value = list.Sum(h => h.EffectiveValue), cost = list.All(h => h.CostBasis is null) ? (decimal?)null : list.Sum(h => h.CostBasis ?? 0m),
            }, tx);
        }
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<HoldingSnapshot>> ListSnapshotsAsync(DateOnly? from = null, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        return (await c.QueryAsync<HoldingSnapshot>("SELECT * FROM holding_snapshots WHERE (@from IS NULL OR as_of >= @from) ORDER BY as_of",
            new { from = from?.ToDateTime(TimeOnly.MinValue) })).ToList();
    }

    public async Task<UpsertOutcome> UpsertTransactionAsync(InvestmentTransaction t, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        var now = DateTime.UtcNow;
        long? existingId = t.ExternalId is null
            ? await c.ExecuteScalarAsync<long?>("SELECT id FROM investment_transactions WHERE account_id = @AccountId AND fingerprint = @Fingerprint LIMIT 1", t)
            : await c.ExecuteScalarAsync<long?>("SELECT id FROM investment_transactions WHERE account_id = @AccountId AND external_id = @ExternalId", t);
        var args = new
        {
            t.AccountId, t.ExternalId, t.SecurityId, TradeDate = t.TradeDate.Date, t.Type, t.Subtype, Name = Trim(t.Name, 500), t.Quantity, t.Price,
            t.Amount, t.Fees, t.Currency, Source = (int)t.Source, t.Fingerprint, now, id = existingId,
        };
        if (existingId is null)
        {
            await c.ExecuteAsync("""
                INSERT INTO investment_transactions (account_id, external_id, security_id, trade_date, type, subtype, name, quantity, price,
                                                     amount, fees, currency, source, fingerprint, created_at_utc, updated_at_utc)
                VALUES (@AccountId, @ExternalId, @SecurityId, @TradeDate, @Type, @Subtype, @Name, @Quantity, @Price,
                        @Amount, @Fees, @Currency, @Source, @Fingerprint, @now, @now)
                """, args);
            return UpsertOutcome.Inserted;
        }
        var changed = await c.ExecuteAsync("""
            UPDATE investment_transactions
               SET security_id = @SecurityId, trade_date = @TradeDate, type = @Type, subtype = @Subtype, name = @Name, quantity = @Quantity,
                   price = @Price, amount = @Amount, fees = @Fees, currency = @Currency, fingerprint = @Fingerprint, updated_at_utc = @now
             WHERE id = @id AND NOT (security_id <=> @SecurityId AND trade_date = @TradeDate AND type = @Type AND subtype <=> @Subtype
                   AND name = @Name AND quantity = @Quantity AND price <=> @Price AND amount = @Amount AND fees <=> @Fees)
            """, args);
        return changed > 0 ? UpsertOutcome.Updated : UpsertOutcome.Unchanged;
    }

    public async Task<IReadOnlyList<InvestmentTransaction>> ListTransactionsAsync(DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        return (await c.QueryAsync<InvestmentTransaction>("""
            SELECT * FROM investment_transactions
             WHERE (@from IS NULL OR trade_date >= @from) AND (@to IS NULL OR trade_date <= @to)
             ORDER BY trade_date, id
            """, new { from = from?.ToDateTime(TimeOnly.MinValue), to = to?.ToDateTime(TimeOnly.MinValue) })).ToList();
    }

    public async Task<DateTime?> GetLatestTradeDateAsync(long institutionId, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        return await c.ExecuteScalarAsync<DateTime?>("""
            SELECT MAX(t.trade_date) FROM investment_transactions t JOIN accounts a ON a.id = t.account_id WHERE a.institution_id = @institutionId
            """, new { institutionId });
    }

    public async Task<int> DeleteTransactionsByExternalIdAsync(long accountId, IReadOnlyCollection<string> externalIds, CancellationToken ct = default)
    {
        if (externalIds.Count == 0) return 0;
        using var c = await _f.OpenAsync(ct);
        return await c.ExecuteAsync("DELETE FROM investment_transactions WHERE account_id = @accountId AND external_id IN @externalIds",
            new { accountId, externalIds });
    }

    public async Task UpsertPricesAsync(long securityId, IReadOnlyList<SecurityPrice> prices, CancellationToken ct = default)
    {
        if (prices.Count == 0) return;
        using var c = await _f.OpenAsync(ct);
        using var tx = await c.BeginTransactionAsync(ct);
        foreach (var chunk in prices.Chunk(500))
        {
            var values = string.Join(",", chunk.Select((_, i) => $"(@s, @d{i}, @c{i}, @a{i})"));
            var p = new DynamicParameters();
            p.Add("s", securityId);
            for (var i = 0; i < chunk.Length; i++)
            {
                p.Add("d" + i, chunk[i].AsOf.Date);
                p.Add("c" + i, chunk[i].Close);
                p.Add("a" + i, chunk[i].AdjClose);
            }
            await c.ExecuteAsync($"""
                INSERT INTO security_prices (security_id, as_of, close, adj_close) VALUES {values}
                ON DUPLICATE KEY UPDATE close = VALUES(close), adj_close = VALUES(adj_close)
                """, p, tx);
        }
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<SecurityPrice>> ListPricesAsync(DateOnly? from = null, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        return (await c.QueryAsync<SecurityPrice>("SELECT * FROM security_prices WHERE (@from IS NULL OR as_of >= @from) ORDER BY security_id, as_of",
            new { from = from?.ToDateTime(TimeOnly.MinValue) })).ToList();
    }

    public async Task<IReadOnlyDictionary<long, DateTime>> GetLatestPriceDatesAsync(CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        return (await c.QueryAsync<(long SecurityId, DateTime Latest)>("SELECT security_id, MAX(as_of) FROM security_prices GROUP BY security_id"))
            .ToDictionary(r => r.SecurityId, r => r.Latest);
    }

    public async Task<IReadOnlyList<InvestmentTarget>> ListTargetsAsync(CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        return (await c.QueryAsync<InvestmentTarget>("SELECT asset_class, target_pct FROM investment_targets ORDER BY asset_class")).ToList();
    }

    public async Task SaveTargetsAsync(IReadOnlyList<InvestmentTarget> targets, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync("DELETE FROM investment_targets", transaction: tx);
        foreach (var t in targets.Where(t => t.TargetPct > 0))
            await c.ExecuteAsync("INSERT INTO investment_targets (asset_class, target_pct) VALUES (@cls, @TargetPct)", new { cls = (int)t.AssetClass, t.TargetPct }, tx);
        await tx.CommitAsync(ct);
    }

    public async Task SetAccountSubtypeAsync(long accountId, string? subtype, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        await c.ExecuteAsync("UPDATE accounts SET account_subtype = @subtype WHERE id = @accountId AND NOT (account_subtype <=> @subtype)",
            new { accountId, subtype = subtype is { Length: > 60 } ? subtype[..60] : subtype });
    }

    public async Task SetTaxTreatmentAsync(long accountId, TaxTreatment? treatment, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        await c.ExecuteAsync("UPDATE accounts SET tax_treatment = @t WHERE id = @accountId", new { accountId, t = (int?)treatment });
    }

    public async Task<IReadOnlyList<InvestmentPlan>> ListPlansAsync(CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        return (await c.QueryAsync<InvestmentPlan>("SELECT * FROM investment_plans ORDER BY created_at_utc DESC")).ToList();
    }

    public async Task<long> InsertPlanAsync(InvestmentPlan plan, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        await c.ExecuteAsync("""
            INSERT INTO investment_plans (created_at_utc, title, answers_json, plan_markdown, targets_json)
            VALUES (@CreatedAtUtc, @Title, @AnswersJson, @PlanMarkdown, @TargetsJson)
            """, plan);
        return await c.ExecuteScalarAsync<long>("SELECT LAST_INSERT_ID()");
    }

    public async Task DeletePlanAsync(long id, CancellationToken ct = default)
    {
        using var c = await _f.OpenAsync(ct);
        await c.ExecuteAsync("DELETE FROM investment_plans WHERE id = @id", new { id });
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
}
