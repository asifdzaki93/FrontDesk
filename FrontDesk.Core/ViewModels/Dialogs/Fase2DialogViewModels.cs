using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;

namespace FrontDesk.Core.ViewModels.Dialogs;

// ─── 10. CATALOG DIALOG VIEWMODEL ────────────────────────────────────────────
public sealed class CatalogItemRowVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public ItemQuoteDto Dto { get; }
    public string NamaBarang => Dto.NamaBarang;
    public string MetaText => $"{Dto.KodeBarang} • {Dto.Satuan}";
    public string HargaText => $"Rp {Dto.HargaSatuan.ToString("N0", Id)}";

    public CatalogItemRowVm(ItemQuoteDto dto) => Dto = dto;
}

public sealed class CatalogBundleRowVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public BundleDto Dto { get; }
    public string TitleText => $"{Dto.NamaBarang} ({Dto.KodeBarang})";
    public string ComponentsText => $"Komponen: {string.Join(", ", Dto.Components.Select(c => $"{c.NamaBarang} ×{c.Qty:0.##}"))}";
    public string HargaText => $"Rp {Dto.HargaJual.ToString("N0", Id)}";

    public CatalogBundleRowVm(BundleDto dto) => Dto = dto;
}

public sealed record CatalogUnitRowVm(string Label, string HargaText);
public sealed record CatalogGudangRowVm(string KodeGudang, string StokText, bool HasStock);

public sealed partial class CatalogDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly StoreRuntimeSettings _storeSettings;
    private CancellationTokenSource? _detailCts;

    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private CatalogItemRowVm? _selectedItem;
    [ObservableProperty] private CatalogBundleRowVm? _selectedBundle;
    [ObservableProperty] private bool _isItemsEmpty;
    [ObservableProperty] private bool _isBundlesEmpty;

    [ObservableProperty] private string _detailTitle = "Pilih barang untuk melihat rincian";
    [ObservableProperty] private string _detailPrice = "Rp 0";
    [ObservableProperty] private string _detailMeta = string.Empty;
    [ObservableProperty] private string _detailWholesaleText = string.Empty;
    [ObservableProperty] private bool _hasDetailWholesale;
    [ObservableProperty] private string? _productImageUrl;
    [ObservableProperty] private bool _hasNoGudangRows = true;

    public ObservableCollection<CatalogItemRowVm> Items { get; } = [];
    public ObservableCollection<CatalogBundleRowVm> Bundles { get; } = [];
    public ObservableCollection<CatalogUnitRowVm> UnitRows { get; } = [];
    public ObservableCollection<CatalogGudangRowVm> GudangRows { get; } = [];

    public ItemQuoteDto? SelectedToAdd { get; private set; }
    public BundleDto? SelectedBundleToAdd { get; private set; }

    public CatalogDialogViewModel(IKasirApiClient api, StoreRuntimeSettings? storeSettings = null)
    {
        _api = api;
        _storeSettings = storeSettings ?? new StoreRuntimeSettings();
    }

    private static string FormatRp(decimal v) => $"Rp {v.ToString("N0", Id)}";

    partial void OnSelectedItemChanged(CatalogItemRowVm? value)
    {
        _ = LoadDetailAsync(value);
    }

    public async Task InitializeAsync()
    {
        IsBusy = true;
        try
        {
            await SearchAsync();
            var br = await _api.GetBundlesAsync(ct: DialogToken);
            Bundles.Clear();
            if (br.Success && br.Data is not null)
            {
                foreach (var b in br.Data)
                    Bundles.Add(new CatalogBundleRowVm(b));
            }
            IsBundlesEmpty = Bundles.Count == 0;
            SelectedBundle = Bundles.FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task SearchAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            int maxCari = Math.Clamp(_storeSettings.MaxCari <= 0 ? 100 : _storeSettings.MaxCari, 10, 500);
            string? searchBy = _storeSettings.IdPencarian is "NAMA" or "KODE" or "BARCODE" ? _storeSettings.IdPencarian : null;
            var res = await _api.SearchItemsAsync(Query?.Trim() ?? string.Empty, maxCari, searchBy, DialogToken);
            Items.Clear();
            if (res.Success && res.Data is not null)
            {
                foreach (var x in res.Data)
                    Items.Add(new CatalogItemRowVm(x));
            }
            IsItemsEmpty = Items.Count == 0;
            SelectedItem = Items.FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadDetailAsync(CatalogItemRowVm? row)
    {
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        if (row is null) return;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(DialogToken);
        _detailCts = linked;
        try
        {
            var it = row.Dto;
            DetailTitle = $"{it.NamaBarang} ({it.KodeBarang})";
            DetailPrice = $"{FormatRp(it.HargaSatuan)} / {it.Satuan}";

            var qRes = await _api.QuoteItemAsync(it.KodeBarang, 1m, ct: linked.Token);
            if (linked.Token.IsCancellationRequested) return;
            if (qRes.Success && qRes.Data is not null)
            {
                var q = qRes.Data;
                DetailMeta = $"Stok Total: {q.StokAkhir:0.##} {q.SatuanDasar}  •  Sumber: {q.SumberHarga}"
                    + (string.IsNullOrWhiteSpace(q.NamaBarangBonus) ? string.Empty : $"\nBonus Promo: {q.NamaBarangBonus}");
                DetailWholesaleText = _storeSettings.TampilHrgGrosir && q.HasWholesaleTiers ? $"Grosir: {q.WholesaleSummary}" : string.Empty;
                HasDetailWholesale = !string.IsNullOrEmpty(DetailWholesaleText);
            }
            else
            {
                DetailWholesaleText = _storeSettings.TampilHrgGrosir && it.HasWholesaleTiers ? $"Grosir: {it.WholesaleSummary}" : string.Empty;
                HasDetailWholesale = !string.IsNullOrEmpty(DetailWholesaleText);
            }

            UnitRows.Clear();
            var uRes = await _api.GetItemUnitsAsync(it.KodeBarang, linked.Token);
            if (linked.Token.IsCancellationRequested) return;
            if (uRes.Success && uRes.Data is not null)
            {
                var unitSource = _storeSettings.AktifMultiSatuan
                    ? uRes.Data
                    : uRes.Data.Where(u => u.JmlKonversi <= 1m || string.Equals(u.KodeSatuan, it.SatuanDasar, StringComparison.OrdinalIgnoreCase));
                foreach (var u in unitSource)
                    UnitRows.Add(new CatalogUnitRowVm(u.DisplayLabel, FormatRp(u.HrgPersatuan)));
            }

            GudangRows.Clear();
            var gRes = await _api.GetGudangStockByItemAsync(it.KodeBarang, linked.Token);
            if (linked.Token.IsCancellationRequested) return;
            if (gRes.Success && gRes.Data is not null)
            {
                foreach (var g in gRes.Data)
                    GudangRows.Add(new CatalogGudangRowVm(g.KodeGudang, $"{g.StokAkhir:0.##}", g.StokAkhir > 0m));
            }
            HasNoGudangRows = GudangRows.Count == 0;

            var imgRes = await _api.GetItemImageUrl(it.KodeBarang, linked.Token);
            ProductImageUrl = imgRes.Success ? imgRes.Data : null;
        }
        finally
        {
            if (_detailCts == linked)
                _detailCts = null;
        }
    }

    public void CommitSelection()
    {
        if (SelectedTabIndex == 1 && SelectedBundle is not null)
            SelectedBundleToAdd = SelectedBundle.Dto;
        else if (SelectedItem is not null)
            SelectedToAdd = SelectedItem.Dto;
    }

    public override void Dispose()
    {
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        base.Dispose();
    }
}

// ─── 11. QUICK MEMBER DIALOG VIEWMODEL ───────────────────────────────────────
public sealed partial class QuickMemberDialogViewModel : DialogViewModelBase
{
    private readonly IKasirApiClient _api;
    private readonly int _defaultActiveMonths;

    public bool IsEditMode { get; }
    public bool CanEditKode => !IsEditMode;
    public string DialogTitle { get; }
    public string BannerTitle { get; }
    public string BannerSubtitle { get; }
    public string ExtendButtonText { get; }
    public IReadOnlyList<string> LevelOptions { get; } = ["Level 1", "Level 2", "Level 3", "Level 4", "Level 5"];

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Kode Member wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(KodeError))]
    private string _kodePelanggan = string.Empty;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Nama Pelanggan wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(NamaError))]
    private string _namaPelanggan = string.Empty;

    [ObservableProperty] private string _selectedLevel = "Level 1";
    [ObservableProperty] private double _batasKreditDouble;
    [ObservableProperty] private string _noHp = string.Empty;
    [ObservableProperty] private string _noTlp = string.Empty;
    [ObservableProperty] private string _email = string.Empty;
    [ObservableProperty] private string _kota = string.Empty;
    [ObservableProperty] private string _alamat = string.Empty;
    [ObservableProperty] private DateTimeOffset _tglLahir = new(1995, 1, 1, 0, 0, 0, TimeSpan.Zero);
    [ObservableProperty] private DateTimeOffset _expiredDate = DateTimeOffset.Now.AddYears(1);
    [ObservableProperty] private bool _aktifkanPoin = true;

    public string KodeError => GetFieldError(nameof(KodePelanggan));
    public string NamaError => GetFieldError(nameof(NamaPelanggan));
    public string? SavedCustomerCode { get; private set; }

    public QuickMemberDialogViewModel(IKasirApiClient api, CustomerStatusModel? existing = null, decimal masaAktifMemberBulan = 12m)
    {
        _api = api;
        _defaultActiveMonths = Math.Max(1, (int)masaAktifMemberBulan);
        _expiredDate = DateTimeOffset.Now.AddMonths(_defaultActiveMonths);
        ExtendButtonText = $"+{_defaultActiveMonths} Bulan";
        IsEditMode = existing is { IsMember: true };
        DialogTitle = IsEditMode ? $"Edit Data Member — {existing!.KodePelanggan}" : "Daftar Member Baru";
        BannerTitle = IsEditMode ? $"Saldo Poin Saat Ini: {existing!.Poin:N0} Poin (Tetap Aman)" : "Pendaftaran Member Cepat";
        BannerSubtitle = IsEditMode
            ? "Perubahan profil & masa berlaku tidak akan menghapus saldo poin member."
            : "Member baru langsung aktif dan dipilih pada transaksi kasir.";

        if (IsEditMode && existing is not null)
        {
            _kodePelanggan = existing.KodePelanggan;
            _namaPelanggan = existing.NamaPelanggan;
            _noHp = existing.NoHp;
            _noTlp = existing.NoTlp;
            _email = existing.Email;
            _kota = existing.Kota;
            _alamat = existing.Alamat;
            if (!string.IsNullOrWhiteSpace(existing.PLevel) && LevelOptions.Contains(existing.PLevel))
                _selectedLevel = existing.PLevel;
            if (DateTime.TryParse(existing.TglLahir, out var lhr))
                _tglLahir = lhr;
            if (DateTime.TryParse(existing.Expired, out var exp))
                _expiredDate = exp;
            _batasKreditDouble = (double)existing.BatasKredit;
            _aktifkanPoin = existing.StPoin == 1;
        }

        ErrorsChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(KodePelanggan)) OnPropertyChanged(nameof(KodeError));
            else if (e.PropertyName == nameof(NamaPelanggan)) OnPropertyChanged(nameof(NamaError));
        };
    }

    public async Task InitializeAsync()
    {
        if (IsEditMode || !string.IsNullOrWhiteSpace(KodePelanggan))
            return;
        var res = await _api.GetNextCustomerCodeAsync(DialogToken);
        if (res.Success && !string.IsNullOrWhiteSpace(res.Data) && string.IsNullOrWhiteSpace(KodePelanggan))
            KodePelanggan = res.Data!;
    }

    [RelayCommand]
    public void ExtendOneYear() => ExpiredDate = DateTimeOffset.Now.AddMonths(_defaultActiveMonths);

    public Task<bool> SubmitAsync() => ExecuteGuardedAsync(async ct =>
    {
        if (!ValidateForm())
            return false;

        decimal limit = double.IsNaN(BatasKreditDouble) || double.IsInfinity(BatasKreditDouble)
            ? 0m
            : Math.Max(0m, Convert.ToDecimal(BatasKreditDouble));

        var payload = new
        {
            kodePelanggan = KodePelanggan.Trim(),
            namaPelanggan = NamaPelanggan.Trim(),
            noHp = NoHp?.Trim() ?? string.Empty,
            noTlp = NoTlp?.Trim() ?? string.Empty,
            email = Email?.Trim() ?? string.Empty,
            kota = Kota?.Trim() ?? string.Empty,
            alamat = Alamat?.Trim() ?? string.Empty,
            pLevel = SelectedLevel ?? "Level 1",
            tglLahir = TglLahir.DateTime,
            expired = ExpiredDate.DateTime,
            batasKredit = limit,
            stPoin = AktifkanPoin ? 1 : 0,
            aktif = 1
        };

        var res = await _api.UpsertCustomerAsync(payload, ct);
        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal menyimpan data member.";
            return false;
        }

        SavedCustomerCode = KodePelanggan.Trim();
        return true;
    });
}

// ─── 12. PETTY CASH DIALOG VIEWMODEL ─────────────────────────────────────────
public sealed class PettyCashHistoryRowVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public bool IsMasuk { get; }
    public string JenisBadge => IsMasuk ? "MASUK" : "KELUAR";
    public string TitleText { get; }
    public string MetaText { get; }
    public string NominalText { get; }
    public string SaldoBadgeText { get; }

    public PettyCashHistoryRowVm(PettyCashRow row)
    {
        IsMasuk = row.Masuk > 0m || row.Jenis.Equals("Masuk", StringComparison.OrdinalIgnoreCase);
        decimal nom = IsMasuk ? row.Masuk : row.Keluar;
        TitleText = string.IsNullOrWhiteSpace(row.Keterangan) ? row.Notrans : row.Keterangan;
        MetaText = $"{row.Tanggal} • {row.Notrans}";
        NominalText = $"Rp {nom.ToString("N0", Id)}";
        SaldoBadgeText = $"Saldo Rp {row.Saldo.ToString("N0", Id)}";
    }
}

public sealed partial class PettyCashDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly IHardwareBridgeService? _hardware;
    private readonly TerminalSettings? _terminal;
    private readonly string _storeName;

    public IReadOnlyList<string> KelompokOptions { get; } = ["Kantor", "Bank"];
    public IReadOnlyList<string> JenisArusOptions { get; } = ["Keluar", "Masuk"];

    [ObservableProperty] private string _saldoKantorText = "Rp 0";
    [ObservableProperty] private string _saldoBankText = "Rp 0";

    // Tab 1: Input Kas
    [ObservableProperty] private string _selectedKelompok = "Kantor";
    [ObservableProperty] private int _selectedJenisIndex;
    [ObservableProperty] private double _nominalDouble;
    [ObservableProperty] private string _noInvoice = string.Empty;
    [ObservableProperty] private string _jenisBiaya = string.Empty;
    [ObservableProperty] private string _keterangan = string.Empty;
    [ObservableProperty] private bool _shouldPrintKas;

    // Tab 2: History
    [ObservableProperty] private string _selectedHistoryKelompok = "Kantor";
    [ObservableProperty] private bool _isHistoryEmpty;
    public ObservableCollection<PettyCashHistoryRowVm> HistoryRows { get; } = [];

    // Tab 3: Mutasi Kas
    [ObservableProperty] private string _fromKelompok = "Kantor";
    [ObservableProperty] private string _toKelompok = "Bank";
    [ObservableProperty] private double _mutasiNominalDouble;
    [ObservableProperty] private string _mutasiKeterangan = string.Empty;

    public PettyCashDialogViewModel(
        IKasirApiClient api,
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        _api = api;
        _hardware = hardware;
        _terminal = terminal;
        _storeName = storeName;
    }

    private static string FormatRp(decimal v) => $"Rp {v.ToString("N0", Id)}";

    partial void OnSelectedHistoryKelompokChanged(string value)
    {
        _ = RefreshHistoryAsync();
    }

    public async Task RefreshAllAsync()
    {
        IsBusy = true;
        try
        {
            var rk = await _api.GetPettyCashAsync("Kantor", DialogToken);
            if (rk.Success && rk.Data is not null)
                SaldoKantorText = FormatRp(rk.Data.LastOrDefault()?.Saldo ?? 0m);

            var rb = await _api.GetPettyCashAsync("Bank", DialogToken);
            if (rb.Success && rb.Data is not null)
                SaldoBankText = FormatRp(rb.Data.LastOrDefault()?.Saldo ?? 0m);

            await RefreshHistoryCoreAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RefreshHistoryAsync()
    {
        IsBusy = true;
        try
        {
            await RefreshHistoryCoreAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshHistoryCoreAsync()
    {
        var kel = SelectedHistoryKelompok ?? "Kantor";
        var r = await _api.GetPettyCashAsync(kel, DialogToken);
        var data = r.Success && r.Data is not null ? r.Data.TakeLast(50).Reverse().ToList() : [];
        HistoryRows.Clear();
        foreach (var row in data)
            HistoryRows.Add(new PettyCashHistoryRowVm(row));
        IsHistoryEmpty = HistoryRows.Count == 0;
    }

    [RelayCommand]
    public Task SavePettyCashAsync() => ExecuteGuardedAsync(async ct =>
    {
        ClearMessages();
        decimal nom = double.IsNaN(NominalDouble) || double.IsInfinity(NominalDouble) ? 0m : Convert.ToDecimal(NominalDouble);
        if (nom <= 0m)
        {
            ErrorMessage = "Nominal transaksi kas harus lebih besar dari Rp 0.";
            return false;
        }

        string kel = SelectedKelompok ?? "Kantor";
        string jns = JenisArusOptions[Math.Clamp(SelectedJenisIndex, 0, JenisArusOptions.Count - 1)];
        string ket = Keterangan?.Trim() ?? string.Empty;
        string inv = NoInvoice?.Trim() ?? string.Empty;

        var res = await _api.AddPettyCashAsync(new
        {
            kelompok = kel,
            jenis = jns,
            nominal = nom,
            noInvoice = string.IsNullOrWhiteSpace(inv) ? null : inv,
            jenisBiaya = JenisBiaya?.Trim() ?? string.Empty,
            keterangan = ket
        }, ct);

        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal menyimpan transaksi kas.";
            return false;
        }

        string? printWarn = null;
        if (ShouldPrintKas && _hardware is not null && _terminal is not null)
        {
            var txt = ReceiptFormatter.FormatPettyCashReceiptText(_storeName, res.Data ?? "-", kel, jns, nom, ket, inv, _terminal.ReceiptColumns);
            if (!_hardware.PrintRawEscPos(_terminal.PrinterName, ReceiptFormatter.BuildEscPosBytes(txt), out var printErr))
                printWarn = printErr ?? "Printer bukti kas gagal mencetak.";
        }

        NominalDouble = 0;
        Keterangan = string.Empty;
        NoInvoice = string.Empty;
        JenisBiaya = string.Empty;

        if (!string.IsNullOrWhiteSpace(printWarn))
            ErrorMessage = $"Kas tercatat ({res.Data}), namun cetak gagal: {printWarn}";
        else
            InfoMessage = $"Transaksi kas berhasil dicatat ({res.Data}).";

        await RefreshAllAsync();
        return true;
    });

    [RelayCommand]
    public Task TransferCashAsync() => ExecuteGuardedAsync(async ct =>
    {
        ClearMessages();
        decimal nom = double.IsNaN(MutasiNominalDouble) || double.IsInfinity(MutasiNominalDouble) ? 0m : Convert.ToDecimal(MutasiNominalDouble);
        string from = FromKelompok ?? "Kantor";
        string to = ToKelompok ?? "Bank";
        if (nom <= 0m || string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            ErrorMessage = "Pilih kas asal & kas tujuan yang berbeda, serta isi nominal > Rp 0.";
            return false;
        }

        var res = await _api.TransferCashAsync(from, to, nom, MutasiKeterangan?.Trim() ?? string.Empty, ct);
        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal memproses mutasi kas.";
            return false;
        }

        MutasiNominalDouble = 0;
        MutasiKeterangan = string.Empty;
        InfoMessage = $"Mutasi {from} → {to} sebesar {FormatRp(nom)} berhasil.";
        await RefreshAllAsync();
        return true;
    });
}

// ─── 13. RECEIVABLE PAY DIALOG VIEWMODEL ─────────────────────────────────────
public sealed partial class ReceivableItemVm : ObservableObject
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly Action _onChanged;

    public ReceivableRow Row { get; }
    public string TitleText => $"{Row.Notrans} — {Row.NamaPelanggan}";
    public string MetaText => $"Sisa: Rp {Row.SisaPiutang.ToString("N0", Id)}  •  JT: {Row.TglJatuhTempo}";
    public string TerminBadgeText => $"Termin #{Row.SetoranKe} ({Row.CicilanTerbayar}/{Row.JmlCicilan})";
    public bool IsOverdue => Row.IsOverdue;

    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private double _bayarDouble;

    public decimal EffectiveBayar =>
        double.IsNaN(BayarDouble) || double.IsInfinity(BayarDouble) ? 0m : Math.Max(0m, Convert.ToDecimal(BayarDouble));

    public ReceivableItemVm(ReceivableRow row, Action onChanged)
    {
        Row = row;
        _onChanged = onChanged;
        _bayarDouble = (double)row.SisaPiutang;
    }

    partial void OnIsCheckedChanged(bool value) => _onChanged();
    partial void OnBayarDoubleChanged(double value) => _onChanged();
}

public sealed partial class ReceivablePayDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly IHardwareBridgeService? _hardware;
    private readonly TerminalSettings? _terminal;
    private readonly string _storeName;

    public IReadOnlyList<string> MetodeOptions { get; } = ["Tunai", "Transfer", "QRIS", "Kartu", "Giro"];
    public ObservableCollection<ReceivableItemVm> Rows { get; } = [];

    [ObservableProperty] private string _customerFilter = string.Empty;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _totalSelectedText = "Rp 0";
    [ObservableProperty] private double _potonganDouble;
    [ObservableProperty] private double _dendaDouble;
    [ObservableProperty] private string _selectedMetode = "Tunai";
    [ObservableProperty] private string _noRef = string.Empty;
    [ObservableProperty] private string _keterangan = string.Empty;
    [ObservableProperty] private bool _shouldPrint = true;

    public ReceivablePayDialogViewModel(
        IKasirApiClient api,
        string? initialCustomer = null,
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        _api = api;
        _hardware = hardware;
        _terminal = terminal;
        _storeName = storeName;
        if (!string.IsNullOrWhiteSpace(initialCustomer) && !initialCustomer.Equals("Tunai", StringComparison.OrdinalIgnoreCase))
            _customerFilter = initialCustomer;
    }

    private static decimal SafeDec(double d) =>
        double.IsNaN(d) || double.IsInfinity(d) ? 0m : Math.Max(0m, Convert.ToDecimal(d));

    partial void OnPotonganDoubleChanged(double value) => RecalculateTotal();
    partial void OnDendaDoubleChanged(double value) => RecalculateTotal();

    public void RecalculateTotal()
    {
        decimal tot = Rows.Where(x => x.IsChecked).Sum(x => x.EffectiveBayar);
        decimal final = Math.Max(0m, tot + SafeDec(DendaDouble) - SafeDec(PotonganDouble));
        TotalSelectedText = $"Rp {final.ToString("N0", Id)}";
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            Rows.Clear();
            var res = await _api.GetReceivablesAsync(CustomerFilter?.Trim(), DialogToken);
            if (res.Success && res.Data is not null)
            {
                foreach (var r in res.Data)
                    Rows.Add(new ReceivableItemVm(r, RecalculateTotal));
            }
            else if (!res.Success && !string.IsNullOrWhiteSpace(res.Error))
            {
                ErrorMessage = res.Error;
            }
            IsEmpty = Rows.Count == 0;
            RecalculateTotal();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public Task<bool> PaySelectedAsync() => ExecuteGuardedAsync(async ct =>
    {
        ClearMessages();
        var picked = Rows.Where(x => x.IsChecked).ToList();
        if (picked.Count == 0)
        {
            ErrorMessage = "Centang minimal 1 faktur piutang yang akan dibayar.";
            return false;
        }

        decimal pot = SafeDec(PotonganDouble);
        decimal denda = SafeDec(DendaDouble);
        string cara = SelectedMetode ?? "Tunai";
        string noRef = NoRef?.Trim() ?? string.Empty;
        string ket = Keterangan?.Trim() ?? string.Empty;

        var items = picked.Select((p, idx) => new
        {
            notrans = p.Row.Notrans,
            setoranKe = Math.Max(1, p.Row.SetoranKe),
            jmlBayar = p.EffectiveBayar > 0m ? p.EffectiveBayar : p.Row.SisaPiutang,
            potongan = idx == 0 ? pot : 0m,
            denda = idx == 0 ? denda : 0m,
            caraBayar = cara,
            noRef = noRef,
            keterangan = ket
        }).ToList();

        var res = await _api.BatchPayReceivablesAsync(new { items }, ct);
        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal membayar cicilan piutang.";
            return false;
        }

        string? printWarn = null;
        if (ShouldPrint && _hardware is not null && _terminal is not null)
        {
            var txt = ReceiptFormatter.FormatInstallmentReceiptText(
                _storeName,
                picked[0].Row.NamaPelanggan,
                cara,
                noRef,
                items.Select(i => (i.notrans, i.setoranKe, i.jmlBayar, i.potongan, i.denda)),
                _terminal.ReceiptColumns);
            if (!_hardware.PrintRawEscPos(_terminal.PrinterName, ReceiptFormatter.BuildEscPosBytes(txt), out var printErr))
                printWarn = printErr ?? "Printer bukti cicilan gagal mencetak.";
        }

        if (!string.IsNullOrWhiteSpace(printWarn))
            ErrorMessage = $"Pembayaran {items.Count} piutang tercatat, namun cetak gagal: {printWarn}";
        else
            InfoMessage = $"Pembayaran {items.Count} piutang berhasil dicatat!";

        await LoadAsync();
        return true;
    });
}

