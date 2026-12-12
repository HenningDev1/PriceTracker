using Avalonia;
using Avalonia.Media;
using PriceTracker.Services;

namespace PriceTracker.Wishlists.Services;

public sealed record CoverOption(string Name, Color From, Color To)
{
    public IBrush Brush { get; } = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(From, 0), new GradientStop(To, 1) },
    };

    public Color Mid => ThemeService.Mix(From, To, 0.5);
    public IBrush SoftBrush { get; } = new SolidColorBrush(ThemeService.Mix(From, To, 0.5), 0.14);
    public IBrush SolidBrush { get; } = new SolidColorBrush(ThemeService.Mix(From, To, 0.5));
}

public sealed record IconOption(string Name, Geometry Geometry);

public sealed record TitleStyleOption(string Name, FontFamily? Family, FontWeight Weight, string Sample)
{
    public FontFamily DisplayFamily => Family ?? ThemeService.CurrentFont();
    public override string ToString() => Name;
}

/// <summary>Everything a wishlist can be decorated with: covers, icons, patterns and title fonts.</summary>
public static class Decor
{
    public static readonly IReadOnlyList<CoverOption> Covers =
    [
        new("Sunset", Color.Parse("#FF5E9C"), Color.Parse("#FFA03A")),
        new("Candy", Color.Parse("#F093FB"), Color.Parse("#F5576C")),
        new("Peach", Color.Parse("#FFB88C"), Color.Parse("#E96479")),
        new("Gold", Color.Parse("#F7B733"), Color.Parse("#FC4A1A")),
        new("Lime", Color.Parse("#A8E063"), Color.Parse("#56AB2F")),
        new("Mint", Color.Parse("#43E97B"), Color.Parse("#20BFA9")),
        new("Lagoon", Color.Parse("#36D1DC"), Color.Parse("#5B86E5")),
        new("Sky", Color.Parse("#7FD6FF"), Color.Parse("#3F7CF0")),
        new("Lavender", Color.Parse("#B39DFF"), Color.Parse("#E68FD8")),
        new("Berry", Color.Parse("#8E2DE2"), Color.Parse("#4A00E0")),
        new("Midnight", Color.Parse("#2B5876"), Color.Parse("#4E4376")),
        new("Graphite", Color.Parse("#6E6E73"), Color.Parse("#2C2C2E")),
    ];

    public static readonly IReadOnlyList<string> Patterns = ["None", "Dots", "Grid", "Stripes", "Waves", "Confetti", "Stars", "Hearts"];

    public static readonly IReadOnlyList<string> Layouts = ["List", "Grid"];

    public static readonly IReadOnlyList<TitleStyleOption> TitleStyles =
    [
        new("Default", null, FontWeight.Bold, "Aa"),
        new("Serif", new FontFamily("Georgia, Times New Roman"), FontWeight.Bold, "Aa"),
        new("Elegant", new FontFamily("Palatino Linotype, Book Antiqua, Georgia"), FontWeight.Normal, "Aa"),
        new("Handwritten", new FontFamily("Segoe Print, Ink Free, Segoe Script"), FontWeight.Bold, "Aa"),
        new("Condensed", new FontFamily("Bahnschrift SemiCondensed, Bahnschrift, Arial Narrow"), FontWeight.SemiBold, "Aa"),
        new("Mono", new FontFamily("Cascadia Code, Consolas"), FontWeight.SemiBold, "Aa"),
    ];

    /// <summary>Line icons on a 24×24 grid, drawn with a round stroke.</summary>
    public static readonly IReadOnlyList<IconOption> Icons =
    [
        Icon("Gift", "M3.5,9 L20.5,9 L20.5,12.5 L3.5,12.5 Z M5,12.5 L5,20.5 L19,20.5 L19,12.5 M12,9 L12,20.5 M12,9 C10.5,5 6.5,4.5 6.8,7.2 C7,8.6 9.5,9 12,9 C14.5,9 17,8.6 17.2,7.2 C17.5,4.5 13.5,5 12,9"),
        Icon("Heart", "M12,20 C5,15.5 2.5,11.5 3.5,8 C4.5,4.5 9,3.8 12,7.5 C15,3.8 19.5,4.5 20.5,8 C21.5,11.5 19,15.5 12,20 Z"),
        Icon("Star", "M12,2.8 L14.8,8.6 L21.1,9.4 L16.5,13.7 L17.7,20 L12,16.9 L6.3,20 L7.5,13.7 L2.9,9.4 L9.2,8.6 Z"),
        Icon("Sparkles", "M10,3 Q10,10 3,10 Q10,10 10,17 Q10,10 17,10 Q10,10 10,3 Z M18,13.5 Q18,17 14.5,17 Q18,17 18,20.5 Q18,17 21.5,17 Q18,17 18,13.5 Z"),
        Icon("Gamepad", "M7,8 L17,8 C20,8 21.5,10.5 21.5,14 C21.5,17.5 19.5,18.5 17.8,17 L15.5,15 L8.5,15 L6.2,17 C4.5,18.5 2.5,17.5 2.5,14 C2.5,10.5 4,8 7,8 Z M7,10.5 L7,13.5 M5.5,12 L8.5,12 M16,11 L16.01,11 M18,13 L18.01,13"),
        Icon("Chip", "M7,7 L17,7 L17,17 L7,17 Z M10,10 L14,10 L14,14 L10,14 Z M9.5,7 L9.5,4 M14.5,7 L14.5,4 M9.5,17 L9.5,20 M14.5,17 L14.5,20 M7,9.5 L4,9.5 M7,14.5 L4,14.5 M17,9.5 L20,9.5 M17,14.5 L20,14.5"),
        Icon("Monitor", "M3,4.5 L21,4.5 L21,16 L3,16 Z M12,16 L12,19.5 M7.5,19.5 L16.5,19.5"),
        Icon("Headphones", "M4,15 L4,12 A8,8 0 0 1 20,12 L20,15 M4,14 L7,14 L7,20 L5.5,20 C4.6,20 4,19.4 4,18.5 Z M20,14 L17,14 L17,20 L18.5,20 C19.4,20 20,19.4 20,18.5 Z"),
        Icon("Camera", "M3,8 L7,8 L8.5,5.5 L15.5,5.5 L17,8 L21,8 L21,19 L3,19 Z M12,10 A3.3,3.3 0 1 1 11.99,10 Z"),
        Icon("Phone", "M7.5,2.5 L16.5,2.5 C17.3,2.5 18,3.2 18,4 L18,20 C18,20.8 17.3,21.5 16.5,21.5 L7.5,21.5 C6.7,21.5 6,20.8 6,20 L6,4 C6,3.2 6.7,2.5 7.5,2.5 Z M10.5,18.5 L13.5,18.5"),
        Icon("Watch", "M8,6 L9,2.5 L15,2.5 L16,6 M8,18 L9,21.5 L15,21.5 L16,18 M12,6 A6,6 0 1 1 11.99,6 Z M12,9.5 L12,12 L13.8,13.2"),
        Icon("Book", "M4,4.5 C7,3.5 10,4 12,6 C14,4 17,3.5 20,4.5 L20,19 C17,18 14,18.5 12,20 C10,18.5 7,18 4,19 Z M12,6 L12,20"),
        Icon("Shirt", "M8.5,3.5 L3,6.5 L5,10.5 L7,9.5 L7,20.5 L17,20.5 L17,9.5 L19,10.5 L21,6.5 L15.5,3.5 C15,5 13.8,6 12,6 C10.2,6 9,5 8.5,3.5 Z"),
        Icon("Home", "M3,10.5 L12,3 L21,10.5 M5.5,8.8 L5.5,20 L10,20 L10,14 L14,14 L14,20 L18.5,20 L18.5,8.8"),
        Icon("Plane", "M2.5,13 L9,11 L14,3.5 L16,3.5 L13.5,11 L19.5,11 C21,11 21.5,12 21.5,12.5 C21.5,13 21,14 19.5,14 L13.5,14 L16,21 L14,21 L9,14 L2.5,13 Z"),
        Icon("Music", "M9,18 L9,5 L20,3 L20,16 M9,18 A2.5,2.5 0 1 1 8.99,18 M20,16 A2.5,2.5 0 1 1 19.99,16 M9,9 L20,7"),
        Icon("Bike", "M5.5,17.5 A3.5,3.5 0 1 1 5.49,17.5 M18.5,17.5 A3.5,3.5 0 1 1 18.49,17.5 M5.5,17.5 L9,10 L15,10 L18.5,17.5 M9,10 L12,17.5 L15,10 M8,7 L11,7 M14,6.5 L16.5,6.5 L18.5,17.5"),
        Icon("Coffee", "M4,9 L17,9 L17,15 C17,18 14.5,20 11.5,20 L9.5,20 C6.5,20 4,18 4,15 Z M17,10.5 L18.5,10.5 C20,10.5 21,11.5 21,13 C21,14.5 20,15.5 18.5,15.5 L17,15.5 M8,3 C7,4.5 9,5 8,6.5 M12,3 C11,4.5 13,5 12,6.5"),
        Icon("Tree", "M12,2.5 L17,9 L14.5,9 L19,15 L5,15 L9.5,9 L7,9 Z M12,15 L12,21"),
        Icon("Cake", "M4,12 L20,12 L20,20.5 L4,20.5 Z M4,15.5 C6,17 8,14 10,15.5 C12,17 14,14 16,15.5 C18,17 19,15.5 20,15.5 M8,12 L8,9 M12,12 L12,9 M16,12 L16,9 M8,6.5 L8,7 M12,6.5 L12,7 M16,6.5 L16,7"),
    ];

    private static IconOption Icon(string name, string data) => new(name, StreamGeometry.Parse(data));

    public static CoverOption Cover(string? name) => Covers.FirstOrDefault(c => c.Name == name) ?? Covers[0];
    public static IconOption IconFor(string? name) => Icons.FirstOrDefault(i => i.Name == name) ?? Icons[0];
    public static TitleStyleOption TitleStyle(string? name) => TitleStyles.FirstOrDefault(t => t.Name == name) ?? TitleStyles[0];
}
