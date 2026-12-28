using System.Diagnostics;
using System.IO;
using System.Net.Http;

namespace RobloxAccountManager.Services;

/// <summary>
/// Optional detailed log for troubleshooting (Settings > Debug log). Writes to debug.log in the app's
/// data folder. Never writes cookies, passwords or login tickets: requests are logged by method,
/// address (without the query string) and result only.
/// </summary>
public static class DebugLog
{
    private static readonly object Gate = new();
    private const long MaxBytes = 5 * 1024 * 1024;

    public static bool Enabled { get; set; }

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxAccountManager", "debug.log");

    public static void Write(string message)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > MaxBytes) File.Move(FilePath, FilePath + ".old", overwrite: true);
                File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

/// <summary>Logs each Roblox web request when the debug log is on.</summary>
public sealed class DebugLogHandler : DelegatingHandler
{
    public DebugLogHandler(HttpMessageHandler inner) : base(inner) { }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (!DebugLog.Enabled) return await base.SendAsync(request, ct);
        var url = request.RequestUri is Uri u ? u.GetLeftPart(UriPartial.Path) : "?";
        var sw = Stopwatch.StartNew();
        try
        {
            var res = await base.SendAsync(request, ct);
            DebugLog.Write($"HTTP {request.Method} {url} -> {(int)res.StatusCode} {res.ReasonPhrase} ({sw.ElapsedMilliseconds} ms)");
            return res;
        }
        catch (Exception ex)
        {
            DebugLog.Write($"HTTP {request.Method} {url} -> failed after {sw.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}");
            throw;
        }
    }
}
