using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;

namespace FrontDesk.Core.ViewModels.Dialogs;

// ─── 1. OPEN SHIFT DIALOG VIEWMODEL ──────────────────────────────────────────
public sealed partial class OpenShiftDialogViewModel : DialogViewModelBase
{
    private readonly IKasirApiClient _api;

    public string CashierName { get; }
    public string ShiftSubtitle { get; }
    public bool IsTouchMode { get; }

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Range(0.0, 1_000_000_000.0, ErrorMessage = "Modal awal harus bernilai >= Rp 0.")]
    [NotifyPropertyChangedFor(nameof(SaldoAwalError))]
    private double _saldoAwalDouble;

    public string SaldoAwalError => GetFieldError(nameof(SaldoAwalDouble));
    public ActiveShiftInfo? OpenedShift { get; private set; }

    public OpenShiftDialogViewModel(IKasirApiClient api, string cashierName, bool isTouchMode = false)
    {
        _api = api;
        CashierName = string.IsNullOrWhiteSpace(cashierName) ? "Kasir" : cashierName;
        ShiftSubtitle = $"Shift Tanggal {DateTime.Now:dd MMM yyyy • HH:mm}";
        IsTouchMode = isTouchMode;
        ErrorsChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SaldoAwalDouble))
                OnPropertyChanged(nameof(SaldoAwalError));
        };
    }

    public void SetPreset(decimal amount)
    {
        SaldoAwalDouble = (double)Math.Max(0m, amount);
    }

    public Task<bool> SubmitAsync() => ExecuteGuardedAsync(async ct =>
    {
        if (double.IsNaN(SaldoAwalDouble) || double.IsInfinity(SaldoAwalDouble))
            SaldoAwalDouble = 0;

        if (!ValidateForm())
            return false;

        decimal awal = Math.Max(0m, Convert.ToDecimal(SaldoAwalDouble));
        var res = await _api.OpenShiftAsync(awal, ct);
        if (!res.Success || res.Data is null)
        {
            ErrorMessage = res.Error ?? "Gagal membuka shift kasir.";
            return false;
        }

        OpenedShift = res.Data;
        return true;
    });
}

// ─── 2. SUPERVISOR AUTH DIALOG VIEWMODEL ─────────────────────────────────────
public sealed partial class SupervisorAuthDialogViewModel : DialogViewModelBase
{
    private readonly IKasirApiClient _api;

    public string BannerTitle { get; }

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "User ID Administrator / Supervisor wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(UsrIdError))]
    private string _usrId = "admin";

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Password otorisasi wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(PasswordError))]
    private string _password = string.Empty;

    public string UsrIdError => GetFieldError(nameof(UsrId));
    public string PasswordError => GetFieldError(nameof(Password));

    public bool IsAuthorized { get; private set; }
    public string? AuthorizedBy { get; private set; }
    public string? AuthorizedId { get; private set; }
    public string? OverrideToken { get; private set; }

    public SupervisorAuthDialogViewModel(IKasirApiClient api, string actionTitle)
    {
        _api = api;
        BannerTitle = $"Izin Diperlukan: {actionTitle}";
        ErrorsChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UsrId)) OnPropertyChanged(nameof(UsrIdError));
            else if (e.PropertyName == nameof(Password)) OnPropertyChanged(nameof(PasswordError));
        };
    }

    public Task<bool> VerifyAsync() => ExecuteGuardedAsync(async ct =>
    {
        if (!ValidateForm())
            return false;

        var res = await _api.VerifySupervisorDetailAsync(UsrId.Trim(), Password, ct);
        if (!res.Success || res.Data is null)
        {
            ErrorMessage = res.Error ?? "Verifikasi otorisasi gagal.";
            return false;
        }

        IsAuthorized = true;
        AuthorizedBy = res.Data.SupervisorName;
        AuthorizedId = res.Data.SupervisorId;
        OverrideToken = res.Data.OverrideToken;
        return true;
    });
}

// ─── 3. CLOSE SHIFT DIALOG VIEWMODEL ─────────────────────────────────────────
public sealed partial class DenominationItemVm : ObservableObject
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly Action _onChanged;

    public DenominationRow Model { get; }
    public string NominalLabel { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubtotalLabel))]
    private double _jmlDouble;

    public string SubtotalLabel => $"Rp {Model.Subtotal.ToString("N0", Id)}";

    public DenominationItemVm(decimal nominal, Action onChanged)
    {
        _onChanged = onChanged;
        Model = new DenominationRow { Jenis = "Tunai", Nominal = nominal, Jml = 0 };
        NominalLabel = $"Rp {nominal.ToString("N0", Id)}";
    }

    partial void OnJmlDoubleChanged(double value)
    {
        int jml = double.IsNaN(value) || double.IsInfinity(value) ? 0 : Math.Max(0, (int)Math.Round(value));
        Model.Jml = jml;
        OnPropertyChanged(nameof(SubtotalLabel));
        _onChanged();
    }
}

public sealed partial class ShiftExpenseItemVm : ObservableObject
{
    private readonly Action _onChanged;
    public DenominationRow Model { get; } = new() { Jenis = "Keluar", Nominal = 0m, Jml = 1 };

    [ObservableProperty] private double _nominalDouble;
    [ObservableProperty] private string _keterangan = string.Empty;

    public ShiftExpenseItemVm(Action onChanged)
    {
        _onChanged = onChanged;
    }

    partial void OnNominalDoubleChanged(double value)
    {
        Model.Nominal = double.IsNaN(value) || double.IsInfinity(value) ? 0m : Math.Max(0m, Convert.ToDecimal(value));
        _onChanged();
    }

    partial void OnKeteranganChanged(string value)
    {
        Model.Keterangan = value ?? string.Empty;
    }
}

public sealed partial class CloseShiftDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly IHardwareBridgeService _hardware;
    private readonly TerminalSettings _terminal;
    private readonly string _storeName;
    private readonly string _cashierDisplay;
    private readonly SetoranSummaryDto _summary;

    public string DialogTitle => $"Tutup Shift & Rekonsiliasi Laci — {_summary.Notrans}";
    public bool IsTouchMode => _terminal.TouchMode;

    public ObservableCollection<DenominationItemVm> LeftDenominations { get; } = [];
    public ObservableCollection<DenominationItemVm> RightDenominations { get; } = [];
    public ObservableCollection<ShiftExpenseItemVm> ExpenseRows { get; } = [];

    public string ModalAwalText { get; }
    public string PenjualanBarangText { get; }
    public string ReturPenjualanText { get; }
    public string ExpectedDrawerText { get; }
    public string TotalKreditText { get; }
    public string TotalKartuText { get; }
    public string TotalVoucherPoinText { get; }

    [ObservableProperty] private string _fisikDihitungText = "Rp 0";
    [ObservableProperty] private string _pengeluaranLaciText = "Rp 0";
    [ObservableProperty] private string _selisihLabel = "SELISIH KAS — PAS / SEIMBANG";
    [ObservableProperty] private string _selisihText = "Rp 0";
    [ObservableProperty] private int _selisihState; // 0 = Pas, -1 = Kurang, 1 = Lebih
    [ObservableProperty] private string _catatan = string.Empty;
    [ObservableProperty] private bool _shouldPrint = true;

    public bool ShiftClosed { get; private set; }
    public string? PrintWarning { get; private set; }

    public CloseShiftDialogViewModel(
        IKasirApiClient api,
        IHardwareBridgeService hardware,
        TerminalSettings terminal,
        string storeName,
        string cashierDisplay,
        SetoranSummaryDto summary)
    {
        _api = api;
        _hardware = hardware;
        _terminal = terminal;
        _storeName = storeName;
        _cashierDisplay = cashierDisplay;
        _summary = summary;

        ModalAwalText = FormatRp(summary.SaldoAwal);
        PenjualanBarangText = FormatRp(summary.TotalTrans);
        ReturPenjualanText = FormatRp(summary.TotalRetur);
        ExpectedDrawerText = FormatRp(summary.ExpectedDrawer);
        TotalKreditText = FormatRp(summary.TotalKredit);
        TotalKartuText = FormatRp(summary.TotalDebet + summary.TotalKartuKredit);
        TotalVoucherPoinText = FormatRp(summary.TotalVoucher + summary.TotalPoin);

        decimal[] leftPresets = [100000, 50000, 20000, 10000, 5000];
        decimal[] rightPresets = [2000, 1000, 500, 200, 100];
        foreach (var nom in leftPresets)
            LeftDenominations.Add(new DenominationItemVm(nom, () => Recalculate()));
        foreach (var nom in rightPresets)
            RightDenominations.Add(new DenominationItemVm(nom, () => Recalculate()));

        AddExpenseRow();
        Recalculate();
    }

    private static string FormatRp(decimal v) => $"Rp {v.ToString("N0", Id)}";

    private IEnumerable<DenominationRow> AllTunaiModels =>
        LeftDenominations.Concat(RightDenominations).Select(x => x.Model);

    [RelayCommand]
    public void AddExpenseRow()
    {
        ExpenseRows.Add(new ShiftExpenseItemVm(() => Recalculate()));
    }

    public void RemoveExpenseRow(ShiftExpenseItemVm row)
    {
        ExpenseRows.Remove(row);
        Recalculate();
    }

    public SetoranCalcResult Recalculate()
    {
        var calc = PosCalculator.ComputeSetoran(
            _summary.SaldoAwal,
            _summary.ExpectedTunai,
            AllTunaiModels.Select(x => x.Subtotal),
            ExpenseRows.Select(x => x.Model.Subtotal));

        FisikDihitungText = FormatRp(calc.TotalTunaiFisik);
        PengeluaranLaciText = FormatRp(calc.TotalPengeluaran);
        SelisihText = FormatRp(calc.Selisih);

        if (calc.Selisih == 0m)
        {
            SelisihState = 0;
            SelisihLabel = "SELISIH KAS — PAS / SEIMBANG";
        }
        else if (calc.Selisih < 0m)
        {
            SelisihState = -1;
            SelisihLabel = "SELISIH KAS — KURANG SETOR";
        }
        else
        {
            SelisihState = 1;
            SelisihLabel = "SELISIH KAS — LEBIH SETOR";
        }

        return calc;
    }

    public Task<bool> SubmitAsync() => ExecuteGuardedAsync(async ct =>
    {
        if (ExpenseRows.Any(x => x.Model.Nominal > 0m && string.IsNullOrWhiteSpace(x.Keterangan)))
        {
            ErrorMessage = "Mohon isi keterangan bon untuk setiap baris pengeluaran laci yang bernominal > 0.";
            return false;
        }

        var calc = Recalculate();
        var tunaiList = AllTunaiModels.ToList();
        var keluarList = ExpenseRows.Select(x => x.Model).ToList();

        var denoms = tunaiList.Where(x => x.Jml > 0)
            .Concat(keluarList.Where(x => x.Nominal > 0m && x.Jml > 0))
            .Select(x => new { jenis = x.Jenis, nominal = x.Nominal, jml = x.Jml, keterangan = x.Keterangan })
            .ToList();

        var payload = new
        {
            notrans = _summary.Notrans,
            saldoAwal = _summary.SaldoAwal,
            jmlSetor = calc.TotalUangSetoran,
            jmlTransTunai = _summary.ExpectedTunai,
            catatan = Catatan?.Trim() ?? string.Empty,
            denominations = denoms
        };

        var res = await _api.CloseShiftDepositAsync(payload, ct);
        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal menutup shift kasir.";
            return false;
        }

        if (ShouldPrint)
        {
            var txt = ReceiptFormatter.FormatSetoranReceiptText(
                _storeName,
                _cashierDisplay,
                _summary,
                tunaiList,
                keluarList,
                calc,
                Catatan?.Trim() ?? string.Empty,
                _terminal.ReceiptColumns);
            var bytes = ReceiptFormatter.BuildEscPosBytes(txt, cutPaper: true);
            if (!_hardware.PrintRawEscPos(_terminal.PrinterName, bytes, out var printErr))
                PrintWarning = printErr ?? "Shift ditutup, tetapi struk setoran gagal dicetak.";
        }

        ShiftClosed = true;
        return true;
    });
}
