using System.Windows;
using System.Windows.Media;

namespace Hoard.Desktop.Services;

/// <summary>
/// Hoard's dark palette, matching the ECharts dashboards (Reports/Web/dashboard.css): a near-black navy canvas, slate
/// panels with blue-grey hairlines, and saturated status colors. Applied over WPF-UI's dark theme by putting the same
/// resource keys directly in the application's resources, which win over the merged theme dictionary. Light theme
/// removes them again and is WPF-UI's own.
/// </summary>
public static class NeonTheme
{
    // Dashboard tokens: --bg #0d1016, --panel #151a23, --panel-2 #1b212c, --border #252c3a, --text #e3e7f0, --muted #8a93a8.
    public const string Canvas = "#0A0D12";
    public const string Page = "#0D1016";
    public const string Panel = "#151A23";
    public const string Panel2 = "#1B212C";
    public const string Border = "#252C3A";

    /// <summary>Color key, its brush key, and the value. WPF-UI's brushes take their color through StaticResource, so both are replaced.</summary>
    private static readonly (string Color, string Brush, string Hex)[] Palette =
    [
        ("ApplicationBackgroundColor", "ApplicationBackgroundBrush", Canvas),

        // Page surface (the rounded area right of the rail) and cards on it.
        ("LayerFillColorDefault", "LayerFillColorDefaultBrush", Page),
        ("LayerFillColorAlt", "LayerFillColorAltBrush", "#10141C"),
        ("LayerOnMicaBaseAltFillColorDefault", "LayerOnMicaBaseAltFillColorDefaultBrush", Panel),
        ("CardBackgroundFillColorDefault", "CardBackgroundFillColorDefaultBrush", Panel),
        ("CardBackgroundFillColorSecondary", "CardBackgroundFillColorSecondaryBrush", Panel2),
        ("CardStrokeColorDefault", "CardStrokeColorDefaultBrush", Border),
        ("CardStrokeColorDefaultSolid", "CardStrokeColorDefaultSolidBrush", Border),

        // Popups, flyouts, menus, dialogs.
        ("SolidBackgroundFillColorBase", "SolidBackgroundFillColorBaseBrush", Page),
        ("SolidBackgroundFillColorBaseAlt", "SolidBackgroundFillColorBaseAltBrush", Canvas),
        ("SolidBackgroundFillColorSecondary", "SolidBackgroundFillColorSecondaryBrush", Panel),
        ("SolidBackgroundFillColorTertiary", "SolidBackgroundFillColorTertiaryBrush", Panel2),
        ("SolidBackgroundFillColorQuarternary", "SolidBackgroundFillColorQuarternaryBrush", "#222A37"),

        // Buttons, text boxes, combo boxes: slate faces, blue-grey edges.
        ("ControlFillColorDefault", "ControlFillColorDefaultBrush", Panel2),
        ("ControlFillColorSecondary", "ControlFillColorSecondaryBrush", "#232B39"),
        ("ControlFillColorTertiary", "ControlFillColorTertiaryBrush", "#161B24"),
        ("ControlFillColorInputActive", "ControlFillColorInputActiveBrush", "#0F131B"),
        ("ControlFillColorDisabled", "ControlFillColorDisabledBrush", "#141821"),
        ("ControlSolidFillColorDefault", "ControlSolidFillColorDefaultBrush", Panel2),
        ("ControlStrokeColorDefault", "ControlStrokeColorDefaultBrush", "#2A3242"),
        ("ControlStrokeColorSecondary", "ControlStrokeColorSecondaryBrush", "#364056"),
        ("ControlStrokeColorTertiary", "ControlStrokeColorTertiaryBrush", "#20262F"),
        ("ControlStrongStrokeColorDefault", "ControlStrongStrokeColorDefaultBrush", "#6B7488"),
        ("ControlStrongFillColorDefault", "ControlStrongFillColorDefaultBrush", "#8A93A8"),
        ("DividerStrokeColorDefault", "DividerStrokeColorDefaultBrush", Border),
        ("SurfaceStrokeColorDefault", "SurfaceStrokeColorDefaultBrush", "#2A3242"),
        ("SurfaceStrokeColorFlyout", "SurfaceStrokeColorFlyoutBrush", "#2A3242"),

        // Hover and pressed washes on list rows and subtle buttons: a hint of the dashboard blue instead of grey.
        ("SubtleFillColorSecondary", "SubtleFillColorSecondaryBrush", "#1F2E9BFF"),
        ("SubtleFillColorTertiary", "SubtleFillColorTertiaryBrush", "#142E9BFF"),

        ("TextFillColorPrimary", "TextFillColorPrimaryBrush", "#E8ECF5"),
        ("TextFillColorSecondary", "TextFillColorSecondaryBrush", "#A7B0C3"),
        ("TextFillColorTertiary", "TextFillColorTertiaryBrush", "#7F889C"),
        ("TextFillColorDisabled", "TextFillColorDisabledBrush", "#565E70"),

        // Status colors from the dashboards (POS, NEG, STATUS).
        ("SystemFillColorSuccess", "SystemFillColorSuccessBrush", "#1FD68F"),
        ("SystemFillColorCritical", "SystemFillColorCriticalBrush", "#FF4D6D"),
        ("SystemFillColorCaution", "SystemFillColorCautionBrush", "#FFB020"),
        ("SystemFillColorAttention", "SystemFillColorAttentionBrush", "#00B4FF"),
        ("SystemFillColorSuccessBackground", "SystemFillColorSuccessBackgroundBrush", "#0F2E24"),
        ("SystemFillColorCriticalBackground", "SystemFillColorCriticalBackgroundBrush", "#3A1520"),
        ("SystemFillColorCautionBackground", "SystemFillColorCautionBackgroundBrush", "#33270C"),
        ("SystemFillColorAttentionBackground", "SystemFillColorAttentionBackgroundBrush", "#0C2638"),
    ];

    /// <summary>Message bars: deep tints of the status colors with a matching hairline, instead of WPF-UI's browns.</summary>
    private static readonly (string Key, string Hex)[] Brushes =
    [
        ("InfoBarErrorSeverityBackgroundBrush", "#3A1520"), ("InfoBarErrorSeverityBorderBrush", "#6E2235"),
        ("InfoBarWarningSeverityBackgroundBrush", "#33270C"), ("InfoBarWarningSeverityBorderBrush", "#6B4E12"),
        ("InfoBarSuccessSeverityBackgroundBrush", "#0F2E24"), ("InfoBarSuccessSeverityBorderBrush", "#1B5E45"),
        ("InfoBarInformationalSeverityBackgroundBrush", "#0C2638"), ("InfoBarInformationalSeverityBorderBrush", "#174B6E"),
    ];

    /// <summary>Gradient edge WPF-UI draws around buttons and inputs: a lighter top over the slate stroke.</summary>
    private const string ElevationBorderKey = "ControlElevationBorderBrush";

    /// <summary>Puts the dark palette in place (<paramref name="dark"/>) or takes it out (light theme).</summary>
    public static void Apply(bool dark)
    {
        if (Application.Current is not { } app) return;
        var resources = app.Resources;
        foreach (var (colorKey, brushKey, hex) in Palette)
        {
            if (dark)
            {
                var color = (Color)ColorConverter.ConvertFromString(hex);
                resources[colorKey] = color;
                resources[brushKey] = Frozen(new SolidColorBrush(color));
            }
            else
            {
                resources.Remove(colorKey);
                resources.Remove(brushKey);
            }
        }
        foreach (var (key, hex) in Brushes)
        {
            if (dark) resources[key] = Frozen(new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)));
            else resources.Remove(key);
        }
        if (dark)
        {
            resources[ElevationBorderKey] = Frozen(new LinearGradientBrush(
                new GradientStopCollection { new((Color)ColorConverter.ConvertFromString("#3A455C"), 0), new((Color)ColorConverter.ConvertFromString("#2A3242"), 0.12) },
                new Point(0, 0), new Point(0, 3)) { MappingMode = BrushMappingMode.Absolute });
        }
        else
        {
            resources.Remove(ElevationBorderKey);
            // Text on accent fills: back to the light theme's own (the accent manager re-applies the fills themselves).
            foreach (var key in LightResetKeys) resources.Remove(key);
        }
    }

    /// <summary>
    /// Vivid accent shades for the dark theme. WPF-UI lightens the accent into pastels on dark backgrounds; the dashboards
    /// use the color at full strength (selected buttons, highlights) with white text, so the dark theme does the same.
    /// </summary>
    public static void ApplyAccent(Color accent)
    {
        if (Application.Current is not { } app) return;
        var r = app.Resources;
        Color light1 = Lighten(accent, 0.18), light2 = Lighten(accent, 0.34);
        void Set(string key, Color c) { r[key] = c; r[key + "Brush"] = Frozen(new SolidColorBrush(c)); }
        Set("SystemAccentColorPrimary", accent);
        Set("SystemAccentColorSecondary", light1);
        Set("SystemAccentColorTertiary", light2);
        r["AccentFillColorDefaultBrush"] = Frozen(new SolidColorBrush(accent));
        r["AccentFillColorSecondaryBrush"] = Frozen(new SolidColorBrush(light1));
        r["AccentFillColorTertiaryBrush"] = Frozen(new SolidColorBrush(Darken(accent, 0.12)));
        // Accent-colored text (links, selected tab headers) on the dark canvas: lighter, so it stays readable.
        r["AccentTextFillColorPrimaryBrush"] = Frozen(new SolidColorBrush(Lighten(accent, 0.42)));
        r["AccentTextFillColorSecondaryBrush"] = Frozen(new SolidColorBrush(Lighten(accent, 0.30)));
        r["AccentTextFillColorTertiaryBrush"] = Frozen(new SolidColorBrush(Lighten(accent, 0.18)));
        // Primary buttons (Appearance="Primary"): the accent itself, a lighter hover, a deeper press.
        r["AccentButtonBackground"] = Frozen(new SolidColorBrush(accent));
        r["AccentButtonBackgroundPointerOver"] = Frozen(new SolidColorBrush(Lighten(accent, 0.12)));
        r["AccentButtonBackgroundPressed"] = Frozen(new SolidColorBrush(Darken(accent, 0.12)));
        var onAccent = TextOn(accent);
        foreach (var key in AccentForegroundKeys) r[key] = Frozen(new SolidColorBrush(onAccent));
        r["TextOnAccentFillColorPrimary"] = onAccent;
        r["TextOnAccentFillColorPrimaryBrush"] = Frozen(new SolidColorBrush(onAccent));
        r["TextOnAccentFillColorSecondaryBrush"] = Frozen(new SolidColorBrush(Color.FromArgb(0xB3, onAccent.R, onAccent.G, onAccent.B)));
    }

    /// <summary>Text and glyphs drawn on an accent fill: primary buttons, checked toggle buttons, check-box ticks.</summary>
    private static readonly string[] AccentForegroundKeys =
    [
        "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed",
        "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPointerOver", "ToggleButtonForegroundCheckedPressed",
        "CheckBoxCheckGlyphForeground",
    ];
    /// <summary>
    /// What light theme takes back: the button and text-on-accent overrides. The system accent shades are not removed,
    /// because the accent manager has just written the light theme's own into the same dictionary.
    /// </summary>
    private static readonly string[] LightResetKeys =
    [
        "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed",
        "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed",
        "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPointerOver", "ToggleButtonForegroundCheckedPressed",
        "CheckBoxCheckGlyphForeground",
        "TextOnAccentFillColorPrimary", "TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSecondaryBrush",
    ];

    /// <summary>White on the accent unless it is too pale for white to read (gold, cyan), then the dashboard ink.</summary>
    private static Color TextOn(Color c)
    {
        static double Lin(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        var l = 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
        return 1.05 / (l + 0.05) >= 3.2 ? Colors.White : (Color)ColorConverter.ConvertFromString(Page);
    }

    private static Color Lighten(Color c, double f) =>
        Color.FromRgb((byte)(c.R + (255 - c.R) * f), (byte)(c.G + (255 - c.G) * f), (byte)(c.B + (255 - c.B) * f));

    private static Color Darken(Color c, double f) =>
        Color.FromRgb((byte)(c.R * (1 - f)), (byte)(c.G * (1 - f)), (byte)(c.B * (1 - f)));

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
