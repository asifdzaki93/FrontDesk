using System.Diagnostics;
using System.Text;
using Microsoft.UI.Xaml;

namespace FrontDesk.Helpers;

/// <summary>
/// Pencatat crash & exception global ke %LocalAppData%\SimposFrontDesk\logs\crash.log
/// serta penahan UI exception non-fatal agar aplikasi kasir tidak tertutup mendadak.
/// </summary>
public static class CrashLogger
{
    private static readonly object SyncLock = new();

    public static string LogFilePath { get; } = ResolveLogFilePath();

    private static string ResolveLogFilePath()
    {
        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var baseDir = !string.IsNullOrWhiteSpace(localAppData)
                ? Path.Combine(localAppData, "SimposFrontDesk", "logs")
                : Path.Combine(AppContext.BaseDirectory, "logs");

            Directory.CreateDirectory(baseDir);
            return Path.Combine(baseDir, "crash.log");
        }
        catch
        {
            var fallbackDir = Path.Combine(AppContext.BaseDirectory, "logs");
            try { Directory.CreateDirectory(fallbackDir); } catch { /* abaikan */ }
            return Path.Combine(fallbackDir, "crash.log");
        }
    }

    public static void RegisterGlobalHandlers(Application app)
    {
        app.UnhandledException += (_, e) =>
        {
            LogException("UI.UnhandledException", e.Exception, e.Message);
            // Tahan exception UI non-fatal agar sesi transaksi kasir tidak mati mendadak
            e.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            LogException(
                $"AppDomain.UnhandledException (IsTerminating={e.IsTerminating})",
                e.ExceptionObject as Exception,
                e.ExceptionObject?.ToString());
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogException("TaskScheduler.UnobservedTaskException", e.Exception);
            e.SetObserved();
        };
    }

    public static void LogInfo(string source, string message)
    {
        WriteRaw($"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] [INFO] [{source}] {message}{Environment.NewLine}");
    }

    public static void LogException(string source, Exception? ex, string? extraMessage = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] [ERROR] [{source}]");
        if (!string.IsNullOrWhiteSpace(extraMessage))
            sb.AppendLine($"Message: {extraMessage}");

        int depth = 0;
        var current = ex;
        while (current is not null && depth < 6)
        {
            var prefix = depth == 0 ? "Exception" : $"Inner[{depth}]";
            sb.AppendLine($"{prefix}: {current.GetType().FullName} (HResult=0x{current.HResult:X8}): {current.Message}");
            if (!string.IsNullOrWhiteSpace(current.StackTrace))
                sb.AppendLine(current.StackTrace);
            current = current.InnerException;
            depth++;
        }

        sb.AppendLine(new string('-', 80));
        var payload = sb.ToString();
        Debug.WriteLine(payload);
        WriteRaw(payload);
    }

    private static void WriteRaw(string text)
    {
        try
        {
            lock (SyncLock)
            {
                File.AppendAllText(LogFilePath, text, Encoding.UTF8);
            }
        }
        catch
        {
            // Jangan pernah melempar exception dari dalam crash logger
        }
    }
}

