using System.Globalization;
using System.Text.Json;
using Hoard.Desktop.Services;

namespace Hoard.Desktop.Reports;

/// <summary>
/// A view model that drives an ECharts page (Reports/Web) in a <see cref="Controls.WebDashboardHost"/>: it receives the
/// page's JSON messages and raises <see cref="PostToWeb"/> with JSON for the page.
/// </summary>
public interface IWebDashboardBridge
{
    event Action<string>? PostToWeb;
    Task HandleWebMessageAsync(string json);
}

/// <summary>Messages shared by every dashboard host: the start-up message and theme updates.</summary>
public static class WebDashboard
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(object message) => JsonSerializer.Serialize(message, Json);

    /// <summary>What the page needs to start: theme, formatting culture and the page to show.</summary>
    public static object InitMessage(string page, ThemeService theme) => new
    {
        type = "init",
        page,
        theme = ThemeInfo(theme),
        locale = CultureInfo.CurrentCulture.Name,
        currency = CurrencyCode(),
        today = DateOnly.FromDateTime(DateTime.Today),
    };

    public static object ThemeMessage(ThemeService theme) => new { type = "theme", theme = ThemeInfo(theme) };

    private static object ThemeInfo(ThemeService theme) => new { dark = theme.IsDark, accent = theme.AccentHex };

    private static string CurrencyCode()
    {
        try { return new RegionInfo(CultureInfo.CurrentCulture.Name).ISOCurrencySymbol; }
        catch (ArgumentException) { return "USD"; }
    }

    public static DateOnly ParseDate(JsonElement args, string name) =>
        DateOnly.ParseExact(args.GetProperty(name).GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static long? OptionalLong(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;
}
