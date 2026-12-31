using FrontDesk.Core.Contracts;
using FrontDesk.Helpers;
using FrontDesk.Infrastructure.Api;
using FrontDesk.Infrastructure.Config;
using FrontDesk.Infrastructure.Hardware;
using FrontDesk.Infrastructure.State;
using FrontDesk.Services;
using FrontDesk.ViewModels;
using FrontDesk.Views.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

namespace FrontDesk;

public partial class App : Application
{
    public static ServiceProvider Services { get; private set; } = null!;
    public static LoginWindow? LoginWindow { get; set; }
    public static MainWindow? MainWindow { get; set; }
    public static ElementTheme CurrentTheme { get; set; } = ElementTheme.Default;

    public App()
    {
        CrashLogger.RegisterGlobalHandlers(this);

        try
        {
            InitializeComponent();

            var services = new ServiceCollection();
            var terminal = TerminalSettingIniReader.Load();
            DisplayScaleHelper.SetInitialScale(terminal.DisplayScale);

            var printSvc = new Simpos.Printing.SimposPrintService();
            // Sinkronkan profil printers.json dengan TerminalSettings saat startup
            terminal.ReceiptEnabled = printSvc.Config.Receipt.Enabled;
            terminal.UseServerPrintBehavior = printSvc.Config.UseServerPrintBehavior;
            terminal.LocalAutoPrint = printSvc.Config.LocalAutoPrint;
            terminal.LocalPrintLogoOnReceipt = printSvc.Config.LocalPrintLogoOnReceipt;
            terminal.DrawerEnabled = printSvc.Config.Drawer.Enabled;
            terminal.DrawerAutoOpenOnCash = printSvc.Config.Drawer.AutoOpenOnCash;
            if (!string.IsNullOrWhiteSpace(printSvc.Config.Receipt.Name))
                terminal.PrinterName = printSvc.Config.Receipt.Name;
            if (printSvc.Config.Receipt.ReceiptColumns is 32 or 40)
                terminal.ReceiptColumns = printSvc.Config.Receipt.ReceiptColumns;

            var session = new SessionState { Terminal = terminal };
            services.AddSingleton<ISessionState>(session);
            services.AddSingleton<ISessionRecoveryService, LocalSessionRecoveryService>();
            services.AddSingleton<IKasirApiClient>(_ => new KasirApiClient(terminal.ApiBaseUrl));
            services.AddSingleton<Simpos.Printing.ISimposPrintService>(printSvc);
            services.AddSingleton<IHardwareBridgeService>(sp => new RawPrinterService(sp.GetRequiredService<Simpos.Printing.ISimposPrintService>()));
            services.AddSingleton<INavigationService, NavigationService>();
            services.AddSingleton<IDialogService, DialogService>();
            services.AddTransient<LoginPageViewModel>();
            services.AddTransient<PosPageViewModel>();
            services.AddTransient<CustomerDisplayViewModel>();

            Services = services.BuildServiceProvider();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("App.ctor", ex);
            throw;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
#if !DISABLE_XAML_GENERATED_MAIN
            if (!SingleInstanceGuard.TryAcquireOrActivateExisting())
            {
                Services.Dispose();
                Exit();
                return;
            }
#endif

            if (LoginWindow is not null || MainWindow is not null)
                return;

            OpenLoginWindow();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("App.OnLaunched", ex);
            SingleInstanceGuard.Release();
            throw;
        }
    }

    public static void OpenLoginWindow()
    {
        if (LoginWindow is not null)
        {
            LoginWindow.AppWindow.MoveInZOrderAtTop();
            LoginWindow.Activate();
            return;
        }

        var loginWin = new LoginWindow();
        LoginWindow = loginWin;
        loginWin.ConfigureAndCenter();
        loginWin.Activate();
    }

    public static Task CompleteLoginAsync()
    {
        var nav = GetService<INavigationService>();
        var dlg = GetService<IDialogService>();

        if (MainWindow is null)
        {
            var mw = new MainWindow(nav, dlg);
            mw.Closed += (_, _) =>
            {
                if (ReferenceEquals(MainWindow, mw))
                    MainWindow = null;

                if (!mw.SuppressExitOnClose && LoginWindow is null)
                {
                    SingleInstanceGuard.Release();
                    Services.Dispose();
                }
            };
            MainWindow = mw;
        }

        nav.NavigateToPos();
        MainWindow.Activate();
        MainWindow.ApplyInitialPlacement();

        if (LoginWindow is { } lw)
        {
            lw.SuppressExitOnClose = true;
            LoginWindow = null;
            lw.Close();
        }

        return Task.CompletedTask;
    }

    public static void ReturnToLoginWindow()
    {
        OpenLoginWindow();

        if (MainWindow is { } mw)
        {
            mw.SuppressCloseGuard();
            mw.SuppressExitOnClose = true;
            MainWindow = null;
            mw.Close();
        }
    }

    public static void ShutdownFromLoginWindow()
    {
        try
        {
            SingleInstanceGuard.Release();
            Services?.Dispose();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("App.ShutdownFromLoginWindow", ex);
        }
        finally
        {
            Current.Exit();
        }
    }

    public static T GetService<T>() where T : notnull => Services.GetRequiredService<T>();
}
