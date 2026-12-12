using System.Diagnostics;

namespace PriceTracker.Wishlists.Services;

/// <summary>
/// Fallback downloader using the curl.exe that ships with Windows 10/11. Some shops' bot protection
/// refuses .NET's HTTP client but accepts curl, which uses Windows' own TLS stack.
/// </summary>
public static class Curl
{
    public sealed record Result(byte[] Body, Uri FinalUrl);

    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36";
    private const long MaxBytes = 8 * 1024 * 1024;

    private static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "curl.exe");

    /// <summary>GETs the URL; null when curl is missing, fails or the server doesn't answer with 2xx.</summary>
    public static async Task<Result?> GetAsync(string url, CancellationToken ct = default, string? referer = null)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(Exe)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;

        var file = Path.Combine(Path.GetTempPath(), "wishlist-" + Guid.NewGuid().ToString("N") + ".tmp");
        var psi = new ProcessStartInfo(Exe)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // Arguments are passed one by one (no shell), so the link can't inject options
        foreach (var a in new[]
        {
            "--silent", "--location", "--compressed", "--max-time", "15", "--max-filesize", MaxBytes.ToString(),
            "--proto", "=http,https",
            "--user-agent", UserAgent,
            "--header", "Accept: text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8",
            "--header", "Accept-Language: de-DE,de;q=0.9,en;q=0.7",
            "--output", file,
            "--write-out", "%{http_code} %{url_effective}",
        }) psi.ArgumentList.Add(a);
        if (referer is not null) { psi.ArgumentList.Add("--referer"); psi.ArgumentList.Add(referer); }
        psi.ArgumentList.Add("--url");
        psi.ArgumentList.Add(uri.AbsoluteUri);

        try
        {
            using var p = Process.Start(psi);
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEndAsync(ct);
            _ = p.StandardError.ReadToEndAsync(ct);
            try { await p.WaitForExitAsync(ct); }
            catch (OperationCanceledException) { try { p.Kill(); } catch { } throw; }
            var parts = (await output).Trim().Split(' ', 2);
            if (p.ExitCode != 0 || parts.Length < 2 || !parts[0].StartsWith('2') || !File.Exists(file)) return null;
            var final = Uri.TryCreate(parts[1], UriKind.Absolute, out var f) ? f : uri;
            return new Result(await File.ReadAllBytesAsync(file, ct), final);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
        finally
        {
            try { File.Delete(file); } catch { }
        }
    }
}
