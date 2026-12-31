using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;

namespace FrontDesk.Core.ViewModels.Dialogs;

// ─── 4. SEARCH ITEM DIALOG VIEWMODEL ─────────────────────────────────────────
public sealed class SearchItemRowVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public ItemQuoteDto Dto { get; }
    public string NamaBarang => Dto.NamaBarang;
    public string KodeBarang => Dto.KodeBarang;
    public string Satuan => Dto.Satuan;
    public string StokText => $"Stok {Dto.StokAkhir:0.##}";
    public string HargaText => $"Rp {Dto.HargaSatuan.ToString("N0", Id)}";
    public bool HasDiscount => Dto.DiskonPersen > 0m;
    public string DiscountBadgeText => $"Diskon {Dto.DiskonPersen:0.##}%";
    public bool HasBonus => !string.IsNullOrWhiteSpace(Dto.NamaBarangBonus);
    public string BonusBadgeText => $"Bonus: {Dto.NamaBarangBonus}";
    public bool HasQtyTerjual => Dto.QtyTerjual > 0m;
    public string QtyTerjualBadge => $"Terjual {Dto.QtyTerjual:0.##}";
    public bool IsOutOfStock => Dto.StokAkhir <= 0m;

    public SearchItemRowVm(ItemQuoteDto dto) => Dto = dto;
}

public sealed partial class SearchItemDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly StoreRuntimeSettings _storeSettings;
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _detailCts;

    public IReadOnlyList<string> SearchByOptions { get; } = ["SEMUA", "NAMA", "KODE", "BARCODE"];

    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private string _selectedSearchBy = "NAMA";
    [ObservableProperty] private SearchItemRowVm? _selectedRow;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _listSectionHeader = "PRODUK TERLARIS (30 HARI TERAKHIR)";
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private string _previewTitle = "Pilih barang untuk melihat rincian";
    [ObservableProperty] private string _previewCodeMeta = "Gunakan panah ↑/↓ untuk navigasi cepat, Enter untuk memasukkan ke kasir.";
    [ObservableProperty] private string _previewPrice = string.Empty;
    [ObservableProperty] private string _previewStokText = "-";
    [ObservableProperty] private string _previewSumberText = "-";
    [ObservableProperty] private string _previewTerjualText = string.Empty;
    [ObservableProperty] private bool _hasPreviewTerjual;
    [ObservableProperty] private string _previewBonusText = string.Empty;
    [ObservableProperty] private bool _hasPreviewBonus;
    [ObservableProperty] private string _previewWholesaleText = string.Empty;
    [ObservableProperty] private bool _hasPreviewWholesale;
    [ObservableProperty] private string? _productImageUrl;
    [ObservableProperty] private bool _hasNoGudangRows = true;

    public ObservableCollection<SearchItemRowVm> Results { get; } = [];
    public ObservableCollection<CatalogUnitRowVm> UnitRows { get; } = [];
    public ObservableCollection<CatalogGudangRowVm> GudangRows { get; } = [];
    public ItemQuoteDto? CommittedItem { get; private set; }

    public SearchItemDialogViewModel(IKasirApiClient api, StoreRuntimeSettings? storeSettings = null)
    {
        _api = api;
        _storeSettings = storeSettings ?? new StoreRuntimeSettings();
        var idPenc = (_storeSettings.IdPencarian ?? "NAMA").Trim().ToUpperInvariant();
        _selectedSearchBy = SearchByOptions.Contains(idPenc) ? idPenc : "NAMA";
    }

    private static string FormatRp(decimal v) => $"Rp {v.ToString("N0", Id)}";

    partial void OnSelectedRowChanged(SearchItemRowVm? value)
    {
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        _detailCts = null;

        if (value is null)
        {
            HasSelection = false;
            PreviewTitle = "Pilih barang untuk melihat rincian";
            PreviewCodeMeta = "Gunakan panah ↑/↓ untuk navigasi cepat, Enter untuk memasukkan ke kasir.";
            PreviewPrice = string.Empty;
            PreviewStokText = "-";
            PreviewSumberText = "-";
            PreviewTerjualText = string.Empty;
            HasPreviewTerjual = false;
            PreviewBonusText = string.Empty;
            HasPreviewBonus = false;
            PreviewWholesaleText = string.Empty;
            HasPreviewWholesale = false;
            ProductImageUrl = null;
            UnitRows.Clear();
            GudangRows.Clear();
            HasNoGudangRows = true;
            return;
        }

        var it = value.Dto;
        HasSelection = true;
        PreviewTitle = it.NamaBarang;
        PreviewCodeMeta = $"Kode: {it.KodeBarang}  •  Satuan: {it.Satuan}";
        PreviewPrice = $"{FormatRp(it.HargaSatuan)} / {it.Satuan}";
        PreviewStokText = $"{it.StokAkhir:0.##} {it.SatuanDasar}";
        PreviewSumberText = it.SumberHarga;
        HasPreviewTerjual = it.QtyTerjual > 0m;
        PreviewTerjualText = HasPreviewTerjual ? $"Terjual {it.QtyTerjual:0.##} (30 hr)" : string.Empty;
        HasPreviewBonus = !string.IsNullOrWhiteSpace(it.NamaBarangBonus);
        PreviewBonusText = HasPreviewBonus ? $"Bonus: {it.NamaBarangBonus}" : string.Empty;
        PreviewWholesaleText = _storeSettings.TampilHrgGrosir ? it.WholesaleSummary : string.Empty;
        HasPreviewWholesale = !string.IsNullOrEmpty(PreviewWholesaleText);

        _ = LoadDetailAsync(it);
    }

    private async Task LoadDetailAsync(ItemQuoteDto it)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(DialogToken);
        _detailCts = linked;
        try
        {
            var imgRes = await _api.GetItemImageUrl(it.KodeBarang, linked.Token);
            if (!linked.Token.IsCancellationRequested)
                ProductImageUrl = imgRes.Success ? imgRes.Data : null;

            var qRes = await _api.QuoteItemAsync(it.KodeBarang, 1m, ct: linked.Token);
            if (linked.Token.IsCancellationRequested) return;
            if (qRes.Success && qRes.Data is not null)
            {
                var q = qRes.Data;
                PreviewPrice = $"{FormatRp(q.HargaSatuan)} / {q.Satuan}";
                PreviewStokText = $"{q.StokAkhir:0.##} {q.SatuanDasar}";
                PreviewSumberText = q.SumberHarga;
                HasPreviewBonus = !string.IsNullOrWhiteSpace(q.NamaBarangBonus);
                PreviewBonusText = HasPreviewBonus ? $"Bonus: {q.NamaBarangBonus}" : string.Empty;
                if (_storeSettings.TampilHrgGrosir && q.HasWholesaleTiers)
                {
                    PreviewWholesaleText = q.WholesaleSummary;
                    HasPreviewWholesale = true;
                }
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
        }
        finally
        {
            if (_detailCts == linked)
                _detailCts = null;
        }
    }

    [RelayCommand]
    public async Task SearchAsync()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(DialogToken);
        _searchCts = linked;

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var trimmed = Query?.Trim() ?? string.Empty;
            int maxCari = Math.Clamp(_storeSettings.MaxCari <= 0 ? 100 : _storeSettings.MaxCari, 10, 500);
            string? searchBy = SelectedSearchBy is "NAMA" or "KODE" or "BARCODE" ? SelectedSearchBy : null;
            ApiResult<List<ItemQuoteDto>> res;
            if (string.IsNullOrEmpty(trimmed))
            {
                ListSectionHeader = "PRODUK TERLARIS (30 HARI TERAKHIR)";
                res = await _api.GetTopItemsAsync(Math.Min(maxCari, 100), 30, linked.Token);
                if (!res.Success || res.Data is null || res.Data.Count == 0)
                    res = await _api.SearchItemsAsync(string.Empty, maxCari, searchBy, linked.Token);
            }
            else
            {
                ListSectionHeader = $"HASIL PENCARIAN \"{trimmed}\"";
                res = await _api.SearchItemsAsync(trimmed, maxCari, searchBy, linked.Token);
            }

            if (linked.Token.IsCancellationRequested) return;

            Results.Clear();
            if (res.Success && res.Data is not null)
            {
                foreach (var x in res.Data)
                    Results.Add(new SearchItemRowVm(x));
            }
            else if (!res.Success && !string.IsNullOrWhiteSpace(res.Error))
            {
                ErrorMessage = res.Error;
            }

            IsEmpty = Results.Count == 0;
            SelectedRow = Results.FirstOrDefault();
        }
        finally
        {
            if (_searchCts == linked)
                _searchCts = null;
            IsBusy = false;
        }
    }

    public void CommitSelection()
    {
        if (SelectedRow is not null)
            CommittedItem = SelectedRow.Dto;
    }

    public override void Dispose()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        base.Dispose();
    }
}

// ─── 5. SEARCH CUSTOMER DIALOG VIEWMODEL ─────────────────────────────────────
public sealed class CustomerRowVm
{
    public CustomerStatusModel Model { get; }
    public string KodePelanggan => Model.KodePelanggan;
    public string NamaPelanggan => Model.NamaPelanggan;
    public string LevelText => string.IsNullOrWhiteSpace(Model.PLevel) ? "Umum" : Model.PLevel;
    public string PoinText => $"{Model.Poin:N0} Poin";

    public CustomerRowVm(CustomerStatusModel model) => Model = model;
}

public sealed partial class SearchCustomerDialogViewModel : DialogViewModelBase
{
    private readonly IKasirApiClient _api;
    private CancellationTokenSource? _searchCts;

    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private CustomerRowVm? _selectedRow;
    [ObservableProperty] private bool _isEmpty;

    public ObservableCollection<CustomerRowVm> Results { get; } = [];

    public string? SelectedCustomerCode { get; private set; }
    public bool RequestNewMember { get; set; }
    public string? RequestEditCustomerCode { get; set; }

    public SearchCustomerDialogViewModel(IKasirApiClient api)
    {
        _api = api;
    }

    [RelayCommand]
    public async Task SearchAsync()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(DialogToken);
        _searchCts = linked;

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var res = await _api.SearchCustomersAsync(Query?.Trim() ?? string.Empty, linked.Token);
            if (linked.Token.IsCancellationRequested) return;

            Results.Clear();
            if (res.Success && res.Data is not null)
            {
                foreach (var c in res.Data)
                    Results.Add(new CustomerRowVm(c));
            }
            else if (!res.Success && !string.IsNullOrWhiteSpace(res.Error))
            {
                ErrorMessage = res.Error;
            }

            IsEmpty = Results.Count == 0;
            SelectedRow = Results.FirstOrDefault();
        }
        finally
        {
            if (_searchCts == linked)
                _searchCts = null;
            IsBusy = false;
        }
    }

    public void CommitMemberSelection()
    {
        if (SelectedRow is not null)
            SelectedCustomerCode = SelectedRow.KodePelanggan;
    }

    public void CommitGeneralCustomer()
    {
        SelectedCustomerCode = "Tunai";
    }

    public override void Dispose()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        base.Dispose();
    }
}

// ─── 6. PENDING LIST DIALOG VIEWMODEL ────────────────────────────────────────
public sealed class PendingRowVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public PendingSummaryDto Dto { get; }
    public string Notrans => Dto.Notrans;
    public string NamaPelanggan => Dto.NamaPelanggan;
    public string ItemCountBadge => $"{Dto.ItemCount} item";
    public string TotalText => $"Rp {Dto.Total.ToString("N0", Id)}";

    public PendingRowVm(PendingSummaryDto dto) => Dto = dto;
}

public sealed partial class PendingListDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly string _storeName;
    private readonly string? _storeAddress;
    private readonly string? _storePhone;
    private readonly int _columns;
    private CancellationTokenSource? _deleteConfirmCts;
    private CancellationTokenSource? _previewCts;
    private bool _confirmingDelete;

    [ObservableProperty] private PendingRowVm? _selectedItem;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _previewText = "Pilih transaksi pending untuk melihat rincian item.";
    [ObservableProperty] private string _deleteButtonText = "Hapus Pending";

    public ObservableCollection<PendingRowVm> Items { get; } = [];
    public string? RecallNotrans { get; private set; }

    public PendingListDialogViewModel(
        IKasirApiClient api,
        string storeName = "SIMPOS",
        string? storeAddress = null,
        string? storePhone = null,
        int columns = 40)
    {
        _api = api;
        _storeName = storeName;
        _storeAddress = storeAddress;
        _storePhone = storePhone;
        _columns = columns;
    }

    partial void OnSelectedItemChanged(PendingRowVm? value)
    {
        ResetDeleteConfirm();
        _ = LoadPreviewAsync(value);
    }

    public async Task LoadAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var res = await _api.GetPendingListAsync(DialogToken);
            Items.Clear();
            if (res.Success && res.Data is not null)
            {
                foreach (var x in res.Data)
                    Items.Add(new PendingRowVm(x));
            }
            else if (!res.Success && !string.IsNullOrWhiteSpace(res.Error))
            {
                ErrorMessage = res.Error;
            }

            IsEmpty = Items.Count == 0;
            SelectedItem = Items.FirstOrDefault();
            if (IsEmpty)
                PreviewText = "Tidak ada transaksi pending.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadPreviewAsync(PendingRowVm? row)
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        if (row is null) return;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(DialogToken);
        _previewCts = linked;
        try
        {
            var d = await _api.GetPendingDetailAsync(row.Notrans, linked.Token);
            if (linked.Token.IsCancellationRequested) return;
            if (!d.Success)
            {
                PreviewText = d.Error ?? "Gagal memuat detail pending.";
                return;
            }

            PreviewText = ReceiptFormatter.FormatPendingOrderText(
                _storeName,
                row.Notrans,
                d.Data.NamaPelanggan,
                d.Data.Items.Select(x => (x.NamaBarang, x.QtyJual, x.SatuanJual, x.HrgJual, x.Diskon)),
                _columns,
                _storeAddress,
                _storePhone,
                d.Data.CaraBayar);
        }
        finally
        {
            if (_previewCts == linked)
                _previewCts = null;
        }
    }

    public void CommitRecall()
    {
        if (SelectedItem is not null)
            RecallNotrans = SelectedItem.Notrans;
    }

    public async Task<bool> HandleDeleteClickAsync()
    {
        if (SelectedItem is null)
            return false;

        if (!_confirmingDelete)
        {
            _confirmingDelete = true;
            DeleteButtonText = "Konfirmasi Hapus?";
            _deleteConfirmCts?.Cancel();
            _deleteConfirmCts?.Dispose();
            var cts = CancellationTokenSource.CreateLinkedTokenSource(DialogToken);
            _deleteConfirmCts = cts;
            _ = ResetConfirmAfterDelayAsync(cts.Token);
            return false;
        }

        string targetNo = SelectedItem.Notrans;
        ResetDeleteConfirm();
        return await ExecuteGuardedAsync(async ct =>
        {
            var del = await _api.DeletePendingAsync(targetNo, ct);
            if (!del.Success)
            {
                ErrorMessage = del.Error ?? "Gagal menghapus transaksi pending.";
                return false;
            }
            await LoadAsync();
            return true;
        });
    }

    private async Task ResetConfirmAfterDelayAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(3000, ct);
            if (!ct.IsCancellationRequested)
                ResetDeleteConfirm();
        }
        catch (OperationCanceledException) { }
    }

    private void ResetDeleteConfirm()
    {
        _deleteConfirmCts?.Cancel();
        _deleteConfirmCts?.Dispose();
        _deleteConfirmCts = null;
        _confirmingDelete = false;
        DeleteButtonText = "Hapus Pending";
    }

    public override void Dispose()
    {
        ResetDeleteConfirm();
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        base.Dispose();
    }
}

