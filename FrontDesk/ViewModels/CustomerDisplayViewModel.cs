using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FrontDesk.Core.Models;

namespace FrontDesk.ViewModels;

public sealed partial class CustomerDisplayViewModel : ObservableObject, IDisposable
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".webp"
    };

    private ObservableCollection<CartItemModel>? _cartItems;
    private string _baseStoreName = "SIMPOS";
    private IReadOnlyList<string> _promoSlides = [];
    private int _slideIndex;
    private bool _isShowingThankYou;

    [ObservableProperty] private string _storeTitle = "SELAMAT DATANG";
    [ObservableProperty] private string _greetingText = "SELAMAT DATANG";
    [ObservableProperty] private string _promoBannerText = "Terima kasih telah berbelanja bersama kami.";
    [ObservableProperty] private string _totalLabelText = "TOTAL BELANJA";
    [ObservableProperty] private string _bigTotalText = "Rp 0";
    [ObservableProperty] private bool _isCartEmpty = true;
    [ObservableProperty] private bool _hasPromoSlides;
    [ObservableProperty] private string? _currentSlideUri;

    public ObservableCollection<CartItemModel>? CartItems => _cartItems;
    public int SlideCount => _promoSlides.Count;

    public void Attach(string storeName, ObservableCollection<CartItemModel> cartItems)
    {
        if (_cartItems is not null)
            _cartItems.CollectionChanged -= OnCartCollectionChanged;

        _baseStoreName = string.IsNullOrWhiteSpace(storeName) ? "SIMPOS" : storeName;
        _cartItems = cartItems;
        _cartItems.CollectionChanged += OnCartCollectionChanged;

        StoreTitle = _baseStoreName;
        GreetingText = $"SELAMAT DATANG DI\n{_baseStoreName}";
        IsCartEmpty = _cartItems.Count == 0;
        OnPropertyChanged(nameof(CartItems));
    }

    public async Task LoadPromoSlidesAsync()
    {
        var promoDir = Path.Combine(AppContext.BaseDirectory, "_promo");
        var files = await Task.Run(() =>
        {
            if (!Directory.Exists(promoDir))
                return Array.Empty<string>();

            return Directory.EnumerateFiles(promoDir)
                .Where(f => ImageExtensions.Contains(Path.GetExtension(f)))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        });

        _promoSlides = files;
        HasPromoSlides = _promoSlides.Count > 0;
        _slideIndex = 0;
        CurrentSlideUri = HasPromoSlides ? _promoSlides[0] : null;
    }

    public void AdvanceSlide()
    {
        if (_promoSlides.Count <= 1) return;
        _slideIndex = (_slideIndex + 1) % _promoSlides.Count;
        CurrentSlideUri = _promoSlides[_slideIndex];
    }

    private void OnCartCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_cartItems is null) return;
        if (_cartItems.Count > 0 && _isShowingThankYou)
            ResetThankYouState();
        IsCartEmpty = _cartItems.Count == 0;
    }

    public void UpdateTotals(decimal grandTotal, string? promoText)
    {
        IsCartEmpty = _cartItems is null || _cartItems.Count == 0;
        if (_isShowingThankYou && IsCartEmpty && grandTotal == 0m)
            return;

        if (_isShowingThankYou && !IsCartEmpty)
            ResetThankYouState();

        TotalLabelText = "TOTAL BELANJA";
        BigTotalText = $"Rp {grandTotal.ToString("N0", Id)}";
        PromoBannerText = string.IsNullOrWhiteSpace(promoText)
            ? "Terima kasih telah berbelanja bersama kami."
            : promoText;
    }

    public void EnterThankYouState(decimal kembalian, string storeName)
    {
        _isShowingThankYou = true;
        TotalLabelText = "KEMBALIAN";
        BigTotalText = $"Rp {kembalian.ToString("N0", Id)}";
        GreetingText = $"TERIMA KASIH SUDAH BERBELANJA DI\n{storeName}";
    }

    public void ResetThankYouState()
    {
        _isShowingThankYou = false;
        TotalLabelText = "TOTAL BELANJA";
        GreetingText = $"SELAMAT DATANG DI\n{_baseStoreName}";
        if (IsCartEmpty)
            BigTotalText = "Rp 0";
    }

    public void Dispose()
    {
        if (_cartItems is not null)
        {
            _cartItems.CollectionChanged -= OnCartCollectionChanged;
            _cartItems = null;
        }
    }
}

