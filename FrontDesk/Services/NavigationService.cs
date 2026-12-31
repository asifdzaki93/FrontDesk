using System.Diagnostics;
using FrontDesk.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Services;

public sealed class NavigationService : INavigationService
{
    private MainWindow? _window;
    private Frame? _frame;

    public bool IsFullScreen => _window?.IsFullScreen ?? false;
    public ElementTheme CurrentTheme => _window?.CurrentTheme ?? ElementTheme.Default;
    public event Action? WindowClosing;

    public void AttachWindow(MainWindow window, Frame rootFrame)
    {
        if (_window is not null)
            _window.WindowClosing -= OnWindowClosing;

        _window = window;
        _frame = rootFrame;
        _window.WindowClosing += OnWindowClosing;
    }

    private void OnWindowClosing() => WindowClosing?.Invoke();

    public bool NavigateToLogin()
    {
        App.ReturnToLoginWindow();
        return true;
    }

    public bool NavigateToPos() => _frame?.Navigate(typeof(PosPage)) ?? false;

    public void ToggleTheme()
    {
        if (_window is not null && App.MainWindow is not null)
        {
            _window.ToggleTheme();
            return;
        }
        App.LoginWindow?.ToggleTheme();
    }

    public void ToggleFullScreen() => _window?.ToggleFullScreen();

    public void LaunchTouchKeyboard()
    {
        try
        {
            string tabTip = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
                "microsoft shared",
                "ink",
                "TabTip.exe");

            if (File.Exists(tabTip))
                Process.Start(new ProcessStartInfo(tabTip) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("osk.exe") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[NavigationService] LaunchTouchKeyboard failed: {ex.Message}");
        }
    }

    public void LaunchCalculator()
    {
        try
        {
            Process.Start(new ProcessStartInfo("calc.exe") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[NavigationService] LaunchCalculator failed: {ex.Message}");
        }
    }
}

