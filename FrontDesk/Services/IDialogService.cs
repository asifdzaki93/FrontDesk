using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Services;

public interface IDialogService
{
    bool IsDialogOpen { get; }
    void SetXamlRootProvider(Func<XamlRoot?> xamlRootProvider);
    void SetThemeProvider(Func<ElementTheme> themeProvider);
    Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog, double? preferredWidth = null);
    Task<bool> ShowConfirmAsync(
        string title,
        string message,
        string primaryText = "Ya",
        string closeText = "Batal",
        ContentDialogButton defaultButton = ContentDialogButton.Primary);
    Task ShowMessageAsync(string title, string message, string closeText = "Tutup");
}
