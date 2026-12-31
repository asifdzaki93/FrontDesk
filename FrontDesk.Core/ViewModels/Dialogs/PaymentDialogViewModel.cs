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
    private CustomerStatusModel _customer;
    private readonly IReadOnlyList<CartItemModel> _cartItems;
    private readonly decimal _subtotalItems;
    private readonly CartPromoDto? _activeCartPromo;
    private readonly string? _activePendingNotrans;

    public CustomerStatusModel CurrentCustomer => _customer;
    public bool CustomerChangedInDialog { get; private set; }

    [ObservableProperty] private string _dialogTitle = string.Empty;
    public IReadOnlyList<string> JenisKartuOptions { get; } = ["Debet", "Kartu Kredit"];
    public IReadOnlyList<string> JenisCicilanOptions { get; } = ["Per Bulan", "Per Minggu"];
    public IReadOnlyList<BankOption> Banks { get; }

    public ObservableCollection<SmartCashOptionVm> SmartCashOptions { get; } = [];
    public ObservableCollection<AppliedVoucherVm> AppliedVouchers { get; } = [];
    public ObservableCollection<TenderChipVm> TenderLines { get; } = [];
    public ObservableCollection<CustomerStatusModel> MemberSearchResults { get; } = [];

    // Tunai & Faktur
    [ObservableProperty] private double _tunaiDouble;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Range(0.0, 100.0, ErrorMessage = "Diskon faktur harus antara 0% hingga 100%.")]
    private double _diskonPersenDouble;

    [ObservableProperty] private double _potonganDouble;
    [ObservableProperty] private double _biayaLainDouble;
    [ObservableProperty] private bool _isNumpadVisible;
    [ObservableProperty] private bool _isPotonganExpanded;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditInvoiceDiscount))]
    [NotifyPropertyChangedFor(nameof(ShowDiscountUnlockButton))]
    private bool _hasDiscountOverride;
    [ObservableProperty] private string _discountSupUsrId = "admin";
    [ObservableProperty] private string _discountSupPassword = string.Empty;
    [ObservableProperty] private string? _discountUnlockMessage;

    // Below-cost / Supervisor override state
    [ObservableProperty] private string? _supervisorOverrideToken;
    [ObservableProperty] private bool _hasBelowCostViolation;
    [ObservableProperty] private bool _needsBelowCostSupervisorPin;
    [ObservableProperty] private bool _needsBelowCostAdminConfirm;
    [ObservableProperty] private bool _confirmBelowCostAdmin;
    [ObservableProperty] private string _belowCostAlertText = string.Empty;
    [ObservableProperty] private string _supAuthUsrId = "admin";
    [ObservableProperty] private string _supAuthPassword = string.Empty;

    public bool CanEditInvoiceDiscount =>
        _session.CurrentUser?.IsAdminOrSupervisor == true
        || _session.StoreSettings.IjinUserUpdateDiskon
        || HasDiscountOverride;
    public bool ShowDiscountUnlockButton => !CanEditInvoiceDiscount;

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
    [ObservableProperty] private bool _canRedeemPoints;
    [ObservableProperty] private double _maxRedeemablePointsDouble;
    [ObservableProperty] private string _poinBannerTitle = string.Empty;
    [ObservableProperty] private string _poinBannerSubtitle = string.Empty;
    [ObservableProperty] private string _useAllPointsButtonText = "Gunakan Semua Poin (0)";
    [ObservableProperty] private double _poinTukarDouble;
    [ObservableProperty] private string _poinPreviewText = "Belum ada poin yang digunakan pada transaksi ini.";

    // Kredit / Cicilan + Inline Member Picker
    [ObservableProperty] private bool _canUseCredit;
    [ObservableProperty] private bool _needsMemberForCredit;
    [ObservableProperty] private bool _isMemberExpiredForCredit;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInlineMemberPicker))]
    private bool _isChangingCreditMember;
    [ObservableProperty] private string _creditMemberSummaryText = string.Empty;
    [ObservableProperty] private string _creditBlockedBannerTitle = "Kredit Khusus Member Terdaftar";
    [ObservableProperty] private string _creditBlockedBannerSubtitle = "Pelanggan Umum tidak dapat transaksi kredit. Cari atau scan kartu member di bawah terlebih dahulu.";
    [ObservableProperty] private string _memberSearchQuery = string.Empty;
    [ObservableProperty] private bool _isSearchingMembers;
    [ObservableProperty] private bool _hasMemberSearchResults;
    [ObservableProperty] private string _memberSearchEmptyHint = "Ketik kode, nama, atau No. HP member lalu tekan Enter.";

    public bool ShowInlineMemberPicker => !CanUseCredit || IsChangingCreditMember;

    [ObservableProperty] private bool _hasCreditLimit;
    [ObservableProperty] private bool _hasPositiveRemainingCredit;
    [ObservableProperty] private string _creditLimitBannerTitle = string.Empty;
    [ObservableProperty] private string _creditLimitBannerSubtitle = string.Empty;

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
    public bool HasPpn => _session.StoreSettings.PpnPersen > 0m;
    [ObservableProperty] private string _ppnSummaryText = string.Empty;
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
        IReadOnlyList<BankOption> banks,
        string? supervisorOverrideToken = null)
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
        _supervisorOverrideToken = supervisorOverrideToken;

        _tunaiDouble = (double)initialGrandTotal;
        _diskonPersenDouble = (double)(activeCartPromo?.PotonganPersen ?? 0m);
        _isNumpadVisible = session.Terminal.TouchMode;
        _isPotonganExpanded = !session.Terminal.TouchMode;

        VoucherBannerSubtitle = session.StoreSettings.MinBeliVoucher > 0m
            ? $"Minimum belanja barang voucher: {FormatRp(session.StoreSettings.MinBeliVoucher)}"
            : "Dapat menggabungkan beberapa voucher aktif sekaligus.";

        bool useServerPrint = session.Terminal.UseServerPrintBehavior;
        _shouldPrintReceipt = session.Terminal.ReceiptEnabled
            && (useServerPrint ? (session.StoreSettings.AutoCetakStruk || session.StoreSettings.KonfirmasiCetak) : session.Terminal.LocalAutoPrint);
        _shouldOpenDrawer = session.Terminal.DrawerEnabled && session.Terminal.DrawerAutoOpenOnCash;

        ApplyCustomerState(customer);

        if (activeCartPromo is not null)
        {
            HasAutoPromo = true;
            AutoPromoBadgeText = $"Auto Promo: {activeCartPromo.KodePromo} ({activeCartPromo.PotonganPersen:0.##}%)";
        }

        RebuildSmartCashButtons();
        Recalculate();
    }

    private void ApplyCustomerState(CustomerStatusModel customer)
    {
        _customer = customer;
        string custMeta = customer.IsMember
            ? $"{customer.NamaPelanggan} ({customer.KodePelanggan} • {customer.PLevel} • {customer.Poin:N0} Poin)"
            : "Pelanggan Umum (Tunai)";
        DialogTitle = $"Pembayaran — {custMeta}";

        CanRedeemPoints = customer.IsMember && customer.StPoin == 1 && customer.Poin > 0 && !customer.IsExpired;
        MaxRedeemablePointsDouble = Math.Max(0, customer.Poin);
        PoinBannerTitle = CanRedeemPoints ? $"Saldo Poin: {customer.Poin:N0} Poin" : "Penukaran Poin Tidak Tersedia";
        PoinBannerSubtitle = CanRedeemPoints
            ? $"1 Poin = {FormatRp(_session.StoreSettings.NilaiPoin)} (Maks. {FormatRp(customer.Poin * _session.StoreSettings.NilaiPoin)})"
            : "Pilih member aktif yang memiliki saldo poin dan belum kedaluwarsa.";
        UseAllPointsButtonText = $"Gunakan Semua Poin ({customer.Poin:N0})";
        if (!CanRedeemPoints && PoinTukarDouble > 0)
            PoinTukarDouble = 0;

        CanUseCredit = customer.IsMember && !customer.IsExpired;
        NeedsMemberForCredit = !customer.IsMember;
        IsMemberExpiredForCredit = customer.IsMember && customer.IsExpired;
        CreditMemberSummaryText = customer.IsMember
            ? $"{customer.NamaPelanggan} ({customer.KodePelanggan}{(string.IsNullOrWhiteSpace(customer.PLevel) ? "" : $" • {customer.PLevel}")})"
            : "Pelanggan Umum (Tunai)";

        if (IsMemberExpiredForCredit)
        {
            CreditBlockedBannerTitle = $"Member Kedaluwarsa ({customer.Expired ?? "-"})";
            CreditBlockedBannerSubtitle = $"{customer.NamaPelanggan} tidak dapat transaksi kredit karena keanggotaan sudah habis. Pilih member aktif lain.";
        }
        else
        {
            CreditBlockedBannerTitle = "Kredit Khusus Member Terdaftar";
            CreditBlockedBannerSubtitle = "Pelanggan Umum tidak dapat transaksi kredit. Cari atau scan kartu member di bawah terlebih dahulu.";
        }

        HasCreditLimit = CanUseCredit && customer.BatasKredit > 0m;
        HasPositiveRemainingCredit = customer.SisaBatasKredit > 0m;
        if (HasCreditLimit)
        {
            CreditLimitBannerTitle = $"Sisa Batas Kredit: {FormatRp(customer.SisaBatasKredit)}";
            CreditLimitBannerSubtitle = $"Plafon: {FormatRp(customer.BatasKredit)} • Piutang Berjalan: {FormatRp(customer.PiutangBerjalan)}";
        }
        else
        {
            CreditLimitBannerTitle = string.Empty;
            CreditLimitBannerSubtitle = string.Empty;
        }

        if (!CanUseCredit && IsKreditMode)
            IsKreditMode = false;

        OnPropertyChanged(nameof(ShowInlineMemberPicker));
    }

    [RelayCommand]
    public void ToggleChangeCreditMember()
    {
        IsChangingCreditMember = !IsChangingCreditMember;
    }

    [RelayCommand]
    public async Task SearchCreditMembersAsync()
    {
        IsSearchingMembers = true;
        ErrorMessage = null;
        try
        {
            var q = MemberSearchQuery?.Trim() ?? string.Empty;
            var res = await _api.SearchCustomersAsync(q, DialogToken);
            MemberSearchResults.Clear();
            if (!res.Success || res.Data is null)
            {
                MemberSearchEmptyHint = res.Error ?? "Gagal mencari daftar member.";
                HasMemberSearchResults = false;
                return;
            }

            var members = res.Data.Where(c => c.IsMember).Take(12).ToList();
            foreach (var m in members)
                MemberSearchResults.Add(m);

            HasMemberSearchResults = MemberSearchResults.Count > 0;
            MemberSearchEmptyHint = HasMemberSearchResults
                ? string.Empty
                : "Member tidak ditemukan. Coba kata kunci kode, nama, atau No. HP lain.";

            // Jika scan kartu / ketik kode persis 1 hasil, langsung pilih otomatis
            if (members.Count == 1 && !string.IsNullOrEmpty(q) &&
                members[0].KodePelanggan.Equals(q, StringComparison.OrdinalIgnoreCase))
            {
                await SelectCreditMemberAsync(members[0].KodePelanggan);
            }
        }
        finally
        {
            IsSearchingMembers = false;
        }
    }

    public async Task SelectCreditMemberAsync(string kodePelanggan)
    {
        if (string.IsNullOrWhiteSpace(kodePelanggan)) return;
        IsSearchingMembers = true;
        ErrorMessage = null;
        try
        {
            var st = await _api.GetCustomerStatusAsync(kodePelanggan.Trim(), DialogToken);
            if (!st.Success || st.Data is null || !st.Data.IsMember)
            {
                ErrorMessage = st.Error ?? $"Data member '{kodePelanggan}' tidak ditemukan.";
                return;
            }

            var fresh = st.Data;
            if (fresh.IsExpired)
            {
                ApplyCustomerState(fresh);
                CustomerChangedInDialog = true;
                ErrorMessage = $"Member '{fresh.NamaPelanggan}' telah kedaluwarsa ({fresh.Expired ?? "-"}) dan tidak dapat transaksi kredit.";
                Recalculate();
                return;
            }

            ApplyCustomerState(fresh);
            CustomerChangedInDialog = true;
            IsChangingCreditMember = false;
            MemberSearchResults.Clear();
            HasMemberSearchResults = false;
            MemberSearchQuery = string.Empty;
            IsKreditMode = true;
            Recalculate();
        }
        finally
        {
            IsSearchingMembers = false;
        }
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
        if (value && !CanUseCredit)
        {
            ErrorMessage = IsMemberExpiredForCredit
                ? $"Member '{_customer.NamaPelanggan}' telah kedaluwarsa dan tidak dapat transaksi kredit."
                : "Pembayaran kredit hanya berlaku untuk member terdaftar. Pilih member terlebih dahulu.";
            IsKreditMode = false;
            return;
        }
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

    public TotalsBreakdownResult ComputeCurrentBreakdown()
    {
        decimal nilaiKartu = SafeDec(NilaiKartuDouble);
        decimal adminKartuPersen = SafeDec(AdminKartuPersenDouble);
        decimal adminKartuNilai = Math.Round(nilaiKartu * (adminKartuPersen / 100m), 2);
        return PosCalculator.ComputeTotalsBreakdown(
            _subtotalItems,
            SafeDec(DiskonPersenDouble),
            SafeDec(PotonganDouble),
            _session.StoreSettings.PpnPersen,
            SafeDec(BiayaLainDouble),
            adminKartuNilai,
            IsKreditMode ? SafeDec(BiayaAdminKreditDouble) : 0m,
            _session.StoreSettings.Pembulatan,
            _session.StoreSettings.ModePembulatan);
    }

    public decimal ComputeCurrentGrandTotal() => ComputeCurrentBreakdown().GrandTotal;

    private IReadOnlyList<string> EvaluateBelowCostViolations()
    {
        if (!_session.StoreSettings.BlockBelowCost)
            return [];
        return PosCalculator.EvaluateBelowCostLines(
            _cartItems.Select(x => (x.NamaBarang, x.HargaBeli, x.Qty * Math.Max(1m, x.JmlKonversi), x.Subtotal)),
            SafeDec(DiskonPersenDouble),
            SafeDec(PotonganDouble),
            AppliedVouchers.Sum(x => x.Value));
    }

    [RelayCommand]
    public async Task UnlockInvoiceDiscountAsync()
    {
        ErrorMessage = null;
        DiscountUnlockMessage = null;
        if (string.IsNullOrWhiteSpace(DiscountSupUsrId) || string.IsNullOrWhiteSpace(DiscountSupPassword))
        {
            DiscountUnlockMessage = "ID dan password Supervisor wajib diisi.";
            return;
        }
        IsBusy = true;
        try
        {
            var res = await _api.VerifySupervisorDetailAsync(DiscountSupUsrId.Trim(), DiscountSupPassword, DialogToken);
            if (!res.Success || res.Data is null)
            {
                DiscountUnlockMessage = res.Error ?? "Verifikasi Supervisor gagal.";
                return;
            }
            SupervisorOverrideToken = res.Data.OverrideToken;
            HasDiscountOverride = true;
            DiscountSupPassword = string.Empty;
            DiscountUnlockMessage = $"Diskon dibuka oleh {res.Data.SupervisorName}.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task VerifyBelowCostSupervisorAsync()
    {
        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(SupAuthUsrId) || string.IsNullOrWhiteSpace(SupAuthPassword))
        {
            ErrorMessage = "ID dan password Supervisor wajib diisi.";
            return;
        }
        IsBusy = true;
        try
        {
            var res = await _api.VerifySupervisorDetailAsync(SupAuthUsrId.Trim(), SupAuthPassword, DialogToken);
            if (!res.Success || res.Data is null)
            {
                ErrorMessage = res.Error ?? "Verifikasi Supervisor gagal.";
                return;
            }
            SupervisorOverrideToken = res.Data.OverrideToken;
            SupAuthPassword = string.Empty;
            Recalculate();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Recalculate()
    {
        var bd = ComputeCurrentBreakdown();
        decimal grandTotal = bd.GrandTotal;
        decimal tunai = _liveTunaiOverride ?? SafeDec(TunaiDouble);
        decimal vcr = AppliedVouchers.Sum(x => x.Value);
        decimal kartu = SafeDec(NilaiKartuDouble);
        decimal poinPts = SafeDec(PoinTukarDouble);
        decimal poinNil = poinPts * _session.StoreSettings.NilaiPoin;

        var res = PosCalculator.ComputeSettlement(grandTotal, IsKreditMode, tunai, vcr, kartu, poinNil);
        GrandTotalText = FormatRp(res.GrandTotal);
        PaidSummaryText = $"Subtotal {FormatRp(_subtotalItems)}  •  Terbayar {FormatRp(res.TotalNonKreditPaid)}";
        PpnSummaryText = bd.PpnNominal > 0m
            ? $"DPP {FormatRp(bd.DppNet)} + PPN {_session.StoreSettings.PpnPersen:0.##}% ({FormatRp(bd.PpnNominal)})"
            : string.Empty;
        PoinPreviewText = poinPts > 0
            ? $"Potongan Poin: {FormatRp(poinNil)} • Sisa Poin: {Math.Max(0, _customer.Poin - (int)poinPts):N0}"
            : "Belum ada poin yang digunakan pada transaksi ini.";

        var violations = EvaluateBelowCostViolations();
        HasBelowCostViolation = violations.Count > 0;
        if (HasBelowCostViolation)
        {
            BelowCostAlertText = $"Harga neto di bawah modal: {string.Join("; ", violations.Take(2))}";
            bool isPriv = _session.CurrentUser?.IsAdminOrSupervisor == true;
            NeedsBelowCostAdminConfirm = isPriv;
            NeedsBelowCostSupervisorPin = !isPriv && string.IsNullOrWhiteSpace(SupervisorOverrideToken);
        }
        else
        {
            BelowCostAlertText = string.Empty;
            NeedsBelowCostAdminConfirm = false;
            NeedsBelowCostSupervisorPin = false;
        }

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
        decimal eligibleSubtotal = _cartItems.Where(x => x.DptVoucher == 1).Sum(x => x.Subtotal);
        if (eligibleSubtotal <= 0m)
        {
            ErrorMessage = "Tidak ada barang bertanda Terima Voucher (DPT_VOUCHER = 1) di keranjang.";
            return;
        }
        if (minBeli > 0m && eligibleSubtotal < minBeli)
        {
            ErrorMessage = $"Subtotal item yang menerima voucher ({FormatRp(eligibleSubtotal)}) kurang dari minimum voucher ({FormatRp(minBeli)}).";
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
        var bd = ComputeCurrentBreakdown();
        decimal grandTotal = bd.GrandTotal;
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
            Header1 = _session.StoreSettings.HeaderStruk1,
            Header2 = _session.StoreSettings.HeaderStruk2,
            Header3 = _session.StoreSettings.HeaderStruk3,
            Footer1 = _session.StoreSettings.FooterStruk1,
            Footer2 = _session.StoreSettings.FooterStruk2,
            Footer3 = _session.StoreSettings.FooterStruk3,
            Notrans = "(PREVIEW)",
            Tanggal = DateTime.Now.ToString("dd/MM/yyyy HH:mm"),
            Kasir = _cashierDisplay,
            Member = _customer.NamaPelanggan,
            Items = _cartItems.Select(x => new ReceiptLineItem(x.NamaBarang, x.Qty, x.SatuanJual, x.HargaSatuan, x.DiskonNominal, x.Subtotal)).ToList(),
            Subtotal = _subtotalItems,
            Diskon = bd.DiskonFaktur,
            Potongan = bd.Potongan,
            PpnPersen = _session.StoreSettings.PpnPersen,
            PpnNominal = bd.PpnNominal,
            PembulatanNominal = bd.RoundingAdjustment,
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
        decimal eligibleVcrSubtotal = _cartItems.Where(x => x.DptVoucher == 1).Sum(x => x.Subtotal);
        if (AppliedVouchers.Count > 0)
        {
            if (eligibleVcrSubtotal <= 0m)
            {
                ErrorMessage = "Voucher tidak dapat digunakan: tidak ada barang bertanda Terima Voucher (DPT_VOUCHER = 1).";
                return false;
            }
            if (minBeliVcr > 0m && eligibleVcrSubtotal < minBeliVcr)
            {
                ErrorMessage = $"Subtotal item penerima voucher ({FormatRp(eligibleVcrSubtotal)}) di bawah minimum voucher ({FormatRp(minBeliVcr)}).";
                return false;
            }
        }

        if (IsKreditMode && !CanUseCredit)
        {
            ErrorMessage = IsMemberExpiredForCredit
                ? $"Member '{_customer.NamaPelanggan}' telah kedaluwarsa dan tidak dapat melakukan transaksi kredit."
                : "Pembayaran kredit hanya berlaku untuk pelanggan member terdaftar. Pilih member terlebih dahulu di tab Kredit.";
            return false;
        }

        bool overCreditLimit = IsKreditMode && _customer.BatasKredit > 0m && settle.TotalKredit > _customer.SisaBatasKredit;
        if (overCreditLimit && !ConfirmCreditOverLimit)
        {
            ErrorMessage = $"Kredit ({FormatRp(settle.TotalKredit)}) melebihi sisa batas kredit ({FormatRp(_customer.SisaBatasKredit)}). Centang persetujuan di tab Kredit.";
            return false;
        }

        var belowCostViolations = EvaluateBelowCostViolations();
        bool hasBelowCost = belowCostViolations.Count > 0;
        if (hasBelowCost)
        {
            bool isPriv = _session.CurrentUser?.IsAdminOrSupervisor == true;
            if (isPriv && !ConfirmBelowCostAdmin && string.IsNullOrWhiteSpace(SupervisorOverrideToken))
            {
                NeedsBelowCostAdminConfirm = true;
                ErrorMessage = $"Penjualan di bawah modal ({string.Join("; ", belowCostViolations.Take(2))}). Centang persetujuan override di panel kanan.";
                return false;
            }
            if (!isPriv && string.IsNullOrWhiteSpace(SupervisorOverrideToken))
            {
                NeedsBelowCostSupervisorPin = true;
                ErrorMessage = $"Penjualan di bawah modal ({string.Join("; ", belowCostViolations.Take(2))}). Verifikasi PIN Supervisor di panel kanan.";
                return false;
            }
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
            blockBelowCost = _session.StoreSettings.BlockBelowCost,
            allowBelowCostOverride = hasBelowCost,
            supervisorOverrideToken = SupervisorOverrideToken,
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

