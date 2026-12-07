using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hoard.Desktop.Services;

/// <summary>
/// The brand kit's logo, app icon and navigation icons (Assets/Brand/dark|light), published as application resources so
/// XAML uses them with <c>{DynamicResource Brand…}</c> and they switch with the theme. The light kit is drawn for light
/// backgrounds, the dark kit (lighter outlines) for dark ones. The rail uses the kit's full-color icons.
/// </summary>
public static class BrandAssets
{
    /// <summary>Resource key → file in Assets/Brand/&lt;theme&gt;/.</summary>
    private static readonly (string Key, string File)[] Images =
    [
        ("BrandLogo", "hoard-logo-lockup.png"),
        ("BrandAppIconImage", "hoard-app-icon.png"),
        ("BrandAppIcon", "hoard-app-icon.ico"),
        ("BrandNavDashboard", "hoard-icon-dashboard.png"),
        ("BrandNavInstitutions", "hoard-icon-accounts.png"), // the bank building
        ("BrandNavAccounts", "hoard-icon-wallet.png"),
        ("BrandNavTransactions", "hoard-icon-transactions.png"),
        ("BrandNavBudget", "hoard-icon-goal.png"), // the target
        ("BrandNavReports", "hoard-icon-reports.png"),
        ("BrandNavInvestments", "hoard-icon-piggy.png"),
        ("BrandNavAdvisor", "hoard-icon-ai-advisor.png"),
        ("BrandNavSettings", "hoard-icon-settings.png"),
        ("BrandAdvisor", "hoard-icon-ai-advisor.png"),
    ];

    private static readonly Dictionary<string, ImageSource> Cache = new();

    public static void Apply(bool dark)
    {
        if (Application.Current is not { } app) return;
        var theme = dark ? "dark" : "light";
        foreach (var (key, file) in Images)
        {
            try
            {
                app.Resources[key] = Load(theme, file);
            }
            catch (Exception ex)
            {
                // A missing picture must not stop the app; the spot is simply left empty.
                ErrorLog.Write(ex, "Brand image " + file);
            }
        }
    }

    private static ImageSource Load(string theme, string file)
    {
        var path = $"{theme}/{file}";
        if (Cache.TryGetValue(path, out var cached)) return cached;
        var uri = new Uri($"pack://application:,,,/Assets/Brand/{path}", UriKind.Absolute);
        ImageSource image;
        if (file.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
        {
            // A BitmapFrame from the icon decoder: Window.Icon then picks the icon's own 16/32 px frames for the title bar
            // and taskbar instead of shrinking one large image.
            image = BitmapFrame.Create(uri, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
        else
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = uri;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            image = bitmap;
        }
        image.Freeze();
        Cache[path] = image;
        return image;
    }
}
