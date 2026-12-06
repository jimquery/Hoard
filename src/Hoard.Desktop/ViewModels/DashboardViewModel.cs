using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hoard.Desktop.Reports;
using Hoard.Desktop.Services;

namespace Hoard.Desktop.ViewModels;

/// <summary>
/// Home page: an ECharts dashboard (the "home" page of Reports/Web) that combines the most useful report charts, with a
/// header that filters everything by person, bank, institution and months. The page does the filtering and asks for the
/// data of the chosen accounts and months; this view model answers through <see cref="ReportDashboardData"/>.
/// </summary>
public sealed partial class DashboardViewModel : ObservableObject, IWebDashboardBridge
{
    private const string Page = "home";

    private readonly ReportDashboardData _data;
    private readonly ThemeService _theme;

    public DashboardViewModel(ReportDashboardData data, ThemeService theme)
    {
        _data = data;
        _theme = theme;
        theme.Changed += () => Post(WebDashboard.ThemeMessage(theme));
    }

    public event Action<string>? PostToWeb;

    /// <summary>Set by the main view model: opens the Transactions page filtered to a category (or all) and a date range.</summary>
    public Func<long?, DateOnly, DateOnly, Task>? ShowTransactions { get; set; }
    /// <summary>Set by the main view model: opens Reports on the named dashboard page ("networth", "spending", …).</summary>
    public Action<string>? OpenReport { get; set; }

    [ObservableProperty] private string _status = "";

    /// <summary>Data changed (sync, categorization, duplicates): the page drops what it holds and reloads.</summary>
    [RelayCommand]
    public Task LoadAsync()
    {
        Post(new { type = "refresh" });
        return Task.CompletedTask;
    }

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
                    Post(WebDashboard.InitMessage(Page, _theme));
                    break;
                case "get":
                    Reply(id, await _data.GetAsync(Page, args));
                    break;
                case "navigate":
                    if (args.GetProperty("page").GetString() is { } page) OpenReport?.Invoke(page);
                    Reply(id, null);
                    break;
                case "openTransactions":
                    if (ShowTransactions is not null)
                        await ShowTransactions(WebDashboard.OptionalLong(args, "categoryId"), WebDashboard.ParseDate(args, "from"), WebDashboard.ParseDate(args, "to"));
                    Reply(id, null);
                    break;
                case "error":
                    ErrorLog.Write(new InvalidOperationException(args.ToString()), "Dashboard script");
                    break;
                default:
                    throw new InvalidOperationException($"Unknown message \"{kind}\".");
            }
            Status = "";
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Dashboard");
            if (id is not null) Post(new { id, ok = false, error = ex.Message });
            else Status = ex.Message;
        }
    }

    private void Reply(long? id, object? data)
    {
        if (id is not null) Post(new { id, ok = true, data });
    }

    private void Post(object message) => PostToWeb?.Invoke(WebDashboard.Serialize(message));
}
