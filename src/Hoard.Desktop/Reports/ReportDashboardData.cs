using System.Globalization;
using System.Text.Json;
using Hoard.Core.Budgeting;
using Hoard.Core.Data;
using Hoard.Core.Domain;
using Hoard.Core.Reporting;
using Hoard.Core.Reporting.Weekly;

namespace Hoard.Desktop.Reports;

/// <summary>
/// Builds the data behind the ECharts report dashboards (Reports/Web). Every figure comes from the same services the
/// rest of Hoard uses (<see cref="ReportingService"/>, <see cref="BudgetService"/>), so the dashboards follow the same
/// rules: pending, duplicate and hidden-account transactions are left out, transfers are never income or spending,
/// and only account types ticked for spending reports feed the transaction-based pages. The page receives plain data
/// and does all the slicing and cross-filtering itself.
/// </summary>
public sealed class ReportDashboardData
{
    private readonly ReportingService _reports;
    private readonly IReportRepository _repo;
    private readonly IAccountRepository _accounts;
    private readonly BudgetService _budget;
    private readonly IInstitutionRepository _institutions;

    /// <summary>The most series a stacked chart gets before the smallest fold into one.</summary>
    private const int MaxStackedSeries = 12;
    private const string OtherTypesName = "All other types";

    private readonly Hoard.Core.Investments.PortfolioService? _portfolio;

    public ReportDashboardData(ReportingService reports, IReportRepository repo, IAccountRepository accounts, BudgetService budget, IInstitutionRepository institutions,
        Hoard.Core.Investments.PortfolioService? portfolio = null)
    {
        _portfolio = portfolio;
        _institutions = institutions;
        _reports = reports;
        _repo = repo;
        _accounts = accounts;
        _budget = budget;
    }

    /// <summary>Returns the data for one dashboard page; <paramref name="args"/> carries the page's own controls.</summary>
    public Task<object> GetAsync(string page, JsonElement args) => page switch
    {
        "home" => HomeAsync(Date(args, "from"), Date(args, "to"), Names(args, "people"), Names(args, "banks"), Names(args, "institutions")),
        "networth" => NetWorthAsync(Int(args, "months"), Bool(args, "includeEstimated") ?? true),
        "cashflow" => CashFlowAsync(Int(args, "months") ?? 12),
        "spending" => SpendingAsync(Date(args, "from"), Date(args, "to")),
        "budget" => BudgetAsync(Date(args, "month")),
        "balances" => BalancesAsync(),
        "college" => CollegeAsync(Long(args, "typeId"), Dec(args, "ratePercent") ?? 6m, Dec(args, "contribution")),
        "subscriptions" => SubscriptionsAsync(),
        _ => throw new ArgumentException($"Unknown report page \"{page}\"."),
    };

    // ---------------------------------------------------------------- Home dashboard

    /// <summary>The most points a net-worth line gets on the home dashboard; longer ranges are thinned evenly.</summary>
    private const int MaxHomePoints = 400;

    /// <summary>
    /// The home dashboard. Every account (so the page can build its person, bank and institution filters), and for the
    /// accounts that match the filters (each null or empty = any) and the chosen months: net worth over time, monthly
    /// income and expenses, and each spending transaction.
    /// </summary>
    /// <summary>The home page's portfolio tiles (v5); null when there are no holdings, so the panels stay hidden.</summary>
    private async Task<object?> InvestmentSummaryAsync()
    {
        if (_portfolio is null) return null;
        try
        {
            var r = await _portfolio.BuildAsync(DateOnly.FromDateTime(DateTime.Today).AddMonths(-12));
            if (r.IsEmpty || r.Holdings.Count == 0) return null;
            return new
            {
                total = r.TotalValue, gain = r.UnrealizedGain, changeMonth = r.ChangeMonth, changeYear = r.ChangeYear, equity = r.EquityShare,
                annualized = r.Total.AnnualizedReturn, income = r.TrailingYearIncome,
                byClass = r.ByAssetClass.Select(x => new { name = x.Name, value = x.Value, key = Hoard.Core.Domain.AssetClasses.All.FirstOrDefault(c => Hoard.Core.Domain.AssetClasses.Label(c) == x.Name).ToString() }),
                alerts = r.Drift.Count(d => d.Alert),
                concentration = r.Concentration.Count,
            };
        }
        catch (Exception ex)
        {
            Services.ErrorLog.Write(ex, "Dashboard investments");
            return null;
        }
    }

    private async Task<object> HomeAsync(DateOnly? fromArg, DateOnly? toArg, IReadOnlySet<string>? people, IReadOnlySet<string>? banks, IReadOnlySet<string>? institutionNames)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var toMonth = FirstOfMonth(toArg ?? today);
        if (toMonth > FirstOfMonth(today)) toMonth = FirstOfMonth(today);
        DateOnly? fromMonth = fromArg is { } f ? FirstOfMonth(f) : null; // null = all history
        if (fromMonth > toMonth) fromMonth = toMonth;
        var end = toMonth.AddMonths(1).AddDays(-1);
        if (end > today) end = today;

        var balances = await _repo.ListAccountBalancesAsync();
        IReadOnlySet<long>? accountIds = people is null && banks is null && institutionNames is null ? null
            : balances.Where(a => (people is null || people.Contains(OwnerLabel(a)))
                                  && (banks is null || banks.Contains(BankLabel(a)))
                                  && (institutionNames is null || institutionNames.Contains(a.InstitutionName)))
                .Select(a => a.AccountId).ToHashSet();
        var spendingTypes = (await _repo.ListAccountTypesAsync()).Where(t => t.IncludeInSpending).Select(t => t.Id).ToHashSet();
        var institutions = await _institutions.ListAsync();
        var report = await _reports.NetWorthAsync(fromMonth, end, accountIds);
        bool Selected(long id) => accountIds is null || accountIds.Contains(id);

        // Monthly income and expenses: the first month with data when the range is "all".
        var cashFrom = fromMonth ?? (report.Points.Count > 0 ? FirstOfMonth(report.Points[0].Date) : toMonth.AddMonths(-11));
        var cash = (await _reports.IncomeVsExpenseByAccountAsync(cashFrom, toMonth.AddMonths(1))).Where(r => Selected(r.AccountId)).ToList();
        var byMonth = cash.GroupBy(r => r.Month).ToDictionary(g => g.Key, g => (Income: g.Sum(r => r.Income), Expense: g.Sum(r => r.Expense)));
        var months = new List<object>();
        for (var m = cashFrom; m <= toMonth; m = m.AddMonths(1))
        {
            var v = byMonth.GetValueOrDefault(m);
            months.Add(new { month = m, income = v.Income, expense = v.Expense });
        }

        var spending = (await _repo.ListSpendingActivityAsync(cashFrom, end.AddDays(1))).Where(r => Selected(r.AccountId)).ToList();

        object? netWorth = null;
        if (report.Points.Count > 0)
        {
            var points = Thin(report.Points, MaxHomePoints);
            var types = FoldTypes(report.AssetTypes, report.LiabilityTypes, points);
            netWorth = new
            {
                dates = points.Select(p => p.Date).ToList(),
                netWorth = points.Select(p => p.NetWorth).ToList(),
                assets = points.Select(p => p.Assets).ToList(),
                liabilities = points.Select(p => p.Liabilities).ToList(),
                types = types.Select(t => new { name = t.Name, kind = t.Kind, values = points.Select(t.Value).ToList() }).ToList(),
                estimatedDays = report.Points.Count(p => p.IsEstimated),
                days = report.Points.Count,
            };
        }

        var lastSync = institutions.Where(i => i.LastSyncAtUtc is not null).Select(i => i.LastSyncAtUtc).Max();
        var investments = await InvestmentSummaryAsync();
        return new
        {
            investments,
            from = fromMonth,
            to = toMonth,
            end,
            firstMonth = cashFrom,
            latestBalanceUtc = balances.Where(b => b.BalanceDateUtc is not null).Select(b => b.BalanceDateUtc).Max(),
            lastSyncUtc = lastSync,
            failingInstitutions = institutions.Count(i => i.LastSyncStatus == SyncStatus.Failed),
            accounts = balances.Select(a =>
            {
                var change = report.AccountChanges.GetValueOrDefault(a.AccountId);
                return new
                {
                    id = a.AccountId,
                    name = a.Name,
                    owner = OwnerLabel(a),
                    bank = BankLabel(a),
                    institution = a.InstitutionName,
                    type = a.TypeName ?? ReportingService.UntypedName,
                    kind = a.TypeKind == AccountKind.Liability ? "liability" : "asset",
                    balance = a.Balance,
                    excluded = a.ExcludeFromNetWorth,
                    spending = a.TypeId is { } t && spendingTypes.Contains(t),
                    start = change?.Start,
                    end = change?.End,
                };
            }).ToList(),
            netWorth,
            months,
            spending = spending.Select(r => new
            {
                id = r.Id,
                d = DateOnly.FromDateTime(r.PostedAtUtc),
                amt = r.Spent,
                m = WeeklyReportBuilder.Merchant(r),
                desc = r.Description,
                acct = r.AccountName,
                g = r.GroupName,
                gid = r.GroupId,
                c = r.CategoryName ?? "Uncategorized",
                cid = r.CategoryId,
            }).ToList(),
            scope = await SpendingScopeAsync(),
        };
    }

    private const string Unassigned = "Unassigned";
    private static string OwnerLabel(AccountBalanceRow a) => string.IsNullOrWhiteSpace(a.OwnerName) ? Unassigned : a.OwnerName;
    private static string BankLabel(AccountBalanceRow a) => string.IsNullOrWhiteSpace(a.BankName) ? a.InstitutionName : a.BankName;

    /// <summary>At most <paramref name="max"/> evenly spaced points, always keeping the first and the last.</summary>
    private static IReadOnlyList<NetWorthPoint> Thin(IReadOnlyList<NetWorthPoint> points, int max)
    {
        if (points.Count <= max) return points;
        var step = (double)(points.Count - 1) / (max - 1);
        return Enumerable.Range(0, max).Select(i => points[(int)Math.Round(i * step)]).ToList();
    }

    // ---------------------------------------------------------------- Net worth

    private async Task<object> NetWorthAsync(int? months, bool includeEstimated)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var report = await _reports.NetWorthAsync(months is { } m ? today.AddMonths(-m) : null, today);
        var balances = await _reports.BalancesByTypeAsync();
        var allocation = balances.Groups.Where(g => g.Total != 0).Select(g => new
        {
            name = g.Name,
            kind = g.Kind == AccountKind.Liability ? "liability" : "asset",
            total = g.Total,
            accounts = g.Accounts.Where(a => !a.ExcludeFromNetWorth && a.Balance != 0)
                .Select(a => new { name = a.Name, institution = a.BankName, balance = a.Balance }).ToList(),
        }).ToList();

        if (report.Points.Count == 0)
            return new { empty = true, allocation };

        // "Include estimated history" off: only days on which every balance was observed at a sync.
        var points = includeEstimated ? report.Points : report.Points.Where(p => !p.IsEstimated).ToList();
        var observedOnlyEmpty = points.Count == 0;
        if (observedOnlyEmpty) points = report.Points;

        var types = FoldTypes(report.AssetTypes, report.LiabilityTypes, points);
        return new
        {
            empty = false,
            dates = points.Select(p => p.Date).ToList(),
            netWorth = points.Select(p => p.NetWorth).ToList(),
            assets = points.Select(p => p.Assets).ToList(),
            liabilities = points.Select(p => p.Liabilities).ToList(),
            estimated = points.Select(p => p.IsEstimated).ToList(),
            types = types.Select(t => new { name = t.Name, kind = t.Kind, values = points.Select(t.Value).ToList() }).ToList(),
            reliableFrom = report.ReliableFrom,
            observedOnlyEmpty,
            estimatedDays = points.Count(p => p.IsEstimated),
            allocation,
        };
    }

    private static List<(string Name, string Kind, Func<NetWorthPoint, decimal> Value)> FoldTypes(
        IReadOnlyList<string> assetTypes, IReadOnlyList<string> liabilityTypes, IReadOnlyList<NetWorthPoint> points)
    {
        var all = assetTypes.Select(t => (Name: t, Kind: "asset")).Concat(liabilityTypes.Select(t => (Name: t, Kind: "liability"))).ToList();
        if (all.Count <= MaxStackedSeries)
            return all.Select(t => (t.Name, t.Kind, (Func<NetWorthPoint, decimal>)(p => p.ByType.GetValueOrDefault(t.Name)))).ToList();
        // Keep the largest asset types by latest balance (every liability type stays); fold the other assets together.
        var latest = points[^1].ByType;
        var keepAssets = assetTypes.Where(t => t != OtherTypesName)
            .OrderByDescending(t => latest.GetValueOrDefault(t)).Take(Math.Max(1, MaxStackedSeries - 1 - liabilityTypes.Count)).ToList();
        var rest = assetTypes.Except(keepAssets).ToHashSet();
        var result = keepAssets.Select(t => (t, "asset", (Func<NetWorthPoint, decimal>)(p => p.ByType.GetValueOrDefault(t)))).ToList();
        result.Add((OtherTypesName, "asset", p => rest.Sum(t => p.ByType.GetValueOrDefault(t))));
        result.AddRange(liabilityTypes.Select(t => (t, "liability", (Func<NetWorthPoint, decimal>)(p => p.ByType.GetValueOrDefault(t)))));
        return result;
    }

    // ---------------------------------------------------------------- Cash flow

    private async Task<object> CashFlowAsync(int months)
    {
        months = Math.Clamp(months, 3, 120);
        var thisMonth = FirstOfMonth(DateOnly.FromDateTime(DateTime.Today));
        var from = thisMonth.AddMonths(-(months - 1));
        var rows = await _reports.IncomeVsExpenseAsync(from, thisMonth);
        var byGroup = await _repo.MonthlySpendingByGroupAsync(from, thisMonth.AddMonths(1));
        return new
        {
            currentMonth = thisMonth,
            months = rows.Select(r => new
            {
                month = r.Month, income = r.Income, expense = r.Expense, net = r.Net,
                uncategorized = r.UncategorizedIncome + r.UncategorizedExpense,
            }).ToList(),
            groups = byGroup.Select(g => new { month = g.Month, groupId = g.GroupId, group = g.GroupName, amount = g.Amount }).ToList(),
            scope = await SpendingScopeAsync(),
        };
    }

    // ---------------------------------------------------------------- Spending explorer

    private async Task<object> SpendingAsync(DateOnly? fromArg, DateOnly? toArg)
    {
        var thisMonth = FirstOfMonth(DateOnly.FromDateTime(DateTime.Today));
        var to = FirstOfMonth(toArg ?? thisMonth);
        var from = FirstOfMonth(fromArg ?? to.AddMonths(-11));
        if (from > to) (from, to) = (to, from);
        var rows = await _repo.ListSpendingActivityAsync(from, to.AddMonths(1));
        // The same months a year earlier, by group, for the "vs. a year ago" comparison (it follows a group filter).
        var prior = await _repo.MonthlySpendingByGroupAsync(from.AddYears(-1), to.AddMonths(1).AddYears(-1));
        return new
        {
            from, to,
            transactions = rows.Select(r => new
            {
                id = r.Id,
                d = DateOnly.FromDateTime(r.PostedAtUtc),
                amt = r.Spent,
                m = WeeklyReportBuilder.Merchant(r),
                desc = r.Description,
                acct = r.AccountName,
                g = r.GroupName,
                gid = r.GroupId,
                c = r.CategoryName ?? "Uncategorized",
                cid = r.CategoryId,
            }).ToList(),
            prior = prior.Select(p => new { month = p.Month.AddYears(1), group = p.GroupName, amount = p.Amount }).ToList(),
            scope = await SpendingScopeAsync(),
        };
    }

    // ---------------------------------------------------------------- Budget

    private async Task<object> BudgetAsync(DateOnly? monthArg)
    {
        var month = FirstOfMonth(monthArg ?? DateOnly.FromDateTime(DateTime.Today));
        var budget = await _budget.GetMonthAsync(month);
        var history = await _budget.HistoryAsync(month.AddMonths(-11), month);
        return new
        {
            month = budget.Month,
            isCurrentMonth = budget.IsCurrentMonth,
            dayOfMonth = budget.DayOfMonth,
            daysInMonth = budget.DaysInMonth,
            totalTarget = budget.TotalTarget,
            targetedActual = budget.TargetedActual,
            targetedProjected = budget.TargetedProjected,
            totalActual = budget.TotalActual,
            lines = budget.Lines.Where(l => l.Target is not null || l.Actual != 0 || l.Forecast.Predicted > 0).Select(l => new
            {
                groupId = l.GroupId, group = l.GroupName, target = l.Target, actual = l.Actual, projected = l.Projected,
                forecast = l.Forecast.Predicted, used = l.Used, status = StatusKey(l.Status),
            }).ToList(),
            history = history.Select(h => new { month = h.Month, groupId = h.GroupId, group = h.GroupName, target = h.Target, actual = h.Actual }).ToList(),
        };
    }

    private static string StatusKey(BudgetStatus s) => s switch
    {
        BudgetStatus.Over => "over",
        BudgetStatus.AtRisk => "risk",
        BudgetStatus.OnTrack => "ok",
        _ => "none",
    };

    // ---------------------------------------------------------------- Balances

    private async Task<object> BalancesAsync()
    {
        var report = await _reports.BalancesByTypeAsync();
        return new
        {
            netWorth = report.NetWorth,
            assets = report.Assets,
            liabilities = report.Liabilities,
            latestBalanceUtc = report.LatestBalanceUtc,
            groups = report.Groups.Select(g => new
            {
                typeId = g.TypeId, name = g.Name, kind = g.Kind == AccountKind.Liability ? "liability" : "asset", color = g.Color,
                total = g.Total, excludedTotal = g.ExcludedTotal,
                accounts = g.Accounts.Select(a => new
                {
                    id = a.AccountId, name = a.Name, institution = a.BankName, owner = a.OwnerName ?? "Unassigned",
                    balance = a.Balance, excluded = a.ExcludeFromNetWorth, asOf = a.BalanceDateUtc,
                }).ToList(),
            }).ToList(),
        };
    }

    // ---------------------------------------------------------------- College savings

    private async Task<object> CollegeAsync(long? typeId, decimal ratePercent, decimal? contribution)
    {
        var types = (await _repo.ListAccountTypesAsync()).Select(t => new { id = t.Id, name = t.Name }).ToList();
        var pick = types.FirstOrDefault(t => t.id == typeId)
                   ?? types.FirstOrDefault(t => t.name.Contains("College", StringComparison.OrdinalIgnoreCase))
                   ?? types.FirstOrDefault();
        if (pick is null) return new { types, typeId = (long?)null, owners = Array.Empty<object>() };

        var rate = Math.Clamp(ratePercent, -50m, 50m) / 100m;
        var report = await _reports.CollegeSavingsAsync(pick.id, rate, contribution);
        var today = report.AsOf;
        return new
        {
            types,
            typeId = (long?)pick.id,
            typeName = report.TypeName,
            annualRate = report.AnnualRate,
            currentTotal = report.CurrentTotal,
            projectedTotal = report.ProjectedTotal,
            owners = report.Owners.Select(o => new
            {
                name = o.OwnerName,
                age = o.AgeNow,
                hasBirthday = o.DateOfBirth is not null,
                eighteenth = o.EighteenthBirthday,
                monthsTo18 = o.MonthsTo18,
                current = o.CurrentTotal,
                monthly = o.MonthlyContribution,
                projected = o.ProjectedAt18,
                accounts = o.Accounts.Select(a => new
                {
                    accountId = a.AccountId, name = a.Name, bank = a.BankName, balance = a.Balance, monthly = a.MonthlyContribution,
                    source = a.ContributionSource switch
                    {
                        ContributionSource.Planned => "planned",
                        ContributionSource.PageOverride => "page figure",
                        _ => "12-mo avg",
                    },
                    planned = a.PlannedMonthlyContribution,
                    projected = a.ProjectedAt18,
                }).ToList(),
                // Month-by-month growth until the 18th birthday: what was put in (balance today plus contributions) and the total with growth.
                path = o.MonthsTo18 is { } n && n > 0
                    ? Enumerable.Range(0, n + 1).Select(m => new
                    {
                        date = today.AddMonths(m),
                        value = o.Accounts.Sum(a => CollegeProjection.FutureValue(a.Balance, a.MonthlyContribution, report.AnnualRate, m)),
                        contributed = o.Accounts.Sum(a => a.Balance + a.MonthlyContribution * m),
                    }).ToList()
                    : null,
            }).ToList(),
        };
    }

    public Task SetPlannedContributionAsync(long accountId, decimal? planned) =>
        _accounts.SetPlannedContributionAsync(accountId, planned is { } p ? Math.Round(p, 2) : null);

    // ---------------------------------------------------------------- Subscriptions

    private async Task<object> SubscriptionsAsync()
    {
        var report = await _reports.SubscriptionsAsync();
        return new
        {
            from = report.From,
            asOf = report.AsOf,
            examined = report.TransactionsExamined,
            activeAnnualCost = report.ActiveAnnualCost,
            subscriptions = report.Subscriptions.OrderByDescending(s => s.AnnualCost).Select(s => new
            {
                vendor = s.Vendor,
                cadence = SubscriptionDetector.CadenceLabel(s.Cadence),
                typical = s.TypicalAmount,
                latest = s.LatestAmount,
                annual = s.AnnualCost,
                first = s.FirstCharge,
                last = s.LastCharge,
                active = s.IsActive,
                accounts = s.Accounts,
                category = s.CategoryName,
                charges = s.Charges.OrderBy(c => c.PostedOn)
                    .Select(c => new { date = c.PostedOn, amount = c.Amount, desc = c.Description, account = c.AccountName }).ToList(),
            }).ToList(),
        };
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Which account types feed the transaction-based pages, for the note under them.</summary>
    private async Task<string> SpendingScopeAsync()
    {
        var types = (await _accounts.ListCategoriesAsync()).Where(t => t.IncludeInSpending).Select(t => t.Name).ToList();
        return types.Count == 0
            ? "No account type is ticked for spending reports (Accounts › Account types), so nothing is counted."
            : $"Counts transactions in {string.Join(", ", types)} accounts only (Accounts › Account types › Spending reports). Transfers are excluded.";
    }

    private static DateOnly FirstOfMonth(DateOnly d) => new(d.Year, d.Month, 1);

    private static JsonElement? Prop(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? v : null;

    private static int? Int(JsonElement a, string n) => Prop(a, n) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt32(out var i) ? i : null;
    private static long? Long(JsonElement a, string n) => Prop(a, n) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var i) ? i : null;
    private static decimal? Dec(JsonElement a, string n) => Prop(a, n) is { ValueKind: JsonValueKind.Number } v && v.TryGetDecimal(out var d) ? d : null;
    private static bool? Bool(JsonElement a, string n) => Prop(a, n) is { } v && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
    /// <summary>A list of names; null when absent or empty (no filter).</summary>
    private static IReadOnlySet<string>? Names(JsonElement a, string n) =>
        Prop(a, n) is { ValueKind: JsonValueKind.Array } v && v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToHashSet(StringComparer.Ordinal) is { Count: > 0 } set
            ? set : null;
    private static DateOnly? Date(JsonElement a, string n) =>
        Prop(a, n) is { ValueKind: JsonValueKind.String } v && DateOnly.TryParseExact(v.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
