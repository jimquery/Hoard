using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hoard.Desktop.Reports;
using Hoard.Desktop.Services;

namespace Hoard.Desktop.ViewModels;

public sealed record RangeOption(string Label, int? Months)
{
    public override string ToString() => Label;
}

public sealed record MonthOption(DateOnly Month)
{
    public string Label => Month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
    public override string ToString() => Label;
}

/// <summary>
/// Backs the Reports page. The seven analysis reports are ECharts dashboards (Reports/Web) hosted in one WebView2;
/// this view model is their bridge: the page asks for a report's data with a JSON message, gets an answer built by
/// <see cref="ReportDashboardData"/>, and sends actions back (open transactions, save a planned contribution).
/// Possible duplicates and Weekly spending stay native WPF tabs.
/// </summary>
public sealed partial class ReportsViewModel : ObservableObject, IWebDashboardBridge
{
    public const int NetWorthTab = 0, IncomeTab = 1, SpendingTab = 2, BudgetTab = 3, BalancesTab = 4, CollegeTab = 5, SubscriptionsTab = 6,
        DuplicatesTab = 7, WeeklyTab = 8;

    /// <summary>The dashboard page shown for each report tab (index = tab).</summary>
    public static readonly string[] DashboardPages = ["networth", "cashflow", "spending", "budget", "balances", "college", "subscriptions"];

    private readonly ReportDashboardData _data;
    private readonly ThemeService _theme;

    public ReportsViewModel(ReportDashboardData data, ThemeService theme, DuplicatesViewModel duplicates, WeeklyReportViewModel weekly)
    {
        _data = data;
        _theme = theme;
        Duplicates = duplicates;
        Weekly = weekly;
        Duplicates.Saved += () => { DuplicatesChanged?.Invoke(); _ = LoadAllAsync(); };
        theme.Changed += () => Post(WebDashboard.ThemeMessage(theme));
    }

    /// <summary>Set by the main view model: opens the Transactions page filtered to a category (or all) and a date range.</summary>
    public Func<long?, DateOnly, DateOnly, Task>? ShowTransactions { get; set; }

    /// <summary>Raised with a JSON message for the dashboard page; the view forwards it to the WebView2.</summary>
    public event Action<string>? PostToWeb;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "";
    /// <summary>Which report tab is showing (see the *Tab constants).</summary>
    [ObservableProperty] private int _selectedReportIndex;

    /// <summary>True while one of the dashboard tabs is selected, so the view shows the WebView2.</summary>
    public bool IsDashboardTab => SelectedReportIndex is >= 0 and < DuplicatesTab;
    public bool IsDuplicatesTab => SelectedReportIndex == DuplicatesTab;
    public bool IsWeeklyTab => SelectedReportIndex == WeeklyTab;

    /// <summary>Reports › Possible duplicates.</summary>
    public DuplicatesViewModel Duplicates { get; }
    /// <summary>Reports › Weekly spending (and its email schedule).</summary>
    public WeeklyReportViewModel Weekly { get; }
    /// <summary>Raised after duplicates were marked or unmarked, so the other pages refresh.</summary>
    public event Action? DuplicatesChanged;

    private string CurrentPage => DashboardPages[Math.Clamp(SelectedReportIndex, 0, DashboardPages.Length - 1)];

    partial void OnSelectedReportIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsDashboardTab));
        OnPropertyChanged(nameof(IsDuplicatesTab));
        OnPropertyChanged(nameof(IsWeeklyTab));
        // The duplicates scan reads every transaction in range, so it runs when its tab is opened.
        if (value == DuplicatesTab && !Duplicates.HasPendingChanges && !Duplicates.IsBusy) Run(Duplicates.LoadAsync, "Possible duplicates");
        if (value == WeeklyTab) { Weekly.RefreshSummary(); Run(Weekly.EnsureLoadedAsync, "Weekly spending"); }
        if (IsDashboardTab) Post(new { type = "show", page = CurrentPage });
    }

    /// <summary>Data changed (sync, categorization, duplicates): the dashboards drop what they hold and reload the page on view.</summary>
    [RelayCommand]
    public Task LoadAllAsync()
    {
        Status = "";
        Post(new { type = "refresh" });
        return Task.CompletedTask;
    }

    /// <summary>
    /// Handles one message from the dashboard page. Requests carry an id and get exactly one reply with that id
    /// ({ id, ok, data } or { id, ok: false, error }).
    /// </summary>
    public async Task HandleWebMessageAsync(string json)
    {
        long? id = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("id", out var idEl) && idEl.TryGetInt64(out var i)) id = i;
            var kind = root.TryGetProperty("kind", out var k) ? k.GetString() : null;
            var args = root.TryGetProperty("args", out var a) ? a.Clone() : default;
            switch (kind)
            {
                case "ready":
                    Post(WebDashboard.InitMessage(CurrentPage, _theme));
                    break;
                case "get":
                    var page = root.GetProperty("page").GetString() ?? "";
                    IsBusy = true;
                    try { Reply(id, await _data.GetAsync(page, args)); }
                    finally { IsBusy = false; }
                    break;
                case "navigate":
                    var target = Array.IndexOf(DashboardPages, args.GetProperty("page").GetString());
                    if (target >= 0) SelectedReportIndex = target;
                    Reply(id, null);
                    break;
                case "openTransactions":
                    await OpenTransactionsAsync(args);
                    Reply(id, null);
                    break;
                case "setPlanned":
                    var accountId = args.GetProperty("accountId").GetInt64();
                    decimal? planned = args.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;
                    await _data.SetPlannedContributionAsync(accountId, planned);
                    Reply(id, null);
                    break;
                case "error":
                    ErrorLog.Write(new InvalidOperationException(args.ToString()), "Reports dashboard script");
                    break;
                default:
                    throw new InvalidOperationException($"Unknown message \"{kind}\".");
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Reports");
            if (id is not null) Post(new { id, ok = false, error = ex.Message });
            else Status = ex.Message;
        }
    }

    private async Task OpenTransactionsAsync(JsonElement args)
    {
        if (ShowTransactions is null) return;
        await ShowTransactions(WebDashboard.OptionalLong(args, "categoryId"), WebDashboard.ParseDate(args, "from"), WebDashboard.ParseDate(args, "to"));
    }

    private void Reply(long? id, object? data)
    {
        if (id is not null) Post(new { id, ok = true, data });
    }

    private void Post(object message) => PostToWeb?.Invoke(WebDashboard.Serialize(message));

    /// <summary>Runs a fire-and-forget load; without this an exception vanished and the tab silently kept stale data.</summary>
    private async void Run(Func<Task> load, string context)
    {
        try
        {
            await load();
            Status = "";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            ErrorLog.Write(ex, context);
        }
    }
}
