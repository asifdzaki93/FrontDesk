using FrontDesk.Helpers;
using FrontDesk.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIEx;

namespace FrontDesk;

public sealed partial class MainWindow : WindowEx
{
    private bool _customTitleBarActive;
    private Func<Task<bool>>? _closeGuard;
    private bool _allowClose;
    private bool _isClosePromptActive;

    public bool IsFullScreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
    public ElementTheme CurrentTheme => RootGrid.ActualTheme;
    internal bool SuppressExitOnClose { get; set; }
    public event Action? WindowClosing;

    public MainWindow(INavigationService navigationService, IDialogService dialogService)
    {
        InitializeComponent();

        Title = "SIMPOS FrontDesk";
        TryApplyWindowIcon();
        ThemeResourceHelper.ApplyBackdropOrFallback(this, RootGrid);
        TryConfigureTitleBar();

        if (App.CurrentTheme is ElementTheme.Light or ElementTheme.Dark)
            RootGrid.RequestedTheme = App.CurrentTheme;

        dialogService.SetXamlRootProvider(() => RootGrid.XamlRoot);
        dialogService.SetThemeProvider(() => RootGrid.ActualTheme);
        navigationService.AttachWindow(this, RootFrame);

        AppWindow.Closing += OnAppWindowClosing;
        Closed += (_, _) => WindowClosing?.Invoke();
    }

    public void SetCloseGuard(Func<Task<bool>>? guard) => _closeGuard = guard;

    internal void SuppressCloseGuard()
    {
        _closeGuard = null;
        _allowClose = true;
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose || _closeGuard is null)
            return;

        args.Cancel = true;
        if (_isClosePromptActive)
            return;

        _isClosePromptActive = true;
        _ = RunCloseGuardAsync();
    }

    private async Task RunCloseGuardAsync()
    {
        try
        {
            bool shouldClose = _closeGuard is null || await _closeGuard();
            if (shouldClose)
            {
                _allowClose = true;
                Close();
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindow.RunCloseGuardAsync", ex);
        }
        finally
        {
            _isClosePromptActive = false;
        }
    }

    public void ApplyInitialPlacement()
    {
        try
        {
            this.Maximize();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindow.ApplyInitialPlacement", ex);
        }
    }

    private void TryApplyWindowIcon()
    {
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Icon.ico");
            if (File.Exists(iconPath))
                AppWindow.SetIcon(iconPath);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindow.TryApplyWindowIcon", ex);
        }
    }

    private void TryConfigureTitleBar()
    {
        try
        {
            var logoBmp = ThemeResourceHelper.TryLoadLocalBitmap("Assets", "AppLogo.png");
            if (logoBmp is not null)
            {
                AppTitleBar.IconSource = new ImageIconSource { ImageSource = logoBmp };
            }

            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                ExtendsContentIntoTitleBar = true;
                SetTitleBar(AppTitleBar);
                _customTitleBarActive = true;
            }
            else
            {
                AppTitleBar.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindow.TryConfigureTitleBar", ex);
            _customTitleBarActive = false;
            AppTitleBar.Visibility = Visibility.Collapsed;
        }
    }

    public void ToggleFullScreen()
    {
        try
        {
            if (IsFullScreen)
            {
                AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
                if (_customTitleBarActive)
                    AppTitleBar.Visibility = Visibility.Visible;
                this.Maximize();
            }
            else
            {
                AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
                AppTitleBar.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindow.ToggleFullScreen", ex);
        }
    }

    public void NavigateTo(Type pageType) => RootFrame.Navigate(pageType);

    public void ToggleTheme()
    {
        var next = RootGrid.ActualTheme == ElementTheme.Dark
            ? ElementTheme.Light
            : ElementTheme.Dark;
        RootGrid.RequestedTheme = next;
        App.CurrentTheme = next;
    }
}
