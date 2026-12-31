using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using FrontDesk.Core.Models;
using FrontDesk.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using WinUIEx;

namespace FrontDesk.Views;

public sealed partial class CustomerDisplayWindow : WindowEx
{
    public CustomerDisplayViewModel ViewModel { get; }
    private DispatcherTimer? _slideTimer;
    private DispatcherTimer? _thankYouTimer;

    public Visibility BoolToVis(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public Visibility InverseBoolToVis(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public CustomerDisplayWindow(string storeName, ObservableCollection<CartItemModel> cartItems)
    {
        InitializeComponent();
        Helpers.ThemeResourceHelper.ApplyBackdropOrFallback(this, RootGrid);
        ViewModel = App.GetService<CustomerDisplayViewModel>();
        ViewModel.Attach(storeName, cartItems);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        TrySetWindowIcon();
        PositionOnSecondaryDisplayIfAvailable();

        Closed += OnWindowClosed;
        _ = InitializeSlidesAsync();
    }

    private async Task InitializeSlidesAsync()
    {
        try
        {
            var term = App.GetService<FrontDesk.Core.Contracts.ISessionState>().Terminal;
            if (!term.ImagePreview)
            {
                ViewModel.HasPromoSlides = false;
                ViewModel.CurrentSlideUri = null;
                return;
            }

            await ViewModel.LoadPromoSlidesAsync();
            UpdateSlideImageSource();
            if (ViewModel.SlideCount > 1)
            {
                int sec = Math.Clamp(term.ImageTimerSeconds, 1, 60);
                _slideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(sec) };
                _slideTimer.Tick += OnSlideTimerTick;
                _slideTimer.Start();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[CustomerDisplayWindow] InitializeSlidesAsync failed: {ex.Message}");
        }
    }

    private void OnSlideTimerTick(object? sender, object e) => ViewModel.AdvanceSlide();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.CurrentSlideUri))
            UpdateSlideImageSource();
    }

    private void UpdateSlideImageSource()
    {
        if (string.IsNullOrWhiteSpace(ViewModel.CurrentSlideUri))
        {
            PromoSlideImage.Source = null;
            return;
        }

        try
        {
            PromoSlideImage.Source = new BitmapImage(new Uri(ViewModel.CurrentSlideUri));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[CustomerDisplayWindow] BitmapImage load failed: {ex.Message}");
        }
    }

    private void TrySetWindowIcon()
    {
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Icon.ico");
            if (File.Exists(iconPath))
                AppWindow.SetIcon(iconPath);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[CustomerDisplayWindow] SetIcon failed: {ex.Message}");
        }
    }

    private void PositionOnSecondaryDisplayIfAvailable()
    {
        try
        {
            var term = App.GetService<FrontDesk.Core.Contracts.ISessionState>().Terminal;
            var displays = DisplayArea.FindAll();
            int idx = Math.Max(0, term.DualDisplayMonitorIndex);
            if (displays.Count > 1)
            {
                int targetIdx = idx < displays.Count ? idx : 1;
                AppWindow.MoveAndResize(displays[targetIdx].WorkArea);
            }
            else
            {
                AppWindow.Resize(new global::Windows.Graphics.SizeInt32(1024, 640));
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[CustomerDisplayWindow] PositionOnSecondaryDisplay failed: {ex.Message}");
        }
    }

    public void UpdateTotals(decimal grandTotal, string? promoText) =>
        ViewModel.UpdateTotals(grandTotal, promoText);

    public void ShowThankYou(decimal kembalian, string storeName)
    {
        ViewModel.EnterThankYouState(kembalian, storeName);
        _thankYouTimer?.Stop();
        _thankYouTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        _thankYouTimer.Tick -= OnThankYouTimerTick;
        _thankYouTimer.Tick += OnThankYouTimerTick;
        _thankYouTimer.Start();
    }

    private void OnThankYouTimerTick(object? sender, object e)
    {
        _thankYouTimer?.Stop();
        ViewModel.ResetThankYouState();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        if (_slideTimer is not null)
        {
            _slideTimer.Stop();
            _slideTimer.Tick -= OnSlideTimerTick;
            _slideTimer = null;
        }
        if (_thankYouTimer is not null)
        {
            _thankYouTimer.Stop();
            _thankYouTimer.Tick -= OnThankYouTimerTick;
            _thankYouTimer = null;
        }
        ViewModel.Dispose();
    }
}
