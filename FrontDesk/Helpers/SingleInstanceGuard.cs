using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FrontDesk.Helpers;

/// <summary>
/// Penjaga Single-Instance berbasis Win32 named Mutex yang 100% aman untuk WinUI 3 unpackaged.
/// Jika aplikasi sudah terbuka di PC kasir, jendela yang ada otomatis dibawa ke depan.
/// </summary>
public static class SingleInstanceGuard
{
    private const string MutexName = @"Local\SIMPOS_FrontDesk_SingleInstance";
    private const int SW_RESTORE = 9;
    private static Mutex? _mutex;
    private static bool _ownsMutex;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    public static bool TryAcquireOrActivateExisting()
    {
        try
        {
            _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
            if (createdNew)
            {
                _ownsMutex = true;
                return true;
            }

            _ownsMutex = false;
            ActivateExistingWindow();
            return false;
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SingleInstanceGuard.TryAcquireOrActivateExisting", ex);
            return true; // Jangan blokir pembukaan kasir bila mutex OS gagal
        }
    }

    public static void Release()
    {
        try
        {
            if (_ownsMutex && _mutex is not null)
            {
                _mutex.ReleaseMutex();
                _ownsMutex = false;
            }
            _mutex?.Dispose();
            _mutex = null;
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SingleInstanceGuard.Release", ex);
        }
    }

    private static void ActivateExistingWindow()
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            foreach (var proc in Process.GetProcessesByName(current.ProcessName))
            {
                using (proc)
                {
                    if (proc.Id == current.Id) continue;
                    var hwnd = proc.MainWindowHandle;
                    if (hwnd == IntPtr.Zero) continue;

                    if (IsIconic(hwnd))
                        ShowWindowAsync(hwnd, SW_RESTORE);
                    SetForegroundWindow(hwnd);
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("SingleInstanceGuard.ActivateExistingWindow", ex);
        }
    }
}

