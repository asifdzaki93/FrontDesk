using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Services;

public interface INavigationService
{
    bool IsFullScreen { get; }
    ElementTheme CurrentTheme { get; }
    event Action? WindowClosing;

    void AttachWindow(MainWindow window, Frame rootFrame);
    bool NavigateToLogin();
    bool NavigateToPos();
    void ToggleTheme();
    void ToggleFullScreen();
    void LaunchTouchKeyboard();
    void LaunchCalculator();
}

