using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using PriceTracker.Models;

namespace PriceTracker.Services;

public sealed record AccentOption(string Name, Color Color)
{
    public IBrush Brush => new SolidColorBrush(Color);
}

/// A background palette: a colour that is blended into the window, sidebar and cards.
public sealed record TintOption(string Name, Color Color, double Strength)
{
    public IBrush Brush => new SolidColorBrush(Color);
}

/// Applies the user's appearance choices (light/dark, accent colour, background tint, font, text size) at runtime.
public static class ThemeService
{
    public static readonly AccentOption[] Accents =
    {
        new("Green", Color.Parse("#10B981")),
        new("Blue", Color.Parse("#0A84FF")),
        new("Indigo", Color.Parse("#5E5CE6")),
        new("Purple", Color.Parse("#BF5AF2")),
        new("Pink", Color.Parse("#FF375F")),
        new("Coral", Color.Parse("#FF6F61")),
        new("Red", Color.Parse("#FF453A")),
        new("Orange", Color.Parse("#FF9F0A")),
        new("Yellow", Color.Parse("#E6B800")),
        new("Teal", Color.Parse("#30B0C7")),
        new("Graphite", Color.Parse("#8E8E93")),
    };

    public static readonly TintOption[] Tints =
    {
        new("Neutral", Color.Parse("#8E8E93"), 0),
        new("Blush", Color.Parse("#FF5E9C"), 0.07),
        new("Sand", Color.Parse("#E0A060"), 0.08),
        new("Mint", Color.Parse("#34C79A"), 0.07),
        new("Ocean", Color.Parse("#2F86FF"), 0.07),
        new("Lavender", Color.Parse("#9B7BFF"), 0.08),
    };

    public static readonly string[] Modes = { "System", "Light", "Dark" };

    public const string InterName = "Inter";

    /// Raised after colours, font or scale changed (also when Windows switches light/dark).
    public static event Action? Changed;

    /// The settings last applied (the app's settings object; replaced by tests).
    public static AppSettings Current { get; private set; } = new();

    public static List<string> AvailableFonts()
    {
        var list = new List<string> { InterName };
        try
        {
            var preferred = new[] { "Segoe UI Variable Display", "Segoe UI Variable Text", "Segoe UI", "Arial", "Calibri", "Verdana", "Bahnschrift", "Consolas" };
            var installed = FontManager.Current.SystemFonts.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            list.AddRange(preferred.Where(installed.Contains));
            list.AddRange(installed.Where(f => !f.StartsWith('@') && !list.Contains(f, StringComparer.OrdinalIgnoreCase)).OrderBy(f => f));
        }
        catch { /* headless / no system fonts */ }
        return list;
    }

    public static Color AccentColor
    {
        get
        {
            var s = Current;
            if (s.Accent == "Custom" && Color.TryParse(s.CustomAccent, out var custom)) return custom;
            return (Accents.FirstOrDefault(a => a.Name == s.Accent) ?? Accents[0]).Color;
        }
    }

    public static TintOption CurrentTint => Tints.FirstOrDefault(t => t.Name == Current.Tint) ?? Tints[0];

    public static FontFamily CurrentFont() =>
        string.IsNullOrWhiteSpace(Current.FontFamily) || Current.FontFamily == InterName
            ? new FontFamily("fonts:Inter#Inter")
            : new FontFamily(Current.FontFamily);

    public static double UiScale => Math.Clamp(Current.UiScale, 0.8, 1.4);

    public static bool IsDark => Application.Current?.ActualThemeVariant == ThemeVariant.Dark;

    private static bool _hooked;

    public static void Apply(AppSettings s)
    {
        Current = s;
        var app = Application.Current;
        if (app == null) return;

        app.RequestedThemeVariant = s.ThemeMode switch
        {
            "Light" => ThemeVariant.Light,
            "Dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
        if (!_hooked)
        {
            _hooked = true;
            app.ActualThemeVariantChanged += (_, _) => ApplyColors();
        }

        var r = app.Resources;
        r["AppFont"] = CurrentFont();
        var k = Math.Clamp(s.FontScale, 0.8, 1.4);
        r["FontXS"] = 11 * k;
        r["FontS"] = 12 * k;
        r["FontM"] = 13.5 * k;
        r["FontL"] = 15.5 * k;
        r["FontXL"] = 20 * k;
        r["FontXXL"] = 28 * k;
        ApplyColors();
    }

    private static void ApplyColors()
    {
        var app = Application.Current;
        if (app == null) return;
        var r = app.Resources;
        var c = AccentColor;
        r["AccentColor"] = c;
        r["AccentBrush"] = new SolidColorBrush(c);
        r["AccentSoftBrush"] = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B));
        r["AccentHoverBrush"] = new SolidColorBrush(Shade(c, -0.08));
        r["AccentForegroundBrush"] = new SolidColorBrush(Luma(c) > 0.62 ? Color.Parse("#1D1D1F") : Colors.White);
        // Fluent controls (toggles, sliders, focus rings) follow the accent too.
        r["SystemAccentColor"] = c;
        r["SystemAccentColorLight1"] = Shade(c, 0.15);
        r["SystemAccentColorLight2"] = Shade(c, 0.30);
        r["SystemAccentColorLight3"] = Shade(c, 0.45);
        r["SystemAccentColorDark1"] = Shade(c, -0.12);
        r["SystemAccentColorDark2"] = Shade(c, -0.24);
        r["SystemAccentColorDark3"] = Shade(c, -0.36);

        // Background tint: blend the tint colour into the neutral surfaces of the active variant.
        var dark = IsDark;
        var tint = CurrentTint;
        Color Surface(string light, string darkHex, double extra = 1)
            => Mix(Color.Parse(dark ? darkHex : light), tint.Color, tint.Strength * extra * (dark ? 1.1 : 1));
        var window = Surface("#F5F5F7", "#1C1C1E");
        var sidebar = Surface("#EBEBEF", "#252528", 1.4);
        var card = Surface("#FFFFFF", "#2A2A2D", 0.45);
        r["WindowBg"] = new SolidColorBrush(window);
        r["SidebarBg"] = new SolidColorBrush(sidebar);
        r["SidebarTranslucentBg"] = new SolidColorBrush(sidebar, dark ? 0.8 : 0.85);
        r["CardBg"] = new SolidColorBrush(card);
        // The wishlist pages use their own token names for the same surfaces.
        r["BgWindowBrush"] = new SolidColorBrush(window);
        r["BgSidebarSolidBrush"] = new SolidColorBrush(sidebar);
        r["BgSidebarBrush"] = new SolidColorBrush(sidebar, dark ? 0.8 : 0.85);
        r["BgCardBrush"] = new SolidColorBrush(card);
        r["BgCardHoverBrush"] = new SolidColorBrush(Surface("#FBFBFD", "#313135", 0.6));

        Changed?.Invoke();
    }

    private static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;

    public static Color Shade(Color c, double amount)
    {
        static byte M(byte v, double a) => (byte)Math.Clamp(a >= 0 ? v + (255 - v) * a : v * (1 + a), 0, 255);
        return Color.FromArgb(c.A, M(c.R, amount), M(c.G, amount), M(c.B, amount));
    }

    public static Color Mix(Color a, Color b, double t)
    {
        static byte L(byte x, byte y, double t) => (byte)Math.Round(x + (y - x) * t);
        return Color.FromArgb(255, L(a.R, b.R, t), L(a.G, b.G, t), L(a.B, b.B, t));
    }

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
