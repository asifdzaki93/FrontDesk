using System.Diagnostics;
using FrontDesk.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FrontDesk.Views;

public sealed partial class LoginPage : Page
{
    public LoginPageViewModel ViewModel { get; }
    private CancellationTokenSource? _pageCts;

    public LoginPage()
    {
        InitializeComponent();
        BrandLogoImage.Source = Helpers.ThemeResourceHelper.TryLoadLocalBitmap("Assets", "AppLogo.png");
        ViewModel = App.GetService<LoginPageViewModel>();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = new CancellationTokenSource();

        try
        {
            await ViewModel.CheckHealthAsync(_pageCts.Token);
            if (!IsLoaded) return;

            if (string.IsNullOrWhiteSpace(ViewModel.UsrId))
                UsrIdBox.Focus(FocusState.Programmatic);
            else
                PwdBox.Focus(FocusState.Programmatic);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LoginPage] OnLoaded error: {ex.Message}");
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
    }

    private async void PwdBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        try
        {
            await ViewModel.LoginAsync(_pageCts?.Token ?? default);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LoginPage] Login error: {ex.Message}");
        }
    }
}
