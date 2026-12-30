using FrontDesk.Core.Contracts;
using FrontDesk.Helpers;
using FrontDesk.Infrastructure.Api;
using FrontDesk.Infrastructure.Config;
using FrontDesk.Infrastructure.Hardware;
using FrontDesk.Infrastructure.State;
using FrontDesk.Services;
using FrontDesk.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

namespace FrontDesk;

public partial class App : Application
{
    public static ServiceProvider Services { get; private set; } = null!;
    public static MainWindow MainWindow { get; private set; } = null!;

    public App()
    {
        CrashLogger.RegisterGlobalHandlers(this);

        try
        {
            InitializeComponent();

            var services = new ServiceCollection();
            var terminal = TerminalSettingIniReader.Load();
            DisplayScaleHelper.SetInitialScale(terminal.DisplayScale);

            var session = new SessionState { Terminal = terminal };
            services.AddSingleton<ISessionState>(session);
            services.AddSingleton<ISessionRecoveryService, LocalSessionRecoveryService>();
            services.AddSingleton<IKasirApiClient>(_ => new KasirApiClient(terminal.ApiBaseUrl));
            services.AddSingleton<Simpos.Printing.ISimposPrintService>(_ => new Simpos.Printing.SimposPrintService());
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
            if (!SingleInstanceGuard.TryAcquireOrActivateExisting())
            {
                Services.Dispose();
                Exit();
                return;
            }

            MainWindow = new MainWindow(
                GetService<INavigationService>(),
                GetService<IDialogService>());

            MainWindow.Closed += (_, _) =>
            {
                SingleInstanceGuard.Release();
                Services.Dispose();
            };
            MainWindow.Activate();
            MainWindow.ApplyInitialPlacement();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("App.OnLaunched", ex);
            SingleInstanceGuard.Release();
            throw;
        }
    }

    public static T GetService<T>() where T : notnull => Services.GetRequiredService<T>();
}
