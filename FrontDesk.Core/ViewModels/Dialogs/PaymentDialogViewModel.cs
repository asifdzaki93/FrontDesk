using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;

namespace FrontDesk.Core.ViewModels.Dialogs;

public sealed class SmartCashOptionVm
{
    public string Label { get; }
    public decimal Amount { get; }
    public string AccessKey { get; }

    public SmartCashOptionVm(string label, decimal amount, string accessKey)
    {
        Label = label;
        Amount = amount;
        AccessKey = accessKey;
    }
}

public sealed class AppliedVoucherVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public string Code { get; }
    public decimal Value { get; }
    public string SummaryLabel => $"{Code} — Rp {Value.ToString("N0", Id)}";

    public AppliedVoucherVm(string code, decimal value)
    {
        Code = code;
        Value = value;
    }
}

public sealed class TenderChipVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public string Label { get; }
    public string AmountText { get; }
    public Action? ClearAction { get; }
    public bool CanClear => ClearAction is not null;

    public TenderChipVm(string label, decimal amount, Action? clearAction)
    {
        Label = label;
        AmountText = $"Rp {amount.ToString("N0", Id)}";
        ClearAction = clearAction;
    }
}

public sealed partial class PaymentDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");

    private readonly IKasirApiClient _api;
    private readonly ISessionState _session;
    private readonly string _storeName;
    private readonly string _cashierDisplay;
    private readonly CustomerStatusModel _customer;
    private readonly IReadOnlyList<CartItemModel> _cartItems;
    private readonly decimal _subtotalItems;
    private readonly CartPromoDto? _activeCartPromo;
    private readonly string? _activePendingNotrans;

    public string DialogTitle { get; }
    public IReadOnlyList<string> JenisKartuOptions { get; } = ["Debet", "Kartu Kredit"];
    public IReadOnlyList<string> JenisCicilanOptions { get; } = ["Per Bulan", "Per Minggu"];
    public IReadOnlyList<BankOption> Banks { get; }

    public ObservableCollection<SmartCashOptionVm> SmartCashOptions { get; } = [];
    public ObservableCollection<AppliedVoucherVm> AppliedVouchers { get; } = [];
    public ObservableCollection<TenderChipVm> TenderLines { get; } = [];

    // Tunai & Faktur
    [ObservableProperty] private double _tunaiDouble;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Range(0.0, 100.0, ErrorMessage = "Diskon faktur harus antara 0% hingga 100%.")]
    private double _diskonPersenDouble;

    [ObservableProperty] private double _potonganDouble;
    [ObservableProperty] private double _biayaLainDouble;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleNumpadButtonText))]
    private bool _isNumpadVisible;
    [ObservableProperty] private bool _isPotonganExpanded;

    // Kartu / EDC
    [ObservableProperty] private string _selectedJenisKartu = "Debet";
    [ObservableProperty] private BankOption? _selectedBank;
    [ObservableProperty] private double _nilaiKartuDouble;
    [ObservableProperty] private double _adminKartuPersenDouble;
    [ObservableProperty] private string _noRefBank = string.Empty;
    [ObservableProperty] private string _noRek = string.Empty;
    [ObservableProperty] private string _namaRek = string.Empty;

    // Voucher
    [ObservableProperty] private string _voucherInput = string.Empty;
    [ObservableProperty] private bool _hasNoVouchers = true;
    [ObservableProperty] private VoucherCheckDto? _conflictVoucher;
    [ObservableProperty] private bool _hasVoucherConflict;
    [ObservableProperty] private string _voucherConflictMessage = string.Empty;
    public string VoucherBannerSubtitle { get; }

    // Poin Member
    public bool CanRedeemPoints { get; }
    public double MaxRedeemablePointsDouble { get; }
    public string PoinBannerTitle { get; }
    public string PoinBannerSubtitle { get; }
    public string UseAllPointsButtonText { get; }
    [ObservableProperty] private double _poinTukarDouble;
    [ObservableProperty] private string _poinPreviewText = "Belum ada poin yang digunakan pada transaksi ini.";

    // Kredit / Cicilan
    public bool HasCreditLimit { get; }
    public bool HasPositiveRemainingCredit { get; }
    public string CreditLimitBannerTitle { get; } = string.Empty;
    public string CreditLimitBannerSubtitle { get; } = string.Empty;

    [ObservableProperty] private bool _isKreditMode;
    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Range(1.0, 60.0, ErrorMessage = "Tenor cicilan harus antara 1 s/d 60.")]
    private double _jmlCicilanDouble = 1;
    [ObservableProperty] private string _selectedJenisCicilan = "Per Bulan";
    [ObservableProperty] private DateTimeOffset _tglJatuhTempo = DateTimeOffset.Now.AddMonths(1);
    [ObservableProperty] private double _biayaAdminKreditPersenDouble;
    [ObservableProperty] private double _biayaAdminKreditDouble;
    [ObservableProperty] private bool _isOverCreditLimit;
    [ObservableProperty] private bool _confirmCreditOverLimit;

    // Summary & Output
    public bool HasAutoPromo { get; }
    public string AutoPromoBadgeText { get; } = string.Empty;
    [ObservableProperty] private string _grandTotalText = "Rp 0";
    [ObservableProperty] private string _paidSummaryText = string.Empty;
    [ObservableProperty] private string _settlementLabelText = "KEMBALIAN TUNAI";
    [ObservableProperty] private string _settlementValueText = "Rp 0";
    [ObservableProperty] private int _settlementState; // 0 = Valid/Success, -1 = Short/Danger, 1 = Kredit/Warning
    [ObservableProperty] private bool _hasNoTenderLines;
    [ObservableProperty] private bool _shouldPrintReceipt = true;
    [ObservableProperty] private bool _shouldOpenDrawer = true;

    public string ToggleNumpadButtonText => IsNumpadVisible ? "Sembunyikan Numpad Sentuh" : "Tampilkan Numpad Sentuh (000)";
    public SaleCreatedDto? CreatedSale { get; private set; }

    public PaymentDialogViewModel(
        IKasirApiClient api,
        ISessionState session,
        string storeName,
        string cashierDisplay,
        CustomerStatusModel customer,
        IReadOnlyList<CartItemModel> cartItems,
        decimal subtotalItems,
        decimal initialGrandTotal,
        CartPromoDto? activeCartPromo,
        string? activePendingNotrans,
        IReadOnlyList<BankOption> banks)
    {
        _api = api;
        _session = session;
        _storeName = storeName;
        _cashierDisplay = cashierDisplay;
        _customer = customer;
        _cartItems = cartItems;
        _subtotalItems = subtotalItems;
        _activeCartPromo = activeCartPromo;
        _activePendingNotrans = activePendingNotrans;
        Banks = banks;

        string custMeta = customer.IsMember
            ? $"{customer.NamaPelanggan} ({customer.KodePelanggan} • {customer.PLevel} • {customer.Poin:N0} Poin)"
            : "Pelanggan Umum (Tunai)";
        DialogTitle = $"Pembayaran — {custMeta}";

        _tunaiDouble = (double)initialGrandTotal;
        _diskonPersenDouble = (double)(activeCartPromo?.PotonganPersen ?? 0m);
        _isNumpadVisible = session.Terminal.TouchMode;
        _isPotonganExpanded = !session.Terminal.TouchMode;

        VoucherBannerSubtitle = session.StoreSettings.MinBeliVoucher > 0m
            ? $"Minimum belanja voucher: {FormatRp(session.StoreSettings.MinBeliVoucher)}"
            : "Dapat menggabungkan beberapa voucher aktif sekaligus.";

        CanRedeemPoints = customer.IsMember && customer.StPoin == 1 && customer.Poin > 0 && !customer.IsExpired;
        MaxRedeemablePointsDouble = Math.Max(0, customer.Poin);
        PoinBannerTitle = CanRedeemPoints ? $"Saldo Poin: {customer.Poin:N0} Poin" : "Penukaran Poin Tidak Tersedia";
        PoinBannerSubtitle = CanRedeemPoints
            ? $"1 Poin = {FormatRp(session.StoreSettings.NilaiPoin)} (Maks. {FormatRp(customer.Poin * session.StoreSettings.NilaiPoin)})"
            : "Pilih member aktif yang memiliki saldo poin dan belum kedaluwarsa.";
        UseAllPointsButtonText = $"Gunakan Semua Poin ({customer.Poin:N0})";

        HasCreditLimit = customer.BatasKredit > 0m;
        HasPositiveRemainingCredit = customer.SisaBatasKredit > 0m;
        if (HasCreditLimit)
        {
            CreditLimitBannerTitle = $"Sisa Batas Kredit: {FormatRp(customer.SisaBatasKredit)}";
            CreditLimitBannerSubtitle = $"Plafon: {FormatRp(customer.BatasKredit)} • Piutang Berjalan: {FormatRp(customer.PiutangBerjalan)}";
        }

        if (activeCartPromo is not null)
        {
            HasAutoPromo = true;
            AutoPromoBadgeText = $"Auto Promo: {activeCartPromo.KodePromo} ({activeCartPromo.PotonganPersen:0.##}%)";
        }

        RebuildSmartCashButtons();
        Recalculate();
    }

    private static string FormatRp(decimal v) => $"Rp {v.ToString("N0", Id)}";

    private static decimal SafeDec(double d) =>
        double.IsNaN(d) || double.IsInfinity(d) ? 0m : Math.Max(0m, Convert.ToDecimal(d));

    private decimal? _liveTunaiOverride;

    partial void OnTunaiDoubleChanged(double value)
    {
        _liveTunaiOverride = null;
        Recalculate();
    }
    partial void OnDiskonPersenDoubleChanged(double value) { RebuildSmartCashButtons(); Recalculate(); }
    partial void OnPotonganDoubleChanged(double value) { RebuildSmartCashButtons(); Recalculate(); }
    partial void OnBiayaLainDoubleChanged(double value) { RebuildSmartCashButtons(); Recalculate(); }
    partial void OnNilaiKartuDoubleChanged(double value) => Recalculate();
    partial void OnAdminKartuPersenDoubleChanged(double value) { RebuildSmartCashButtons(); Recalculate(); }
    partial void OnSelectedJenisKartuChanged(string value) => Recalculate();
    partial void OnPoinTukarDoubleChanged(double value) => Recalculate();
    partial void OnJmlCicilanDoubleChanged(double value) => Recalculate();
    partial void OnBiayaAdminKreditDoubleChanged(double value) => Recalculate();

    partial void OnSelectedBankChanged(BankOption? value)
    {
        if (value is not null)
            AdminKartuPersenDouble = (double)value.BiayaAdmin;
        Recalculate();
    }

    partial void OnBiayaAdminKreditPersenDoubleChanged(double value)
    {
        decimal pct = SafeDec(value);
        if (pct > 0m)
            BiayaAdminKreditDouble = (double)Math.Round(_subtotalItems * (pct / 100m), 2);
        Recalculate();
    }

    partial void OnIsKreditModeChanged(bool value)
    {
        if (value)
            TunaiDouble = 0;
        Recalculate();
    }

    [RelayCommand]
    public void ToggleNumpad() => IsNumpadVisible = !IsNumpadVisible;

    public void ApplySmartCash(decimal amount)
    {
        _liveTunaiOverride = null;
        TunaiDouble = (double)amount;
    }

    /// <summary>
    /// Memperbarui perhitungan Kembalian / Kurang Bayar secara live setiap ketikan angka
    /// tanpa mengganggu posisi kursor pada NumberBox.
    /// </summary>
    public void UpdateLiveTunai(decimal amount)
    {
        _liveTunaiOverride = Math.Max(0m, amount);
        Recalculate();
    }

    [RelayCommand]
    public void FillRemainingToCard()
    {
        decimal curTotal = ComputeCurrentGrandTotal();
        decimal nonCash = AppliedVouchers.Sum(x => x.Value) + (SafeDec(PoinTukarDouble) * _session.StoreSettings.NilaiPoin);
        decimal curTunai = SafeDec(TunaiDouble);
        if (curTunai >= Math.Max(0m, curTotal - nonCash))
            TunaiDouble = 0;
        decimal rem = Math.Max(0m, curTotal - nonCash - SafeDec(TunaiDouble));
        NilaiKartuDouble = (double)rem;
    }

    [RelayCommand]
    public void UseMaxPoints()
    {
        if (!CanRedeemPoints) return;
        decimal unit = Math.Max(1m, _session.StoreSettings.NilaiPoin);
        int maxNeeded = (int)Math.Min(_customer.Poin, Math.Floor(ComputeCurrentGrandTotal() / unit));
        PoinTukarDouble = Math.Max(0, maxNeeded);
    }

    private void RebuildSmartCashButtons()
    {
        SmartCashOptions.Clear();
        decimal gt = ComputeCurrentGrandTotal();
        var amounts = PosCalculator.ComputeSmartCashAmounts(gt);
        for (int i = 0; i < amounts.Count; i++)
        {
            decimal amt = amounts[i];
            string label = i == 0 && amt == gt ? "Uang Pas" : amt.ToString("N0", Id);
            SmartCashOptions.Add(new SmartCashOptionVm(label, amt, (i + 1).ToString(CultureInfo.InvariantCulture)));
        }
    }

    public decimal ComputeCurrentGrandTotal()
    {
        decimal nilaiKartu = SafeDec(NilaiKartuDouble);
        decimal adminKartuPersen = SafeDec(AdminKartuPersenDouble);
        decimal adminKartuNilai = Math.Round(nilaiKartu * (adminKartuPersen / 100m), 2);
        return PosCalculator.ComputeGrandTotal(
            _subtotalItems,
            SafeDec(DiskonPersenDouble),
            SafeDec(PotonganDouble),
            SafeDec(BiayaLainDouble),
            adminKartuNilai,
            IsKreditMode ? SafeDec(BiayaAdminKreditDouble) : 0m,
            _session.StoreSettings.Pembulatan);
    }

    public void Recalculate()
    {
        decimal grandTotal = ComputeCurrentGrandTotal();
        decimal tunai = _liveTunaiOverride ?? SafeDec(TunaiDouble);
        decimal vcr = AppliedVouchers.Sum(x => x.Value);
        decimal kartu = SafeDec(NilaiKartuDouble);
        decimal poinPts = SafeDec(PoinTukarDouble);
        decimal poinNil = poinPts * _session.StoreSettings.NilaiPoin;

        var res = PosCalculator.ComputeSettlement(grandTotal, IsKreditMode, tunai, vcr, kartu, poinNil);
        GrandTotalText = FormatRp(res.GrandTotal);
        PaidSummaryText = $"Subtotal {FormatRp(_subtotalItems)}  •  Terbayar {FormatRp(res.TotalNonKreditPaid)}";
        PoinPreviewText = poinPts > 0
            ? $"Potongan Poin: {FormatRp(poinNil)} • Sisa Poin: {Math.Max(0, _customer.Poin - (int)poinPts):N0}"
            : "Belum ada poin yang digunakan pada transaksi ini.";

        if (IsKreditMode)
        {
            SettlementLabelText = "SISA TAGIHAN KREDIT / PIUTANG";
            SettlementValueText = FormatRp(res.TotalKredit);
            SettlementState = 1;
            IsOverCreditLimit = _customer.BatasKredit > 0m && res.TotalKredit > _customer.SisaBatasKredit;
        }
        else
        {
            IsOverCreditLimit = false;
            SettlementLabelText = res.IsValid ? "KEMBALIAN TUNAI" : "KURANG BAYAR";
            decimal diff = res.IsValid ? res.Kembalian : Math.Max(0m, res.GrandTotal - res.TotalNonKreditPaid);
            SettlementValueText = FormatRp(diff);
            SettlementState = res.IsValid ? 0 : -1;
        }

        HasNoVouchers = AppliedVouchers.Count == 0;
        RebuildTenderLines(tunai, kartu, poinPts, poinNil, res.TotalKredit);
    }

    private void RebuildTenderLines(decimal tunai, decimal kartu, decimal poinPts, decimal poinNil, decimal sisaKredit)
    {
        TenderLines.Clear();
        if (tunai > 0m)
            TenderLines.Add(new TenderChipVm("Tunai", tunai, () => TunaiDouble = 0));
        if (kartu > 0m)
            TenderLines.Add(new TenderChipVm(SelectedJenisKartu ?? "Kartu", kartu, () => NilaiKartuDouble = 0));
        foreach (var v in AppliedVouchers.ToList())
            TenderLines.Add(new TenderChipVm($"Voucher {v.Code}", v.Value, () => RemoveVoucher(v)));
        if (poinNil > 0m)
            TenderLines.Add(new TenderChipVm($"Poin ({poinPts:0})", poinNil, () => PoinTukarDouble = 0));
        if (IsKreditMode)
            TenderLines.Add(new TenderChipVm($"Kredit ({Math.Max(1, (int)SafeDec(JmlCicilanDouble))}x)", sisaKredit, null));

        HasNoTenderLines = TenderLines.Count == 0;
    }

    public async Task<IReadOnlyList<VoucherListRow>> FetchActiveVouchersAsync()
    {
        var vr = await _api.GetVouchersAsync(DialogToken);
        return vr.Success && vr.Data is not null
            ? vr.Data.Where(v => v.Status == 1).ToList()
            : [];
    }

    [RelayCommand]
    public async Task AddVoucherAsync()
    {
        var code = VoucherInput?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(code)) return;
        if (AppliedVouchers.Any(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase))) return;

        ErrorMessage = null;
        var res = await _api.ValidateVoucherAsync(code, DialogToken);
        if (!res.Success || res.Data is null || !res.Data.Valid)
        {
            ErrorMessage = res.Error ?? $"Voucher '{code}' tidak valid.";
            return;
        }

        decimal minBeli = _session.StoreSettings.MinBeliVoucher;
        decimal curTotal = ComputeCurrentGrandTotal();
        if (minBeli > 0m && curTotal < minBeli)
        {
            ErrorMessage = $"Belanja ({FormatRp(curTotal)}) kurang dari minimum voucher ({FormatRp(minBeli)}).";
            return;
        }

        if (SafeDec(DiskonPersenDouble) > 0m || SafeDec(PotonganDouble) > 0m)
        {
            ConflictVoucher = res.Data;
            VoucherConflictMessage = $"Pembayaran memakai voucher '{res.Data.KodeVoucher}' tidak mendapat diskon faktur. Hapus diskon & hitung ulang?";
            HasVoucherConflict = true;
            return;
        }

        AppliedVouchers.Add(new AppliedVoucherVm(res.Data.KodeVoucher, res.Data.Nilai));
        VoucherInput = string.Empty;
        Recalculate();
    }

    [RelayCommand]
    public void ConfirmClearDiscountAndApplyVoucher()
    {
        if (ConflictVoucher is not { } v) return;
        DiskonPersenDouble = 0;
        PotonganDouble = 0;
        HasVoucherConflict = false;
        ConflictVoucher = null;
        AppliedVouchers.Add(new AppliedVoucherVm(v.KodeVoucher, v.Nilai));
        VoucherInput = string.Empty;
        RebuildSmartCashButtons();
        Recalculate();
    }

    [RelayCommand]
    public void CancelVoucherConflict()
    {
        HasVoucherConflict = false;
        ConflictVoucher = null;
    }

    public void RemoveVoucher(AppliedVoucherVm voucher)
    {
        AppliedVouchers.Remove(voucher);
        Recalculate();
    }

    public string BuildPreviewReceiptText()
    {
        decimal grandTotal = ComputeCurrentGrandTotal();
        decimal tunai = SafeDec(TunaiDouble);
        decimal vcr = AppliedVouchers.Sum(x => x.Value);
        decimal kartu = SafeDec(NilaiKartuDouble);
        decimal poinNil = SafeDec(PoinTukarDouble) * _session.StoreSettings.NilaiPoin;
        decimal adminKartuNilai = Math.Round(kartu * (SafeDec(AdminKartuPersenDouble) / 100m), 2);
        decimal biayaAdminKredit = IsKreditMode ? SafeDec(BiayaAdminKreditDouble) : 0m;
        var settle = PosCalculator.ComputeSettlement(grandTotal, IsKreditMode, tunai, vcr, kartu, poinNil);

        var draft = new ReceiptData
        {
            StoreName = _storeName,
            StoreAddress = _session.StoreSettings.Alamat,
            StorePhone = _session.StoreSettings.Telp,
            Notrans = "(PREVIEW)",
            Tanggal = DateTime.Now.ToString("dd/MM/yyyy HH:mm"),
            Kasir = _cashierDisplay,
            Member = _customer.NamaPelanggan,
            Items = _cartItems.Select(x => new ReceiptLineItem(x.NamaBarang, x.Qty, x.SatuanJual, x.HargaSatuan, x.DiskonNominal, x.Subtotal)).ToList(),
            Subtotal = _subtotalItems,
            Diskon = Math.Round(_subtotalItems * (SafeDec(DiskonPersenDouble) / 100m), 2),
            Potongan = SafeDec(PotonganDouble),
            BiayaLain = SafeDec(BiayaLainDouble) + biayaAdminKredit,
            AdminKartuNilai = adminKartuNilai,
            GrandTotal = settle.GrandTotal,
            Dibayar = tunai,
            NilaiVoucher = vcr,
            NilaiPoin = poinNil,
            NilaiKartu = kartu,
            JenisKartu = kartu > 0m ? (SelectedJenisKartu ?? "Kartu") : string.Empty,
            NoRefBank = NoRefBank?.Trim() ?? string.Empty,
            TotalKredit = settle.TotalKredit,
            TglJatuhTempo = IsKreditMode ? TglJatuhTempo.ToString("dd/MM/yyyy") : string.Empty,
            Kembalian = settle.Kembalian,
            TotalPoinMember = _customer.Poin
        };
        return ReceiptFormatter.FormatSalesReceiptText(draft, _session.Terminal.ReceiptColumns);
    }

    public Task<bool> ProcessSaleAsync() => ExecuteGuardedAsync(async ct =>
    {
        if (!ValidateForm())
            return false;

        decimal grandTotal = ComputeCurrentGrandTotal();
        decimal tunai = _liveTunaiOverride ?? SafeDec(TunaiDouble);
        if (_liveTunaiOverride.HasValue)
            TunaiDouble = (double)_liveTunaiOverride.Value;
        decimal vcrTotal = AppliedVouchers.Sum(x => x.Value);
        decimal kartu = SafeDec(NilaiKartuDouble);
        int poinTukar = (int)SafeDec(PoinTukarDouble);
        decimal poinNil = poinTukar * _session.StoreSettings.NilaiPoin;

        var settle = PosCalculator.ComputeSettlement(grandTotal, IsKreditMode, tunai, vcrTotal, kartu, poinNil);
        if (!IsKreditMode && !settle.IsValid)
        {
            ErrorMessage = "Nominal pembayaran masih kurang dari Grand Total.";
            return false;
        }

        decimal minBeliVcr = _session.StoreSettings.MinBeliVoucher;
        if (AppliedVouchers.Count > 0 && minBeliVcr > 0m && grandTotal < minBeliVcr)
        {
            ErrorMessage = $"Grand Total ({FormatRp(grandTotal)}) di bawah minimum belanja voucher ({FormatRp(minBeliVcr)}).";
            return false;
        }

        bool overCreditLimit = IsKreditMode && _customer.BatasKredit > 0m && settle.TotalKredit > _customer.SisaBatasKredit;
        if (overCreditLimit && !ConfirmCreditOverLimit)
        {
            ErrorMessage = $"Kredit ({FormatRp(settle.TotalKredit)}) melebihi sisa batas kredit ({FormatRp(_customer.SisaBatasKredit)}). Centang persetujuan di tab Kredit.";
            return false;
        }

        decimal adminKartuPersen = SafeDec(AdminKartuPersenDouble);
        decimal adminKartuNilai = Math.Round(kartu * (adminKartuPersen / 100m), 2);

        var payload = new
        {
            kodePelanggan = _customer.KodePelanggan,
            namaPelanggan = _customer.NamaPelanggan,
            caraBayar = IsKreditMode ? "Kredit" : "Tunai",
            kodeGudang = _session.StoreSettings.GudangPenjualan,
            potongan = SafeDec(PotonganDouble),
            diskonPersen = SafeDec(DiskonPersenDouble),
            biayaLain = SafeDec(BiayaLainDouble),
            dibayar = tunai,
            kodeVoucher = AppliedVouchers.FirstOrDefault()?.Code,
            kodeVouchers = AppliedVouchers.Select(x => x.Code).ToList(),
            nilaiVoucher = vcrTotal,
            jenisKartu = kartu > 0m ? SelectedJenisKartu : null,
            kodeBank = kartu > 0m ? SelectedBank?.KodeBank : null,
            noRefBank = kartu > 0m ? NoRefBank?.Trim() : null,
            nilaiKartu = kartu,
            adminKartuPersen = adminKartuPersen,
            adminKartuNilai = adminKartuNilai,
            poinTukar = poinTukar,
            nilaiPoin = poinNil,
            jmlCicilan = IsKreditMode ? Math.Max(1, (int)SafeDec(JmlCicilanDouble)) : 0,
            jenisCicilan = IsKreditMode ? SelectedJenisCicilan : null,
            biayaAdminPersen = IsKreditMode ? SafeDec(BiayaAdminKreditPersenDouble) : 0m,
            biayaAdmin = IsKreditMode ? SafeDec(BiayaAdminKreditDouble) : 0m,
            noRek = NoRek?.Trim(),
            namaRek = NamaRek?.Trim(),
            tglJatuhTempo = IsKreditMode ? TglJatuhTempo.DateTime : (DateTime?)null,
            pendingNotrans = _activePendingNotrans,
            kodeSetoran = _session.ActiveShift?.Notrans,
            blockBelowCost = _session.Terminal.HargaLbhRendah,
            allowExceedCreditLimit = !overCreditLimit || ConfirmCreditOverLimit,
            items = _cartItems.Select(x => new
            {
                kodeBarang = x.KodeBarang,
                qty = x.Qty,
                satuanJual = x.SatuanJual,
                hargaJualOverride = x.HargaOverride,
                diskonPersen = x.DiskonPersen,
                diskonNominal = x.DiskonNominal
            }).ToList()
        };

        var res = await _api.CreateSaleAsync(payload, ct);
        if (!res.Success || res.Data is null)
        {
            ErrorMessage = res.Error ?? "Gagal menyimpan transaksi penjualan.";
            return false;
        }

        CreatedSale = res.Data;
        return true;
    });
}

