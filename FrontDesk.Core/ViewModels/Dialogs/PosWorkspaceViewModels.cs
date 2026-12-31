using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;

namespace FrontDesk.Core.ViewModels.Dialogs;

public sealed record LabelLayoutInfo(
    string PaperMode,
    string Preset,
    float WidthMm,
    float HeightMm,
    int Columns,
    int RowsPerPage,
    float GapHMm,
    float GapVMm,
    float MarginLeftMm,
    float MarginTopMm,
    string DisplayName);

public sealed partial class PriceTagWorkspaceViewModel : DialogViewModelBase
{
    private static readonly CultureInfo IdCulture = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly StoreRuntimeSettings _storeSettings;

    public ObservableCollection<PriceTagQueueItemModel> QueueItems { get; } = [];

    [ObservableProperty] private PriceTagQueueItemModel? _selectedQueueItem;
    [ObservableProperty] private string _scanInput = string.Empty;

    [ObservableProperty] private string _spotlightHeaderText = "ITEM TERAKHIR MASUK ANTREAN";
    [ObservableProperty] private string _spotlightTitle = string.Empty;
    [ObservableProperty] private string _spotlightMeta = string.Empty;
    [ObservableProperty] private string _spotlightCopiesBadge = string.Empty;
    [ObservableProperty] private bool _hasSpotlight;
    [ObservableProperty] private bool _isSpotlightError;

    [ObservableProperty] private double _uniformCopiesDouble = 1.0;
    [ObservableProperty] private string _selectedTemplate = "pricetag_normal";
    [ObservableProperty] private string _selectedPreset = "a4_3x8";
    [ObservableProperty] private string _selectedCodeSource = "barcode";
    [ObservableProperty] private string _selectedTopInfo = "nama";
    [ObservableProperty] private bool _showStoreName = true;
    [ObservableProperty] private bool _showName = true;
    [ObservableProperty] private bool _showPrice = true;
    [ObservableProperty] private bool _showUnit = true;
    [ObservableProperty] private bool _showPlu = true;
    [ObservableProperty] private bool _showRackCode = true;
    [ObservableProperty] private bool _showWholesalePrice;

    [ObservableProperty] private bool _isFullSheetPreview;
    [ObservableProperty] private int _previewPageIndex;
    [ObservableProperty] private int _previewTotalPages = 1;
    [ObservableProperty] private string _printerTargetText = "(Default Windows)";

    public event Action? PreviewInvalidated;
    public event Action? ScanSucceeded;
    public event Action? ScanFailed;

    public bool IsQueueEmpty => QueueItems.Count == 0;
    public int TotalSku => QueueItems.Count;
    public int TotalCopies => QueueItems.Sum(x => x.Copies);
    public string TotalSkuText => $"{QueueItems.Count} SKU";
    public string TotalCopiesHeroText => $"{TotalCopies:N0} LABEL";
    public bool IsTopInfoEnabled => string.Equals(SelectedTemplate, "barcode_label", StringComparison.OrdinalIgnoreCase);
    public bool IsSingleLabelPreview => !IsFullSheetPreview;
    public string PreviewPageText => $"Hal {PreviewPageIndex + 1} / {Math.Max(1, PreviewTotalPages)}";
    public bool CanGoPrevPage => PreviewPageIndex > 0;
    public bool CanGoNextPage => PreviewPageIndex + 1 < Math.Max(1, PreviewTotalPages);

    public string EstimatedSummaryText
    {
        get
        {
            var layout = ResolveLayout(SelectedPreset);
            int total = TotalCopies;
            if (total == 0)
                return $"Belum ada antrean  •  {layout.DisplayName}";

            if (string.Equals(layout.PaperMode, "a4", StringComparison.OrdinalIgnoreCase))
            {
                int perPage = Math.Max(1, layout.Columns * layout.RowsPerPage);
                int estPages = (int)Math.Ceiling(total / (double)perPage);
                return $"{QueueItems.Count} SKU  •  Estimasi {estPages} lbr {layout.DisplayName}";
            }

            int perRow = Math.Max(1, layout.Columns);
            int estRows = (int)Math.Ceiling(total / (double)perRow);
            return $"{QueueItems.Count} SKU  •  Estimasi {estRows} baris {layout.DisplayName}";
        }
    }

    public string PreviewSpecText
    {
        get
        {
            var layout = ResolveLayout(SelectedPreset);
            string tplLabel = SelectedTemplate switch
            {
                "pricetag_compact" => "Ringkas",
                "pricetag_promo" => "Promo",
                "barcode_label" => "Stiker Barcode",
                _ => "Price Tag Normal"
            };
            return IsFullSheetPreview
                ? $"{layout.DisplayName} · {tplLabel} ({TotalCopies:N0} stiker)"
                : $"{layout.WidthMm:0.##}×{layout.HeightMm:0.##} mm · {tplLabel}";
        }
    }

    public PriceTagWorkspaceViewModel(
        IKasirApiClient api,
        StoreRuntimeSettings? storeSettings = null,
        string printerTargetDisplay = "(Default Windows)",
        string defaultTemplate = "pricetag_normal",
        string defaultPreset = "a4_3x8",
        string defaultTopInfo = "nama",
        int defaultCopies = 1,
        bool showStoreName = true,
        bool showName = true,
        bool showPrice = true,
        bool showUnit = true,
        bool showPlu = true,
        bool showRackCode = true,
        bool showWholesalePrice = false)
    {
        _api = api;
        _storeSettings = storeSettings ?? new StoreRuntimeSettings();
        _printerTargetText = string.IsNullOrWhiteSpace(printerTargetDisplay) ? "(Default Windows)" : printerTargetDisplay;
        _selectedTemplate = string.IsNullOrWhiteSpace(defaultTemplate) ? "pricetag_normal" : defaultTemplate;
        _selectedPreset = string.IsNullOrWhiteSpace(defaultPreset) ? "a4_3x8" : defaultPreset;
        _selectedTopInfo = string.IsNullOrWhiteSpace(defaultTopInfo) ? "nama" : defaultTopInfo;
        _uniformCopiesDouble = Math.Clamp(defaultCopies, 1, 500);
        _showStoreName = showStoreName;
        _showName = showName;
        _showPrice = showPrice;
        _showUnit = showUnit;
        _showPlu = showPlu;
        _showRackCode = showRackCode;
        _showWholesalePrice = showWholesalePrice;
    }

    public void ApplyPrinterDefaults(
        string printerTargetDisplay,
        string defaultPreset,
        string defaultTopInfo,
        int defaultCopies,
        bool showStoreName,
        bool showName,
        bool showPrice,
        bool showUnit,
        bool showPlu,
        bool showRackCode)
    {
        PrinterTargetText = string.IsNullOrWhiteSpace(printerTargetDisplay) ? "(Default Windows)" : printerTargetDisplay;
        if (!string.IsNullOrWhiteSpace(defaultPreset)) SelectedPreset = defaultPreset;
        if (!string.IsNullOrWhiteSpace(defaultTopInfo)) SelectedTopInfo = defaultTopInfo;
        UniformCopiesDouble = Math.Clamp(defaultCopies, 1, 500);
        ShowStoreName = showStoreName;
        ShowName = showName;
        ShowPrice = showPrice;
        ShowUnit = showUnit;
        ShowPlu = showPlu;
        ShowRackCode = showRackCode;
    }

    public static LabelLayoutInfo ResolveLayout(string? preset)
    {
        string code = (preset ?? "a4_3x8").Trim().ToLowerInvariant();
        return code switch
        {
            "a4_3x7" => new("a4", code, 70f, 42.4f, 3, 7, 0f, 0f, 0f, 0f, "A4 3×7"),
            "a4_4x10" => new("a4", code, 52.5f, 29.7f, 4, 10, 0f, 0f, 0f, 0f, "A4 4×10"),
            "roll_1c_58x40" => new("roll", code, 58f, 40f, 1, 1, 0f, 0f, 1.5f, 0f, "Roll 58×40 mm"),
            "roll_1c_50x30" => new("roll", code, 50f, 30f, 1, 1, 0f, 0f, 1.5f, 0f, "Roll 50×30 mm"),
            "roll_1c_40x30" => new("roll", code, 40f, 30f, 1, 1, 0f, 0f, 1.5f, 0f, "Roll 40×30 mm"),
            "roll_2c_40x30" => new("roll", code, 40f, 30f, 2, 1, 2f, 0f, 1.5f, 0f, "Roll 2×40×30 mm"),
            "roll_2c_35x22" => new("roll", code, 35f, 22f, 2, 1, 2f, 0f, 1.5f, 0f, "Roll 2×35×22 mm"),
            "roll_3c_33x15" => new("roll", code, 33f, 15f, 3, 1, 2f, 0f, 1.5f, 0f, "Roll 3×33×15 mm"),
            _ => new("a4", "a4_3x8", 70f, 37f, 3, 8, 0f, 0f, 0f, 0.5f, "A4 3×8")
        };
    }

    partial void OnSelectedQueueItemChanged(PriceTagQueueItemModel? value)
    {
        foreach (var item in QueueItems)
            item.IsActiveRow = ReferenceEquals(item, value);

        if (!IsFullSheetPreview)
            PreviewInvalidated?.Invoke();
    }

    partial void OnSelectedTemplateChanged(string value)
    {
        OnPropertyChanged(nameof(IsTopInfoEnabled));
        OnPropertyChanged(nameof(PreviewSpecText));
        PreviewInvalidated?.Invoke();
    }

    partial void OnSelectedPresetChanged(string value)
    {
        PreviewPageIndex = 0;
        OnPropertyChanged(nameof(EstimatedSummaryText));
        OnPropertyChanged(nameof(PreviewSpecText));
        PreviewInvalidated?.Invoke();
    }

    partial void OnSelectedCodeSourceChanged(string value) => PreviewInvalidated?.Invoke();
    partial void OnSelectedTopInfoChanged(string value) => PreviewInvalidated?.Invoke();
    partial void OnShowStoreNameChanged(bool value) => PreviewInvalidated?.Invoke();
    partial void OnShowNameChanged(bool value) => PreviewInvalidated?.Invoke();
    partial void OnShowPriceChanged(bool value) => PreviewInvalidated?.Invoke();
    partial void OnShowUnitChanged(bool value) => PreviewInvalidated?.Invoke();
    partial void OnShowPluChanged(bool value) => PreviewInvalidated?.Invoke();
    partial void OnShowRackCodeChanged(bool value) => PreviewInvalidated?.Invoke();
    partial void OnShowWholesalePriceChanged(bool value) => PreviewInvalidated?.Invoke();

    partial void OnIsFullSheetPreviewChanged(bool value)
    {
        PreviewPageIndex = 0;
        OnPropertyChanged(nameof(IsSingleLabelPreview));
        OnPropertyChanged(nameof(PreviewSpecText));
        PreviewInvalidated?.Invoke();
    }

    partial void OnPreviewPageIndexChanged(int value)
    {
        OnPropertyChanged(nameof(PreviewPageText));
        OnPropertyChanged(nameof(CanGoPrevPage));
        OnPropertyChanged(nameof(CanGoNextPage));
    }

    partial void OnPreviewTotalPagesChanged(int value)
    {
        if (PreviewPageIndex >= Math.Max(1, value))
            PreviewPageIndex = Math.Max(0, value - 1);
        OnPropertyChanged(nameof(PreviewPageText));
        OnPropertyChanged(nameof(CanGoPrevPage));
        OnPropertyChanged(nameof(CanGoNextPage));
    }

    [RelayCommand]
    public async Task ScanAndAddAsync()
    {
        var (qtyOverride, code) = PosCalculator.ParseBarcodeInput(ScanInput);
        if (string.IsNullOrEmpty(code))
            return;

        int copies = qtyOverride.HasValue
            ? Math.Clamp((int)Math.Ceiling(qtyOverride.Value), 1, 500)
            : 1;

        var added = await AddItemByCodeAsync(code, copies);
        if (added)
            ScanInput = string.Empty;
    }

    public async Task<bool> AddItemByCodeAsync(string code, int copiesToAdd = 1)
    {
        var cleanCode = (code ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleanCode))
            return false;

        copiesToAdd = Math.Clamp(copiesToAdd, 1, 500);
        IsBusy = true;
        ErrorMessage = null;
        InfoMessage = null;

        try
        {
            var res = await _api.QuoteItemAsync(cleanCode, 1m, ct: DialogToken);
            if (!res.Success || res.Data is null)
            {
                SetSpotlightError(
                    $"BARANG TIDAK DITEMUKAN: '{cleanCode}'",
                    res.Error ?? "Periksa kembali barcode/PLU atau tekan F10 untuk mencari.");
                ScanFailed?.Invoke();
                return false;
            }

            var dto = res.Data;
            var existing = QueueItems.FirstOrDefault(x =>
                string.Equals(x.KodeBarang, dto.KodeBarang, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                existing.NamaBarang = dto.NamaBarang;
                existing.HargaJual = dto.HargaSatuan;
                existing.Satuan = dto.Satuan;
                existing.Copies = Math.Clamp(existing.Copies + copiesToAdd, 1, 500);
                SelectedQueueItem = existing;
                SetSpotlightSuccess(
                    existing,
                    "COPY LABEL DITAMBAHKAN",
                    $"Total {existing.Copies} copy label siap cetak");
            }
            else
            {
                var row = new PriceTagQueueItemModel
                {
                    No = QueueItems.Count + 1,
                    KodeBarang = dto.KodeBarang,
                    Barcode = cleanCode,
                    NamaBarang = dto.NamaBarang,
                    Satuan = dto.Satuan,
                    HargaJual = dto.HargaSatuan,
                    Copies = copiesToAdd
                };
                QueueItems.Add(row);
                RenumberRows();
                SelectedQueueItem = row;
                SetSpotlightSuccess(
                    row,
                    "MASUK ANTREAN LABEL",
                    $"Harga {row.HargaFormatted} / {row.Satuan}");
            }

            NotifyQueueChanged(invalidatePreview: true);
            ScanSucceeded?.Invoke();
            return true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void SetItemCopies(PriceTagQueueItemModel row, int newCopies)
    {
        int clamped = Math.Clamp(newCopies, 1, 500);
        if (row.Copies == clamped)
            return;

        row.Copies = clamped;
        NotifyQueueChanged(invalidatePreview: IsFullSheetPreview);
    }

    public void ChangeItemCopies(PriceTagQueueItemModel row, int delta) =>
        SetItemCopies(row, row.Copies + delta);

    [RelayCommand]
    public void ApplyUniformCopiesToAll()
    {
        int target = double.IsNaN(UniformCopiesDouble) || double.IsInfinity(UniformCopiesDouble)
            ? 1
            : Math.Clamp((int)Math.Round(UniformCopiesDouble), 1, 500);

        if (QueueItems.Count == 0)
            return;

        foreach (var item in QueueItems)
            item.Copies = target;

        InfoMessage = $"Jumlah copy seluruh {QueueItems.Count} barang diatur ke {target} label.";
        NotifyQueueChanged(invalidatePreview: IsFullSheetPreview);
    }

    public void RemoveItem(PriceTagQueueItemModel? row)
    {
        if (row is null)
            return;

        int idx = QueueItems.IndexOf(row);
        if (idx < 0)
            return;

        QueueItems.RemoveAt(idx);
        RenumberRows();

        if (QueueItems.Count > 0)
        {
            var next = QueueItems[Math.Min(idx, QueueItems.Count - 1)];
            SelectedQueueItem = next;
            SetSpotlightSuccess(next, "BARIS ANTREAN AKTIF", next.MetaText);
        }
        else
        {
            SelectedQueueItem = null;
            ClearSpotlight();
        }

        NotifyQueueChanged(invalidatePreview: true);
    }

    [RelayCommand]
    public void ClearQueue()
    {
        QueueItems.Clear();
        SelectedQueueItem = null;
        PreviewPageIndex = 0;
        PreviewTotalPages = 1;
        ClearSpotlight();
        ErrorMessage = null;
        InfoMessage = null;
        NotifyQueueChanged(invalidatePreview: true);
    }

    public void StepPreviewPage(int delta)
    {
        int total = Math.Max(1, PreviewTotalPages);
        int next = Math.Clamp(PreviewPageIndex + delta, 0, total - 1);
        if (next != PreviewPageIndex)
            PreviewPageIndex = next;
    }

    public object? BuildPdfPayload(bool singleLabelZoomPreview)
    {
        if (QueueItems.Count == 0)
            return null;

        var layout = ResolveLayout(SelectedPreset);

        if (singleLabelZoomPreview)
        {
            var target = SelectedQueueItem ?? QueueItems[0];
            float previewW = layout.WidthMm;
            float previewH = layout.HeightMm;
            if (!string.Equals(SelectedTemplate, "barcode_label", StringComparison.OrdinalIgnoreCase) && previewH < 26f)
            {
                previewW = string.Equals(SelectedTemplate, "pricetag_compact", StringComparison.OrdinalIgnoreCase) ? 52.5f : 70f;
                previewH = string.Equals(SelectedTemplate, "pricetag_compact", StringComparison.OrdinalIgnoreCase) ? 29.7f : 37f;
            }

            return new
            {
                Items = new[] { new { KodeBarang = target.KodeBarang, Copies = 1 } },
                PaperMode = "roll",
                Preset = "custom",
                Template = SelectedTemplate,
                LabelTopInfo = SelectedTopInfo,
                LabelWidthMm = previewW,
                LabelHeightMm = previewH,
                Columns = 1,
                HorizontalGapMm = 0f,
                VerticalGapMm = 0f,
                PageMarginLeftMm = 0f,
                PageMarginTopMm = 0f,
                ShowStoreName,
                ShowName,
                ShowPrice,
                ShowUnit,
                ShowPlu,
                ShowRackCode,
                ShowWholesalePrice,
                CodeSource = SelectedCodeSource
            };
        }

        return new
        {
            Items = QueueItems.Select(x => new { KodeBarang = x.KodeBarang, Copies = x.Copies }).ToList(),
            PaperMode = layout.PaperMode,
            Preset = layout.Preset,
            Template = SelectedTemplate,
            LabelTopInfo = SelectedTopInfo,
            LabelWidthMm = layout.WidthMm,
            LabelHeightMm = layout.HeightMm,
            Columns = layout.Columns,
            HorizontalGapMm = layout.GapHMm,
            VerticalGapMm = layout.GapVMm,
            PageMarginLeftMm = layout.MarginLeftMm,
            PageMarginTopMm = layout.MarginTopMm,
            ShowStoreName,
            ShowName,
            ShowPrice,
            ShowUnit,
            ShowPlu,
            ShowRackCode,
            ShowWholesalePrice,
            CodeSource = SelectedCodeSource
        };
    }

    private void RenumberRows()
    {
        for (int i = 0; i < QueueItems.Count; i++)
            QueueItems[i].No = i + 1;
    }

    private void NotifyQueueChanged(bool invalidatePreview)
    {
        OnPropertyChanged(nameof(IsQueueEmpty));
        OnPropertyChanged(nameof(TotalSku));
        OnPropertyChanged(nameof(TotalCopies));
        OnPropertyChanged(nameof(TotalSkuText));
        OnPropertyChanged(nameof(TotalCopiesHeroText));
        OnPropertyChanged(nameof(EstimatedSummaryText));
        OnPropertyChanged(nameof(PreviewSpecText));
        if (invalidatePreview)
            PreviewInvalidated?.Invoke();
    }

    private void SetSpotlightSuccess(PriceTagQueueItemModel row, string header, string meta)
    {
        SpotlightHeaderText = header;
        SpotlightTitle = row.NamaBarang;
        SpotlightMeta = meta;
        SpotlightCopiesBadge = $"×{row.Copies}";
        IsSpotlightError = false;
        HasSpotlight = true;
    }

    private void SetSpotlightError(string title, string detail)
    {
        SpotlightHeaderText = "SCAN / ANTREAN GAGAL";
        SpotlightTitle = title;
        SpotlightMeta = detail;
        SpotlightCopiesBadge = "!";
        IsSpotlightError = true;
        HasSpotlight = true;
        ErrorMessage = detail;
    }

    private void ClearSpotlight()
    {
        HasSpotlight = false;
        IsSpotlightError = false;
        SpotlightTitle = string.Empty;
        SpotlightMeta = string.Empty;
        SpotlightCopiesBadge = string.Empty;
    }
}

public sealed partial class InternalUsageWorkspaceViewModel : DialogViewModelBase
{
    private static readonly CultureInfo IdCulture = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly StoreRuntimeSettings _storeSettings;
    private readonly string _storeName;

    public ObservableCollection<InternalUsageQueueItemModel> QueueItems { get; } = [];

    [ObservableProperty] private InternalUsageQueueItemModel? _selectedQueueItem;
    [ObservableProperty] private string _scanInput = string.Empty;
    [ObservableProperty] private string _kodeGudang;
    [ObservableProperty] private string _keterangan = string.Empty;
    [ObservableProperty] private bool _shouldPrintReceipt = true;

    [ObservableProperty] private string _spotlightHeaderText = "ITEM TERAKHIR MASUK DAFTAR";
    [ObservableProperty] private string _spotlightTitle = string.Empty;
    [ObservableProperty] private string _spotlightMeta = string.Empty;
    [ObservableProperty] private string _spotlightQtyBadge = string.Empty;
    [ObservableProperty] private string _spotlightSubtotalText = string.Empty;
    [ObservableProperty] private bool _hasSpotlight;
    [ObservableProperty] private bool _isSpotlightError;

    public int ReceiptColumns { get; set; } = 40;
    public string? LastCreatedNotrans { get; private set; }
    public string LastSavedKeterangan { get; private set; } = string.Empty;
    public IReadOnlyList<(string Kode, string Nama, decimal Qty)> LastSavedReceiptLines { get; private set; } = [];

    public event Action? ScanSucceeded;
    public event Action? ScanFailed;

    public bool IsQueueEmpty => QueueItems.Count == 0;
    public decimal TotalPokok => QueueItems.Sum(x => x.SubtotalHpp);
    public decimal TotalQty => QueueItems.Sum(x => x.Qty);
    public string TotalPokokText => $"Rp {TotalPokok.ToString("N0", IdCulture)}";
    public string ItemSummaryText => $"{QueueItems.Count} Item  •  {TotalQty:0.##} Qty";

    public string PreviewReceiptText => ReceiptFormatter.FormatInternalUsageText(
        _storeName,
        QueueItems.Count == 0 ? "DRAFT" : "PREVIEW-BHP",
        string.IsNullOrWhiteSpace(Keterangan) ? "Pemakaian Internal" : Keterangan.Trim(),
        QueueItems.Select(x => (x.KodeBarang, $"{x.NamaBarang} ({x.SatuanJual})", x.Qty)),
        ReceiptColumns);

    public InternalUsageWorkspaceViewModel(
        IKasirApiClient api,
        StoreRuntimeSettings? storeSettings = null,
        string storeName = "SIMPOS")
    {
        _api = api;
        _storeSettings = storeSettings ?? new StoreRuntimeSettings();
        _storeName = string.IsNullOrWhiteSpace(storeName) ? _storeSettings.NamaPerusahaan : storeName;
        _kodeGudang = string.IsNullOrWhiteSpace(_storeSettings.GudangPenjualan) ? "GD01" : _storeSettings.GudangPenjualan;
    }

    partial void OnSelectedQueueItemChanged(InternalUsageQueueItemModel? value)
    {
        foreach (var item in QueueItems)
            item.IsActiveRow = ReferenceEquals(item, value);
    }

    partial void OnKeteranganChanged(string value) =>
        OnPropertyChanged(nameof(PreviewReceiptText));

    [RelayCommand]
    public async Task ScanAndAddAsync()
    {
        var (qtyOverride, code) = PosCalculator.ParseBarcodeInput(ScanInput);
        if (string.IsNullOrEmpty(code))
            return;

        decimal qty = qtyOverride ?? 1m;
        if (await AddItemByCodeAsync(code, qty))
            ScanInput = string.Empty;
    }

    public async Task<bool> AddItemByCodeAsync(string code, decimal qtyToAdd = 1m)
    {
        var cleanCode = (code ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleanCode))
            return false;

        qtyToAdd = Math.Max(0.01m, qtyToAdd);
        IsBusy = true;
        ErrorMessage = null;
        InfoMessage = null;

        try
        {
            var res = await _api.QuoteItemAsync(cleanCode, 1m, ct: DialogToken);
            if (!res.Success || res.Data is null)
            {
                SetSpotlightError(
                    $"BARANG TIDAK DITEMUKAN: '{cleanCode}'",
                    res.Error ?? "Periksa kembali kode/barcode atau tekan F10 untuk mencari.");
                ScanFailed?.Invoke();
                return false;
            }

            var q = res.Data;
            var existing = QueueItems.FirstOrDefault(x =>
                string.Equals(x.KodeBarang, q.KodeBarang, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.SatuanJual, q.Satuan, StringComparison.OrdinalIgnoreCase));

            decimal projectedBaseQty = existing is not null
                ? (existing.Qty + qtyToAdd) * existing.JmlKonversi
                : qtyToAdd * q.JmlKonversi;

            if (!_storeSettings.IjinStokMin && q.StokAkhir < projectedBaseQty)
            {
                string msg = $"Stok '{q.NamaBarang}' tidak mencukupi (tersedia {q.StokAkhir:0.##} {q.SatuanDasar}, butuh {projectedBaseQty:0.##} {q.SatuanDasar}).";
                SetSpotlightError($"STOK KURANG: {q.NamaBarang}", msg);
                ScanFailed?.Invoke();
                return false;
            }

            if (existing is not null)
            {
                existing.Qty += qtyToAdd;
                existing.HargaBeli = q.HargaBeli;
                existing.StokAkhir = q.StokAkhir;
                existing.NotifyCalculated();
                SelectedQueueItem = existing;
                SetSpotlightSuccess(existing, "QTY PEMAKAIAN BERTAMBAH");
            }
            else
            {
                var row = new InternalUsageQueueItemModel
                {
                    No = QueueItems.Count + 1,
                    KodeBarang = q.KodeBarang,
                    NamaBarang = q.NamaBarang,
                    SatuanDasar = q.SatuanDasar,
                    SatuanJual = q.Satuan,
                    JmlKonversi = Math.Max(1m, q.JmlKonversi),
                    Qty = qtyToAdd,
                    HargaBeli = q.HargaBeli,
                    StokAkhir = q.StokAkhir
                };

                if (_storeSettings.AktifMultiSatuan)
                {
                    var unitsRes = await _api.GetItemUnitsAsync(q.KodeBarang, DialogToken);
                    if (unitsRes.Success && unitsRes.Data is { Count: > 0 })
                    {
                        foreach (var u in unitsRes.Data)
                            row.AvailableUnits.Add(u);
                    }
                }
                if (row.AvailableUnits.Count == 0)
                    row.AvailableUnits.Add(new UnitOption(q.Satuan, Math.Max(1m, q.JmlKonversi), q.HargaSatuan));

                QueueItems.Add(row);
                RenumberRows();
                SelectedQueueItem = row;
                SetSpotlightSuccess(row, "MASUK DAFTAR PEMAKAIAN BHP");
            }

            NotifyTotalsChanged();
            ScanSucceeded?.Invoke();
            return true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public bool ChangeQty(InternalUsageQueueItemModel row, decimal newQty)
    {
        if (newQty <= 0m)
        {
            RemoveItem(row);
            return true;
        }

        decimal newBase = newQty * row.JmlKonversi;
        if (!_storeSettings.IjinStokMin && row.StokAkhir < newBase)
        {
            string msg = $"Stok '{row.NamaBarang}' hanya tersisa {row.StokAkhir:0.##} {row.SatuanDasar}.";
            SetSpotlightError($"STOK TERBATAS: {row.NamaBarang}", msg);
            row.NotifyCalculated();
            return false;
        }

        ErrorMessage = null;
        row.Qty = newQty;
        row.NotifyCalculated();
        SelectedQueueItem = row;
        SetSpotlightSuccess(row, "QTY PEMAKAIAN DIPERBARUI");
        NotifyTotalsChanged();
        return true;
    }

    public bool ChangeUnit(InternalUsageQueueItemModel row, string newSatuan)
    {
        var opt = row.AvailableUnits.FirstOrDefault(u =>
            string.Equals(u.KodeSatuan, newSatuan, StringComparison.OrdinalIgnoreCase));
        if (opt is null)
            return false;

        decimal newBase = row.Qty * Math.Max(1m, opt.JmlKonversi);
        if (!_storeSettings.IjinStokMin && row.StokAkhir < newBase)
        {
            string msg = $"Stok '{row.NamaBarang}' ({row.StokAkhir:0.##} {row.SatuanDasar}) tidak cukup untuk {row.Qty:0.##} {opt.KodeSatuan}.";
            SetSpotlightError($"STOK KURANG ({opt.KodeSatuan})", msg);
            row.NotifyCalculated();
            return false;
        }

        ErrorMessage = null;
        row.SatuanJual = opt.KodeSatuan;
        row.JmlKonversi = Math.Max(1m, opt.JmlKonversi);
        row.NotifyCalculated();
        SelectedQueueItem = row;
        SetSpotlightSuccess(row, "SATUAN PEMAKAIAN DIPERBARUI");
        NotifyTotalsChanged();
        return true;
    }

    public void RemoveItem(InternalUsageQueueItemModel? row)
    {
        if (row is null)
            return;

        int idx = QueueItems.IndexOf(row);
        if (idx < 0)
            return;

        QueueItems.RemoveAt(idx);
        RenumberRows();

        if (QueueItems.Count > 0)
        {
            var next = QueueItems[Math.Min(idx, QueueItems.Count - 1)];
            SelectedQueueItem = next;
            SetSpotlightSuccess(next, "BARIS PEMAKAIAN AKTIF");
        }
        else
        {
            SelectedQueueItem = null;
            ClearSpotlight();
        }

        NotifyTotalsChanged();
    }

    [RelayCommand]
    public void ClearQueue()
    {
        QueueItems.Clear();
        SelectedQueueItem = null;
        ClearSpotlight();
        ErrorMessage = null;
        InfoMessage = null;
        NotifyTotalsChanged();
    }

    public Task<bool> SubmitAsync() => ExecuteGuardedAsync(async ct =>
    {
        if (QueueItems.Count == 0)
        {
            ErrorMessage = "Tambahkan minimal 1 barang yang dipakai terlebih dahulu.";
            return false;
        }

        string ket = string.IsNullOrWhiteSpace(Keterangan) ? "Pemakaian Internal" : Keterangan.Trim();
        var receiptSnapshot = QueueItems
            .Select(x => (x.KodeBarang, $"{x.NamaBarang} ({x.SatuanJual})", x.Qty))
            .ToList();

        var payload = new
        {
            kodeGudang = string.IsNullOrWhiteSpace(KodeGudang) ? "GD01" : KodeGudang.Trim(),
            keterangan = ket,
            items = QueueItems.Select(x => new { kodeBarang = x.KodeBarang, qty = x.BaseQty }).ToList()
        };

        var res = await _api.CreateInternalUsageAsync(payload, ct);
        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal menyimpan pemakaian internal.";
            return false;
        }

        LastCreatedNotrans = res.Data;
        LastSavedKeterangan = ket;
        LastSavedReceiptLines = receiptSnapshot;

        QueueItems.Clear();
        SelectedQueueItem = null;
        Keterangan = string.Empty;
        ClearSpotlight();
        NotifyTotalsChanged();
        InfoMessage = $"Pemakaian BHP tersimpan ({LastCreatedNotrans}).";
        return true;
    });

    public string BuildPrintableReceiptText(string notrans) =>
        ReceiptFormatter.FormatInternalUsageText(
            _storeName,
            notrans,
            LastSavedKeterangan,
            LastSavedReceiptLines,
            ReceiptColumns);

    private void RenumberRows()
    {
        for (int i = 0; i < QueueItems.Count; i++)
            QueueItems[i].No = i + 1;
    }

    private void NotifyTotalsChanged()
    {
        OnPropertyChanged(nameof(IsQueueEmpty));
        OnPropertyChanged(nameof(TotalPokok));
        OnPropertyChanged(nameof(TotalQty));
        OnPropertyChanged(nameof(TotalPokokText));
        OnPropertyChanged(nameof(ItemSummaryText));
        OnPropertyChanged(nameof(PreviewReceiptText));
    }

    private void SetSpotlightSuccess(InternalUsageQueueItemModel row, string header)
    {
        SpotlightHeaderText = header;
        SpotlightTitle = row.NamaBarang;
        SpotlightMeta = row.MetaText;
        SpotlightQtyBadge = $"{row.Qty:0.##} {row.SatuanJual}";
        SpotlightSubtotalText = row.SubtotalHppFormatted;
        IsSpotlightError = false;
        HasSpotlight = true;
    }

    private void SetSpotlightError(string title, string detail)
    {
        SpotlightHeaderText = "STOK / INPUT BERMASALAH";
        SpotlightTitle = title;
        SpotlightMeta = detail;
        SpotlightQtyBadge = "!";
        SpotlightSubtotalText = string.Empty;
        IsSpotlightError = true;
        HasSpotlight = true;
        ErrorMessage = detail;
    }

    private void ClearSpotlight()
    {
        HasSpotlight = false;
        IsSpotlightError = false;
        SpotlightTitle = string.Empty;
        SpotlightMeta = string.Empty;
        SpotlightQtyBadge = string.Empty;
        SpotlightSubtotalText = string.Empty;
    }
}

