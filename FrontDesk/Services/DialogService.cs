using System.Diagnostics;
using FrontDesk.Core.ViewModels;
using FrontDesk.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Services;

/// <summary>
/// Layanan modal terpusat yang menjamin hanya 1 ContentDialog terbuka pada satu waktu,
/// menyinkronkan tema Light/Dark dari MainWindow ke PopupRoot dialog,
/// menerapkan warna semantik Success (Primary) &amp; Danger (Batal/Tutup),
/// serta membersihkan ViewModel otomatis saat dialog ditutup.
/// </summary>
public sealed class DialogService : IDialogService
{
    private readonly SemaphoreSlim _dialogGate = new(1, 1);
    private Func<XamlRoot?>? _xamlRootProvider;
    private Func<ElementTheme>? _themeProvider;

    public bool IsDialogOpen => _dialogGate.CurrentCount == 0;

    public void SetXamlRootProvider(Func<XamlRoot?> xamlRootProvider)
    {
        _xamlRootProvider = xamlRootProvider;
    }

    public void SetThemeProvider(Func<ElementTheme> themeProvider)
    {
        _themeProvider = themeProvider;
    }

    public async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog, double? preferredWidth = null)
    {
        var xamlRoot = dialog.XamlRoot ?? _xamlRootProvider?.Invoke();
        if (xamlRoot is null)
        {
            Debug.WriteLine("[DialogService] XamlRoot belum tersedia, membatalkan pembukaan dialog.");
            return ContentDialogResult.None;
        }

        // Jika sudah ada ContentDialog aktif (misal user menekan F2/F4 saat dialog terbuka), tolak dengan aman tanpa crash.
        if (!await _dialogGate.WaitAsync(0).ConfigureAwait(true))
            return ContentDialogResult.None;

        try
        {
            dialog.XamlRoot = xamlRoot;
            dialog.UseSystemFocusVisuals = true;

            // Sinkronkan tema dialog dengan tema aktif MainWindow (karena PopupRoot tidak mewarisi RootGrid.RequestedTheme)
            if (_themeProvider is not null)
            {
                var activeTheme = _themeProvider();
                if (activeTheme is ElementTheme.Light or ElementTheme.Dark)
                    dialog.RequestedTheme = activeTheme;
            }

            // Terapkan warna semantik konsisten: Primary = Success (Hijau), Close ("Batal"/"Tutup"/"Nanti") = Danger (Merah)
            if (dialog.PrimaryButtonStyle is null &&
                !string.IsNullOrWhiteSpace(dialog.PrimaryButtonText) &&
                Application.Current?.Resources.TryGetValue("SuccessButtonStyle", out var succObj) == true &&
                succObj is Style successStyle)
            {
                dialog.PrimaryButtonStyle = successStyle;

                // WinUI 3 ContentDialog overrides Primary button with AccentButtonStyle when DefaultButton == Primary.
                if (dialog.DefaultButton == ContentDialogButton.Primary)
                {
                    var succBg = ThemeResourceHelper.TryGetBrush(dialog, "SuccessButtonBgBrush");
                    var succHover = ThemeResourceHelper.TryGetBrush(dialog, "SuccessButtonHoverBrush");
                    var succPressed = ThemeResourceHelper.TryGetBrush(dialog, "SuccessButtonPressedBrush");
                    var succFg = ThemeResourceHelper.TryGetBrush(dialog, "SuccessButtonFgBrush");
                    if (succBg is not null)
                    {
                        SetDialogResourceSafe(dialog, "AccentButtonBackground", succBg);
                        SetDialogResourceSafe(dialog, "AccentButtonBorderBrush", succBg);
                    }
                    if (succHover is not null)
                    {
                        SetDialogResourceSafe(dialog, "AccentButtonBackgroundPointerOver", succHover);
                        SetDialogResourceSafe(dialog, "AccentButtonBorderBrushPointerOver", succHover);
                    }
                    if (succPressed is not null)
                    {
                        SetDialogResourceSafe(dialog, "AccentButtonBackgroundPressed", succPressed);
                        SetDialogResourceSafe(dialog, "AccentButtonBorderBrushPressed", succPressed);
                    }
                    if (succFg is not null)
                    {
                        SetDialogResourceSafe(dialog, "AccentButtonForeground", succFg);
                        SetDialogResourceSafe(dialog, "AccentButtonForegroundPointerOver", succFg);
                        SetDialogResourceSafe(dialog, "AccentButtonForegroundPressed", succFg);
                    }
                }
            }

            if (dialog.CloseButtonStyle is null &&
                !string.IsNullOrWhiteSpace(dialog.CloseButtonText) &&
                Application.Current?.Resources.TryGetValue("DangerButtonStyle", out var dangObj) == true &&
                dangObj is Style dangerStyle)
            {
                dialog.CloseButtonStyle = dangerStyle;
            }

            double availW = xamlRoot.Size.Width > 0 ? Math.Max(400.0, xamlRoot.Size.Width - 48.0) : 1120.0;
            double availH = xamlRoot.Size.Height > 0 ? Math.Max(420.0, xamlRoot.Size.Height - 36.0) : 880.0;
            double safeContentH = Math.Clamp(availH - 168.0, 360.0, 560.0);

            double contentPreferredW = preferredWidth
                ?? (dialog.Content as FrameworkElement)?.Width
                ?? (dialog.Content as FrameworkElement)?.MinWidth
                ?? double.NaN;

            double targetMaxW = !double.IsNaN(contentPreferredW) && contentPreferredW > 0
                ? Math.Clamp(contentPreferredW + 52.0, 420.0, Math.Min(1120.0, availW))
                : Math.Min(1120.0, availW);

            SetDialogResourceSafe(dialog, "ContentDialogMaxWidth", targetMaxW);
            SetDialogResourceSafe(dialog, "ContentDialogMinWidth", Math.Min(400.0, targetMaxW));
            SetDialogResourceSafe(dialog, "ContentDialogMaxHeight", Math.Min(880.0, availH));

            if (dialog.Content is FrameworkElement contentElement)
            {
                if (!double.IsNaN(contentElement.Width) && contentElement.Width > availW - 52.0)
                    contentElement.Width = Math.Max(360.0, availW - 52.0);

                if (!double.IsNaN(contentElement.Height) && contentElement.Height > safeContentH)
                    contentElement.Height = safeContentH;

                contentElement.MaxHeight = safeContentH;
            }

            return await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException($"DialogService.ShowDialogAsync({dialog.GetType().Name})", ex);
            return ContentDialogResult.None;
        }
        finally
        {
            if (dialog.DataContext is DialogViewModelBase vm)
            {
                vm.CancelPendingOperations();
            }
            _dialogGate.Release();
        }
    }

    private static void SetDialogResourceSafe(ContentDialog dialog, string key, object value)
    {
        try
        {
            dialog.Resources[key] = value;
        }
        catch (Exception ex)
        {
            CrashLogger.LogException($"DialogService.SetDialogResourceSafe({key})", ex);
        }
    }

    public async Task<bool> ShowConfirmAsync(
        string title,
        string message,
        string primaryText = "Ya",
        string closeText = "Batal",
        ContentDialogButton defaultButton = ContentDialogButton.Primary)
    {
        var dlg = new ContentDialog
        {
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440
            },
            PrimaryButtonText = primaryText,
            CloseButtonText = closeText,
            DefaultButton = defaultButton
        };

        var result = await ShowDialogAsync(dlg, 440);
        return result == ContentDialogResult.Primary;
    }

    public async Task ShowMessageAsync(string title, string message, string closeText = "Tutup")
    {
        var dlg = new ContentDialog
        {
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440
            },
            CloseButtonText = closeText,
            DefaultButton = ContentDialogButton.Close
        };

        await ShowDialogAsync(dlg, 440);
    }
}
