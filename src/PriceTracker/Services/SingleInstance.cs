using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PriceTracker.Services;

/// Brings an already running Price Tracker window to the front instead of starting a second copy.
public static class SingleInstance
{
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    private static IEnumerable<Process> Others()
    {
        var me = Process.GetCurrentProcess();
        return Process.GetProcessesByName(me.ProcessName).Where(p => p.Id != me.Id);
    }

    public static void ActivateExisting()
    {
        foreach (var p in Others())
        {
            if (p.MainWindowHandle == IntPtr.Zero) continue;
            if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9); // SW_RESTORE
            SetForegroundWindow(p.MainWindowHandle);
            return;
        }
    }

    internal static Version? VersionOf(string? productVersion) =>
        Version.TryParse(productVersion?.Split('+')[0], out var v) ? v : null;

    /// <summary>
    /// The copy that is already running is an older version (for example 1.x started with Windows).
    /// Opening it would show the old app, so offer to close it and start this one instead.
    /// Returns true when the old copy was closed.
    /// </summary>
    public static bool ReplaceOlderVersion()
    {
        var mine = VersionOf(typeof(SingleInstance).Assembly.GetName().Version?.ToString());
        if (mine is null) return false;
        foreach (var p in Others())
        {
            string? path; Version? theirs;
            try { path = p.MainModule?.FileName; theirs = VersionOf(p.MainModule?.FileVersionInfo.ProductVersion); }
            catch { continue; } // no access
            if (theirs is null || theirs >= mine) continue;

            const uint YesNo = 0x4, Question = 0x20, Yes = 6;
            var answer = MessageBoxW(IntPtr.Zero,
                $"An older Price Tracker (version {theirs.ToString(3)}) is still running:\n{path}\n\n" +
                "It may have been started with Windows. It doesn't know about wishlists and overwrites your settings.\n\n" +
                $"Close it and open Price Tracker {mine.ToString(3)}?",
                "Price Tracker", YesNo | Question);
            if (answer != Yes) return false;
            try
            {
                p.Kill();
                p.WaitForExit(5000);
            }
            catch { return false; }
            return true;
        }
        return false;
    }
}
