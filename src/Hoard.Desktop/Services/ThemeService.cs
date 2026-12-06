using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hoard.Core.Configuration;
using Hoard.Desktop.ViewModels;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Hoard.Desktop.Services;

public sealed record AccentPreset(string Name, string? Hex)
{
    /// <summary>The color shown beside the name (none for the Windows accent, which this app does not know in advance).</summary>
    public string? Swatch => Hex == ThemeService.WindowsAccent ? null : Hex ?? ThemeService.HoardBlue;

    public override string ToString() => Name;
}

/// <summary>
/// Applies the persisted UI theme (System/Light/Dark), accent color and window backdrop through WPF-UI. The dark theme
/// is Hoard's own (<see cref="NeonTheme"/>): the dashboards' navy canvas and slate panels on a solid window background,
/// so Mica/Acrylic apply to the light theme only.
/// and tells interested view models (charts) when the theme changes between light and dark - whether from Settings or,
/// under "System", from Windows switching while the app runs.
/// </summary>
public sealed class ThemeService
{
    private readonly HoardSettings _settings;
    private bool? _lastDark;

    /// <summary>Hoard's default accent: the blue of the dashboards' highlights and selected buttons.</summary>
    public const string HoardBlue = "#1D7BFF";
    /// <summary>Stored as the accent to follow the Windows accent color.</summary>
    public const string WindowsAccent = "windows";

    /// <summary>The previous presets' colors, so an accent picked before the dashboard palette maps to its brighter version.</summary>
    private static readonly Dictionary<string, string> LegacyAccents = new(StringComparer.OrdinalIgnoreCase)
    {
        ["#2a78d6"] = HoardBlue, ["#1baf7a"] = "#00C2A8", ["#008300"] = "#16C784", ["#4a3aa7"] = "#8B4DFF",
        ["#eb6834"] = "#FF6B2C", ["#e87ba4"] = "#FF2E88", ["#e34948"] = "#FF4D5E", ["#eda100"] = "#FFB020",
    };

    private static bool _windowHookRegistered;
    /// <summary>The service whose settings new windows follow (start-up can create a second one after setup).</summary>
    private static ThemeService? _current;

    public ThemeService(HoardSettings settings)
    {
        _settings = settings;
        if (_settings.Ui.AccentColor is { } old && LegacyAccents.TryGetValue(old, out var bright)) _settings.Ui.AccentColor = bright;
        _current = this;
        if (!_windowHookRegistered)
        {
            _windowHookRegistered = true;
            // Every Hoard window (main window and dialogs) gets the theme's background as it opens.
            EventManager.RegisterClassHandler(typeof(FluentWindow), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) => ApplyWindowBackground((FluentWindow)sender, ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark, _current?.Backdrop ?? "Mica")));
        }
        ApplicationThemeManager.Changed += (_, _) =>
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess()) OnThemeManagerChanged();
            else dispatcher.BeginInvoke(OnThemeManagerChanged);
        };
    }

    public static IReadOnlyList<string> ThemeOptions { get; } = ["System", "Light", "Dark"];
    public static IReadOnlyList<string> BackdropOptions { get; } = ["Mica", "Acrylic", "None"];
    public static IReadOnlyList<AccentPreset> AccentPresets { get; } =
    [
        new("Hoard blue (default)", null),
        new("Windows accent", WindowsAccent),
        new("Cyan", "#00B4FF"),
        new("Teal", "#00C2A8"),
        new("Green", "#16C784"),
        new("Violet", "#8B4DFF"),
        new("Orange", "#FF6B2C"),
        new("Pink", "#FF2E88"),
        new("Red", "#FF4D5E"),
        new("Gold", "#FFB020"),
    ];

    /// <summary>Raised when the effective theme flips between light and dark. Chart paints are already updated.</summary>
    public event Action? Changed;

    public string Theme => _settings.Ui.Theme;
    /// <summary>The accent in effect as #RRGGBB, or null when it follows Windows.</summary>
    public string? AccentHex => _settings.Ui.AccentColor == WindowsAccent ? null : _settings.Ui.AccentColor ?? HoardBlue;
    public string Backdrop => _settings.Ui.Backdrop;
    public bool IsDark => ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;

    /// <summary>Hoard blue unless an accent was chosen; null for "Windows accent" (WPF-UI follows the system color).</summary>
    private Color? CustomAccent => _settings.Ui.AccentColor == WindowsAccent ? null : TryParseColor(_settings.Ui.AccentColor ?? HoardBlue);

    /// <summary>Apply the persisted settings. Call once at start-up before any window is shown, and after changes.</summary>
    public void Apply()
    {
        var backdrop = ParseBackdrop(_settings.Ui.Backdrop);
        var customAccent = CustomAccent;

        switch (_settings.Ui.Theme)
        {
            case "Dark":
                ApplicationThemeManager.Apply(ApplicationTheme.Dark, backdrop, updateAccent: customAccent is null);
                break;
            case "Light":
                ApplicationThemeManager.Apply(ApplicationTheme.Light, backdrop, updateAccent: customAccent is null);
                break;
            default:
                ApplicationThemeManager.ApplySystemTheme(updateAccent: customAccent is null);
                break;
        }

        ApplyPalette();
        RaiseIfChanged();
    }

    /// <summary>The dark palette and solid window backgrounds in dark; WPF-UI's own look and the chosen backdrop in light.</summary>
    private void ApplyPalette()
    {
        var dark = IsDark;
        // The accent is re-applied for the theme in effect every time: a Windows light/dark switch under "System" does not
        // re-apply a chosen accent, and would otherwise keep the other theme's shades.
        var customAccent = CustomAccent;
        if (customAccent is { } accent)
            ApplicationAccentColorManager.Apply(accent, dark ? ApplicationTheme.Dark : ApplicationTheme.Light, systemGlassColor: false);
        NeonTheme.Apply(dark);
        BrandAssets.Apply(dark);
        if (dark && (customAccent ?? Application.Current?.TryFindResource("SystemAccentColor") as Color?) is { } baseAccent)
            NeonTheme.ApplyAccent(baseAccent);
        if (Application.Current is { } app)
            foreach (var w in app.Windows.OfType<FluentWindow>()) ApplyWindowBackground(w, dark, _settings.Ui.Backdrop);
    }

    /// <summary>Windows whose background this service set for the dark theme, so light can hand them back to the backdrop.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FluentWindow, object> Darkened = new();

    private static void ApplyWindowBackground(FluentWindow window, bool dark, string backdrop)
    {
        // Never change WindowBackdropType here: WPF-UI rebuilds the window chrome when it changes, which throws while a
        // window is loading and left the main window without navigation or title-bar buttons. The backdrop stays as the
        // window declares it; in dark an opaque background simply covers it.
        try
        {
            if (dark)
            {
                // Mica tints the window with the wallpaper, which made pages grey next to the dashboards: dark is solid.
                window.SetResourceReference(Control.BackgroundProperty, "ApplicationBackgroundBrush");
                Darkened.AddOrUpdate(window, true);
            }
            else if (Darkened.TryGetValue(window, out _))
            {
                Darkened.Remove(window);
                window.ClearValue(Control.BackgroundProperty);
                WindowBackgroundManager.UpdateBackground(window, ApplicationTheme.Light, ParseBackdrop(backdrop)); // clear again for Mica/Acrylic
            }
        }
        catch (Exception ex)
        {
            // A cosmetic failure must never stop a window from loading.
            ErrorLog.Write(ex, "Window theme");
        }
    }

    private void RaiseIfChanged()
    {
        var dark = IsDark;
        if (_lastDark == dark) return;
        _lastDark = dark;
        ChartResources.Update(dark);
        Changed?.Invoke();
    }

    /// <summary>Follow Windows light/dark switches while the main window is open (only meaningful for Theme = System).</summary>
    public void WatchSystem(Window window)
    {
        if (_settings.Ui.Theme == "System")
            SystemThemeWatcher.Watch(window, ParseBackdrop(_settings.Ui.Backdrop), updateAccents: _settings.Ui.AccentColor == WindowsAccent);
    }

    private void OnThemeManagerChanged()
    {
        ApplyPalette();
        RaiseIfChanged();
    }

    public void Update(string theme, string? accentHex, string backdrop)
    {
        _settings.Ui.Theme = ThemeOptions.Contains(theme) ? theme : "System";
        _settings.Ui.AccentColor = accentHex == WindowsAccent ? WindowsAccent : TryParseColor(accentHex) is null ? null : accentHex;
        _settings.Ui.Backdrop = BackdropOptions.Contains(backdrop) ? backdrop : "Mica";
        SettingsStore.Save(_settings);
        Apply();
    }

    public static WindowBackdropType ParseBackdrop(string? name) => name switch
    {
        "Acrylic" => WindowBackdropType.Acrylic,
        "None" => WindowBackdropType.None,
        _ => WindowBackdropType.Mica,
    };

    public static Color? TryParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch (FormatException) { return null; }
    }
}
