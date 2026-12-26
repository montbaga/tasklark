using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Tasklark.App.Ui;

/// <summary>Light, dark or high contrast, as Windows is set.</summary>
public static class Theme
{
    private static readonly (string Name, string Light, string Dark, Func<Color> Contrast)[] Colors =
    [
        ("Paper", "#FCFBF7", "#1B2120", () => SystemColors.WindowColor),
        ("Edge", "#D5D1C4", "#3A4341", () => SystemColors.WindowTextColor),
        ("Ink", "#182522", "#F1EFE8", () => SystemColors.WindowTextColor),
        ("InkSoft", "#586661", "#A9B3AF", () => SystemColors.WindowTextColor),
        ("Line", "#E6E2D7", "#2F3836", () => SystemColors.WindowTextColor),
        ("Field", "#F1EEE4", "#28302F", () => SystemColors.WindowColor),
        ("Hover", "#E6E1D3", "#34403D", () => SystemColors.HighlightColor),
        ("Accent", "#0F6B5C", "#69D2BB", () => SystemColors.HighlightColor),
        ("AccentHover", "#0B5548", "#8ADFCC", () => SystemColors.HotTrackColor),
        ("OnAccent", "#FFFFFF", "#07211C", () => SystemColors.HighlightTextColor),
        ("Good", "#1B7A52", "#74D6A6", () => SystemColors.WindowTextColor),
        ("Bad", "#AE3125", "#F39A8D", () => SystemColors.WindowTextColor),
        ("Warm", "#FFF3D2", "#3A3016", () => SystemColors.WindowColor),
    ];

    /// <summary>The bird and its panel are dark glass on every screen, whatever Windows is set to: they lie over any colour.</summary>
    private static readonly (string Name, string Color, Func<Color> Contrast)[] NightColors =
    [
        ("Paper", "#12221F", () => SystemColors.WindowColor), ("Edge", "#3A4F49", () => SystemColors.WindowTextColor), ("Ink", "#F8F5EC", () => SystemColors.WindowTextColor),
        ("InkSoft", "#A9BCB5", () => SystemColors.WindowTextColor), ("Line", "#26FFFFFF", () => SystemColors.WindowTextColor), ("Field", "#1CFFFFFF", () => SystemColors.WindowColor),
        ("Hover", "#36FFFFFF", () => SystemColors.HighlightColor), ("Accent", "#FFCB66", () => SystemColors.HighlightColor), ("AccentHover", "#FFDC94", () => SystemColors.HotTrackColor),
        ("OnAccent", "#1B1503", () => SystemColors.HighlightTextColor), ("Good", "#86E5B8", () => SystemColors.WindowTextColor), ("Bad", "#FFA898", () => SystemColors.WindowTextColor),
        ("Gold", "#FFCB66", () => SystemColors.HighlightColor), ("Mint", "#8CE6D1", () => SystemColors.HighlightColor),
    ];

    public static ResourceDictionary Night { get; } = new();

    public static bool IsDark { get; private set; }

    public static void Start(Application app)
    {
        Apply(app);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility) app.Dispatcher.BeginInvoke(() => Apply(app));
        };
    }

    private static LinearGradientBrush Down(params string[] colors) =>
        Frozen(new LinearGradientBrush(new GradientStopCollection(colors.Select((c, i) => new GradientStop((Color)ColorConverter.ConvertFromString(c), i / (colors.Length - 1.0)))), new Point(0.5, 0), new Point(0.5, 1)));

    private static T Frozen<T>(T brush) where T : Brush { brush.Freeze(); return brush; }

    private static void Apply(Application app)
    {
        IsDark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
        foreach (var (name, light, dark, contrast) in Colors)
        {
            var color = SystemParameters.HighContrast ? contrast() : (Color)ColorConverter.ConvertFromString(IsDark ? dark : light);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            app.Resources[name] = brush;
        }
        foreach (var (name, night, contrast) in NightColors) Night[name] = Frozen(new SolidColorBrush(SystemParameters.HighContrast ? contrast() : (Color)ColorConverter.ConvertFromString(night)));
        Night["Glass"] = SystemParameters.HighContrast ? Night["Paper"] : Down("#F61B3831", "#F80F211D", "#F90A1714");
        // First light behind the bird. In pixels, so that it stays with the bird when the panel grows.
        Night["Dawn"] = SystemParameters.HighContrast ? Brushes.Transparent : Frozen(new RadialGradientBrush(new GradientStopCollection([new((Color)ColorConverter.ConvertFromString("#6E3FA58F"), 0), new((Color)ColorConverter.ConvertFromString("#243FA58F"), 0.55), new((Color)ColorConverter.ConvertFromString("#003FA58F"), 1)]))
        {
            MappingMode = BrushMappingMode.Absolute, Center = new Point(26, 4), GradientOrigin = new Point(26, 4), RadiusX = 190, RadiusY = 120,
        });
        Night["Rim"] = SystemParameters.HighContrast ? Night["Edge"] : Down("#5CFFFFFF", "#1FFFFFFF", "#14FFFFFF");
    }
}
