using PriceTracker;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;

[assembly: AvaloniaTestApplication(typeof(PriceTracker.Tests.TestApp))]

namespace PriceTracker.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // Never touch the real wishlists / settings.
        Environment.SetEnvironmentVariable("PRICETRACKER_DATA_DIR",
            Path.Combine(Path.GetTempPath(), "PriceTrackerTests-" + Environment.ProcessId));
        PriceTracker.Services.ThemeService.Apply(new PriceTracker.Models.AppSettings());
        return AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
