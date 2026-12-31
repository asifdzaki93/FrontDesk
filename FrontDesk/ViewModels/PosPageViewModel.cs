using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;
using FrontDesk.Helpers;
using FrontDesk.Services;

namespace FrontDesk.ViewModels;

public partial class PosPageViewModel : ObservableObject, IDisposable
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly ISessionState _session;
    private readonly IHardwareBridgeService _hardware;
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;
    private readonly ISessionRecoveryService _recovery;
    private readonly Simpos.Printing.ISimposPrintService? _printService;

    private CancellationTokenSource? _statusDismissCts;
    private CancellationTokenSource? _qtyQuoteCts;
    private CancellationTokenSource? _suggestCts;
    private byte[]? _cachedLogoBytes;
    private bool _logoFetchAttempted;
    private bool _disposed;

    public ObservableCollection<CartItemModel> CartItems { get; } = [];
    public ObservableCollection<ItemQuoteDto> BarcodeSuggestions { get; } = [];
    public List<BankOption> Banks { get; private set; } = [];

    [ObservableProperty] private string _barcodeInput = string.Empty;
    [ObservableProperty] private CartItemModel? _selectedCartItem;
    [ObservableProperty] private CustomerStatusModel _currentCustomer = new();
    [ObservableProperty] private CartPromoDto? _activeCartPromo;
    [ObservableProperty] private string? _activePendingNotrans;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingItems))]
    [NotifyPropertyChangedFor(nameof(PendingButtonText))]
    private int _pendingCount;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isTouchMode;

    // Live Standing-Distance Scale Metrics
    [ObservableProperty] private PosDisplayScale _displayScale = PosDisplayScale.Berdiri;
    [ObservableProperty] private double _heroTotalFontSize = 52.0;
    [ObservableProperty] private double _cartTitleFontSize = 17.0;
    [ObservableProperty] private double _cartMetaFontSize = 13.5;
    [ObservableProperty] private double _cartNumberFontSize = 17.0;
    [ObservableProperty] private double _barcodeFontSize = 18.0;
    [ObservableProperty] private double _payButtonHeight = 62.0;
    [ObservableProperty] private double _rightPanelWidth = 404.0;
    [ObservableProperty] private string _scaleBadgeText = "Berdiri";

    public bool IsScaleStandar => DisplayScale == PosDisplayScale.Standar;
    public bool IsScaleBerdiri => DisplayScale == PosDisplayScale.Berdiri;
    public bool IsScaleEkstraBesar => DisplayScale == PosDisplayScale.EkstraBesar;

    // Peripheral-Vision Spotlight ("Item Terakhir Discan" & Error Alert)
    [ObservableProperty] private bool _hasSpotlight;
    [ObservableProperty] private bool _isSpotlightError;
    [ObservableProperty] private string _spotlightHeaderText = "ITEM TERAKHIR DISCAN";
    [ObservableProperty] private string _spotlightQtyBadge = "×1";
    [ObservableProperty] private string _spotlightTitle = string.Empty;
    [ObservableProperty] private string _spotlightMeta = string.Empty;
    [ObservableProperty] private string _spotlightTotalText = string.Empty;

    // Post-Sale Giant "KEMBALIAN TERAKHIR" Callout
    [ObservableProperty] private bool _hasRecentChangeCallout;
    [ObservableProperty] private string _lastChangeAmountText = "Rp 0";
    [ObservableProperty] private string _lastSaleInvoiceMeta = string.Empty;

    // InfoBar TwoWay-safe state
    [ObservableProperty] private string? _statusBanner;
    [ObservableProperty] private bool _isStatusBannerOpen;
    [ObservableProperty] private string? _errorBanner;
    [ObservableProperty] private bool _isErrorBannerOpen;

    // Header status pills
    [ObservableProperty] private string _storeName = "SIMPOS";
    [ObservableProperty] private string _cashierDisplay = "Kasir";
    [ObservableProperty] private string _shiftBadgeText = "Shift: Belum Dibuka";
    [ObservableProperty] private bool _hasActiveShift;

    // RBAC Menu Permissions
    [ObservableProperty] private bool _canReturn = true;
    [ObservableProperty] private bool _canCatalog = true;
    [ObservableProperty] private bool _canPriceTag = true;
    [ObservableProperty] private bool _canService = true;
    [ObservableProperty] private bool _canMemberPoints = true;
    [ObservableProperty] private bool _canRedeemPoints = true;
    [ObservableProperty] private bool _canGiveGift = true;
    [ObservableProperty] private bool _canPettyCash = true;
    [ObservableProperty] private bool _canReceivables = true;
    [ObservableProperty] private bool _canNewMember = true;

    // Summary totals
    [ObservableProperty] private decimal _subtotalItems;
    [ObservableProperty] private decimal _totalItemDiscount;
    [ObservableProperty] private decimal _ppnNominal;
    [ObservableProperty] private bool _hasPpn;
    [ObservableProperty] private string _ppnLabelText = "PPN";
    [ObservableProperty] private string _ppnText = "Rp 0";
    [ObservableProperty] private decimal _grandTotal;
    [ObservableProperty] private string _grandTotalText = "Rp 0";
    [ObservableProperty] private string _subtotalText = "Rp 0";
    [ObservableProperty] private string _discountText = "Rp 0";
    [ObservableProperty] private string _itemSummaryText = "0 Item • 0 Qty";
    [ObservableProperty] private string _customerBadgeText = "Pelanggan Umum (Tunai)";
    [ObservableProperty] private string? _cartPromoText;
    [ObservableProperty] private bool _isCartEmpty = true;
    [ObservableProperty] private string _lastTransactionText = "Belum ada transaksi pada sesi ini";
    [ObservableProperty] private string? _lastChangeText;
    [ObservableProperty] private string _selectedItemInfoText = "Pilih baris keranjang untuk melihat stok & harga.";
    public string? ActiveSupervisorOverrideToken { get; set; }

    public bool HasPendingItems => PendingCount > 0;
    public string PendingButtonText => PendingCount > 0 ? $"Pending ({PendingCount})" : "Pending";
    public bool IsMultiSatuanEnabled => _session.StoreSettings.AktifMultiSatuan;
    public bool ShowBirthdayGiftBanner => _session.StoreSettings.HadiahMember && CurrentCustomer.IsBirthdayToday;

    partial void OnCurrentCustomerChanged(CustomerStatusModel value) =>
        OnPropertyChanged(nameof(ShowBirthdayGiftBanner));

    public event Action? CartUpdated;
    public event Action? ScanSucceeded;
    public event Action? ScanFailed;
    public event Action? DisplayScaleUpdated;

    public ISessionState Session => _session;
    public IKasirApiClient Api => _api;
    public IHardwareBridgeService Hardware => _hardware;
    public IDialogService Dialogs => _dialogs;
    public INavigationService Navigation => _navigation;

    public PosPageViewModel(
        IKasirApiClient api,
        ISessionState session,
        IHardwareBridgeService hardware,
        IDialogService dialogs,
        INavigationService navigation,
        ISessionRecoveryService recovery,
        Simpos.Printing.ISimposPrintService? printService = null)
    {
        _api = api;
        _session = session;
        _hardware = hardware;
        _dialogs = dialogs;
        _navigation = navigation;
        _recovery = recovery;
        _printService = printService;
        _isTouchMode = session.Terminal.TouchMode;

        DisplayScaleHelper.ScaleChanged += OnGlobalScaleChanged;
        ApplyScaleMetrics(session.Terminal.DisplayScale);
        RefreshHeaderInfo();
        RefreshRbacPermissions();
    }

    private void OnGlobalScaleChanged(PosDisplayScale scale)
    {
        ApplyScaleMetrics(scale);
        DisplayScaleUpdated?.Invoke();
    }

    private void ApplyScaleMetrics(PosDisplayScale scale)
    {
        DisplayScale = scale;
        var m = DisplayScaleHelper.GetMetrics(scale);
        HeroTotalFontSize = m.HeroTotalFontSize;
        CartTitleFontSize = m.CartTitleFontSize;
        CartMetaFontSize = m.CartMetaFontSize;
        CartNumberFontSize = m.CartNumberFontSize;
        BarcodeFontSize = m.BarcodeFontSize;
        PayButtonHeight = m.PayButtonHeight;
        RightPanelWidth = m.RightPanelWidth;
        ScaleBadgeText = scale switch
        {
            PosDisplayScale.Standar => "Standar",
            PosDisplayScale.EkstraBesar => "Ekstra Besar",
            _ => "Berdiri"
        };
        OnPropertyChanged(nameof(IsScaleStandar));
        OnPropertyChanged(nameof(IsScaleBerdiri));
        OnPropertyChanged(nameof(IsScaleEkstraBesar));
    }

    public async Task SetDisplayScaleAsync(PosDisplayScale scale)
    {
        _session.Terminal.DisplayScale = scale;
        DisplayScaleHelper.ApplyScale(scale);
        await _api.SaveTerminalSettingsAsync(_session.Terminal);
        StatusBanner = $"Skala jarak pandang diubah ke mode '{ScaleBadgeText}'.";
    }

    partial void OnBarcodeInputChanged(string value)
    {
        // Begitu kasir mulai mengetik/scan kode baru, bersihkan alert merah scan gagal sebelumnya
        if (!string.IsNullOrEmpty(value) && IsSpotlightError)
        {
            if (SelectedCartItem is not null)
                ShowItemSpotlight(SelectedCartItem, "ITEM AKTIF DI KERANJANG");
            else
                ClearSpotlight();
        }
    }

    private void ShowItemSpotlight(CartItemModel row, string header = "ITEM TERAKHIR DISCAN")
    {
        IsSpotlightError = false;
        HasSpotlight = true;
        SpotlightHeaderText = header;
        SpotlightQtyBadge = $"×{row.Qty:0.##}";
        SpotlightTitle = row.NamaBarang;
        SpotlightMeta = $"@ {row.HargaSatuanFormatted} / {row.SatuanJual}  •  Kode: {row.KodeBarang}  •  Stok: {row.StokAkhir:0.##} {row.SatuanDasar}";
        SpotlightTotalText = row.SubtotalFormatted;
    }

    private void ShowErrorSpotlight(string message)
    {
        IsSpotlightError = true;
        HasSpotlight = true;
        SpotlightHeaderText = "SCAN GAGAL — PERHATIAN KASIR";
        SpotlightQtyBadge = "!";
        SpotlightTitle = message;
        SpotlightMeta = "Periksa kembali barcode / stok barang, lalu scan ulang.";
        SpotlightTotalText = string.Empty;
    }

    private void ClearSpotlight()
    {
        HasSpotlight = false;
        IsSpotlightError = false;
        SpotlightTitle = string.Empty;
        SpotlightMeta = string.Empty;
        SpotlightTotalText = string.Empty;
    }

    partial void OnErrorBannerChanged(string? value)
    {
        IsErrorBannerOpen = !string.IsNullOrWhiteSpace(value);
    }

    partial void OnIsErrorBannerOpenChanged(bool value)
    {
        if (!value && _errorBanner is not null)
        {
            _errorBanner = null;
            OnPropertyChanged(nameof(ErrorBanner));
        }
    }

    partial void OnStatusBannerChanged(string? value)
    {
        _statusDismissCts?.Cancel();
        _statusDismissCts?.Dispose();
        _statusDismissCts = null;

        bool hasText = !string.IsNullOrWhiteSpace(value);
        IsStatusBannerOpen = hasText;
        if (!hasText) return;

        var cts = new CancellationTokenSource();
        _statusDismissCts = cts;
        _ = AutoDismissStatusAsync(value!, cts.Token);
    }

    partial void OnIsStatusBannerOpenChanged(bool value)
    {
        if (!value && _statusBanner is not null)
        {
            _statusDismissCts?.Cancel();
            _statusBanner = null;
            OnPropertyChanged(nameof(StatusBanner));
        }
    }

    private async Task AutoDismissStatusAsync(string expectedMessage, CancellationToken ct)
    {
        try
        {
            await Task.Delay(4000, ct);
            if (!ct.IsCancellationRequested && string.Equals(StatusBanner, expectedMessage, StringComparison.Ordinal))
                StatusBanner = null;
        }
        catch (OperationCanceledException) { }
    }

    public void RefreshHeaderInfo()
    {
        StoreName = string.IsNullOrWhiteSpace(_session.StoreSettings.NamaPerusahaan)
            ? "SIMPOS FrontDesk"
            : _session.StoreSettings.NamaPerusahaan;
        CashierDisplay = _session.CurrentUser is not null
            ? $"{_session.CurrentUser.NamaKaryawan} ({_session.CurrentUser.UsrLevel})"
            : "Kasir";
        HasActiveShift = _session.ActiveShift is not null && !string.IsNullOrWhiteSpace(_session.ActiveShift.Notrans);
        ShiftBadgeText = HasActiveShift
            ? $"Shift: {_session.ActiveShift!.Notrans}"
            : "Shift: Belum Dibuka";
        if (_session.CurrentUser is not null && !string.IsNullOrWhiteSpace(_session.CurrentUser.UsrId))
            _recovery.UpdateActiveShift(_session.CurrentUser.UsrId, _session.ActiveShift?.Notrans);
        IsTouchMode = _session.Terminal.TouchMode;
        if (DisplayScale != _session.Terminal.DisplayScale)
            DisplayScaleHelper.ApplyScale(_session.Terminal.DisplayScale);
    }

    public void RefreshRbacPermissions()
    {
        var s = _session.CurrentUser;
        bool hadiahEnabled = _session.StoreSettings.HadiahMember;
        OnPropertyChanged(nameof(IsMultiSatuanEnabled));
        OnPropertyChanged(nameof(ShowBirthdayGiftBanner));
        if (s is null || s.IsAdminOrSupervisor)
        {
            CanReturn = CanCatalog = CanPriceTag = CanService = CanMemberPoints =
                CanRedeemPoints = CanPettyCash = CanReceivables = CanNewMember = true;
            CanGiveGift = hadiahEnabled;
            return;
        }

        CanReturn = s.HasMenu("MN0014");
        CanCatalog = s.HasMenu("MN0018");
        CanPriceTag = s.HasMenu("MN0019");
        CanService = s.HasMenu("MN0020");
        CanMemberPoints = s.HasMenu("MN0015");
        CanRedeemPoints = s.HasMenu("MN0016");
        CanGiveGift = hadiahEnabled && s.HasMenu("MN0017");
        CanPettyCash = s.HasMenu("MN0021") || s.HasMenu("MN0022") || s.HasMenu("MN0023") || s.HasMenu("MN0024");
        CanReceivables = s.HasMenu("MN0013");
        CanNewMember = s.HasMenu("MN0068");
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        RefreshHeaderInfo();
        RefreshRbacPermissions();
        var banksRes = await _api.GetBanksAsync(ct);
        if (banksRes.Success && banksRes.Data is not null)
            Banks = banksRes.Data;

        var defCust = _session.StoreSettings.PelangganDefault?.Trim();
        if (!string.IsNullOrWhiteSpace(defCust) && !defCust.Equals("Tunai", StringComparison.OrdinalIgnoreCase))
            await SetCustomerAsync(defCust);

        await RefreshPendingCountAsync(ct);
    }

    public async Task RefreshPendingCountAsync(CancellationToken ct = default)
    {
        var pRes = await _api.GetPendingListAsync(ct);
        if (pRes.Success && pRes.Data is not null)
            PendingCount = pRes.Data.Count;
    }

    public async Task UpdateBarcodeSuggestionsAsync(string rawQuery)
    {
        _suggestCts?.Cancel();
        _suggestCts?.Dispose();
        _suggestCts = null;

        var trimmed = rawQuery?.Trim() ?? string.Empty;
        if (trimmed.Length < 2 || trimmed.Contains('*'))
        {
            BarcodeSuggestions.Clear();
            return;
        }

        var cts = new CancellationTokenSource();
        _suggestCts = cts;
        try
        {
            await Task.Delay(260, cts.Token);
            string? searchBy = _session.StoreSettings.IdPencarian is "NAMA" or "KODE" or "BARCODE" ? _session.StoreSettings.IdPencarian : null;
            var res = await _api.SearchItemsAsync(trimmed, 8, searchBy, cts.Token);
            if (cts.Token.IsCancellationRequested) return;

            BarcodeSuggestions.Clear();
            if (res.Success && res.Data is not null)
            {
                foreach (var item in res.Data)
                    BarcodeSuggestions.Add(item);
            }
        }
        catch (OperationCanceledException) { }
    }

    public void CancelSuggestions()
    {
        _suggestCts?.Cancel();
        BarcodeSuggestions.Clear();
    }

    [RelayCommand]
    public async Task ScanOrAddItemAsync()
    {
        CancelSuggestions();
        ErrorBanner = null;
        StatusBanner = null;
        var raw = BarcodeInput?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(raw)) return;

        var (qtyOverride, code) = PosCalculator.ParseBarcodeInput(raw);
        if (string.IsNullOrEmpty(code))
        {
            BarcodeInput = string.Empty;
            return;
        }

        decimal qtyToAdd = qtyOverride ?? 1m;
        if (qtyToAdd > 500m)
        {
            bool confirmed = await _dialogs.ShowConfirmAsync(
                "Konfirmasi Jumlah Besar",
                $"Tambahkan {qtyToAdd:N0} pcs untuk '{code}' ke keranjang?",
                primaryText: "Ya, Tambahkan",
                closeText: "Batal",
                defaultButton: Microsoft.UI.Xaml.Controls.ContentDialogButton.Close);

            if (!confirmed)
            {
                BarcodeInput = string.Empty;
                return;
            }
        }

        BarcodeInput = string.Empty;
        await AddItemByCodeAsync(code, qtyToAdd, null);
    }

    public async Task AddItemByCodeAsync(string code, decimal qty, string? unit)
    {
        CancelSuggestions();
        ErrorBanner = null;
        IsBusy = true;
        try
        {
            string? custCode = CurrentCustomer.IsMember ? CurrentCustomer.KodePelanggan : null;
            var quoteRes = await _api.QuoteItemAsync(code, qty, custCode, unit);
            if (!quoteRes.Success || quoteRes.Data is null)
            {
                string msg = quoteRes.Error ?? $"Barang '{code}' tidak ditemukan.";
                ErrorBanner = msg;
                ShowErrorSpotlight(msg);
                ScanFailed?.Invoke();
                return;
            }

            var q = quoteRes.Data;

            decimal qtyDasar = q.Qty * Math.Max(1m, q.JmlKonversi);
            decimal unitNetBase = qtyDasar > 0m ? q.Subtotal / qtyDasar : 0m;
            if (_session.StoreSettings.BlockBelowCost && q.HargaBeli > 0m && (unitNetBase + 0.01m) < q.HargaBeli)
            {
                string msg = $"Harga neto '{q.NamaBarang}' (Rp {unitNetBase:N0}) di bawah modal (Rp {q.HargaBeli:N0}).";
                if (!await AuthorizeBelowCostScanAsync(q.NamaBarang, msg))
                {
                    ErrorBanner = msg;
                    ShowErrorSpotlight(msg);
                    ScanFailed?.Invoke();
                    return;
                }
            }

            var existing = _session.StoreSettings.UpdateJmlBarangSama
                ? CartItems.FirstOrDefault(x =>
                    x.KodeBarang.Equals(q.KodeBarang, StringComparison.OrdinalIgnoreCase) &&
                    x.SatuanJual.Equals(q.Satuan, StringComparison.OrdinalIgnoreCase))
                : null;

            CartItemModel affectedRow;
            if (existing is not null)
            {
                decimal newQty = existing.Qty + qty;
                var requote = await _api.QuoteItemAsync(q.KodeBarang, newQty, custCode, q.Satuan);
                var rq = requote.Success && requote.Data is not null ? requote.Data : q;

                if (!_session.StoreSettings.IjinStokMin && rq.StokAkhir < (newQty * rq.JmlKonversi))
                {
                    string msg = $"Stok '{rq.NamaBarang}' tidak cukup (tersedia {rq.StokAkhir:0.##} {rq.SatuanDasar}).";
                    ErrorBanner = msg;
                    ShowErrorSpotlight(msg);
                    ScanFailed?.Invoke();
                    return;
                }

                ApplyQuoteToRow(existing, rq, newQty);
                SelectedCartItem = existing;
                affectedRow = existing;
            }
            else
            {
                if (!_session.StoreSettings.IjinStokMin && q.StokAkhir < (qty * q.JmlKonversi))
                {
                    string msg = $"Stok '{q.NamaBarang}' tidak cukup (tersedia {q.StokAkhir:0.##} {q.SatuanDasar}).";
                    ErrorBanner = msg;
                    ShowErrorSpotlight(msg);
                    ScanFailed?.Invoke();
                    return;
                }

                var row = new CartItemModel { No = CartItems.Count + 1 };
                ApplyQuoteToRow(row, q, qty);

                var unitsRes = _session.StoreSettings.AktifMultiSatuan
                    ? await _api.GetItemUnitsAsync(q.KodeBarang)
                    : null;
                if (unitsRes is not null && unitsRes.Success && unitsRes.Data is not null && unitsRes.Data.Count > 0)
                {
                    foreach (var u in unitsRes.Data)
                        row.AvailableUnits.Add(u);
                }
                else
                {
                    row.AvailableUnits.Add(new UnitOption(q.Satuan, q.JmlKonversi, q.HargaSatuan));
                }

                CartItems.Add(row);
                SelectedCartItem = row;
                affectedRow = row;
            }

            // Begitu item baru masuk, sembunyikan kartu Kembalian transaksi sebelumnya
            HasRecentChangeCallout = false;
            LastChangeText = null;
            ShowItemSpotlight(affectedRow, "ITEM TERAKHIR DISCAN");
            SendVfdUpdate(affectedRow.NamaBarang, $"{affectedRow.Qty:0.##} x {affectedRow.HargaSatuan:N0}");
            ScanSucceeded?.Invoke();
            await RecalculateTotalsAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyQuoteToRow(CartItemModel row, ItemQuoteDto q, decimal qty)
    {
        row.KodeBarang = q.KodeBarang;
        row.NamaBarang = q.NamaBarang;
        row.SatuanDasar = q.SatuanDasar;
        row.SatuanJual = q.Satuan;
        row.JmlKonversi = q.JmlKonversi;
        row.Qty = qty;
        row.HargaBeli = q.HargaBeli;
        row.HargaSatuan = row.HargaOverride ?? q.HargaSatuan;
        if (!row.HasManualDiscount)
        {
            row.DiskonPersen = q.DiskonPersen;
            row.DiskonNominal = q.DiskonNominal;
        }
        row.StokAkhir = q.StokAkhir;
        row.DptVoucher = q.DptVoucher;
        row.SumberHarga = row.HargaOverride.HasValue ? "Override" : q.SumberHarga;
        row.KodeBarangBonus = q.KodeBarangBonus;
        row.NamaBarangBonus = q.NamaBarangBonus;
        row.WholesaleInfo = _session.StoreSettings.TampilHrgGrosir ? q.WholesaleSummary : string.Empty;
        row.RecalcSubtotal();
    }

    public async Task RestorePendingLineAsync(PendingLineDto line)
    {
        await AddItemByCodeAsync(line.KodeBarang, line.QtyJual, line.SatuanJual);
        var row = CartItems.LastOrDefault(x => x.KodeBarang.Equals(line.KodeBarang, StringComparison.OrdinalIgnoreCase));
        if (row is null) return;

        if (line.HrgJual > 0m && line.HrgJual != row.HargaSatuan)
        {
            row.HargaOverride = line.HrgJual;
            row.HargaSatuan = line.HrgJual;
            row.SumberHarga = "Override";
        }
        if (line.Diskon > 0m)
        {
            row.HasManualDiscount = true;
            row.DiskonPersen = 0m;
            row.DiskonNominal = line.Diskon;
        }
        row.RecalcSubtotal();
        ShowItemSpotlight(row, "ITEM PENDING DI-RECALL");
        await RecalculateTotalsAsync();
    }

    public Task ChangeItemQtyAsync(CartItemModel row, decimal delta) =>
        SetItemQtyAsync(row, row.Qty + delta);

    public async Task SetItemQtyAsync(CartItemModel row, decimal nextQty)
    {
        ErrorBanner = null;
        if (nextQty <= 0m)
        {
            await RemoveCartItemAsync(row);
            return;
        }

        if (Math.Abs(nextQty - row.Qty) < 0.0001m)
            return;

        decimal previousQty = row.Qty;
        row.Qty = nextQty;
        row.RecalcSubtotal();
        ShowItemSpotlight(row, "QTY BARIS DIPERBARUI");
        await RecalculateTotalsAsync();

        _qtyQuoteCts?.Cancel();
        _qtyQuoteCts?.Dispose();
        var cts = new CancellationTokenSource();
        _qtyQuoteCts = cts;

        try
        {
            await Task.Delay(200, cts.Token);
            if (cts.Token.IsCancellationRequested || !CartItems.Contains(row)) return;

            string? custCode = CurrentCustomer.IsMember ? CurrentCustomer.KodePelanggan : null;
            var res = await _api.QuoteItemAsync(row.KodeBarang, row.Qty, custCode, row.SatuanJual, cts.Token);
            if (res.Success && res.Data is not null)
            {
                if (!_session.StoreSettings.IjinStokMin && res.Data.StokAkhir < (row.Qty * res.Data.JmlKonversi))
                {
                    row.Qty = previousQty;
                    row.RecalcSubtotal();
                    string msg = $"Stok '{row.NamaBarang}' tidak mencukupi (tersedia {res.Data.StokAkhir:0.##}).";
                    ErrorBanner = msg;
                    ShowErrorSpotlight(msg);
                    ScanFailed?.Invoke();
                    await RecalculateTotalsAsync();
                    return;
                }
                decimal qtyDasar = res.Data.Qty * Math.Max(1m, res.Data.JmlKonversi);
                decimal unitNetBase = qtyDasar > 0m ? res.Data.Subtotal / qtyDasar : 0m;
                if (_session.StoreSettings.BlockBelowCost && res.Data.HargaBeli > 0m && (unitNetBase + 0.01m) < res.Data.HargaBeli)
                {
                    string warn = $"Harga neto '{res.Data.NamaBarang}' (Rp {unitNetBase:N0}) di bawah modal (Rp {res.Data.HargaBeli:N0}).";
                    if (!await AuthorizeBelowCostScanAsync(res.Data.NamaBarang, warn))
                    {
                        row.Qty = previousQty;
                        row.RecalcSubtotal();
                        ErrorBanner = warn;
                        ShowErrorSpotlight(warn);
                        await RecalculateTotalsAsync();
                        return;
                    }
                }
                ApplyQuoteToRow(row, res.Data, row.Qty);
                ShowItemSpotlight(row, "QTY BARIS DIPERBARUI");
                SendVfdUpdate(row.NamaBarang, $"{row.Qty:0.##} x {row.HargaSatuan:N0}");
                await RecalculateTotalsAsync();
            }
        }
        catch (OperationCanceledException) { }
    }

    public async Task ChangeItemUnitAsync(CartItemModel row, string newSatuan)
    {
        if (!_session.StoreSettings.AktifMultiSatuan) return;
        if (string.Equals(row.SatuanJual, newSatuan, StringComparison.OrdinalIgnoreCase)) return;
        ErrorBanner = null;
        string? custCode = CurrentCustomer.IsMember ? CurrentCustomer.KodePelanggan : null;
        var res = await _api.QuoteItemAsync(row.KodeBarang, row.Qty, custCode, newSatuan);
        if (res.Success && res.Data is not null)
        {
            decimal qtyDasar = res.Data.Qty * Math.Max(1m, res.Data.JmlKonversi);
            decimal unitNetBase = qtyDasar > 0m ? res.Data.Subtotal / qtyDasar : 0m;
            if (_session.StoreSettings.BlockBelowCost && res.Data.HargaBeli > 0m && (unitNetBase + 0.01m) < res.Data.HargaBeli)
            {
                string warn = $"Harga satuan '{newSatuan}' (Rp {unitNetBase:N0}) di bawah modal (Rp {res.Data.HargaBeli:N0}).";
                if (!await AuthorizeBelowCostScanAsync(res.Data.NamaBarang, warn))
                {
                    ErrorBanner = warn;
                    ShowErrorSpotlight(warn);
                    return;
                }
            }
            row.HargaOverride = null;
            row.HasManualDiscount = false;
            ApplyQuoteToRow(row, res.Data, row.Qty);
            LastChangeText = null;
            ShowItemSpotlight(row, "SATUAN BARIS DIPERBARUI");
            SendVfdUpdate(row.NamaBarang, $"{row.Qty:0.##} {row.SatuanJual} {row.Subtotal:N0}");
            await RecalculateTotalsAsync();
        }
    }

    private async Task<bool> AuthorizeBelowCostScanAsync(string itemName, string warningMsg)
    {
        if (_dialogs.IsDialogOpen)
            return false;

        if (_session.CurrentUser?.IsAdminOrSupervisor == true)
        {
            return await _dialogs.ShowConfirmAsync(
                "Peringatan Harga < Modal",
                $"{warningMsg}\n\nTetap masukkan barang ini ke keranjang (tercatat di Audit Log)?",
                "Ya, Lanjutkan",
                "Batal",
                Microsoft.UI.Xaml.Controls.ContentDialogButton.Close);
        }

        if (!string.IsNullOrWhiteSpace(ActiveSupervisorOverrideToken))
            return true;

        bool askPin = await _dialogs.ShowConfirmAsync(
            "Harga Jual di Bawah Modal",
            $"{warningMsg}\n\nKasir tidak dapat menjual di bawah modal tanpa izin Supervisor.",
            "Masukkan PIN Supervisor",
            "Batal",
            Microsoft.UI.Xaml.Controls.ContentDialogButton.Close);
        if (!askPin) return false;

        var authDlg = new Views.Dialogs.SupervisorAuthDialog(_api, $"Jual < Modal ({itemName})");
        await _dialogs.ShowDialogAsync(authDlg);
        if (!authDlg.IsAuthorized) return false;

        ActiveSupervisorOverrideToken = authDlg.OverrideToken;
        return true;
    }

    public async Task<bool> RemoveCartItemAsync(CartItemModel row)
    {
        ErrorBanner = null;
        if (_session.StoreSettings.ProteksiDeleteKasir && _session.CurrentUser?.IsAdminOrSupervisor != true)
        {
            if (_dialogs.IsDialogOpen) return false;
            var authDlg = new Views.Dialogs.SupervisorAuthDialog(_api, $"Hapus Item ({row.NamaBarang})");
            await _dialogs.ShowDialogAsync(authDlg);
            if (!authDlg.IsAuthorized)
            {
                ErrorBanner = $"Penghapusan '{row.NamaBarang}' dibatalkan (wajib otorisasi Supervisor).";
                return false;
            }
            await _api.RecordPosAuditEventAsync(
                row.KodeBarang,
                $"Hapus item keranjang {row.NamaBarang} ({row.Qty:0.##} {row.SatuanJual})",
                "DELETE",
                authDlg.OverrideToken);
        }

        row.IsActiveRow = false;
        CartItems.Remove(row);
        for (int i = 0; i < CartItems.Count; i++)
            CartItems[i].No = i + 1;

        SelectedCartItem = CartItems.LastOrDefault();
        if (SelectedCartItem is not null)
            ShowItemSpotlight(SelectedCartItem, "ITEM AKTIF DI KERANJANG");
        else
            ClearSpotlight();

        await RecalculateTotalsAsync();
        return true;
    }

    public void RemoveCartItem(CartItemModel row)
    {
        _ = RemoveCartItemAsync(row);
    }

    public async Task SetCustomerAsync(string kodePelanggan)
    {
        ErrorBanner = null;
        if (string.IsNullOrWhiteSpace(kodePelanggan) || kodePelanggan.Equals("Tunai", StringComparison.OrdinalIgnoreCase))
        {
            CurrentCustomer = new CustomerStatusModel();
            CustomerBadgeText = "Pelanggan Umum (Tunai)";
            await RequoteAllCartItemsAsync();
            return;
        }

        var res = await _api.GetCustomerStatusAsync(kodePelanggan);
        if (!res.Success || res.Data is null)
        {
            ErrorBanner = res.Error ?? "Gagal memuat status pelanggan.";
            return;
        }

        CurrentCustomer = res.Data;
        var parts = new List<string> { $"{res.Data.NamaPelanggan} ({res.Data.KodePelanggan})" };
        if (!string.IsNullOrWhiteSpace(res.Data.PLevel)) parts.Add(res.Data.PLevel);
        parts.Add($"Poin: {res.Data.Poin:N0}");
        CustomerBadgeText = string.Join(" • ", parts);

        await RequoteAllCartItemsAsync();
    }

    public async Task RequoteAllCartItemsAsync()
    {
        string? custCode = CurrentCustomer.IsMember ? CurrentCustomer.KodePelanggan : null;
        foreach (var row in CartItems)
        {
            var res = await _api.QuoteItemAsync(row.KodeBarang, row.Qty, custCode, row.SatuanJual);
            if (res.Success && res.Data is not null)
            {
                decimal qtyDasar = res.Data.Qty * Math.Max(1m, res.Data.JmlKonversi);
                decimal unitNetBase = qtyDasar > 0m ? res.Data.Subtotal / qtyDasar : 0m;
                if (_session.StoreSettings.BlockBelowCost && res.Data.HargaBeli > 0m && (unitNetBase + 0.01m) < res.Data.HargaBeli)
                {
                    string warn = $"Harga level member untuk '{res.Data.NamaBarang}' (Rp {unitNetBase:N0}) di bawah modal (Rp {res.Data.HargaBeli:N0}).";
                    if (!await AuthorizeBelowCostScanAsync(res.Data.NamaBarang, warn))
                    {
                        ErrorBanner = warn;
                        continue;
                    }
                }
                ApplyQuoteToRow(row, res.Data, row.Qty);
            }
        }
        if (SelectedCartItem is not null && !IsSpotlightError)
            ShowItemSpotlight(SelectedCartItem, "HARGA KERANJANG DISESUAIKAN");
        await RecalculateTotalsAsync();
    }

    partial void OnSelectedCartItemChanged(CartItemModel? oldValue, CartItemModel? newValue)
    {
        if (oldValue is not null)
            oldValue.IsActiveRow = false;
        if (newValue is not null)
        {
            newValue.IsActiveRow = true;
            if (!IsSpotlightError)
                ShowItemSpotlight(newValue, "ITEM AKTIF DI KERANJANG");
        }

        SelectedItemInfoText = newValue is null
            ? "Pilih baris keranjang untuk melihat stok & harga."
            : $"{newValue.NamaBarang}\nStok: {newValue.StokAkhir:0.##} {newValue.SatuanDasar} • Sumber: {newValue.SumberHarga}";
    }

    public void RefreshSpotlightForSelected()
    {
        if (SelectedCartItem is not null)
            ShowItemSpotlight(SelectedCartItem, "BARIS KERANJANG DIPERBARUI");
    }

    public async Task RecalculateTotalsAsync()
    {
        IsCartEmpty = CartItems.Count == 0;
        SubtotalItems = CartItems.Sum(x => x.Subtotal);
        TotalItemDiscount = CartItems.Sum(x => x.DiskonNominal);
        var bd = PosCalculator.ComputeTotalsBreakdown(
            SubtotalItems,
            0m,
            0m,
            _session.StoreSettings.PpnPersen,
            0m,
            0m,
            0m,
            _session.StoreSettings.Pembulatan,
            _session.StoreSettings.ModePembulatan);
        PpnNominal = bd.PpnNominal;
        HasPpn = _session.StoreSettings.PpnPersen > 0m;
        PpnLabelText = $"PPN ({_session.StoreSettings.PpnPersen:0.##}%)";
        PpnText = $"Rp {bd.PpnNominal.ToString("N0", Id)}";
        GrandTotal = bd.GrandTotal;

        SubtotalText = $"Rp {SubtotalItems.ToString("N0", Id)}";
        DiscountText = TotalItemDiscount > 0m ? $"-Rp {TotalItemDiscount.ToString("N0", Id)}" : "Rp 0";
        GrandTotalText = $"Rp {GrandTotal.ToString("N0", Id)}";
        ItemSummaryText = $"{CartItems.Count} Item  •  {CartItems.Sum(x => x.Qty):0.##} Qty";

        if (GrandTotal > 0m)
        {
            var promoRes = await _api.EvaluateCartPromoAsync(GrandTotal);
            ActiveCartPromo = promoRes.Success ? promoRes.Data : null;
            CartPromoText = ActiveCartPromo is not null
                ? $"Promo Total Aktif ({ActiveCartPromo.KodePromo}): Diskon {ActiveCartPromo.PotonganPersen:0.##}% {(string.IsNullOrWhiteSpace(ActiveCartPromo.NamaBarangBonus) ? "" : $"+ Bonus {ActiveCartPromo.NamaBarangBonus}")}"
                : null;
        }
        else
        {
            ActiveCartPromo = null;
            CartPromoText = null;
        }

        SaveOrClearCartDraft();
        CartUpdated?.Invoke();
    }

    public string CurrentUserId => _session.CurrentUser?.UsrId ?? "default";

    public bool CheckPreviousAbruptExit(out SessionRunMarker? marker) =>
        _recovery.WasLastSessionAbrupt(CurrentUserId, out marker);

    public void MarkSessionStarted() =>
        _recovery.MarkSessionStarted(CurrentUserId, _session.ActiveShift?.Notrans);

    public void MarkCleanSessionExit() =>
        _recovery.MarkSessionCleanExit();

    public CartDraftSnapshot? GetRecoverableDraft() =>
        _recovery.LoadCartDraft(CurrentUserId);

    public void DiscardCartDraft() =>
        _recovery.ClearCartDraft(CurrentUserId);

    private void SaveOrClearCartDraft()
    {
        if (_disposed || _session.CurrentUser is null)
            return;

        if (CartItems.Count == 0)
        {
            _recovery.ClearCartDraft(CurrentUserId);
            return;
        }

        _recovery.SaveCartDraft(new CartDraftSnapshot
        {
            UsrId = CurrentUserId,
            KodePelanggan = CurrentCustomer.KodePelanggan,
            NamaPelanggan = CurrentCustomer.NamaPelanggan,
            ActivePendingNotrans = ActivePendingNotrans,
            Items = CartItems.Select(x => new CartDraftItem
            {
                KodeBarang = x.KodeBarang,
                NamaBarang = x.NamaBarang,
                SatuanDasar = x.SatuanDasar,
                SatuanJual = x.SatuanJual,
                JmlKonversi = x.JmlKonversi,
                Qty = x.Qty,
                HargaBeli = x.HargaBeli,
                HargaSatuan = x.HargaSatuan,
                DiskonPersen = x.DiskonPersen,
                DiskonNominal = x.DiskonNominal,
                HargaOverride = x.HargaOverride,
                HasManualDiscount = x.HasManualDiscount
            }).ToList()
        });
    }

    public async Task RestoreCartDraftAsync(CartDraftSnapshot draft)
    {
        if (draft is null || draft.Items.Count == 0)
            return;

        IsBusy = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(draft.KodePelanggan) &&
                !draft.KodePelanggan.Equals("Tunai", StringComparison.OrdinalIgnoreCase))
            {
                await SetCustomerAsync(draft.KodePelanggan);
            }

            CartItems.Clear();
            ActivePendingNotrans = draft.ActivePendingNotrans;
            string? custCode = CurrentCustomer.IsMember ? CurrentCustomer.KodePelanggan : null;

            foreach (var d in draft.Items)
            {
                var row = new CartItemModel
                {
                    No = CartItems.Count + 1,
                    KodeBarang = d.KodeBarang,
                    NamaBarang = d.NamaBarang,
                    SatuanDasar = d.SatuanDasar,
                    SatuanJual = d.SatuanJual,
                    JmlKonversi = Math.Max(1m, d.JmlKonversi),
                    Qty = Math.Max(0.01m, d.Qty),
                    HargaBeli = d.HargaBeli,
                    HargaSatuan = d.HargaSatuan,
                    DiskonPersen = d.DiskonPersen,
                    DiskonNominal = d.DiskonNominal,
                    HargaOverride = d.HargaOverride,
                    HasManualDiscount = d.HasManualDiscount
                };

                var qRes = await _api.QuoteItemAsync(d.KodeBarang, d.Qty, custCode, d.SatuanJual);
                if (qRes.Success && qRes.Data is not null)
                {
                    ApplyQuoteToRow(row, qRes.Data, d.Qty);
                    if (d.HargaOverride.HasValue)
                    {
                        row.HargaOverride = d.HargaOverride;
                        row.HargaSatuan = d.HargaOverride.Value;
                    }
                    if (d.HasManualDiscount)
                    {
                        row.HasManualDiscount = true;
                        row.DiskonPersen = d.DiskonPersen;
                        row.DiskonNominal = d.DiskonNominal;
                    }
                }

                row.RecalcSubtotal();
                if (_session.StoreSettings.AktifMultiSatuan)
                {
                    var unitRes = await _api.GetItemUnitsAsync(d.KodeBarang);
                    if (unitRes.Success && unitRes.Data is not null)
                    {
                        row.AvailableUnits.Clear();
                        foreach (var u in unitRes.Data)
                            row.AvailableUnits.Add(u);
                    }
                }
                if (row.AvailableUnits.Count == 0)
                    row.AvailableUnits.Add(new UnitOption(row.SatuanJual, row.JmlKonversi, row.HargaSatuan));

                CartItems.Add(row);
            }

            SelectedCartItem = CartItems.LastOrDefault();
            await RecalculateTotalsAsync();
            StatusBanner = $"Draft keranjang berhasil dipulihkan ({CartItems.Count} item).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void RecordCompletedSale(SaleCreatedDto sale)
    {
        LastChangeAmountText = $"Rp {sale.Kembalian.ToString("N0", Id)}";
        LastSaleInvoiceMeta = $"Faktur {sale.Notrans}  •  Total Rp {sale.TotalTrans.ToString("N0", Id)}";
        HasRecentChangeCallout = true;
        LastTransactionText = $"Faktur: {sale.Notrans} (Rp {sale.TotalTrans.ToString("N0", Id)})";
        LastChangeText = $"Kembalian: Rp {sale.Kembalian.ToString("N0", Id)}";
    }

    public void ResetTransaction(bool preserveRecentChangeCallout = false)
    {
        foreach (var item in CartItems)
            item.IsActiveRow = false;
        CartItems.Clear();
        SelectedCartItem = null;
        ActivePendingNotrans = null;
        ActiveCartPromo = null;
        CartPromoText = null;
        ActiveSupervisorOverrideToken = null;
        CurrentCustomer = new CustomerStatusModel();
        CustomerBadgeText = "Pelanggan Umum (Tunai)";
        ErrorBanner = null;
        ClearSpotlight();

        if (!preserveRecentChangeCallout)
            HasRecentChangeCallout = false;

        var defCust = _session.StoreSettings.PelangganDefault?.Trim();
        if (!string.IsNullOrWhiteSpace(defCust) && !defCust.Equals("Tunai", StringComparison.OrdinalIgnoreCase))
            _ = SetCustomerAsync(defCust);

        IsCartEmpty = true;
        SubtotalItems = 0m;
        TotalItemDiscount = 0m;
        PpnNominal = 0m;
        HasPpn = _session.StoreSettings.PpnPersen > 0m;
        PpnLabelText = $"PPN ({_session.StoreSettings.PpnPersen:0.##}%)";
        PpnText = "Rp 0";
        GrandTotal = 0m;
        SubtotalText = "Rp 0";
        DiscountText = "Rp 0";
        GrandTotalText = "Rp 0";
        ItemSummaryText = "0 Item  •  0 Qty";
        _recovery.ClearCartDraft(CurrentUserId);
        CartUpdated?.Invoke();
    }

    public async Task<string?> SavePendingTransactionAsync()
    {
        if (CartItems.Count == 0)
        {
            ErrorBanner = "Keranjang masih kosong, tidak ada yang bisa di-pending.";
            return null;
        }

        var payload = new
        {
            notrans = ActivePendingNotrans,
            kodePelanggan = CurrentCustomer.KodePelanggan,
            namaPelanggan = CurrentCustomer.NamaPelanggan,
            caraBayar = "Tunai",
            items = CartItems.Select(x => new
            {
                kodeBarang = x.KodeBarang,
                qty = x.Qty,
                satuanJual = x.SatuanJual,
                hargaJualOverride = x.HargaOverride,
                diskonPersen = x.DiskonPersen,
                diskonNominal = x.DiskonNominal
            }).ToList()
        };

        var res = await _api.SavePendingAsync(payload);
        if (!res.Success || string.IsNullOrWhiteSpace(res.Data))
        {
            ErrorBanner = res.Error ?? "Gagal menyimpan transaksi pending.";
            return null;
        }

        string savedNo = res.Data;
        StatusBanner = $"Transaksi disimpan ke Pending ({savedNo}).";
        ResetTransaction();
        await RefreshPendingCountAsync();
        return savedNo;
    }

    [RelayCommand]
    public async Task SavePendingAsync() => await SavePendingTransactionAsync();

    public async Task<(bool Ok, string? Error)> PrintReceiptAsync(string notrans)
    {
        var recRes = await _api.GetReceiptPayloadAsync(notrans);
        if (!recRes.Success || recRes.Data is null)
            return (false, recRes.Error ?? $"Gagal memuat data struk {notrans}.");

        int cols = _printService is not null
            ? _printService.Config.Receipt.ReceiptColumns
            : _session.Terminal.ReceiptColumns;
        var text = ReceiptFormatter.FormatSalesReceiptText(recRes.Data, cols);

        if (_printService is not null)
        {
            bool printLogo = _printService.Config.UseServerPrintBehavior
                ? (recRes.Data.CetakLogoStruk || _session.StoreSettings.CetakLogoStruk)
                : _printService.Config.LocalPrintLogoOnReceipt;

            byte[]? logoBytes = null;
            if (printLogo)
            {
                if (!_logoFetchAttempted)
                {
                    _logoFetchAttempted = true;
                    var logoRes = await _api.DownloadCompanyLogoAsync();
                    if (logoRes.Success && logoRes.Data is { Length: > 0 })
                        _cachedLogoBytes = logoRes.Data;
                }
                logoBytes = _cachedLogoBytes;
            }

            var res = await _printService.PrintReceiptTextAsync(
                text,
                $"Struk {notrans}",
                openDrawer: false,
                enqueueOnFailure: true,
                logoImageBytes: logoBytes);
            if (!res.Success)
                return (false, res.Queued ? $"Printer offline — struk {notrans} masuk antrean cetak." : (res.Error ?? "Printer struk gagal mencetak."));
            return (true, null);
        }

        var bytes = ReceiptFormatter.BuildEscPosBytes(text, cutPaper: true);
        if (!_hardware.PrintRawEscPos(_session.Terminal.PrinterName, bytes, out var printErr))
            return (false, printErr ?? "Printer struk gagal mencetak.");

        return (true, null);
    }

    public void SendVfdUpdate(string line1, string line2)
    {
        if (_printService is null || !_printService.Config.Vfd.Enabled)
            return;
        _ = Task.Run(async () =>
        {
            try { await _printService.SendVfdMessageAsync(line1, line2); }
            catch { /* abaikan kesalahan non-fatal VFD */ }
        });
    }

    public async Task ToggleTouchModeAsync()
    {
        bool next = !_session.Terminal.TouchMode;
        _session.Terminal.TouchMode = next;
        IsTouchMode = next;
        await _api.SaveTerminalSettingsAsync(_session.Terminal);
        StatusBanner = next
            ? "Mode Layar Sentuh AKTIF (target sentuh diperbesar & numpad layar aktif)."
            : "Mode Layar Sentuh NONAKTIF (mode padat keyboard & barcode scanner).";
    }

    [RelayCommand]
    public void OpenCashDrawer()
    {
        if (_hardware.OpenCashDrawer(_session.Terminal, out var err))
            StatusBanner = "Perintah buka laci kasir berhasil dikirim.";
        else
            ErrorBanner = err ?? "Gagal membuka laci kasir.";
    }

    public void CompleteCleanLogout()
    {
        _recovery.MarkSessionCleanExit();
        Logout();
    }

    public void Logout()
    {
        Dispose();
        _session.Clear();
        _api.SetBearerToken(null);
        _navigation.NavigateToLogin();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        DisplayScaleHelper.ScaleChanged -= OnGlobalScaleChanged;

        _statusDismissCts?.Cancel();
        _statusDismissCts?.Dispose();
        _statusDismissCts = null;

        _qtyQuoteCts?.Cancel();
        _qtyQuoteCts?.Dispose();
        _qtyQuoteCts = null;

        _suggestCts?.Cancel();
        _suggestCts?.Dispose();
        _suggestCts = null;
    }
}
