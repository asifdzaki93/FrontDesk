using System.Diagnostics;
using System.Runtime.InteropServices;
using FrontDesk.Helpers;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Velopack;

namespace FrontDesk;

#if DISABLE_XAML_GENERATED_MAIN

public static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    private static extern int NativeMessageBox(IntPtr hWnd, string lpText, string lpCaption, uint uType);

    [STAThread]
    private static void Main(string[] args)
    {
        // Hook wajib Velopack untuk proses install/update/uninstall
        VelopackApp.Build().Run();

        AppDomain.CurrentDomain.UnhandledException += OnBootstrapUnhandledException;

        try
        {
            CrashLogger.LogInfo("Program", $"Launched BaseDir={AppContext.BaseDirectory}, Cwd={Environment.CurrentDirectory}");

            WinRT.ComWrappersSupport.InitializeComWrappers();

            if (!SingleInstanceGuard.TryAcquireOrActivateExisting())
            {
                Environment.Exit(0);
                return;
            }

            Application.Start((p) =>
            {
                var dispatcherQueue = DispatcherQueue.GetForCurrentThread();
                var context = new DispatcherQueueSynchronizationContext(dispatcherQueue);
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App();
            });
        }
        catch (Exception ex)
        {
            ReportFatalStartupError("Main", ex);
        }
        finally
        {
            SingleInstanceGuard.Release();
        }
    }

    private static void OnBootstrapUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            ReportFatalStartupError("AppDomain.UnhandledException", ex);
        }
    }

    private static void ReportFatalStartupError(string stage, Exception ex)
    {
        CrashLogger.LogException($"Program.{stage}", ex);

        try
        {
            if (!Debugger.IsAttached)
            {
                const uint MB_OK = 0x00000000;
                const uint MB_ICONERROR = 0x00000010;
                NativeMessageBox(
                    IntPtr.Zero,
                    $"SIMPOS FrontDesk gagal dijalankan ({ex.GetType().Name}).\n\n" +
                    $"Detail: {ex.Message}\n\n" +
                    $"Pastikan Microsoft Visual C++ 2015–2022 Redistributable (x64) terpasang.\n" +
                    $"Log error disimpan di:\n{CrashLogger.LogFilePath}",
                    "SIMPOS FrontDesk — Gagal Membuka Aplikasi",
                    MB_OK | MB_ICONERROR);
            }
        }
        catch
        {
            // Jangan lempar exception dari dialog error startup
        }
    }
}

#endif

